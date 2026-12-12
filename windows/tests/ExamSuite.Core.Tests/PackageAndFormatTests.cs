using System.Text;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Text;
using ExamSuite.Core.Validation;
using static ExamSuite.Core.Tests.Build;

namespace ExamSuite.Core.Tests;

/// <summary>Bộ đọc/ghi gói ngoài oracle: đọc lại ảnh, chế độ dễ của bản Admin, trần, CRC, ghi nguyên tử, khoá file Windows.</summary>
public class PackageReaderTests
{
    private static string Fixture(string name) => Zip.Pack(Repo.ExamDir(name));

    [Fact]
    public void Đọc_được_fixture_ảnh_có_trong_MediaPaths_đọc_lại_ảnh_đúng_byte()
    {
        var dir = Repo.ExamDir("kien-thuc-chung");
        var file = Zip.Pack(dir);
        var package = ExamPackageReader.Read(file);
        Assert.NotEmpty(package.MediaPaths);
        foreach (var path in package.MediaPaths)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(dir, path)), ExamPackageReader.ReadMedia(file, path));
        }
        Assert.Empty(package.MissingMedia);
    }

    [Fact]
    public void Không_phải_zip_file_rỗng_thiếu_exam_json()
    {
        var notZip = Path.GetTempFileName();
        File.WriteAllText(notZip, "không phải zip");
        Assert.IsType<ExamFileError.NotAZipArchive>(Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(notZip)));
        var empty = Path.GetTempFileName();
        Assert.IsType<ExamFileError.NotAZipArchive>(Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(empty)));
        var noManifest = Zip.Make([("media/x.txt", [1, 2, 3])]);
        Assert.IsType<ExamFileError.MissingManifest>(Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(noManifest)));
        Assert.IsType<ExamFileError.Unreadable>(Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exam"))));
    }

    [Fact]
    public void Entry_thư_mục_entry_lạ_ảnh_sai_tên_bị_bỏ_qua_trần_số_entry_tính_cả_entry_bị_bỏ_qua()
    {
        var json = File.ReadAllBytes(Path.Combine(Repo.ExamDir("kien-thuc-chung"), "exam.json"));
        var media = Directory.GetFiles(Path.Combine(Repo.ExamDir("kien-thuc-chung"), "media"))
            .Select(f => ("media/" + Path.GetFileName(f), File.ReadAllBytes(f))).ToList();
        var entries = new List<(string, byte[])> { ("folder/", []), ("__MACOSX/x", [1]), ("media/a/b.png", [1]), ("exam.json", json) };
        entries.AddRange(media);
        ExamPackageReader.Read(Zip.Make(entries));
        var error = Assert.Throws<ExamFileError.TooLarge>(() => ExamPackageReader.Read(Zip.Make(entries), limits: new ExamPackageLimits(EntryCount: 3)));
        Assert.Equal(ExamPackageLimits.EntryCountName, error.Entry);
    }

    [Fact]
    public void Trần_kích_thước_exam_json_mỗi_ảnh_và_tổng_giải_nén()
    {
        var file = Fixture("kien-thuc-chung");
        Assert.Equal("exam.json", Assert.Throws<ExamFileError.TooLarge>(() => ExamPackageReader.Read(file, limits: new ExamPackageLimits(ManifestBytes: 10))).Entry);
        Assert.StartsWith("media/", Assert.Throws<ExamFileError.TooLarge>(() => ExamPackageReader.Read(file, limits: new ExamPackageLimits(MediaEntryBytes: 10))).Entry, StringComparison.Ordinal);
        Assert.Equal(ExamPackageLimits.TotalSizeName, Assert.Throws<ExamFileError.TooLarge>(() => ExamPackageReader.Read(file, limits: new ExamPackageLimits(TotalUncompressedBytes: 100))).Entry);
    }

    [Fact]
    public void CRC_sai_thì_CorruptedEntry()
    {
        var file = Zip.Make([("exam.json", File.ReadAllBytes(Path.Combine(Repo.ExamDir("kien-thuc-chung"), "exam.json")))], stored: true);
        var bytes = File.ReadAllBytes(file);
        // Đổi một byte trong dữ liệu (STORED: nằm nguyên văn sau header cục bộ 30 byte + tên 9 byte).
        bytes[30 + 9 + 5] ^= 0x01;
        File.WriteAllBytes(file, bytes);
        Assert.Equal("exam.json", Assert.Throws<ExamFileError.CorruptedEntry>(() => ExamPackageReader.Read(file)).Path);
    }

    [Fact]
    public void Chế_độ_dễ_của_bản_Admin_mở_đề_sai_trường_lạ_khoá_trùng_thiếu_ảnh_và_báo_vấn_đề()
    {
        var exam = Simple(2) with { Sections = [Section(1, Question(1, image: "media/0123456789abcdef.png"), Question(1))] };
        var json = ExamPackageWriter.Manifest(exam).Replace("{\"formatVersion\":1", "{\"formatVersion\":1,\"lạ\":true", StringComparison.Ordinal);
        var file = Zip.ManifestOnly(Encoding.UTF8.GetBytes(json));
        Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(file));
        var package = ExamPackageReader.Read(file, ReadMode.Lenient);
        Assert.Equal(["media/0123456789abcdef.png"], package.MissingMedia);
        Assert.Contains(package.ValidationIssues, i => i.Code == IssueCode.DuplicateID);
        Assert.Contains(package.ValidationIssues, i => i.Code == IssueCode.ImageNotFound);
    }

    [Fact]
    public void Ghi_rồi_đọc_lại_ra_đúng_đề_và_ảnh_ghi_nguyên_tử_đè_file_cũ()
    {
        var conversion = OefReader.Read(Path.Combine(Repo.Fixtures, "oef", "co-ban.oef"));
        var dir = Directory.CreateTempSubdirectory("examsuite-").FullName;
        var target = Path.Combine(dir, "Đề có dấu & khoảng trắng.exam");
        File.WriteAllText(target, "file cũ");
        ExamPackageWriter.WriteAtomically(conversion.Exam, conversion.Media, target);
        var package = ExamPackageReader.Read(target);
        Assert.Equal(ExamPackageWriter.Manifest(conversion.Exam), ExamPackageWriter.Manifest(package.Exam));
        Assert.True(package.MediaPaths.SetEquals(conversion.Media.Keys));
        foreach (var (path, data) in conversion.Media) Assert.Equal(data.ToArray(), ExamPackageReader.ReadMedia(target, path));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task Đang_mở_đọc_vẫn_ghi_đè_được_file_đề_tham_chiếu_tại_chỗ()
    {
        var conversion = OefReader.Read(Path.Combine(Repo.Fixtures, "oef", "co-ban.oef"));
        var dir = Directory.CreateTempSubdirectory("examsuite-").FullName;
        var target = Path.Combine(dir, "de.exam");
        ExamPackageWriter.WriteAtomically(conversion.Exam, conversion.Media, target);
        // Thư viện chỉ mở file đề trong chốc lát: lưu đè trong lúc đó thử lại tới khi file được đóng.
        var reader = ExamPackageReader.OpenShared(target);
        var closer = Task.Run(async () =>
        {
            await Task.Delay(150);
            await reader.DisposeAsync();
        });
        ExamPackageWriter.WriteAtomically(conversion.Exam with { Title = "Đã sửa" }, conversion.Media, target);
        await closer;
        Assert.Equal("Đã sửa", ExamPackageReader.Read(target).Exam.Title);
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public void Exam_json_thoát_ngoặc_kép_gạch_chéo_ký_tự_điều_khiển_trường_tuỳ_chọn_chỉ_ghi_khi_có()
    {
        const string odd = "a\"b\\c\u0000d\u0001e\u001f\tf\ng\rh 😀 ư";
        var exam = Exam([Section(1, Question(1, text: odd, explanation: odd), Question(2, QuestionType.Multiple, correct: "AC", explanation: null))])
            with { Code = "MA-1", HideAnswers = true, Instructions = odd };
        var file = Path.Combine(Directory.CreateTempSubdirectory("examsuite-").FullName, "viet.exam");
        ExamPackageWriter.WriteAtomically(exam, new Dictionary<string, ReadOnlyMemory<byte>>(), file);
        Assert.Equal(ExamPackageWriter.Manifest(exam), ExamPackageWriter.Manifest(ExamPackageReader.Read(file).Exam));
        var json = ExamPackageWriter.Manifest(exam with { Code = null, HideAnswers = false, Instructions = null });
        Assert.DoesNotContain("\"code\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"hideAnswers\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"instructions\"", json, StringComparison.Ordinal);
        Assert.Contains("\\u0000", ExamPackageWriter.Manifest(exam), StringComparison.Ordinal);
    }
}

/// <summary>Bộ đọc <c>.oef</c> ngoài oracle: file hỏng hay dựng có chủ đích chỉ ra <see cref="ExamFileError"/>, không crash hay treo.</summary>
public class OefRobustnessTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(Repo.Fixtures, "oef", name + ".oef"));

    private static void ReadAny(byte[] data, OefLimits? limits = null)
    {
        try
        {
            OefReader.Convert(data, limits);
        }
        catch (ExamFileError)
        {
        }
    }

    [Theory]
    [InlineData("co-ban")]
    [InlineData("goi-dap-an-packed")]
    [InlineData("qua-26-lua-chon")]
    public void Cắt_cụt_ở_mọi_vị_trí(string name)
    {
        var data = Fixture(name);
        for (var length = 0; length < data.Length; length++) ReadAny(data[..length]);
    }

    [Theory]
    [InlineData("co-ban")]
    [InlineData("goi-dap-an-packed")]
    [InlineData("qua-26-lua-chon")]
    public void Đột_biến_ngẫu_nhiên_có_seed(string name)
    {
        var original = Fixture(name).ToList();
        var rng = new SeededGenerator(20_261_031);
        for (var round = 0; round < 1_500; round++)
        {
            var bytes = original.ToList();
            var changes = rng.NextInt(3) + 1;
            for (var c = 0; c < changes; c++)
            {
                var index = (int)rng.NextInt(bytes.Count);
                switch (rng.NextInt(3))
                {
                    case 0: bytes[index] = (byte)rng.Next(); break;
                    case 1: bytes.Insert(index, (byte)rng.Next()); break;
                    default: if (bytes.Count > 1) bytes.RemoveAt(index); break;
                }
            }
            ReadAny([.. bytes]);
        }
    }

    [Fact]
    public void Độ_dài_khổng_lồ_varint_quá_dài_số_trường_0_là_dây_hỏng()
    {
        static void AssertMalformed(long offset, byte[] data) =>
            Assert.Equal(new OefProblem.Malformed(offset), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(data)).Problem);
        AssertMalformed(1, [0x0A, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x40]);
        AssertMalformed(1, [0x0A, .. Enumerable.Repeat((byte)0xFF, 10), 0x01]);
        AssertMalformed(1, [0x18, .. Enumerable.Repeat((byte)0xFF, 9), 0x02]);
        AssertMalformed(0, [0x02, 0x00]);
    }

    [Fact]
    public void Vượt_giới_hạn_file_chữ_số_phần_tử_ảnh_file_rỗng()
    {
        var data = Fixture("co-ban");
        Assert.Equal(new OefProblem.TooLarge(OefLimit.File, 100), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(data, new OefLimits(fileBytes: 100))).Problem);
        Assert.Equal(new OefProblem.TooLarge(OefLimit.Text, 40), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(data, new OefLimits(textBytes: 40))).Problem);
        Assert.Equal(new OefProblem.TooLarge(OefLimit.Elements, 14), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(data, new OefLimits(elementCount: 14))).Problem);
        OefReader.Convert(data, new OefLimits(elementCount: 15));
        Assert.Equal(new OefProblem.ImageTooLarge(new OefPlace(0, 1), 10), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(data, new OefLimits(imageBytes: 10))).Problem);
        Assert.Equal(new OefProblem.NoQuestions(), Assert.Throws<ExamFileError.Oef>(() => OefReader.Convert(Array.Empty<byte>())).Problem);
    }

    [Fact]
    public void Nhận_file_theo_đuôi_không_phân_biệt_hoa_thường()
    {
        Assert.True(ExamSourceReader.IsOef(@"C:\Đề\a.OEF"));
        Assert.False(ExamSourceReader.IsOef(@"C:\Đề\a.exam"));
        var (exam, media) = ExamSourceReader.ReadStrict(Path.Combine(Repo.Fixtures, "oef", "co-ban.oef"));
        Assert.Equal(3, exam.QuestionCount);
        Assert.NotEmpty(media);
    }
}

