using System.IO.Compression;
using System.Text;
using ExamSuite.Core.Json;
using ExamSuite.Core.Validation;

namespace ExamSuite.Core.Packaging;

/// <summary>
/// Đọc gói <c>.exam</c> (docs/product/exam-format.md), cùng kết luận với <c>ExamPackageReader</c> của bản macOS và lõi
/// Kotlin trên oracle chung (fixtures/expected-verdicts.json, fixtures/invalid-json, fixtures/packages). Thứ tự kiểm:
/// zip mở được → entry (đếm mọi entry, trùng tên <c>exam.json</c>/ảnh thì từ chối) → có <c>exam.json</c> → giải nén có
/// trần → độ sâu ≤ trần → UTF-8 → phân tích JSON → gốc là object → <c>formatVersion</c> → chuyển phiên bản →
/// (chỉ nghiêm) dấu phẩy thừa → khoá trùng → trường lạ → <c>null</c> → giải mã model → kiểm từng ảnh (trần, CRC) →
/// (chỉ nghiêm) đường dẫn ảnh → ảnh thiếu → kiểm đề.
/// <para>
/// Dùng <c>System.IO.Compression.ZipArchive</c>: đọc mục lục trung tâm như ZIPFoundation; tên không cờ UTF-8 đọc bằng
/// Latin-1 (mọi bảng mã một byte tương thích ASCII cho cùng kết luận: chỉ tên ASCII như <c>exam.json</c>,
/// <c>media/&lt;hex&gt;.&lt;đuôi&gt;</c> có nghĩa). CRC tự so (không phụ thuộc phiên bản .NET có kiểm hay không).
/// File đề mở với <c>FileShare.ReadWrite | FileShare.Delete</c> và đóng ngay, để bản Admin ghi đè được file đang được
/// Thư viện tham chiếu (plan-windows-v1.md, bẫy khoá file).
/// </para>
/// </summary>
public static class ExamPackageReader
{
    public static ExamPackage Read(string path, ReadMode mode = ReadMode.Strict, ExamPackageLimits? limits = null)
    {
        using var stream = OpenShared(path);
        return Read(stream, mode, limits);
    }

    public static ExamPackage Read(Stream stream, ReadMode mode = ReadMode.Strict, ExamPackageLimits? limits = null)
    {
        using var zip = OpenZip(stream);
        return Read(zip, mode, limits ?? ExamPackageLimits.Default);
    }

    /// <summary>
    /// Đọc gói kèm byte mọi ảnh hợp lệ trong một lượt giải nén của một lần mở file (bản Admin mở đề để sửa: ảnh phải nằm
    /// trong bộ nhớ để lưu lại): đề và ảnh cùng một phiên bản file, trần dung lượng tính chung với <c>exam.json</c>.
    /// </summary>
    public static (ExamPackage Package, IReadOnlyDictionary<string, byte[]> Media) ReadWithMedia(string path, ReadMode mode, ExamPackageLimits? limits = null)
    {
        var l = limits ?? ExamPackageLimits.Default;
        using var stream = OpenShared(path);
        using var zip = OpenZip(stream);
        var media = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var package = Read(zip, mode, l, media);
        return (package, media);
    }

    /// <summary>Ảnh của đề đã đọc từ chính file đó, kiểm lại trần và CRC.</summary>
    public static byte[] ReadMedia(string path, string mediaPath, ExamPackageLimits? limits = null)
    {
        if (!MediaNaming.IsValidPath(mediaPath)) throw new ExamFileError.InvalidMediaPath([mediaPath]);
        var l = limits ?? ExamPackageLimits.Default;
        using var stream = OpenShared(path);
        using var zip = OpenZip(stream);
        // File tham chiếu tại chỗ có thể đổi sau lần đọc trước: đếm entry và chặn trùng tên như lúc đọc (review PR #17, mục 7).
        ZipArchiveEntry? entry = null;
        var count = 0;
        foreach (var e in Entries(zip))
        {
            if (++count > l.EntryCount) throw new ExamFileError.TooLarge(ExamPackageLimits.EntryCountName, l.EntryCount);
            if (IsSkipped(e) || e.FullName != mediaPath) continue;
            if (entry is not null) throw new ExamFileError.DuplicateEntry(mediaPath);
            entry = e;
        }
        if (entry is null) throw new ExamFileError.MissingMedia([mediaPath]);
        return Extract(entry, l.MediaEntryBytes, new Budget(l.TotalUncompressedBytes), keep: true)!;
    }

