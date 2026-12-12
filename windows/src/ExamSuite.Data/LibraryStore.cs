using System.Globalization;
using ExamSuite.Core.Packaging;
using Microsoft.Data.Sqlite;

namespace ExamSuite.Data;

/// <summary>Kết quả thêm một file vào Thư viện (library.md, Thêm đề và phương án 1, 2).</summary>
public abstract record AddOutcome(string Path)
{
    public sealed record Added(LibraryEntry Entry, EntryStatus Status) : AddOutcome(Entry.Path);

    /// <summary>Cùng file đã có: chọn đề đó, báo "Đề đã có trong thư viện" (kèm trạng thái mới nhất sau khi đọc).</summary>
    public sealed record AlreadyInLibrary(LibraryEntry Entry, EntryStatus? Status = null) : AddOutcome(Entry.Path);

    /// <summary>Cùng id đề từ file khác: hỏi "Dùng file mới" / "Huỷ"; chọn Dùng file mới thì gọi <see cref="LibraryStore.UseNewFile"/>.</summary>
    public sealed record SameExamDifferentFile(LibraryEntry Existing, string NewPath, Inspection Inspection) : AddOutcome(NewPath);

    /// <summary>Không thêm (bản Học viên: đề không Sẵn sàng; không phải file đề), kèm lý do; nếu trùng đường dẫn mục đã có thì kèm trạng thái mới để cập nhật thẻ.</summary>
    public sealed record Rejected(string RejectedPath, FileProblem Problem, VerdictKind? Verdict, Guid? ExistingExamId = null, EntryStatus? ExistingStatus = null) : AddOutcome(RejectedPath);
}

/// <summary>Kết quả Tìm file… cho đề mất file (library.md phương án 6): file chọn phải có cùng id đề.</summary>
public abstract record RelocateOutcome
{
    public sealed record Relocated(LibraryEntry Entry, EntryStatus Status) : RelocateOutcome;

    public sealed record DifferentExam(Guid? FoundExamId) : RelocateOutcome;

    public sealed record Unreadable(FileProblem Problem) : RelocateOutcome;
}

/// <summary>Mục vừa xoá khỏi Thư viện, giữ để Hoàn tác (không xoá file, không xoá lịch sử thi).</summary>
public sealed record RemovedEntry(LibraryEntry Entry);

/// <summary>
/// Kho Thư viện của một bản app (docs/product/library.md, windows.md): mỗi id đề một mục, file tham chiếu tại chỗ bằng
/// đường dẫn đầy đủ, lần thi gắn với id đề và còn lại khi đề bị xoá, cài đặt nhỏ. Mọi phương thức an toàn giữa các luồng
/// (mỗi thao tác một kết nối, ghi trong khoá); đọc file đề là việc chậm, giao diện gọi trên luồng nền.
/// </summary>
public sealed class LibraryStore
{
    private readonly LibraryDatabase _db;
    private readonly Lock _write = new();

    public LibraryStore(LibraryDatabase db, AppVariant variant)
    {
        _db = db;
        Variant = variant;
    }

    public AppVariant Variant { get; }

    public string? RecoveredFrom => _db.RecoveredFrom;

