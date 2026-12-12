using System.Globalization;
using System.Security.Cryptography;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Validation;

namespace ExamSuite.Core.Packaging;

/// <summary>Hằng số của định dạng gói (docs/product/exam-format.md).</summary>
public static class ExamFormat
{
    public const long CurrentVersion = Exam.CurrentFormatVersion;
    public const string FileExtension = "exam";
    public const string OefExtension = "oef";
    public const string ManifestName = "exam.json";
    public const string MediaDirectory = "media";
}

/// <summary>Chế độ đọc: <c>Strict</c> của bản Học viên, <c>Lenient</c> của bản Admin (exam-format.md).</summary>
public enum ReadMode
{
    Strict,
    Lenient,
}

/// <summary>
/// Đề đã đọc. Ảnh <b>không</b> nằm trong bộ nhớ: <c>MediaPaths</c> là các ảnh có trong gói và đã được kiểm (đúng tên,
/// kích thước, CRC, trần dung lượng) lúc đọc; app đọc ảnh lúc cần bằng <see cref="ExamPackageReader.ReadMedia"/> từ chính
/// file đề (tham chiếu tại chỗ), để đề 2.000 câu 200 ảnh không giữ hàng trăm MB trong RAM. Chế độ dễ thêm
/// <c>MissingMedia</c> và <c>ValidationIssues</c> (mọi mức) để bản Admin báo mà không chặn.
/// </summary>
public sealed record ExamPackage(
    Exam Exam,
    IReadOnlySet<string> MediaPaths,
    IReadOnlyList<string> MissingMedia,
    IReadOnlyList<ValidationIssue> ValidationIssues);

/// <summary>Trần khi đọc gói (exam-format.md, mục Gói), chống zip bomb; vượt trần → <c>TooLarge</c>/<c>TooDeep</c>.</summary>
public sealed record ExamPackageLimits(
    long ManifestBytes = 32L << 20,
    long MediaEntryBytes = 50L << 20,
    long TotalUncompressedBytes = 1L << 30,
    int EntryCount = 20_000,
    int MaxJsonDepth = 32)
{
    public static readonly ExamPackageLimits Default = new();

    /// <summary>Tên dùng trong <c>TooLarge</c> khi vượt trần số entry hoặc tổng dung lượng (cùng bản macOS).</summary>
    public const string EntryCountName = "<số entry>"; // l10n-ignore
    public const string TotalSizeName = "<tổng giải nén>"; // l10n-ignore
}

/// <summary>Tên ảnh trong gói (exam-format.md): <c>media/&lt;16–64 hex thường&gt;.&lt;png|jpg|jpeg|gif|webp|heic&gt;</c>.</summary>
public static class MediaNaming
{
    public static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string> { "png", "jpg", "jpeg", "gif", "webp", "heic" };

    /// <summary>Số ký tự hex đầu của SHA-256 trong tên ảnh app đặt (như bản macOS).</summary>
    public const int HashPrefixLength = 16;

    /// <summary><c>media/&lt;16 ký tự hex đầu của SHA-256&gt;.&lt;đuôi&gt;</c>, như <c>MediaNaming.path(for:fileExtension:)</c> của bản macOS.</summary>
    public static string PathFor(ReadOnlySpan<byte> data, string extension)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(data, digest);
        var hash = Convert.ToHexStringLower(digest[..(HashPrefixLength / 2)]);
        return $"{ExamFormat.MediaDirectory}/{hash}.{extension}";
    }

    /// <summary>Khớp tuyệt đối mẫu <c>image</c> của schema v1; chặn <c>media/../x.png</c>, <c>media/a/b.png</c>.</summary>
    public static bool IsValidPath(string path) => ExamValidator.IsValidImagePath(path);
}

/// <summary>Khoá hợp lệ ở từng cấp của <c>exam.json</c> v1; trùng <c>properties</c> của schema (test so với schema).</summary>
public static class ExamSchemaKeys
{
    public static readonly IReadOnlySet<string> Exam = new HashSet<string>(StringComparer.Ordinal)
    {
        "formatVersion", "id", "title", "code", "passPercent", "timeLimitMinutes", "hideAnswers", "instructions", "sections",
    };