public class ScorerAndComposerTests
{
    [Fact]
    public void Score1000_percent_chia_lấy_phần_nguyên_đậu_khi_score1000_lớn_hơn_hoặc_bằng_ngưỡng_nhân_10()
    {
        Assert.Equal(666, Scorer.Score1000(2, 3));
        Assert.Equal(66, Scorer.Percent(2, 3));
        Assert.Equal(0, Scorer.Score1000(0, 0));
        Assert.True(Scorer.IsPassed(700, 70));
        Assert.False(Scorer.IsPassed(699, 70));
        for (var total = 1; total <= 200; total++)
        {
            for (var correct = 0; correct <= total; correct++)
            {
                for (var pass = 0; pass <= 100; pass += 7)
                {
                    Assert.Equal(Scorer.IsPassed(Scorer.Score1000(correct, total), pass), correct * 100 >= pass * total || Scorer.Score1000(correct, total) >= pass * 10);
                }
            }
        }
    }

    [Fact]
    public void Single_multiple_chưa_trả_lời_id_ngoài_options()
    {
        var single = Question(1, correct: "B");
        var multiple = Question(2, QuestionType.Multiple, correct: "AC");
        Assert.Equal(QuestionOutcome.Correct, Scorer.Outcome(single, new HashSet<OptionId> { Opt('B') }));
        Assert.Equal(QuestionOutcome.Incorrect, Scorer.Outcome(single, new HashSet<OptionId> { Opt('A'), Opt('B') }));
        Assert.Equal(QuestionOutcome.Correct, Scorer.Outcome(multiple, new HashSet<OptionId> { Opt('C'), Opt('A') }));
        Assert.Equal(QuestionOutcome.Incorrect, Scorer.Outcome(multiple, new HashSet<OptionId> { Opt('A') }));
        Assert.Equal(QuestionOutcome.Unanswered, Scorer.Outcome(multiple, null));
        Assert.Equal(QuestionOutcome.Unanswered, Scorer.Outcome(multiple, new HashSet<OptionId>()));
        Assert.Equal(QuestionOutcome.Incorrect, Scorer.Outcome(single, new HashSet<OptionId> { Opt('Z') }));
    }

