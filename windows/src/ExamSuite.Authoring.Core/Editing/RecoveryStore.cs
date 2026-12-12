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
            if (ReadInfo(Path.Combine(dir, InfoFile)) is not var (original, title, savedAt)) continue;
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

/// <summary>Thư mục nháp của một cửa sổ soạn đề. Ghi nháp chạy nền được (khoá nội bộ); <see cref="Discard"/> khi lưu/đóng sạch.</summary>
public sealed class RecoverySlot : IDisposable
{
    private readonly object _gate = new();
    private FileStream? _lock;

    internal RecoverySlot(string directory, FileStream lockStream)
    {
        Directory = directory;
        _lock = lockStream;
    }

    public string Directory { get; }

    /// <summary>Ghi nháp: gói đầy đủ của đề lúc gọi (ảnh còn dùng) và info.json. Bỏ qua nếu thư mục đã bỏ.</summary>
    public void Write(Exam exam, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> media, string? originalPath, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            if (_lock is null) return;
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
            File.WriteAllBytes(temp, buffer.ToArray());
            File.Move(temp, info, overwrite: true);
        }
    }

    /// <summary>Đề vừa lưu: xoá nháp nhưng giữ khoá (cửa sổ còn mở, sửa tiếp thì ghi nháp mới).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            foreach (var name in new[] { RecoveryStore.DraftFile, RecoveryStore.InfoFile })
            {
                try
                {
                    File.Delete(Path.Combine(Directory, name));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>Bỏ nháp: nhả khoá và xoá thư mục. Lỗi xoá (trình diệt virus giữ file) bỏ qua; lần mở sau dọn tiếp.</summary>
    public void Discard()
    {
        lock (_gate)
        {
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
            _lock?.Dispose();
            _lock = null;
        }
    }
}