    public static readonly IReadOnlySet<string> Section = new HashSet<string>(StringComparer.Ordinal) { "id", "title", "questions" };

    public static readonly IReadOnlySet<string> Question = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "type", "text", "image", "options", "correct", "explanation",
    };

    public static readonly IReadOnlySet<string> Option = new HashSet<string>(StringComparer.Ordinal) { "id", "text" };

    private static string I(int i) => i.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Đường dẫn mọi trường lạ, theo thứ tự đề → phần → câu → lựa chọn; trong một object xếp theo tên khoá. Giá trị sai
    /// kiểu được bỏ qua ở đây (bước giải mã báo). Cùng kết quả với <c>ExamSchemaKeys.unknownFieldPaths</c> của bản macOS.
    /// </summary>
    internal static IReadOnlyList<string> UnknownFieldPaths(JsonObject exam)
    {
        var paths = new List<string>(Unknown(exam, Exam, ""));
        var sections = Objects(exam, "sections");
        for (var si = 0; si < sections.Count; si++)
        {
            var sp = $"sections[{I(si)}]";
            paths.AddRange(Unknown(sections[si], Section, sp));
            var questions = Objects(sections[si], "questions");
            for (var qi = 0; qi < questions.Count; qi++)
            {
                var qp = $"{sp}.questions[{I(qi)}]";
                paths.AddRange(Unknown(questions[qi], Question, qp));
                var options = Objects(questions[qi], "options");
                for (var oi = 0; oi < options.Count; oi++)
                {
                    paths.AddRange(Unknown(options[oi], Option, $"{qp}.options[{I(oi)}]"));
                }
            }
        }
        return paths;
    }

    private static IEnumerable<string> Unknown(JsonObject obj, IReadOnlySet<string> allowed, string prefix) =>
        obj.Entries.Keys.Where(k => !allowed.Contains(k)).Order(StrictJson.KeyOrder).Select(k => StrictJson.Join(prefix, k));

    /// <summary>Phần tử không phải object thay bằng object rỗng để chỉ số trong đường dẫn vẫn đúng vị trí gốc.</summary>
    private static List<JsonObject> Objects(JsonObject parent, string key) =>
        parent.Entries.TryGetValue(key, out var value) && value is JsonArray array
            ? array.Items.Select(item => item as JsonObject ?? new JsonObject(new Dictionary<string, JsonValue>())).ToList()
            : [];

    /// <summary>
    /// Đường dẫn mọi giá trị <c>null</c>, duyệt theo cấu trúc (object theo tên khoá, mảng theo chỉ số), bằng ngăn xếp tường
    /// minh. Cùng thứ tự với <c>StrictJSON.nullValuePaths</c> của bản macOS.
    /// </summary>
    internal static IReadOnlyList<string> NullValuePaths(JsonObject exam)
    {
        var paths = new List<string>();
        var pending = new Stack<(JsonValue Value, string Path)>();
        pending.Push((exam, ""));
        while (pending.Count > 0)
        {
            var (value, path) = pending.Pop();
            switch (value)
            {
                case JsonObject o:
                    foreach (var key in o.Entries.Keys.Order(StrictJson.KeyOrder).Reverse())
                    {
                        pending.Push((o.Entries[key], StrictJson.Join(path, key)));
                    }
                    break;
                case JsonArray a:
                    for (var i = a.Items.Count - 1; i >= 0; i--) pending.Push((a.Items[i], $"{path}[{I(i)}]"));
                    break;
                case JsonNull:
                    paths.Add(path);
                    break;
            }
        }
        return paths;
    }
}

/// <summary>CRC-32 (IEEE 802.3, như zip) tự viết: <c>System.IO.Hashing</c> là gói NuGet ngoài BCL.</summary>
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    /// <summary>Cập nhật giá trị đang chạy (bắt đầu bằng 0).</summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var c = ~crc;
        foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }
}