    [Fact]
    public void Phần_không_có_câu_vẫn_có_mặt_id_lạ_và_lặp_bị_từ_chối()
    {
        var exam = Simple(4, sections: 2);
        var ids = exam.AllQuestions.Select(q => q.Id).ToList();
        var result = Scorer.Score(exam, [ids[0]], new Dictionary<Guid, IReadOnlySet<OptionId>> { [ids[0]] = new HashSet<OptionId> { Opt('A') }, [ids[3]] = new HashSet<OptionId> { Opt('A') } });
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal(1, result.Sections[0].Total);
        Assert.Equal(0, result.Sections[1].Total);
        Assert.Equal(1000, result.Score1000);
        Assert.Throws<ScoringException.UnknownQuestion>(() => Scorer.Score(exam, [Id(77)], new Dictionary<Guid, IReadOnlySet<OptionId>>()));
        Assert.Throws<ScoringException.DuplicateQuestion>(() => Scorer.Score(exam, [ids[0], ids[0]], new Dictionary<Guid, IReadOnlySet<OptionId>>()));
    }

    [Fact]
    public void Chọn_câu_theo_phần_ngẫu_nhiên_N_luyện_lại_câu_sai_và_các_lỗi()
    {
        var exam = Simple(6, sections: 3);
        var sectionIds = exam.Sections.Select(s => s.Id).ToList();
        var bySection = ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Sections(new HashSet<Guid> { sectionIds[2], sectionIds[0] }), false, false, 1));
        Assert.Equal(exam.Sections[0].Questions.Concat(exam.Sections[2].Questions).Select(q => q.Id), bySection.QuestionIds);
        Assert.Throws<CompositionException.UnknownSection>(() => ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Sections(new HashSet<Guid> { Id(5) }), false, false, 1)));
        var random = ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Random(4), false, false, 7));
        Assert.Equal(4, random.QuestionIds.Distinct().Count());
        Assert.Throws<CompositionException.CountOutOfRange>(() => ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Random(7), false, false, 7)));
        var ids = exam.AllQuestions.Select(q => q.Id).ToList();
        var retry = ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Questions([ids[3], ids[1], ids[3]]), false, false, 1));
        Assert.Equal([ids[3], ids[1]], retry.QuestionIds);
        Assert.Throws<CompositionException.UnknownQuestion>(() => ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Questions([Id(77)]), false, false, 1)));
        Assert.Throws<CompositionException.NoQuestions>(() => ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Sections(new HashSet<Guid>()), false, false, 1)));
        var g = new SeededGenerator(1);
        for (var i = 0; i < 1000; i++) Assert.InRange(g.NextInt(long.MaxValue), 0, long.MaxValue - 1);
    }
}

