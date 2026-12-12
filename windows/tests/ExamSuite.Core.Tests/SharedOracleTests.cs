using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;

namespace ExamSuite.Core.Tests;

/// <summary>
/// Oracle dùng chung với lõi Swift và Kotlin (plan-windows-v1.md Phần 2): mỗi test tham số hoá đọc một file trong
/// <c>fixtures/</c>, không chép ca nào vào code. Đổi hành vi lõi thì sửa oracle trước, rồi ba lõi cùng xanh.
/// </summary>
public class SharedOracleTests
{
    private static readonly JsonValue VerdictDoc = Repo.Json("expected-verdicts.json");
    private static readonly JsonValue InvalidJsonDoc = Repo.Json("invalid-json/expected.json");
    private static readonly JsonValue ComposerDoc = Repo.Json("vectors/composer.json");
    private static readonly JsonValue FingerprintDoc = Repo.Json("vectors/question-fingerprints.json");
    private static readonly JsonValue PackagesDoc = Repo.Json("packages/expected.json");
    private static readonly JsonValue OefDoc = Repo.Json("oef/expected.json");

    public static TheoryData<string> VerdictKeys() => new(VerdictDoc.At("verdicts").Keys().Order(StringComparer.Ordinal));

    public static TheoryData<string> InvalidJsonCases() => new(InvalidJsonDoc.At("cases").Keys().Order(StringComparer.Ordinal));

    public static TheoryData<int> CompositionIndices() => new(Enumerable.Range(0, ComposerDoc.At("compositions").Items().Count));

    public static TheoryData<string> PackageNames() => new(PackagesDoc.At("cases").Keys().Order(StringComparer.Ordinal));

    public static TheoryData<string> OefNames() => new(OefDoc.At("files").Keys().Order(StringComparer.Ordinal));

