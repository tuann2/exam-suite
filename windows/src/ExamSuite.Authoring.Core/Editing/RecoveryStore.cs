using System.Globalization;
using System.Text.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Authoring.Editing;

/// <summary>Nháp còn lại của một lần app tắt đột ngột (không cửa sổ nào đang giữ).</summary>
public sealed record RecoveredDraft(Guid DocumentId, string Directory, string? OriginalPath, string Title, DateTimeOffset SavedAt);

/// <summary>
/// Nháp khôi phục sau crash của bản Admin (windows.md: WinUI 3 không có <c>DocumentGroup</c>/Versions như macOS): mỗi cửa sổ
/// soạn đề giữ một thư mục <c>Recovery\&lt;DocumentId&gt;\</c> với <c>draft.exam</c> (gói đầy đủ, ghi nguyên tử),
/// <c>info.json</c> (file gốc, tên đề, thời điểm) và file <c>lock</c> mở độc quyền suốt đời cửa sổ. Lưu hay đóng sạch thì
/// xoá thư mục; lần mở sau, thư mục có <c>lock</c> mở được (không ai giữ) là nháp của lần tắt đột ngột.
/// </summary>
public sealed class RecoveryStore(string directory)
{
    public const string DraftFile = "draft.exam";
    public const string InfoFile = "info.json";
    public const string LockFile = "lock";

    public string Directory { get; } = directory;

