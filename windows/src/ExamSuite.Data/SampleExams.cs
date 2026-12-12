using System.Globalization;
using System.Text;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Data;

/// <summary>
/// Thư mục dữ liệu của mỗi bản app (windows.md): <c>%LocalAppData%\ExamSuite\</c> (Học viên),
/// <c>%LocalAppData%\ExamSuiteAdmin\</c> (Admin); bản Debug thêm hậu tố <c>-Debug</c> nên không bao giờ dùng chung kho với
/// bản cài. UI test truyền thư mục tạm (chế độ cô lập, W5).
/// </summary>
public static class AppDataPaths
{
    public static string Default(AppVariant variant, bool debugBuild)
    {
        var name = variant == AppVariant.Admin ? "ExamSuiteAdmin" : "ExamSuite";
        if (debugBuild) name += "-Debug";
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
    }

    public static string Samples(string dataDirectory) => Path.Combine(dataDirectory, "Samples");
}

/// <summary>Khoá cài đặt nhỏ trong bảng <c>settings</c> của kho.</summary>
public static class SettingKeys
{
    public const string SamplesInstalled = "samples.installed";
    public const string WelcomeDismissed = "welcome.dismissed";
    public const string LibrarySort = "library.sort";
    public const string CandidateName = "session.candidateName";
    public const string LastMode = "session.lastMode";
    public const string ReadingBackground = "reading.background";
    public const string ContentZoom = "content.zoom";
}

public sealed record SampleResult(string Name, AddOutcome? Outcome, FileProblem? Problem);

/// <summary>
/// Đề mẫu (library.md, Đề mẫu và lần đầu mở app): lần đầu mở app, đóng gói từng thư mục đề mẫu đi kèm app
/// (<c>exam.json</c> + <c>media/</c>, nguồn chung <c>Packages/SharedFeatures/Sources/LibraryData/Resources/Samples/</c>)
/// thành <c>&lt;tiêu đề&gt;.exam</c> trong <c>Samples\</c> của thư mục dữ liệu rồi thêm như file thường. Xoá đề mẫu khỏi
/// Thư viện thì không tự tạo lại (Khôi phục đề mẫu ở v1.1).
/// </summary>
public static class SampleExams
{
    public static IReadOnlyList<SampleResult> InstallIfNeeded(LibraryStore store, string sourceRoot, string dataDirectory, DateTimeOffset? now = null)
    {
        if (store.Setting(SettingKeys.SamplesInstalled) == "1") return [];
        var results = Install(store, sourceRoot, dataDirectory, now);
        // Chỉ bật cờ khi có đề mẫu và mọi đề mẫu đều ổn, để lần mở sau thử lại nếu gặp lỗi tạm thời (như bản Swift).
        if (results.Count > 0 && results.All(r => r.Problem is null && r.Outcome is not AddOutcome.Rejected))
        {
            store.SetSetting(SettingKeys.SamplesInstalled, "1");
        }
        return results;
    }

    public static IReadOnlyList<SampleResult> Install(LibraryStore store, string sourceRoot, string dataDirectory, DateTimeOffset? now = null)
    {
        var destination = AppDataPaths.Samples(dataDirectory);
        Directory.CreateDirectory(destination);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<SampleResult>();
        if (!Directory.Exists(sourceRoot)) return results;
        foreach (var dir in Directory.GetDirectories(sourceRoot).Where(d => !Path.GetFileName(d).StartsWith('.')).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(dir);
            try
            {
                var exam = ExamJson.Decode(File.ReadAllBytes(Path.Combine(dir, ExamFormat.ManifestName)));
                var media = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
                var mediaDir = Path.Combine(dir, ExamFormat.MediaDirectory);
                if (Directory.Exists(mediaDir))
                {
                    foreach (var file in Directory.GetFiles(mediaDir).Where(f => !Path.GetFileName(f).StartsWith('.')))
                    {
                        media[ExamFormat.MediaDirectory + "/" + Path.GetFileName(file)] = File.ReadAllBytes(file);
                    }
                }
                var target = Path.Combine(destination, UniqueFileName(exam.Title, used));
                if (store.Entry(exam.Id) is { } existing && FileFacts.Of(existing.Path) is not null)
                {
                    results.Add(new SampleResult(name, new AddOutcome.AlreadyInLibrary(existing), null));
                    continue;
                }
                ExamPackageWriter.WriteAtomically(exam, media, target);
                results.Add(new SampleResult(name, store.Add(target, now, isSample: true), null));
            }
            catch (Exception e) when (e is ExamFileError or IOException or UnauthorizedAccessException)
            {
                results.Add(new SampleResult(name, null, new FileProblem(FileProblemKind.SampleUnavailable, e as ExamFileError, name)));
            }
        }
        return results;
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Tên file hợp lệ trên Windows từ tiêu đề đề (bỏ ký tự cấm, tên dành riêng, dấu chấm/khoảng trắng cuối), không trùng.</summary>
    public static string UniqueFileName(string title, ISet<string> used)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']));
        var b = new StringBuilder();
        foreach (var c in title.Normalize(NormalizationForm.FormC)) b.Append(invalid.Contains(c) || char.IsControl(c) ? ' ' : c);
        var stem = string.Join(' ', b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (stem.Length == 0 || Reserved.Contains(stem)) stem = "De mau";
        if (stem.Length > 80) stem = stem[..80].TrimEnd('.', ' ');
        var name = stem + "." + ExamFormat.FileExtension;
        for (var i = 2; !used.Add(name); i++) name = $"{stem} ({i.ToString(CultureInfo.InvariantCulture)}).{ExamFormat.FileExtension}";
        return name;
    }
}
