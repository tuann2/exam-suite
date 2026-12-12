using System.Buffers.Binary;
using System.Text;
using ExamSuite.Core.Model;

namespace ExamSuite.Import.Tests;

/// <summary>Bộ dựng file <c>.vce</c> tự soạn cho test (theo bố cục của VceImporter, không dùng file bản quyền).</summary>
internal static class VceTestWriter
{
    public sealed record QuestionSpec(
        string Text,
        IReadOnlyList<string> Options,
        string Answer,
        string Explanation = "",
        int SectionId = -1,
        byte MultiFlag = 0,
        int QuestionType = 5,
        bool BoldText = false);

    public static byte[] Build(
        string title = "VCE Test",
        string code = "VCE-01",
        int passingScore = 700,
        int timeLimit = 60,
        IReadOnlyList<(int Id, string Name)>? sections = null,
        IReadOnlyList<string>? groups = null,
        IReadOnlyList<QuestionSpec>? questions = null)
    {
        using var ms = new MemoryStream();
        ms.Write(VceImporter.Magic);
        ms.WriteByte(0); // header u8
        WriteXStr(ms, code);
        WriteXStr(ms, title);
        WriteI32(ms, passingScore);
        WriteI32(ms, timeLimit);
        WriteBlob(ms, []); // version
        ms.Write(new byte[32]); // 4 x i64 dates
        ms.Write(new byte[6]);  // 6 unknown
        WriteBlob(ms, []);      // unknown blob
        WriteBlob(ms, []);      // description

        sections ??= [];
        WriteI32(ms, sections.Count);
        foreach (var (id, name) in sections)
        {
            WriteI32(ms, id);
            WriteXStr(ms, name);
        }

        groups ??= ["Exam A"];
        WriteI32(ms, groups.Count);
        foreach (var g in groups)
        {
            ms.WriteByte(0);
            WriteXStr(ms, g);
        }

        questions ??= [];
        WriteI32(ms, questions.Count);
        foreach (var q in questions)
        {
            var rec = BuildQuestionRecord(q);
            WriteI32(ms, rec.Length);
            ms.Write(rec);
        }

        var totalSize = (int)ms.Length + VceImporter.TrailerLength;
        WriteI32(ms, totalSize);
        WriteI32(ms, 0); // 4 byte unknown before CRC
        var beforeCrc = ms.ToArray();
        var crc = ImportCrc32.Compute(beforeCrc.AsSpan(0, beforeCrc.Length - 4));
        WriteU32(ms, crc);
        return ms.ToArray();
    }

    private static byte[] BuildQuestionRecord(QuestionSpec q)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(q.MultiFlag);
        WriteI32(ms, q.SectionId);
        WriteI32(ms, q.QuestionType);
        WriteI32(ms, 0);

        using var content = new MemoryStream();
        WriteBlob(content, BuildRvfUnicode(q.Text, style: q.BoldText ? 1 : 0));
        foreach (var opt in q.Options) WriteBlob(content, BuildRvfUnicode(opt));
        WriteBlob(content, BuildRvfUnicode(q.Explanation));
        WriteBlob(ms, VceMask.Unmask(content.ToArray()));
        WriteBlob(ms, VceMask.Unmask(Encoding.ASCII.GetBytes(q.Answer)));
        WriteI32(ms, q.Options.Count);
        ms.Write(new byte[3]);
        WriteBlob(ms, []); // case title
        return ms.ToArray();
    }

    private static byte[] BuildRvfUnicode(string text, int style = 0)
    {
        using var ms = new MemoryStream();
        ms.Write("-8 1 3 1\r\n"u8);
        if (text.Length > 0)
        {
            var parts = text.Split('\u2029');
            var header = $"{style.ToString(System.Globalization.CultureInfo.InvariantCulture)} {parts.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)} 0 8 0 \"\"\r\n";
            ms.Write(Encoding.ASCII.GetBytes(header));
            foreach (var part in parts)
            {
                ms.Write(Encoding.Unicode.GetBytes(part));
                ms.Write([(byte)(RvfReader.ParagraphSeparator & 0xFF), (byte)(RvfReader.ParagraphSeparator >> 8)]);
            }
        }
        return ms.ToArray();
    }

    private static void WriteI32(Stream s, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, v);
        s.Write(b);
    }

    private static void WriteU32(Stream s, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        s.Write(b);
    }

    private static void WriteBlob(Stream s, ReadOnlySpan<byte> data)
    {
        WriteI32(s, data.Length);
        s.Write(data);
    }

    private static void WriteXStr(Stream s, string ascii)
    {
        if (ascii.Length == 0)
        {
            WriteI32(s, 0);
            return;
        }
        var masked = VceMask.Unmask(Encoding.Latin1.GetBytes(ascii));
        WriteI32(s, masked.Length + 2);
        s.WriteByte(0xFF);
        s.WriteByte(0xFF);
        s.Write(masked);
    }
}

