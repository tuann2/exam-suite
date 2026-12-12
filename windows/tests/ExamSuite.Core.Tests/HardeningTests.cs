using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExamSuite.Core.Attempt;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Json;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Session;
using ExamSuite.Core.Text;
using static ExamSuite.Core.Tests.Build;

namespace ExamSuite.Core.Tests;

/// <summary>Ca rủi ro cao do review độc lập PR #17 chỉ ra: gói hỏng hay dựng có chủ đích, JSON lồng sâu, payload biên, culture.</summary>
public class HardeningTests
{
    private static readonly byte[] Manifest = File.ReadAllBytes(Path.Combine(Repo.ExamDir("kien-thuc-chung"), "exam.json"));

    private static List<(string, byte[])> MediaOf(string exam) =>
        Directory.GetFiles(Path.Combine(Repo.ExamDir(exam), "media")).Order(StringComparer.Ordinal)
            .Select(f => ("media/" + Path.GetFileName(f), File.ReadAllBytes(f))).ToList();

    /// <summary>Gói với thuộc tính ngoài tuỳ chọn cho từng entry (symlink: kiểu Unix 0xA000 ở 16 bit cao).</summary>
    private static string ZipWithAttributes(IEnumerable<(string Name, byte[] Data, int Attributes)> entries)
    {
        var path = Path.Combine(Path.GetTempPath(), "examsuite-test-" + Guid.NewGuid().ToString("N") + ".exam");
        using (var stream = File.Create(path))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (name, data, attributes) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                entry.ExternalAttributes = attributes;
                using var s = entry.Open();
                s.Write(data);
            }
        }
        return path;
    }

    private const int Symlink = unchecked((int)0xA1FF0000);

    [Fact]
    public void Entry_trùng_tên_exam_json_hay_ảnh_bị_từ_chối()
    {
        var twoManifests = Zip.Make([("exam.json", Manifest), ("exam.json", Manifest)]);
        Assert.Equal("exam.json", Assert.Throws<ExamFileError.DuplicateEntry>(() => ExamPackageReader.Read(twoManifests)).Path);
        var media = MediaOf("kien-thuc-chung");
        var twoImages = Zip.Make([("exam.json", Manifest), media[0], media[0]]);
        Assert.Equal(media[0].Item1, Assert.Throws<ExamFileError.DuplicateEntry>(() => ExamPackageReader.Read(twoImages)).Path);
        Assert.Throws<ExamFileError.DuplicateEntry>(() => ExamPackageReader.ReadMedia(twoImages, media[0].Item1));
    }

    [Fact]
    public void Entry_symlink_bị_bỏ_qua_như_bản_Swift()
    {
        var media = MediaOf("kien-thuc-chung");
        var entries = new List<(string, byte[], int)> { ("exam.json", Encoding.UTF8.GetBytes("../../etc/passwd"), Symlink), ("exam.json", Manifest, 0) };
        entries.AddRange(media.Select(m => (m.Item1, m.Item2, 0)));
        var package = ExamPackageReader.Read(ZipWithAttributes(entries));
        Assert.Equal(5, package.Exam.QuestionCount);

        var linkedImage = new List<(string, byte[], int)> { ("exam.json", Manifest, 0) };
        linkedImage.AddRange(media.Select((m, i) => (m.Item1, i == 0 ? Encoding.UTF8.GetBytes("/tmp/x.png") : m.Item2, i == 0 ? Symlink : 0)));
        var path = ZipWithAttributes(linkedImage);
        Assert.Contains(media[0].Item1, Assert.Throws<ExamFileError.MissingMedia>(() => ExamPackageReader.Read(path)).Paths);
        Assert.Throws<ExamFileError.MissingMedia>(() => ExamPackageReader.ReadMedia(path, media[0].Item1));
        // Zip tạo trên Windows (thuộc tính DOS ở 16 bit thấp) không bị bỏ nhầm.
        Assert.Equal(5, ExamPackageReader.Read(ZipWithAttributes([("exam.json", Manifest, 0x20), .. media.Select(m => (m.Item1, m.Item2, 0x20))])).Exam.QuestionCount);
    }

    /// <summary>Sửa kích thước giải nén khai báo ở header cục bộ và mục lục trung tâm của entry đầu tiên.</summary>
    private static string WithDeclaredSize(byte[] data, uint size, bool stored = true)
    {
        var bytes = File.ReadAllBytes(Zip.Make([("exam.json", data)], stored: stored));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), size);
        for (var i = bytes.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)) == 0x02014b50)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i + 24), size);
                break;
            }
        }
        var path = Path.Combine(Path.GetTempPath(), "examsuite-test-" + Guid.NewGuid().ToString("N") + ".exam");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Kích_thước_khai_báo_nói_dối_thì_CorruptedEntry_không_cấp_phát_theo_khai_báo()
    {
        Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(WithDeclaredSize(Manifest, 10)));
        // DEFLATE: dữ liệu giải nén dài hơn khai báo dừng ngay ở nhánh đọc luồng (re-review PR #17).
        Assert.Equal("exam.json", Assert.Throws<ExamFileError.CorruptedEntry>(() => ExamPackageReader.Read(WithDeclaredSize(Manifest, 10, stored: false))).Path);
        Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(WithDeclaredSize(Manifest, (uint)Manifest.Length + 1000)));
        // Khai báo 32 MiB (vừa trần) cho vài byte: không giữ 32 MiB rồi mới thất bại.
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(WithDeclaredSize([(byte)'{', (byte)'}'], 32u << 20)));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 8 << 20);
    }

    [Fact]
    public void Gói_exam_bị_cắt_cụt_hay_đổi_byte_chỉ_ra_ExamFileError()
    {
        var original = File.ReadAllBytes(Zip.Pack(Repo.ExamDir("kien-thuc-chung")));
        var path = Path.Combine(Path.GetTempPath(), "examsuite-fuzz-" + Guid.NewGuid().ToString("N") + ".exam");
        void ReadAny(byte[] bytes)
        {
            File.WriteAllBytes(path, bytes);
            try
            {
                ExamPackageReader.Read(path);
            }
            catch (ExamFileError)
            {
            }
        }
        for (var length = 0; length < original.Length; length += Math.Max(1, original.Length / 400)) ReadAny(original[..length]);
        var rng = new SeededGenerator(17);
        for (var round = 0; round < 400; round++)
        {
            var bytes = (byte[])original.Clone();
            for (var k = 0; k < 3; k++) bytes[rng.NextInt(bytes.Length)] = (byte)rng.Next();
            ReadAny(bytes);
        }
    }

    [Fact]
    public void Ảnh_sai_CRC_và_các_nhánh_lỗi_của_ReadMedia()
    {
        var media = MediaOf("kien-thuc-chung");
        var file = Zip.Make([("exam.json", Manifest), .. media], stored: true);
        Assert.Throws<ExamFileError.InvalidMediaPath>(() => ExamPackageReader.ReadMedia(file, "media/../x.png"));
        Assert.Throws<ExamFileError.InvalidMediaPath>(() => ExamSourceReader.ReadMedia(Path.Combine(Repo.Fixtures, "oef", "co-ban.oef"), "../x.png"));
        Assert.Throws<ExamFileError.MissingMedia>(() => ExamPackageReader.ReadMedia(file, "media/0123456789abcdef.png"));
        Assert.Throws<ExamFileError.TooLarge>(() => ExamPackageReader.ReadMedia(file, media[0].Item1, new ExamPackageLimits(MediaEntryBytes: 10)));
        var bytes = File.ReadAllBytes(file);
        var at = IndexOf(bytes, media[0].Item2.AsSpan(0, 16));
        bytes[at + 20] ^= 0x01;
        File.WriteAllBytes(file, bytes);
        Assert.Equal(media[0].Item1, Assert.Throws<ExamFileError.CorruptedEntry>(() => ExamPackageReader.Read(file)).Path);
        Assert.Throws<ExamFileError.CorruptedEntry>(() => ExamPackageReader.ReadMedia(file, media[0].Item1));
    }

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle);

    [Fact]
    public void Chế_độ_dễ_vẫn_từ_chối_phiên_bản_mới_hơn_và_lồng_quá_sâu()
    {
        var future = Encoding.UTF8.GetString(Manifest).Replace("\"formatVersion\": 1", "\"formatVersion\": 2", StringComparison.Ordinal)
            .Replace("\"formatVersion\":1", "\"formatVersion\":2", StringComparison.Ordinal);
        Assert.Throws<ExamFileError.UnsupportedVersion>(() => ExamPackageReader.Read(Zip.ManifestOnly(Encoding.UTF8.GetBytes(future)), ReadMode.Lenient));
        var deep = Encoding.UTF8.GetBytes("{\"formatVersion\":1,\"x\":" + new string('[', 40) + new string(']', 40) + "}");
        Assert.Throws<ExamFileError.TooDeep>(() => ExamPackageReader.Read(Zip.ManifestOnly(deep), ReadMode.Lenient));
    }

    [Fact]
    public void JSON_lồng_sâu_không_bao_giờ_tràn_ngăn_xếp()
    {
        var deep = new string('[', 20_000) + new string(']', 20_000);
        Assert.Throws<JsonSyntaxException>(() => StrictJson.Parse(deep));
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode("{\"payloadVersion\":1,\"x\":" + deep + "}"));
        Assert.Throws<ExamFileError.TooDeep>(() => ExamJson.Decode(Encoding.UTF8.GetBytes(deep)));
        Assert.Throws<JsonSyntaxException>(() => StrictJson.Parse("{\"\uD800\":1}"));
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode("{\"payloadVersion\":1,\"\uD800\":1}"));
    }

    [Fact]
    public void Markdown_lồng_sâu_trong_câu_hợp_lệ_không_tràn_ngăn_xếp()
    {
        var nested = new string('[', 2499) + "a" + string.Concat(Enumerable.Repeat("]()", 2499));
        Assert.Contains("a", Markdown.PlainText(nested), StringComparison.Ordinal);
        var stars = string.Concat(Enumerable.Repeat("**", 2000)) + "x" + string.Concat(Enumerable.Repeat("**", 2000));
        Assert.Contains("x", Markdown.PlainText(stars), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"payloadVersion\":1,", "\"payloadVersion\":1.0,")]
    [InlineData("\"total\":5", "\"total\":5.0")]
    [InlineData("\"score1000\":200", "\"score1000\":2e2")]
    [InlineData("\"kind\":\"all\"", "\"kind\":\"all\",\"count\":\"sai\"")]
    [InlineData("\"mode\":\"practice\",", "\"mode\":\"practice\",\"timeLimitMinutes\":null,")]
    [InlineData("\"flagged\":[", "\"flagged\":[],\"flagged\":[")]
    [InlineData("\"fingerprints\":{", "\"fingerprints\":{},\"fingerprints\":{")]
    public void Payload_chặt_như_lõi_Kotlin(string old, string replacement)
    {
        var golden = AttemptSamples.Golden;
        Assert.Contains(old, golden, StringComparison.Ordinal);
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode(golden.Replace(old, replacement, StringComparison.Ordinal)));
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode(golden[..^2] + ",}}"));
    }

    [Fact]
    public void Mâu_thuẫn_cách_chọn_câu_thời_hạn_và_theo_phần_thì_Inconsistent()
    {
        var p = AttemptSamples.Payload();
        var cases = new[]
        {
            p with { Paper = p.Paper with { Options = p.Paper.Options with { Selection = new QuestionSelection.Sections(new HashSet<Guid> { Id(1) }) } } },
            p with { Paper = p.Paper with { Options = p.Paper.Options with { Selection = new QuestionSelection.Random(2) } } },
            p with { Paper = p.Paper with { Options = p.Paper.Options with { Selection = new QuestionSelection.Questions([p.Paper.QuestionIds[0]]) } } },
            p with { Mode = SessionMode.Exam, TimeLimitMinutes = 0, CheckedQuestionIds = new HashSet<Guid>() },
            p with { Result = p.Result with { Sections = [.. p.Result.Sections, p.Result.Sections[0]] } },
            p with { Result = p.Result with { Sections = p.Result.Sections.Select(s => s with { Total = s.Total + 1 }).ToList() } },
        };
        for (var i = 0; i < cases.Length; i++) Assert.True(cases[i].ConsistencyProblem() is not null, $"ca {i}");
    }

    [Fact]
    public void Nộp_khi_đã_quá_giờ_mà_tick_chưa_chạy_bị_từ_chối_với_TimeUp_không_nộp()
    {
        var clock = new FakeClock();
        var exam = Simple(3, timeLimitMinutes: 1);
        var s = ExamSession.Start(exam, ExamComposer.Compose(exam, new CompositionOptions(QuestionSelection.All.Instance, false, false, 1)), SessionMode.Exam, null, "A", clock);
        s.OpenReview();
        clock.Advance(61);
        var error = Assert.Throws<SessionException.InvalidCommand>(s.Submit);
        Assert.Equal(SessionCommand.Submit, error.Command);
        Assert.IsType<SessionPhase.TimeUp>(error.Phase);
        Assert.Null(s.Result);
        s.OpenReview();
        s.Submit();
        Assert.NotNull(s.Result);
    }

    [Theory]
    [InlineData("vi-VN")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    public void Ghi_đọc_gói_payload_kiểm_đề_oef_không_phụ_thuộc_culture_của_máy(string culture)
    {
        var saved = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var conversion = OefReader.Read(Path.Combine(Repo.Fixtures, "oef", "co-ban.oef"));
            var file = Path.Combine(Directory.CreateTempSubdirectory("examsuite-").FullName, "de.exam");
            ExamPackageWriter.WriteAtomically(conversion.Exam, conversion.Media, file);
            Assert.Equal(ExamPackageWriter.Manifest(conversion.Exam), ExamPackageWriter.Manifest(ExamPackageReader.Read(file).Exam));
            Assert.Equal(AttemptSamples.Golden, AttemptSamples.Payload().Encode());
            Assert.Equal(AttemptSamples.Golden, AttemptPayload.Decode(AttemptSamples.Golden).Encode());
            Assert.True(Packaging.ExamSourceReader.IsOef("A.OEF"));
            Assert.Empty(Validation.ExamValidator.Validate(Repo.Exam("kien-thuc-chung"), new HashSet<string>(MediaOf("kien-thuc-chung").Select(m => m.Item1))));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = saved;
        }
    }
}