    public static LibraryStore Open(string directory, AppVariant variant) => new(LibraryDatabase.Open(directory), variant);

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), PathComparison);

    public static bool IsExamFile(string path) =>
        ExamSourceReader.IsOef(path) || string.Equals(System.IO.Path.GetExtension(path), "." + ExamFormat.FileExtension, StringComparison.OrdinalIgnoreCase);

    // ---------- Mục thư viện ----------

    public IReadOnlyList<LibraryEntry> Entries()
    {
        using var c = _db.Connect();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT * FROM entries ORDER BY added_at, exam_id;";
        using var r = q.ExecuteReader();
        var list = new List<LibraryEntry>();
        while (r.Read()) list.Add(ReadEntry(r));
        return list;
    }

    public LibraryEntry? Entry(Guid examId)
    {
        using var c = _db.Connect();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT * FROM entries WHERE exam_id = $id;";
        q.Parameters.AddWithValue("$id", examId.ToString());
        using var r = q.ExecuteReader();
        return r.Read() ? ReadEntry(r) : null;
    }

    /// <summary>Thêm một file (đọc theo chế độ của bản app; chậm, gọi trên luồng nền).</summary>
    public AddOutcome Add(string path, DateTimeOffset? now = null, bool isSample = false)
    {
        var full = System.IO.Path.GetFullPath(path);
        if (!IsExamFile(full)) return new AddOutcome.Rejected(full, new FileProblem(FileProblemKind.NotExamFile, FileName: System.IO.Path.GetFileName(full)), null);
        var inspection = ExamFileInspector.Inspect(full);
        lock (_write)
        {
            // Đúng file của mục đã có: cập nhật thẻ theo lần đọc vừa rồi (kể cả khi file vừa sửa lại hoặc mới hỏng; như bản Swift).
            if (inspection.ExamId is { } foundId && Entry(foundId) is { } sameEntry && SamePath(sameEntry.Path, full))
            {
                var updated = sameEntry with { Facts = inspection.Facts, Summary = inspection.Summary ?? sameEntry.Summary };
                if (updated != sameEntry) Upsert(updated);
                return new AddOutcome.AlreadyInLibrary(updated, inspection.StatusFor(Variant));
            }
            if (!inspection.IsAcceptedBy(Variant) || inspection.ExamId is not { } examId || inspection.Summary is null)
            {
                var problem = inspection.Problem ?? new FileProblem(FileProblemKind.Package);
                var matched = Entries().FirstOrDefault(e => SamePath(e.Path, full));
                if (matched is not null)
                {
                    // File không tồn tại hoặc vị trí cũ nay chứa một đề khác: thẻ cũ chuyển Missing, không ghi đè Summary/Facts.
                    if (inspection.ExamId is not null || inspection.Facts is null)
                    {
                        return new AddOutcome.Rejected(full, problem, inspection.Verdict, matched.ExamId, EntryStatus.Missing);
                    }
                    // Cùng vị trí, không đọc được id đề (file hỏng / bản mới hơn / .oef lỗi): cập nhật Facts (giữ Summary cũ) và trạng thái.
                    var updated = matched with { Facts = inspection.Facts };
                    if (updated != matched) Upsert(updated);
                    return new AddOutcome.Rejected(full, problem, inspection.Verdict, matched.ExamId, inspection.StatusFor(Variant));
                }
                return new AddOutcome.Rejected(full, problem, inspection.Verdict);
            }
            if (Entry(examId) is { } existing)
            {
                return new AddOutcome.SameExamDifferentFile(existing, full, inspection);
            }
            var entry = new LibraryEntry(examId, full, isSample, now ?? DateTimeOffset.UtcNow, inspection.Facts, inspection.Summary);
            Upsert(entry);
            return new AddOutcome.Added(entry, inspection.StatusFor(Variant));
        }
    }

    /// <summary>"Dùng file mới": mục của id đề đó trỏ sang file mới (giữ ngày thêm, lịch sử thi; không còn là đề mẫu).</summary>
    public LibraryEntry UseNewFile(AddOutcome.SameExamDifferentFile choice)
    {
        lock (_write)
        {
            var current = Entry(choice.Existing.ExamId) ?? choice.Existing;
            var entry = current with { Path = choice.NewPath, IsSample = false, Facts = choice.Inspection.Facts, Summary = choice.Inspection.Summary! };
            Upsert(entry);
            return entry;
        }
    }

    /// <summary>Tìm file… cho một mục: file chọn phải đọc được theo chế độ của bản app và có cùng id đề.</summary>
    public RelocateOutcome Relocate(Guid examId, string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        if (!IsExamFile(full)) return new RelocateOutcome.Unreadable(new FileProblem(FileProblemKind.NotExamFile, FileName: System.IO.Path.GetFileName(full)));
        var inspection = ExamFileInspector.Inspect(full);
        if (inspection.ExamId is null)
        {
            return new RelocateOutcome.Unreadable(inspection.Problem ?? new FileProblem(FileProblemKind.Package));
        }
        if (inspection.ExamId != examId) return new RelocateOutcome.DifferentExam(inspection.ExamId);
        if (!inspection.IsAcceptedBy(Variant))
        {
            return new RelocateOutcome.Unreadable(inspection.Problem ?? new FileProblem(FileProblemKind.Package));
        }
        lock (_write)
        {
            var existing = Entry(examId) ?? throw new InvalidOperationException($"không có mục {examId}"); // l10n-ignore
            var entry = existing with { Path = full, IsSample = false, Facts = inspection.Facts, Summary = inspection.Summary ?? existing.Summary };
            Upsert(entry);
            return new RelocateOutcome.Relocated(entry, inspection.StatusFor(Variant));
        }
    }

    /// <summary>Xoá mục khỏi Thư viện (không xoá file, không xoá lịch sử thi); giữ kết quả để Hoàn tác.</summary>
    public RemovedEntry? Remove(Guid examId)
    {
        lock (_write)
        {
            if (Entry(examId) is not { } entry) return null;
            using var c = _db.Connect();
            using var d = c.CreateCommand();
            d.CommandText = "DELETE FROM entries WHERE exam_id = $id;";
            d.Parameters.AddWithValue("$id", examId.ToString());
            d.ExecuteNonQuery();
            return new RemovedEntry(entry);
        }
    }

    /// <summary>Hoàn tác xoá. Trong lúc đó id đề đã được thêm lại từ file khác thì giữ mục mới.</summary>
    public bool Restore(RemovedEntry removed)
    {
        lock (_write)
        {
            if (Entry(removed.Entry.ExamId) is not null) return false;
            Upsert(removed.Entry);
            return true;
        }
    }

    /// <summary>
    /// Làm mới trạng thái của một mục (khi mở app, khi cửa sổ được kích hoạt lại): file không còn → Không tìm thấy file;
    /// kích thước và thời gian sửa như lần đọc trước và <paramref name="previous"/> đã có kết luận → giữ kết luận; khác thì
    /// đọc lại và cập nhật thông tin thẻ. Vị trí cũ giờ chứa đề khác → Không tìm thấy file.
    /// </summary>
    public (LibraryEntry Entry, EntryStatus Status) Refresh(LibraryEntry entry, EntryStatus? previous = null)
    {
        var facts = FileFacts.Of(entry.Path);
        if (facts is null) return (entry, EntryStatus.Missing);
        if (previous is { Kind: not (EntryStatusKind.Checking or EntryStatusKind.Missing) } && facts == entry.Facts) return (entry, previous);
        var inspection = ExamFileInspector.Inspect(entry.Path);
        // File biến mất giữa lúc đọc: không tìm thấy, không phải file hỏng (như ExamFileInspector.refresh của bản Swift).
        if (inspection.ExamId is null && FileFacts.Of(entry.Path) is null) return (entry, EntryStatus.Missing);
        if (inspection.ExamId is { } id && id != entry.ExamId) return (entry, EntryStatus.Missing);
        lock (_write)
        {
            var current = Entry(entry.ExamId);
            if (current is null) return (entry, inspection.StatusFor(Variant));
            if (!SamePath(current.Path, entry.Path)) return (current, previous ?? EntryStatus.Checking);
            var toSave = current with { Facts = inspection.Facts, Summary = inspection.Summary ?? current.Summary };
            if (toSave != current) Upsert(toSave);
            return (toSave, inspection.StatusFor(Variant));
        }
    }

    /// <summary>ISO-8601 UTC cố định độ rộng để thứ tự từ điển trong SQLite khớp tuyệt đối thứ tự thời gian (không lệch múi giờ/DST).</summary>
    private static string UtcIso(DateTimeOffset value) => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private void Upsert(LibraryEntry e)
    {
        using var c = _db.Connect();
        using var u = c.CreateCommand();
        u.CommandText = """
            INSERT INTO entries (exam_id, path, is_sample, added_at, file_size, file_mtime, title, code, question_count,
                section_count, image_count, time_limit_minutes, pass_percent, hide_answers, format_version)
            VALUES ($id, $path, $sample, $added, $size, $mtime, $title, $code, $q, $s, $img, $time, $pass, $hide, $fv)
            ON CONFLICT(exam_id) DO UPDATE SET path = $path, is_sample = $sample, added_at = $added, file_size = $size,
                file_mtime = $mtime, title = $title, code = $code, question_count = $q, section_count = $s,
                image_count = $img, time_limit_minutes = $time, pass_percent = $pass, hide_answers = $hide, format_version = $fv;
            """;
        u.Parameters.AddWithValue("$id", e.ExamId.ToString());
        u.Parameters.AddWithValue("$path", e.Path);
        u.Parameters.AddWithValue("$sample", e.IsSample ? 1 : 0);
        u.Parameters.AddWithValue("$added", UtcIso(e.AddedAt));
        u.Parameters.AddWithValue("$size", (object?)e.Facts?.Size ?? DBNull.Value);
        u.Parameters.AddWithValue("$mtime", (object?)e.Facts?.LastWriteUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) ?? DBNull.Value);
        u.Parameters.AddWithValue("$title", e.Summary.Title);
        u.Parameters.AddWithValue("$code", (object?)e.Summary.Code ?? DBNull.Value);
        u.Parameters.AddWithValue("$q", e.Summary.QuestionCount);
        u.Parameters.AddWithValue("$s", e.Summary.SectionCount);
        u.Parameters.AddWithValue("$img", e.Summary.ImageCount);
        u.Parameters.AddWithValue("$time", e.Summary.TimeLimitMinutes);
        u.Parameters.AddWithValue("$pass", e.Summary.PassPercent);
        u.Parameters.AddWithValue("$hide", e.Summary.HideAnswers ? 1 : 0);
        u.Parameters.AddWithValue("$fv", e.Summary.FormatVersion);
        u.ExecuteNonQuery();
    }

    private static LibraryEntry ReadEntry(SqliteDataReader r)
    {
        FileFacts? facts = r["file_size"] is long size && r["file_mtime"] is string mtime
            ? new FileFacts(size, DateTime.Parse(mtime, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
            : null;
        return new LibraryEntry(
            Guid.Parse((string)r["exam_id"]),
            (string)r["path"],
            (long)r["is_sample"] != 0,
            DateTimeOffset.Parse((string)r["added_at"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            facts,
            new ExamSummary(
                (string)r["title"],
                r["code"] as string,
                (int)(long)r["question_count"],
                (int)(long)r["section_count"],
                (int)(long)r["image_count"],
                (int)(long)r["time_limit_minutes"],
                (int)(long)r["pass_percent"],
                (long)r["hide_answers"] != 0,
                (long)r["format_version"]));
    }

    // ---------- Lần thi ----------

    public void SaveAttempt(AttemptRecord a)
    {
        lock (_write)
        {
            using var c = _db.Connect();
            using var i = c.CreateCommand();
            i.CommandText = """
                INSERT INTO attempts (id, exam_id, exam_title, candidate_name, mode, started_at, submitted_at, elapsed_seconds,
                    score1000, percent, passed, total, correct, payload)
                VALUES ($id, $exam, $title, $name, $mode, $start, $submit, $elapsed, $s1000, $pct, $passed, $total, $correct, $payload);
                """;
            i.Parameters.AddWithValue("$id", a.Id.ToString());
            i.Parameters.AddWithValue("$exam", a.ExamId.ToString());
            i.Parameters.AddWithValue("$title", a.ExamTitle);
            i.Parameters.AddWithValue("$name", a.CandidateName);
            i.Parameters.AddWithValue("$mode", a.Mode);
            i.Parameters.AddWithValue("$start", UtcIso(a.StartedAt));
            i.Parameters.AddWithValue("$submit", UtcIso(a.SubmittedAt));
            i.Parameters.AddWithValue("$elapsed", a.ElapsedSeconds);
            i.Parameters.AddWithValue("$s1000", a.Score1000);
            i.Parameters.AddWithValue("$pct", a.Percent);
            i.Parameters.AddWithValue("$passed", a.Passed ? 1 : 0);
            i.Parameters.AddWithValue("$total", a.Total);
            i.Parameters.AddWithValue("$correct", a.Correct);
            i.Parameters.AddWithValue("$payload", a.Payload);
            i.ExecuteNonQuery();
        }
    }

    /// <summary>Lần thi, mới nhất trước; lọc theo đề khi có <paramref name="examId"/>.</summary>
    public IReadOnlyList<AttemptRecord> Attempts(Guid? examId = null)
    {
        using var c = _db.Connect();
        using var q = c.CreateCommand();
        q.CommandText = examId is null
            ? "SELECT * FROM attempts ORDER BY submitted_at DESC, started_at DESC, id;"
            : "SELECT * FROM attempts WHERE exam_id = $exam ORDER BY submitted_at DESC, started_at DESC, id;";
        if (examId is { } id) q.Parameters.AddWithValue("$exam", id.ToString());
        using var r = q.ExecuteReader();
        var list = new List<AttemptRecord>();
        while (r.Read()) list.Add(ReadAttempt(r));
        return list;
    }

    public AttemptRecord? Attempt(Guid id)
    {
        using var c = _db.Connect();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT * FROM attempts WHERE id = $id;";
        q.Parameters.AddWithValue("$id", id.ToString());
        using var r = q.ExecuteReader();
        return r.Read() ? ReadAttempt(r) : null;
    }

    /// <summary>Lần thi gần nhất của mỗi đề (cho thẻ đề và sắp xếp theo Gần đây, Điểm lần trước).</summary>
    public IReadOnlyDictionary<Guid, AttemptRecord> LatestAttempts() =>
        Attempts().GroupBy(a => a.ExamId).ToDictionary(g => g.Key, g => g.First());

    private static AttemptRecord ReadAttempt(SqliteDataReader r) => new(
        Guid.Parse((string)r["id"]),
        Guid.Parse((string)r["exam_id"]),
        (string)r["exam_title"],
        (string)r["candidate_name"],
        (string)r["mode"],
        DateTimeOffset.Parse((string)r["started_at"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DateTimeOffset.Parse((string)r["submitted_at"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        (double)r["elapsed_seconds"],
        (int)(long)r["score1000"],
        (int)(long)r["percent"],
        (long)r["passed"] != 0,
        (int)(long)r["total"],
        (int)(long)r["correct"],
        (string)r["payload"]);

    // ---------- Cài đặt nhỏ ----------

    public string? Setting(string key)
    {
        using var c = _db.Connect();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT value FROM settings WHERE key = $key;";
        q.Parameters.AddWithValue("$key", key);
        return q.ExecuteScalar() as string;
    }

    public void SetSetting(string key, string? value)
    {
        lock (_write)
        {
            using var c = _db.Connect();
            using var u = c.CreateCommand();
            if (value is null)
            {
                u.CommandText = "DELETE FROM settings WHERE key = $key;";
            }
            else
            {
                u.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = $value;";
                u.Parameters.AddWithValue("$value", value);
            }
            u.Parameters.AddWithValue("$key", key);
            u.ExecuteNonQuery();
        }
    }
}