public class VceImportTests
{
    [Fact]
    public async Task Nhập_vce_một_và_nhiều_đáp_án_phần_nhóm_và_bỏ_nhãn_giải_thích()
    {
        var bytes = VceTestWriter.Build(
            title: "Cloud Architect",
            code: "CLD-101",
            passingScore: 750,
            timeLimit: 120,
            sections: [(1, "Networking")],
            groups: ["Exam A"],
            questions:
            [
                new("Câu một?", ["A1", "B1"], "B", "Explanation/Reference:\u2029Chi tiết câu 1.", SectionId: 1, MultiFlag: 0, BoldText: true),
                new("Câu hai?", ["X", "Y", "Z"], "AC", "", SectionId: -1, MultiFlag: 1),
                new("Câu loại lạ", ["A"], "A", QuestionType: 9),
            ]);

        var result = await ExamImporter.ImportDataAsync(bytes, "cloud.vce");
        Assert.Equal(ImportSourceFormat.Vce, result.SourceFormat);
        Assert.Equal("Cloud Architect", result.Suggestions.Title);
        Assert.Equal("CLD-101", result.Suggestions.Code);
        Assert.Equal(75, result.Suggestions.PassPercent);
        Assert.Equal(120, result.Suggestions.TimeLimitMinutes);
        Assert.Equal(2, result.QuestionCount);
        Assert.Equal(1, result.Report.DroppedCount);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.UnsupportedQuestionType);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.FormattingDropped);

        var net = result.Sections.Single(s => s.Title == "Networking");
        Assert.Equal("Chi tiết câu 1.", net.Questions[0].Explanation);
        var grp = result.Sections.Single(s => s.Title == "Exam A");
        Assert.Equal(QuestionType.Multiple, grp.Questions[0].Type);
        Assert.Equal([OptionId.Of("A")!.Value, OptionId.Of("C")!.Value], grp.Questions[0].Correct);
    }

    [Fact]
    public async Task File_vce_hỏng_cắt_cụt_mọi_vị_trí_và_đột_biến_chỉ_ra_lỗi_có_mã_không_crash()
    {
        var valid = VceTestWriter.Build(questions: [new("Q?", ["A", "B"], "A")]);

        // Sai magic, sai CRC, cắt cụt ở mọi vị trí
        var badMagic = (byte[])valid.Clone();
        badMagic[0] ^= 0xFF;
        var mErr = await Assert.ThrowsAsync<ImportException.UnreadableVce>(() => ExamImporter.ImportDataAsync(badMagic, "m.vce"));
        Assert.IsType<VceProblem.UnknownMagic>(mErr.Problem);

        var badCrc = (byte[])valid.Clone();
        badCrc[^1] ^= 0x01;
        var cErr = await Assert.ThrowsAsync<ImportException.UnreadableVce>(() => ExamImporter.ImportDataAsync(badCrc, "c.vce"));
        Assert.IsType<VceProblem.ChecksumMismatch>(cErr.Problem);

        for (var len = 0; len < valid.Length; len++)
        {
            var cut = valid[..len];
            await Assert.ThrowsAsync<ImportException.UnreadableVce>(() => ExamImporter.ImportDataAsync(cut, "cut.vce"));
        }

        // Đột biến ngẫu nhiên 50 mẫu, tính lại kích thước + CRC-32 để xuyên qua kiểm CRC vào VceFile.Parse / RvfReader
        var rng = new Random(42);
        for (var seed = 0; seed < 50; seed++)
        {
            var mutated = (byte[])valid.Clone();
            var bodyEnd = mutated.Length - 4;
            for (var k = 0; k < 4; k++)
            {
                var pos = rng.Next(8, bodyEnd);
                mutated[pos] = (byte)rng.Next(256);
            }
            // Giữ đúng declaredSize + CRC-32 cuối file để bộ đọc phải đi sâu vào payload
            BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(4, 4), (uint)bodyEnd);
            var crc = ImportCrc32.Compute(mutated.AsSpan(0, bodyEnd));
            BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(bodyEnd, 4), crc);
            try
            {
                await ExamImporter.ImportDataAsync(mutated, "fuzz.vce");
            }
            catch (ImportException)
            {
            }
        }
    }

    [Fact]
    public async Task File_vce_nhiều_nhóm_và_quá_26_lựa_chọn_và_đáp_án_ký_tự_điều_khiển()
    {
        var opts = Enumerable.Range(1, 28).Select(i => i == 26 ? "" : $"Opt {i}").ToArray();
        var data = VceTestWriter.Build(
            sections: [(1, "S1")],
            groups: ["G1", "G2"],
            questions:
            [
                new("Q28?", opts, "A", SectionId: -1),
                new("Q ctrl?", ["One", "Two"], "\u0001", SectionId: 1),
            ]);
        var result = await ExamImporter.ImportDataAsync(data, "edge.vce", sharedSectionTitle: "Chung");
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.MultipleGroups);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.TooManyOptions);
        var q28 = result.Sections.SelectMany(s => s.Questions).First(q => q.Text == "Q28?");
        Assert.Equal(26, q28.Options.Count);
        Assert.False(q28.Options[25].Text.StartsWith('\n'));

        // Đáp án toàn ký tự điều khiển chỉ báo AnswerUnreadable, không báo trùng MissingAnswer
        var qCtrl = result.Sections.SelectMany(s => s.Questions).First(q => q.Text == "Q ctrl?");
        var ctrlEntries = result.Report.Entries.Where(e => e.QuestionId == qCtrl.Id).Select(e => e.Code).ToList();
        Assert.Contains(ImportIssueCode.AnswerUnreadable, ctrlEntries);
        Assert.DoesNotContain(ImportIssueCode.MissingAnswer, ctrlEntries);
    }
}
