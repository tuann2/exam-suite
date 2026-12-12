using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Session;

namespace ExamSuite.Core.Tests;

/// <summary>Đường dẫn oracle dùng chung, đọc tại chỗ từ repo (thuộc tính do build ghi vào assembly).</summary>
public static class Repo
{
    public static readonly string Root = FindRoot();

    public static string Fixtures => Path.Combine(Root, "fixtures");

    public static string Samples => Path.Combine(Root, "Packages", "SharedFeatures", "Sources", "LibraryData", "Resources", "Samples");

    private static string FindRoot()
    {
        var fromBuild = typeof(Repo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "ExamSuiteRepoRoot")?.Value;
        if (fromBuild is not null && File.Exists(Path.Combine(fromBuild, "fixtures", "expected-verdicts.json"))) return fromBuild;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "fixtures", "expected-verdicts.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("không tìm thấy gốc repo (fixtures/expected-verdicts.json)");
    }

    public static JsonValue Json(string relative) =>
        StrictJson.Parse(File.ReadAllText(Path.Combine(Fixtures, relative), Encoding.UTF8)).Root;

    public static string ExamDir(string name) => Path.Combine(Fixtures, "exams", name);

    /// <summary>Đề của fixture <c>exams/&lt;tên&gt;</c> (giải mã, không kiểm nghiêm).</summary>
    public static Exam Exam(string name) => ExamJson.Decode(File.ReadAllBytes(Path.Combine(ExamDir(name), "exam.json")));
}

/// <summary>Truy cập cây JSON của oracle cho gọn.</summary>
public static class J
{
    public static JsonValue At(this JsonValue v, string key) => ((JsonObject)v).Entries[key];

    public static JsonValue? Opt(this JsonValue v, string key) =>
        ((JsonObject)v).Entries.TryGetValue(key, out var x) && x is not JsonNull ? x : null;

    public static IReadOnlyList<JsonValue> Items(this JsonValue v) => ((JsonArray)v).Items;

    public static IReadOnlyList<string> Keys(this JsonValue v) => ((JsonObject)v).Keys;

    public static string Str(this JsonValue v) => v switch
    {
        JsonString s => s.Value,
        JsonNumber n => n.Literal,
        JsonBool b => b.Value ? "true" : "false",
        _ => throw new InvalidOperationException(v.ToString()),
    };

    public static int Int(this JsonValue v) => int.Parse(((JsonNumber)v).Literal, CultureInfo.InvariantCulture);

    public static bool Bool(this JsonValue v) => ((JsonBool)v).Value;

    public static List<string> Strings(this JsonValue v) => v.Items().Select(Str).ToList();
}

/// <summary>Đồng hồ giả: <c>Now</c> và <c>Uptime</c> chỉnh tay.</summary>
public sealed class FakeClock(double uptime = 1_000.0) : ISessionClock
{
    public double Uptime { get; set; } = uptime;

    public DateTimeOffset Wall { get; set; } = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    public DateTimeOffset Now() => Wall;

    public double UptimeSeconds() => Uptime;

    public void Advance(double seconds)
    {
        Uptime += seconds;
        Wall = Wall.AddSeconds(seconds);
    }
}

public static class Zip
{
    /// <summary>Gói zip trong file tạm, giữ thứ tự entry.</summary>
    public static string Make(IEnumerable<(string Name, byte[] Data)> entries, bool stored = false)
    {
        var path = Path.Combine(Path.GetTempPath(), "examsuite-test-" + Guid.NewGuid().ToString("N") + ".exam");
        using (var stream = File.Create(path))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in entries)
            {
                var entry = zip.CreateEntry(name, stored || name.EndsWith('/') ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                using var s = entry.Open();
                s.Write(data);
            }
        }
        return path;
    }

    /// <summary>Đóng gói thư mục đề (exam.json + media/) như scripts/pack_exam.py.</summary>
    public static string Pack(string dir)
    {
        var entries = new List<(string, byte[])> { ("exam.json", File.ReadAllBytes(Path.Combine(dir, "exam.json"))) };
        var media = Path.Combine(dir, "media");
        if (Directory.Exists(media))
        {
            foreach (var file in Directory.GetFiles(media).Order(StringComparer.Ordinal))
            {
                entries.Add(("media/" + Path.GetFileName(file), File.ReadAllBytes(file)));
            }
        }
        return Make(entries);
    }

    public static string ManifestOnly(byte[] json) => Make([("exam.json", json)]);
}

/// <summary>Dựng đề trong test.</summary>
public static class Build
{
    public static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-{n.ToString("D12", CultureInfo.InvariantCulture)}");

    public static OptionId Opt(char letter) => OptionId.Of(letter.ToString())!.Value;

    public static List<ExamOption> Options(int count) =>
        Enumerable.Range(0, count).Select(i => new ExamOption(OptionId.At(i)!.Value, $"Lựa chọn {(char)('A' + i)}")).ToList();

    public static Question Question(
        int n,
        QuestionType type = QuestionType.Single,
        string correct = "A",
        int optionCount = 4,
        string? text = null,
        string? image = null,
        string? explanation = "") =>
        new(Id(n), type, text ?? $"Câu {n}", image, Options(optionCount), correct.Select(Opt).ToList(),
            explanation == "" ? $"Giải thích {n}" : explanation);

    public static ExamSection Section(int n, params Question[] questions) => new(Id(10_000 + n), $"Phần {n}", questions);

    public static Exam Exam(IReadOnlyList<ExamSection> sections, long passPercent = 70, long timeLimitMinutes = 30, bool hideAnswers = false) =>
        new(1, Id(99_999), "Đề thử", null, passPercent, timeLimitMinutes, hideAnswers, null, sections);

    /// <summary>Đề <paramref name="n"/> câu một đáp án đúng A, chia đều vào <paramref name="sections"/> phần.</summary>
    public static Exam Simple(int n, int sections = 1, long timeLimitMinutes = 30, bool hideAnswers = false)
    {
        var per = (n + sections - 1) / sections;
        var list = Enumerable.Range(0, sections).Select(s =>
            Section(s, Enumerable.Range(0, per).Select(i => s * per + i).Where(i => i < n).Select(i => Question(i)).ToArray())).ToList();
        return Exam(list, timeLimitMinutes: timeLimitMinutes, hideAnswers: hideAnswers);
    }
}