    public static TheoryData<string> SampleNames() =>
        new(Directory.GetDirectories(Repo.Samples).Where(d => File.Exists(Path.Combine(d, "exam.json"))).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal));

    private static ulong Hex(string text) => ulong.Parse(text.StartsWith("0x", StringComparison.Ordinal) ? text[2..] : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>Gói của khoá <c>exams/&lt;tên&gt;</c> (kèm media) hay <c>invalid/&lt;tên&gt;</c> (chỉ exam.json).</summary>
    private static string Pack(string key)
    {
        var parts = key.Split('/', 2);
        return parts[0] == "exams"
            ? Zip.Pack(Repo.ExamDir(parts[1]))
            : Zip.ManifestOnly(File.ReadAllBytes(Path.Combine(Repo.Fixtures, "invalid", parts[1] + ".json")));
    }

    private static (string Name, List<string>? Paths) Describe(ExamFileError error) => error switch
    {
        ExamFileError.DuplicateJsonKeys e => ("duplicateJSONKeys", e.Paths.ToList()),
        ExamFileError.NullValues e => ("nullValues", e.Paths.ToList()),
        ExamFileError.UnknownFields e => ("unknownFields", e.Paths.ToList()),
        ExamFileError.TooDeep => ("tooDeep", null),
        ExamFileError.InvalidVersion => ("invalidVersion", null),
        ExamFileError.ValidationFailed e => ("validationFailed", e.Issues.Select(i => i.Code.SwiftName()).ToList()),
        ExamFileError.InvalidJson e => e.Problem switch
        {
            JsonProblem.TrailingCommas p => ("trailingCommas", p.Paths.ToList()),
            JsonProblem.Unparsable => ("unparsable", null),
            JsonProblem.NotUtf8 => ("notUTF8", null),
            JsonProblem.RootNotObject => ("rootNotObject", null),
            JsonProblem.MissingFormatVersion => ("missingFormatVersion", null),
            JsonProblem.FormatVersionNotInteger => ("formatVersionNotInteger", null),
            JsonProblem.InvalidValue p => ("invalidValue", [p.Path]),
            JsonProblem.TypeMismatch p => ("typeMismatch", [p.Path]),
            JsonProblem.ValueMissing p => ("valueMissing", [p.Path]),
            JsonProblem.MissingKey p => ("missingKey", [p.Path, p.Key]),
            _ => (e.Problem.ToString(), null),
        },
        _ => (error.Code, null),
    };

    /// <summary>Mã lỗi như <c>OEFReaderTests.code</c> của lõi Swift (<c>oef.malformed:3</c>, <c>validationFailed:titleEmpty,…</c>).</summary>
    internal static string OefCode(Exception? error) => error switch
    {
        null => "ok",
        ExamFileError.Oef e => "oef." + e.Problem switch
        {
            OefProblem.LegacyFormat => "legacyFormat",
            OefProblem.Malformed p => "malformed:" + p.Offset.ToString(CultureInfo.InvariantCulture),
            OefProblem.NoQuestions => "noQuestions",
            OefProblem.TooLarge p => $"tooLarge:{OefProblem.RawName(p.Limit)}:{p.Value.ToString(CultureInfo.InvariantCulture)}",
            OefProblem.ImageTooLarge p => $"imageTooLarge:{p.Place.Oracle}:{p.Limit.ToString(CultureInfo.InvariantCulture)}",
            OefProblem.UnknownFields p => "unknownFields:" + string.Join(",", p.Paths),
            OefProblem.PassmarkOutOfRange => "passmarkOutOfRange",
            OefProblem.UnsupportedImage p => "unsupportedImage:" + p.Place.Oracle,
            OefProblem.TooManyOptions p => $"tooManyOptions:{p.Place.Oracle}:{p.Count.ToString(CultureInfo.InvariantCulture)}",
            OefProblem.DuplicateOptionLetter p => $"duplicateOptionLetter:{p.Place.Oracle}:{p.Letter}",
            OefProblem.AnswerNotInOptions p => $"answerNotInOptions:{p.Place.Oracle}:" + string.Join(",", p.Letters),
            _ => e.Problem.ToString(),
        },
        ExamFileError.ValidationFailed e => "validationFailed:" + string.Join(",", e.Issues.Select(i => i.Code.SwiftName())),
        _ => error.GetType().Name + ": " + error.Message,
    };

    private static Exception? Catch(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    // ---------- fixtures/expected-verdicts.json ----------

    [Theory]
    [MemberData(nameof(VerdictKeys))]
    public void Kết_luận_theo_expected_verdicts_giống_lõi_Swift(string key)
    {
        var expected = VerdictDoc.At("verdicts").At(key).Str();
        var file = Pack(key);
        var parts = key.Split('/', 2);
        var json = parts[0] == "exams"
            ? Path.Combine(Repo.ExamDir(parts[1]), "exam.json")
            : Path.Combine(Repo.Fixtures, "invalid", parts[1] + ".json");
        var mediaDir = Path.Combine(Repo.ExamDir(parts[1]), "media");
        var media = Directory.Exists(mediaDir) ? Directory.GetFiles(mediaDir).Select(f => "media/" + Path.GetFileName(f)).ToHashSet() : [];
        var strictError = Catch(() => ExamPackageReader.Read(file));

        Exam? exam = null;
        try
        {
            exam = ExamJson.Decode(File.ReadAllBytes(json));
        }
        catch (ExamFileError)
        {
        }
        var actual = exam is null ? "undecodable"
            : ExamValidator.Validate(exam, media).Any(i => i.Severity == IssueSeverity.Error) ? "error"
            : strictError is not null ? "examfile"
            : "valid";
        Assert.Equal(expected, actual);
        switch (expected)
        {
            case "valid":
                Assert.Null(strictError);
                break;
            case "undecodable":
                Assert.IsType<ExamFileError.InvalidJson>(strictError);
                break;
            case "error":
                Assert.True(strictError is ExamFileError.ValidationFailed or ExamFileError.InvalidMediaPath or ExamFileError.MissingMedia, $"{key}: {strictError}");
                break;
            case "examfile":
                Assert.True(
                    strictError is ExamFileError.UnsupportedVersion or ExamFileError.InvalidVersion or ExamFileError.UnknownFields
                        or ExamFileError.DuplicateJsonKeys or ExamFileError.NullValues
                        or ExamFileError.InvalidJson { Problem: JsonProblem.TrailingCommas },
                    $"{key}: {strictError}");
                break;
        }
    }

    [Theory]
    [MemberData(nameof(VerdictKeys))]
    public void Mã_vấn_đề_của_fixture_nhãn_error_đúng_thứ_tự_như_lõi_Swift(string key)
    {
        if (VerdictDoc.At("issueCodes").Opt(key) is not { } codes) return;
        var name = key[(key.IndexOf('/', StringComparison.Ordinal) + 1)..];
        var exam = ExamJson.Decode(File.ReadAllBytes(Path.Combine(Repo.Fixtures, "invalid", name + ".json")));
        Assert.Equal(codes.Strings(), ExamValidator.Validate(exam).Select(i => i.Code.SwiftName()).ToList());
    }

    [Fact]
    public void Khoảng_trắng_đúng_khoá_whiteSpace_25_code_point()
    {
        var listed = new HashSet<int>();
        foreach (var entry in VerdictDoc.At("whiteSpace").Strings())
        {
            var parts = entry.Split('-');
            var from = int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var to = int.Parse(parts[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            for (var c = from; c <= to; c++) listed.Add(c);
        }
        Assert.Equal(25, listed.Count);
        var blank = Enumerable.Range(0, 0x3001).Where(cp => cp is < 0xD800 or > 0xDFFF && ExamValidator.IsBlank(char.ConvertFromUtf32(cp))).ToHashSet();
        Assert.True(listed.SetEquals(blank));
        foreach (var cp in new[] { 0x200B, 0x1C, 0x1F, 0x180E, 0xFEFF }) Assert.False(ExamValidator.IsBlank(char.ConvertFromUtf32(cp)));
    }

    [Fact]
    public void Đề_biên_khoảng_trắng_chỉ_có_hai_warning_như_lõi_Swift()
    {
        var issues = ExamValidator.Validate(Repo.Exam("bien-khoang-trang"), new HashSet<string>());
        Assert.Equal([IssueCode.DuplicateSectionTitle, IssueCode.MultipleHasSingleCorrect], issues.Select(i => i.Code).ToList());
    }

    // ---------- fixtures/invalid-json ----------

    [Theory]
    [MemberData(nameof(InvalidJsonCases))]
    public void Ca_JSON_dùng_chung_đọc_nghiêm_ra_đúng_lỗi_và_đường_dẫn(string name)
    {
        var expected = InvalidJsonDoc.At("cases").At(name);
        var error = expected.Opt("error")?.Str();
        var paths = expected.Opt("paths")?.Strings();
        var file = Zip.ManifestOnly(File.ReadAllBytes(Path.Combine(Repo.Fixtures, "invalid-json", name + ".json")));
        try
        {
            ExamPackageReader.Read(file);
            Assert.Null(error);
        }
        catch (ExamFileError e)
        {
            var (actualName, actualPaths) = Describe(e);
            Assert.Equal(error, actualName);
            Assert.Equal(paths, actualPaths);
        }
    }

    [Fact]
    public void Mỗi_file_invalid_json_có_đúng_một_dòng_kỳ_vọng()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Fixtures, "invalid-json"), "*.json")
            .Select(Path.GetFileNameWithoutExtension).Where(n => n != "expected").ToHashSet();
        Assert.True(files.SetEquals(InvalidJsonDoc.At("cases").Keys()));
    }

    // ---------- fixtures/packages ----------

    [Theory]
    [MemberData(nameof(PackageNames))]
    public void Gói_nhị_phân_dùng_chung_đọc_nghiêm_đúng_kỳ_vọng(string name)
    {
        var expected = PackagesDoc.At("cases").At(name);
        var path = Path.Combine(Repo.Fixtures, "packages", name + ".exam");
        if (expected.Opt("error") is null)
        {
            var package = ExamPackageReader.Read(path);
            if (expected.Opt("questions") is { } q) Assert.Equal(q.Int(), package.Exam.QuestionCount);
        }
        else
        {
            Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(path));
        }
    }

    [Fact]
    public void Mỗi_gói_trong_fixtures_packages_có_đúng_một_dòng_kỳ_vọng()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Fixtures, "packages"), "*.exam").Select(Path.GetFileNameWithoutExtension).ToHashSet();
        Assert.True(files.SetEquals(PackagesDoc.At("cases").Keys()));
    }

    // ---------- fixtures/oef (nghiêm + dễ) ----------

    [Theory]
    [MemberData(nameof(OefNames))]
    public void File_oef_đọc_nghiêm_ra_đề_hoặc_mã_lỗi_như_lõi_Swift(string name)
    {
        var expected = OefDoc.At("files").At(name).At("strict");
        OefReader.Conversion? conversion = null;
        var error = Catch(() => conversion = OefReader.Read(Path.Combine(Repo.Fixtures, "oef", name + ".oef")));
        if (expected.Opt("error") is { } code)
        {
            Assert.Equal(code.Str(), OefCode(error));
            return;
        }
        Assert.Null(error);
        var expectedExam = ExamJson.Decode(Encoding.UTF8.GetBytes(JsonText(expected.At("exam"))));
        Assert.Equal(ExamPackageWriter.Manifest(expectedExam), ExamPackageWriter.Manifest(conversion!.Exam));
        Assert.True(expected.At("media").Strings().ToHashSet().SetEquals(conversion.Media.Keys));
        foreach (var (path, data) in conversion.Media)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(data.Span));
            Assert.StartsWith($"media/{hash[..16]}.", path, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(OefNames))]
    public void File_oef_đọc_dễ_đúng_oracle_và_ghi_chú_như_lõi_Swift(string name)
    {
        var entry = OefDoc.At("files").At(name);
        var strict = entry.At("strict");
        var expected = entry.At("lenient");
        var path = Path.Combine(Repo.Fixtures, "oef", name + ".oef");
        OefReader.Conversion? conversion = null;
        var error = Catch(() => conversion = OefReader.Read(path, ReadMode.Lenient));
        if (expected.Opt("error") is { } code)
        {
            Assert.Equal(code.Str(), OefCode(error));
            return;
        }
        Assert.Null(error);
        Assert.Equal(expected.At("notes").Strings(), conversion!.AllNotes.Select(n => n.Oracle).ToList());
        if (strict.Opt("error") is null)
        {
            var strictConversion = OefReader.Read(path, ReadMode.Strict);
            Assert.Equal(ExamPackageWriter.Manifest(strictConversion.Exam), ExamPackageWriter.Manifest(conversion.Exam));
            Assert.True(strictConversion.Media.Keys.ToHashSet().SetEquals(conversion.Media.Keys));
            return;
        }
        if (expected.Opt("passPercent") is { } pp) Assert.Equal(pp is JsonNull ? (int?)null : pp.Int(), conversion.PassPercent);
        if (expected.Opt("timeLimitMinutes") is { } tl) Assert.Equal(tl is JsonNull ? (int?)null : tl.Int(), conversion.TimeLimitMinutes);
        var questions = conversion.Exam.AllQuestions.ToList();
        var expectedQuestions = expected.At("questions").Items();
        Assert.Equal(expectedQuestions.Count, questions.Count);
        for (var i = 0; i < expectedQuestions.Count; i++)
        {
            var eq = expectedQuestions[i];
            var aq = questions[i];
            Assert.Equal(eq.At("correct").Str(), string.Join(",", aq.Correct.Select(c => c.Letter)));
            Assert.Equal(eq.At("options").Int(), aq.Options.Count);
            Assert.Equal(eq.At("image").Bool(), aq.Image is not null);
        }
        if (expected.Opt("zText") is { } zText)
        {
            Assert.Equal(zText.Str(), questions[0].Options[^1].Text);
        }
    }

    [Fact]
    public void Mỗi_file_oef_có_đúng_một_dòng_kỳ_vọng()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Fixtures, "oef"), "*.oef").Select(Path.GetFileNameWithoutExtension).ToHashSet();
        Assert.True(files.SetEquals(OefDoc.At("files").Keys()));
        Assert.True(files.Count >= 32);
    }

    [Fact]
    public void Vector_của_oef_id_dẫn_xuất_Markdown_ngưỡng_đậu_loại_ảnh_tên_chữ_cái()
    {
        var v = OefDoc.At("vectors");
        foreach (var id in v.At("ids").Items()) Assert.Equal(id.At("uuid").Str(), OefReader.DerivedId(id.At("name").Str()).ToString());
        var any = OefReader.DerivedId("x").ToString();
        Assert.Equal('8', any[14]);
        Assert.Contains(any[19], "89ab");
        foreach (var m in v.At("markdown").Items()) Assert.Equal(m.At("markdown").Str(), OefReader.Markdown(m.At("plain").Str()));
        foreach (var pair in v.At("passmark").Items())
        {
            var items = pair.Items();
            Assert.Equal((int)double.Parse(items[1].Str(), CultureInfo.InvariantCulture), OefReader.PassPercent(double.Parse(items[0].Str(), CultureInfo.InvariantCulture)));
        }
        foreach (var value in v.At("passmarkOutOfRange").Items()) Assert.Null(OefReader.PassPercent(double.Parse(value.Str(), CultureInfo.InvariantCulture)));
        Assert.Null(OefReader.PassPercent(double.NaN));
        Assert.Null(OefReader.PassPercent(double.PositiveInfinity));
        foreach (var kind in v.At("imageKinds").Items())
        {
            var head = Convert.FromHexString(kind.At("head").Str());
            Assert.Equal(kind.Opt("ext")?.Str(), OefReader.ImageExtension(head));
        }
        foreach (var pair in v.At("letters").Items())
        {
            var items = pair.Items();
            Assert.Equal(items[1].Str(), OefReader.LetterName(unchecked((ulong)long.Parse(items[0].Str(), CultureInfo.InvariantCulture))));
        }
    }

    // ---------- fixtures/vectors/composer.json ----------

    [Fact]
    public void SplitMix64_Next_và_NextInt_đúng_vector_cố_định()
    {
        foreach (var v in ComposerDoc.At("splitmix64").Items())
        {
            var g = new SeededGenerator(Hex(v.At("seed").Str()));
            var expected = v.At("next").Strings().Select(Hex).ToList();
            Assert.Equal(expected, expected.Select(_ => g.Next()).ToList());
        }
        foreach (var v in ComposerDoc.At("nextInt").Items())
        {
            var g = new SeededGenerator(Hex(v.At("seed").Str()));
            var bound = (long)Hex(v.At("bound").Str());
            var expected = v.At("values").Strings().Select(x => (long)Hex(x)).ToList();
            Assert.Equal(expected, expected.Select(_ => g.NextInt(bound)).ToList());
        }
    }

    [Theory]
    [MemberData(nameof(CompositionIndices))]
    public void Chọn_câu_và_xáo_đúng_vector_cố_định(int index)
    {
        var v = ComposerDoc.At("compositions").Items()[index];
        var o = v.At("options");
        var sel = o.At("selection");
        QuestionSelection selection = sel.At("kind").Str() == "random" ? new QuestionSelection.Random(sel.At("count").Int()) : QuestionSelection.All.Instance;
        var options = new CompositionOptions(selection, o.At("shuffleQuestions").Bool(), o.At("shuffleOptions").Bool(), Hex(o.At("seed").Str()));
        var examKey = v.At("exam").Str();
        var paper = ExamComposer.Compose(Repo.Exam(examKey[(examKey.IndexOf('/', StringComparison.Ordinal) + 1)..]), options);
        Assert.Equal(v.At("questionIDs").Strings(), paper.QuestionIds.Select(id => id.ToString()).ToList());
        Assert.Equal(v.At("optionOrders").Strings(), paper.Items.Select(i => string.Concat(i.OptionOrder)).ToList());
        if (v.Opt("sectionIDs") is { } sectionIds) Assert.Equal(sectionIds.Strings(), paper.Items.Select(i => i.SectionId.ToString()).ToList());
    }

    // ---------- fixtures/vectors/question-fingerprints.json ----------

    [Fact]
    public void Dấu_vân_tay_câu_đúng_vector_cố_định_dạng_chuẩn_đúng_từng_byte()
    {
        var vectors = FingerprintDoc.At("vectors").Items();
        Assert.Equal(3, vectors.Count);
        foreach (var v in vectors)
        {
            var q = v.At("question");
            var question = new Question(
                Guid.Parse(q.At("id").Str()),
                QuestionTypes.FromRaw(q.At("type").Str())!.Value,
                q.At("text").Str(),
                q.Opt("image")?.Str(),
                q.At("options").Items().Select(x => new ExamOption(OptionId.Of(x.At("id").Str())!.Value, x.At("text").Str())).ToList(),
                q.At("correct").Strings().Select(x => OptionId.Of(x)!.Value).ToList(),
                q.Opt("explanation")?.Str());
            if (v.Opt("canonical") is { } canonical) Assert.Equal(canonical.Str(), QuestionFingerprint.CanonicalJson(question));
            Assert.Equal(v.At("sha256").Str(), QuestionFingerprint.Fingerprint(question));
        }
    }

    // ---------- schema và đề mẫu ----------

    [Fact]
    public void Khoá_hợp_lệ_của_từng_cấp_trùng_properties_của_schema()
    {
        var schema = StrictJson.Parse(File.ReadAllText(Path.Combine(Repo.Root, "schema", "exam-v1.schema.json"))).Root;
        static HashSet<string> Props(JsonValue obj) => obj.At("properties").Keys().ToHashSet();
        Assert.True(Props(schema).SetEquals(ExamSchemaKeys.Exam));
        var defs = schema.Opt("$defs") ?? schema.At("definitions");
        var found = ((JsonObject)defs).Entries.Values.Where(d => d.Opt("properties") is not null).Select(Props).ToList();
        foreach (var level in new[] { ExamSchemaKeys.Section, ExamSchemaKeys.Question, ExamSchemaKeys.Option })
        {
            Assert.Contains(found, f => f.SetEquals(level));
        }
    }

    [Theory]
    [MemberData(nameof(SampleNames))]
    public void Đề_mẫu_của_Thư_viện_đọc_nghiêm_được_không_có_cả_warning(string name)
    {
        var package = ExamPackageReader.Read(Zip.Pack(Path.Combine(Repo.Samples, name)));
        Assert.Empty(ExamValidator.Validate(package.Exam, package.MediaPaths));
    }

    /// <summary>Chữ JSON của một giá trị đã phân tích (cho đề kỳ vọng trong oracle).</summary>
    internal static string JsonText(JsonValue value)
    {
        var o = new StringBuilder();
        void Write(JsonValue v)
        {
            switch (v)
            {
                case JsonObject obj:
                    o.Append('{');
                    var first = true;
                    foreach (var key in obj.Keys)
                    {
                        if (!first) o.Append(',');
                        first = false;
                        WriteString(key);
                        o.Append(':');
                        Write(obj.Entries[key]);
                    }
                    o.Append('}');
                    break;
                case JsonArray arr:
                    o.Append('[');
                    for (var i = 0; i < arr.Items.Count; i++)
                    {
                        if (i > 0) o.Append(',');
                        Write(arr.Items[i]);
                    }
                    o.Append(']');
                    break;
                case JsonString s:
                    WriteString(s.Value);
                    break;
                case JsonNumber n:
                    o.Append(n.Literal);
                    break;
                case JsonBool b:
                    o.Append(b.Value ? "true" : "false");
                    break;
                default:
                    o.Append("null");
                    break;
            }
        }
        void WriteString(string s)
        {
            o.Append('"');
            foreach (var c in s)
            {
                if (c is '"' or '\\') o.Append('\\').Append(c);
                else if (c < ' ') o.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else o.Append(c);
            }
            o.Append('"');
        }
        Write(value);
        return o.ToString();
    }
}