    /// <summary>Giữ thư mục nháp cho một cửa sổ (tạo nếu chưa có). Hai cửa sổ không giữ chung một thư mục.</summary>
    public RecoverySlot Claim(Guid documentId)
    {
        var dir = Path.Combine(Directory, documentId.ToString("D"));
        System.IO.Directory.CreateDirectory(dir);
        var lockStream = new FileStream(Path.Combine(dir, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        return new RecoverySlot(dir, lockStream);
    }

    /// <summary>Nháp của các lần tắt đột ngột, mới nhất trước. Thư mục hỏng (thiếu nháp/info) bị bỏ qua, không xoá.</summary>
    public IReadOnlyList<RecoveredDraft> FindOrphans()
    {
        if (!System.IO.Directory.Exists(Directory)) return [];
        var found = new List<RecoveredDraft>();
        foreach (var dir in System.IO.Directory.EnumerateDirectories(Directory))
        {
            if (!Guid.TryParseExact(Path.GetFileName(dir), "D", out var id)) continue;
            if (!IsFree(Path.Combine(dir, LockFile))) continue;
            if (!File.Exists(Path.Combine(dir, DraftFile)))
            {
                // Cửa sổ mở rồi đóng đột ngột trước lần ghi nháp đầu: không có gì để khôi phục.
                TryDelete(dir);
                continue;
            }
            // info.json thiếu hay hỏng (tắt giữa hai lần ghi): vẫn cứu nháp, không gắn file gốc, tên lấy từ nháp.
            var (original, title, savedAt) = ReadInfo(Path.Combine(dir, InfoFile)) ?? FallbackInfo(Path.Combine(dir, DraftFile));
            found.Add(new RecoveredDraft(id, dir, original, title, savedAt));
        }
        return found.OrderByDescending(d => d.SavedAt).ToList();
    }

    /// <summary>Mở nháp thành tài liệu (gắn với file gốc nếu có, coi là đã sửa) và giữ lại thư mục cho cửa sổ mới.</summary>
    public (AuthoringDocument Document, RecoverySlot Slot) Restore(RecoveredDraft draft)
    {
        var slot = Claim(draft.DocumentId);
        try
        {
            return (AuthoringDocument.Recovered(draft.DocumentId, Path.Combine(draft.Directory, DraftFile), draft.OriginalPath), slot);
        }
        catch
        {
            slot.Dispose();
            throw;
        }
    }

    /// <summary>Bỏ nháp (người dùng chọn Không khôi phục).</summary>
    public void Discard(RecoveredDraft draft)
    {
        using var slot = Claim(draft.DocumentId);
        slot.Discard();
    }

    private static void TryDelete(string dir)
    {
        try
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool IsFree(string lockPath)
    {
        try
        {
            using var _ = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static (string? Original, string Title, DateTimeOffset SavedAt) FallbackInfo(string draftPath)
    {
        var savedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(draftPath), TimeSpan.Zero);
        try
        {
            return (null, ExamPackageReader.Read(draftPath, ReadMode.Lenient).Exam.Title, savedAt);
        }
        catch (ExamFileError)
        {
            return (null, Path.GetFileName(Path.GetDirectoryName(draftPath)) ?? "", savedAt);
        }
    }

    private static (string? Original, string Title, DateTimeOffset SavedAt)? ReadInfo(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            var original = root.TryGetProperty("originalPath", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var title = root.GetProperty("title").GetString() ?? "";
            var savedAt = DateTimeOffset.Parse(root.GetProperty("savedAt").GetString() ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            return (original, title, savedAt);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>
/// Thư mục nháp của một cửa sổ soạn đề. Ghi nháp chạy nền được: mỗi lần chụp nội dung lấy một số thế hệ
/// (<see cref="NextGeneration"/>); <see cref="Write"/> chỉ ghi khi số đó còn là mới nhất, và <see cref="Clear"/>,
/// <see cref="Discard"/>, <see cref="Dispose"/> nâng thế hệ, nên một lần ghi nền chậm không bao giờ dựng lại nháp cũ sau
/// khi đã lưu hay ghi đè nháp mới hơn.
/// </summary>
public sealed class RecoverySlot : IDisposable
{
    private readonly object _gate = new();
    private FileStream? _lock;
    private long _generation;

    internal RecoverySlot(string directory, FileStream lockStream)
    {
        Directory = directory;
        _lock = lockStream;
    }

    public string Directory { get; }

    /// <summary>Số thế hệ cho một lần chụp nội dung sắp ghi (gọi trên luồng chụp, trước khi đưa việc ghi ra nền).</summary>
    public long NextGeneration()
    {
        lock (_gate) return ++_generation;
    }

    /// <summary>
    /// Ghi nháp: gói đầy đủ của đề lúc chụp và info.json. Bỏ qua nếu thư mục đã bỏ hoặc <paramref name="generation"/> không
    /// còn là lần chụp mới nhất. <c>true</c> nếu đã ghi.
    /// </summary>
    public bool Write(Exam exam, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> media, string? originalPath, long generation, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            if (_lock is null || generation != _generation) return false;
            ExamPackageWriter.WriteAtomically(exam, media, Path.Combine(Directory, RecoveryStore.DraftFile));
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                if (originalPath is not null) json.WriteString("originalPath", originalPath);
                json.WriteString("title", exam.Title);
                json.WriteString("savedAt", (now ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                json.WriteEndObject();
            }
            var info = Path.Combine(Directory, RecoveryStore.InfoFile);
            var temp = info + ".tmp";
            try
            {
                File.WriteAllBytes(temp, buffer.ToArray());
                MoveWithRetry(temp, info);
            }
            finally
            {
                TryDelete(temp);
            }
            return true;
        }
    }

    /// <summary>Đổi tên đè; trình diệt virus hay bộ đánh chỉ mục có thể giữ file trong chốc lát.</summary>
    private static void MoveWithRetry(string source, string target)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 20 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Đề vừa lưu, hoặc Hoàn tác về đúng bản đã lưu: xoá nháp nhưng giữ khoá (cửa sổ còn mở).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _generation++;
            TryDelete(Path.Combine(Directory, RecoveryStore.DraftFile));
            TryDelete(Path.Combine(Directory, RecoveryStore.InfoFile));
        }
    }

    /// <summary>Bỏ nháp: nhả khoá và xoá thư mục. Lỗi xoá (trình diệt virus giữ file) bỏ qua; lần mở sau dọn tiếp.</summary>
    public void Discard()
    {
        lock (_gate)
        {
            _generation++;
            _lock?.Dispose();
            _lock = null;
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Nhả khoá, giữ nháp (app tắt mà cửa sổ chưa đóng sạch: lần sau hỏi khôi phục).</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _generation++;
            _lock?.Dispose();
            _lock = null;
        }
    }
}