public class JsonValidatorMarkdownTests
{
    [Theory]
    [InlineData("{\"a\":01}")]
    [InlineData("{\"a\":+1}")]
    [InlineData("{\"a\":.5}")]
    [InlineData("{\"a\":1.}")]
    [InlineData("{\"a\":\"\u0001\"}")]
    [InlineData("{\"a\":\"\\x\"}")]
    [InlineData("{,\"a\":1}")]
    [InlineData("1")]
    public void Cú_pháp_JSON_chuẩn_bị_từ_chối(string text) => Assert.Throws<JsonSyntaxException>(() => StrictJson.Parse(text));

    [Fact]
    public void Bộ_đếm_độ_sâu_bỏ_qua_ngoặc_trong_chuỗi_lồng_100_nghìn_cấp_không_tràn_stack()
    {
        Assert.False(StrictJson.DepthExceeds(Encoding.UTF8.GetBytes("{\"a\":\"[[[[\\\"[[[\"}"), 1));
        Assert.True(StrictJson.DepthExceeds(Encoding.UTF8.GetBytes(new string('[', 100_000)), 32));
    }

    [Fact]
    public void Thứ_tự_khoá_như_Swift_theo_code_point_sau_NFC()
    {
        var keys = new[] { "b", "a", "😀", "\uFFFF", "e\u0301", "é" }.Order(StrictJson.KeyOrder).ToList();
        Assert.Equal("a", keys[0]);
        Assert.Equal("😀", keys[^1]);
        Assert.Equal(0, StrictJson.KeyOrder.Compare("e\u0301", "é"));
    }