    /// <summary>Mở file đề để đọc, không chặn ghi/xoá của tiến trình khác; lỗi hệ thống file → <see cref="ExamFileError.Unreadable"/>.</summary>
    public static FileStream OpenShared(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ExamFileError.Unreadable(e.GetType().Name + ": " + e.Message);
        }
    }

    private static ZipArchive OpenZip(Stream stream)
    {
        try
        {
            return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.Latin1);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            throw new ExamFileError.NotAZipArchive();
        }
    }

    private static IReadOnlyList<ZipArchiveEntry> Entries(ZipArchive zip)
    {
        try
        {
            return zip.Entries;
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            throw new ExamFileError.NotAZipArchive();
        }
    }

    /// <summary>
    /// Entry không phải file thường bị bỏ qua (exam-format.md: thư mục, symlink…; như <c>entry.type == .file</c> của bản
    /// Swift): tên kết thúc bằng <c>/</c>, hoặc kiểu Unix trong 16 bit cao của thuộc tính ngoài là thư mục hay symlink.
    /// Zip tạo trên Windows chỉ dùng 16 bit thấp nên không bị bỏ nhầm.
    /// </summary>
    internal static bool IsSkipped(ZipArchiveEntry entry)
    {
        if (entry.FullName.EndsWith('/')) return true;
        var unixType = ((uint)entry.ExternalAttributes >> 16) & 0xF000u;
        return unixType is 0xA000u or 0x4000u;
    }

    /// <param name="keepMedia">Khác null thì giữ byte của mọi ảnh hợp lệ vào đây, trong cùng lượt giải nén và cùng ngân sách.</param>
    private static ExamPackage Read(ZipArchive zip, ReadMode mode, ExamPackageLimits limits, Dictionary<string, byte[]>? keepMedia = null)
    {
        ZipArchiveEntry? manifest = null;
        var media = new List<ZipArchiveEntry>();
        var mediaNames = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var entry in Entries(zip))
        {
            count += 1;
            if (count > limits.EntryCount) throw new ExamFileError.TooLarge(ExamPackageLimits.EntryCountName, limits.EntryCount);
            if (IsSkipped(entry)) continue;
            if (entry.FullName == ExamFormat.ManifestName)
            {
                if (manifest is not null) throw new ExamFileError.DuplicateEntry(entry.FullName);
                manifest = entry;
            }
            else if (MediaNaming.IsValidPath(entry.FullName))
            {
                if (!mediaNames.Add(entry.FullName)) throw new ExamFileError.DuplicateEntry(entry.FullName);
                media.Add(entry);
            }
        }
        if (manifest is null) throw new ExamFileError.MissingManifest();

        var budget = new Budget(limits.TotalUncompressedBytes);
        var bytes = Extract(manifest, limits.ManifestBytes, budget, keep: true)!;
        var root = ParseManifest(bytes, mode, limits);
        Model.Exam exam;
        try
        {
            exam = ExamDecoder.Decode(root);
        }
        catch (DecodeException e)
        {
            throw new ExamFileError.InvalidJson(e.Problem);
        }

        // Kiểm mọi ảnh có tên hợp lệ (trần, CRC) như bản macOS giải nén chúng; không giữ dữ liệu.
        foreach (var entry in media)
        {
            var data = Extract(entry, limits.MediaEntryBytes, budget, keep: keepMedia is not null);
            if (keepMedia is not null) keepMedia[entry.FullName] = data!;
        }

        var images = exam.AllQuestions.Select(q => q.Image).OfType<string>().ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var image in images)
        {
            if (seen.Add(image) && (!MediaNaming.IsValidPath(image) || !mediaNames.Contains(image))) missing.Add(image);
        }
        var issues = ExamValidator.Validate(exam, mediaNames);
        if (mode == ReadMode.Strict)
        {
            var seenInvalid = new HashSet<string>(StringComparer.Ordinal);
            var invalid = images.Where(i => !MediaNaming.IsValidPath(i) && seenInvalid.Add(i)).ToList();
            if (invalid.Count > 0) throw new ExamFileError.InvalidMediaPath(invalid);
            if (missing.Count > 0) throw new ExamFileError.MissingMedia(missing);
            var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
            if (errors.Count > 0) throw new ExamFileError.ValidationFailed(errors);
        }
        return new ExamPackage(exam, mediaNames, missing, issues);
    }

    /// <summary>Từ byte của <c>exam.json</c> tới object gốc đã qua mọi kiểm của chế độ trước bước giải mã model.</summary>
    internal static JsonObject ParseManifest(byte[] bytes, ReadMode mode = ReadMode.Strict, ExamPackageLimits? limits = null)
    {
        var l = limits ?? ExamPackageLimits.Default;
        if (StrictJson.DepthExceeds(bytes, l.MaxJsonDepth)) throw new ExamFileError.TooDeep(l.MaxJsonDepth);
        var text = StrictJson.DecodeUtf8(bytes) ?? throw new ExamFileError.InvalidJson(new JsonProblem.NotUtf8());
        ParsedJson parsed;
        try
        {
            parsed = StrictJson.Parse(text, Math.Max(l.MaxJsonDepth, 1));
        }
        catch (JsonSyntaxException e)
        {
            throw new ExamFileError.InvalidJson(new JsonProblem.Unparsable(e.Message));
        }
        var root = parsed.Root as JsonObject ?? throw new ExamFileError.InvalidJson(new JsonProblem.RootNotObject());

        if (!root.Entries.TryGetValue("formatVersion", out var versionValue))
        {
            throw new ExamFileError.InvalidJson(new JsonProblem.MissingFormatVersion());
        }
        long version;
        try
        {
            version = ExamDecoder.AsLong(versionValue, "formatVersion");
        }
        catch (DecodeException)
        {
            throw new ExamFileError.InvalidJson(new JsonProblem.FormatVersionNotInteger());
        }
        if (version > ExamFormat.CurrentVersion) throw new ExamFileError.UnsupportedVersion(version, ExamFormat.CurrentVersion);
        if (version < 1) throw new ExamFileError.InvalidVersion(version);
        // v1 là phiên bản đầu: chưa có bước chuyển nào. Khi có v2, thêm bước v1 → v2 ở đây (kèm fixture, test).
        if (version < ExamFormat.CurrentVersion) throw new ExamFileError.MigrationFailed(version, MigrationProblem.MissingStep);

        if (mode == ReadMode.Strict)
        {
            if (parsed.TrailingCommas.Count > 0) throw new ExamFileError.InvalidJson(new JsonProblem.TrailingCommas(parsed.TrailingCommas));
            if (parsed.DuplicateKeys.Count > 0) throw new ExamFileError.DuplicateJsonKeys(parsed.DuplicateKeys);
            var unknown = ExamSchemaKeys.UnknownFieldPaths(root);
            if (unknown.Count > 0) throw new ExamFileError.UnknownFields(unknown);
            var nulls = ExamSchemaKeys.NullValuePaths(root);
            if (nulls.Count > 0) throw new ExamFileError.NullValues(nulls);
        }
        return root;
    }

    private sealed class Budget(long total)
    {
        public long Total { get; } = total;
        public long Used { get; set; }
    }

    /// <summary>
    /// Giải nén một entry có trần: kích thước khai báo vượt trần entry hoặc làm tổng vượt trần → <c>TooLarge</c> trước khi
    /// giải nén; dữ liệu thật dài hơn khai báo, CRC sai, luồng hỏng → <c>CorruptedEntry</c>.
    /// </summary>
    private static byte[]? Extract(ZipArchiveEntry entry, long entryLimit, Budget budget, bool keep)
    {
        long declared;
        uint expectedCrc;
        try
        {
            declared = entry.Length;
            expectedCrc = entry.Crc32;
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
        {
            throw new ExamFileError.CorruptedEntry(entry.FullName);
        }
        if (declared < 0) throw new ExamFileError.CorruptedEntry(entry.FullName);
        if (declared > entryLimit) throw new ExamFileError.TooLarge(entry.FullName, entryLimit);
        if (declared > budget.Total - budget.Used) throw new ExamFileError.TooLarge(ExamPackageLimits.TotalSizeName, budget.Total);

        // Không cấp phát trước theo kích thước khai báo: gói nói dối kích thước chỉ tốn bộ nhớ theo byte giải nén thật.
        var output = keep ? new MemoryStream((int)Math.Min(declared, 64 * 1024)) : null;
        var crc = 0u;
        long total = 0;
        try
        {
            using var input = entry.Open();
            var buffer = new byte[64 * 1024];
            while (true)
            {
                var n = input.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                total += n;
                if (total > declared) throw new ExamFileError.CorruptedEntry(entry.FullName);
                crc = Crc32.Update(crc, buffer.AsSpan(0, n));
                output?.Write(buffer, 0, n);
            }
        }
        catch (ExamFileError)
        {
            throw;
        }
        catch (Exception)
        {
            throw new ExamFileError.CorruptedEntry(entry.FullName);
        }
        if (total != declared || crc != expectedCrc) throw new ExamFileError.CorruptedEntry(entry.FullName);
        budget.Used += total;
        return output?.ToArray();
    }
}