    [Fact]
    public void Tiêu_đề_phần_trùng_không_phân_biệt_hoa_thường_NFC_Sigma_cuối_từ()
    {
        var exam = Simple(2, sections: 2) with
        {
            Sections =
            [
                new ExamSection(Id(1), "ΟΔΟΣ", [Question(1)]),
                new ExamSection(Id(2), " οδοσ ", [Question(2)]),
                new ExamSection(Id(3), "Café", [Question(3)]),
                new ExamSection(Id(4), "Cafe\u0301", [Question(4)]),
            ],
        };
        var issues = ExamValidator.Validate(exam).Where(i => i.Code == IssueCode.DuplicateSectionTitle).ToList();
        Assert.Equal(2, issues.Count);
    }

    [Fact]
    public void TextLength_đếm_code_point_IsValidCode_IsValidImagePath_khớp_cả_chuỗi()
    {
        Assert.Equal(1, ExamValidator.TextLength("😀"));
        Assert.True(ExamValidator.IsValidCode("AB-1.2_c"));
        Assert.False(ExamValidator.IsValidCode("AB 1"));
        Assert.False(ExamValidator.IsValidCode("AB\n"));
        Assert.True(ExamValidator.IsValidImagePath("media/0123456789abcdef.png"));
        Assert.False(ExamValidator.IsValidImagePath("media/0123456789abcdef.png\n"));
        Assert.False(ExamValidator.IsValidImagePath("media/../0123456789abcdef.png"));
    }

    [Fact]
    public void Markdown_đậm_nghiêng_mã_chữ_trơn_cho_trình_đọc_màn_hình()
    {
        var spans = Markdown.Spans("a **đậm** *ng* `mã` [liên kết](x)");
        Assert.Contains(spans, s => s is { Text: "đậm", Bold: true });
        Assert.Contains(spans, s => s is { Text: "ng", Italic: true });
        Assert.Contains(spans, s => s is { Text: "mã", Code: true });
        Assert.Equal("a đậm ng mã liên kết", Markdown.PlainText("a **đậm** *ng* `mã` [liên kết](x)"));
        Assert.Equal("snake_case và * sao", Markdown.PlainText("snake_case và * sao"));
        Assert.Equal("**x", Markdown.PlainText("**x"));
    }
}
