using System.Text;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;

namespace ExamSuite.Import.Tests;

public class TextAndMojibakeTests
{
    [Fact]
    public async Task Nhập_txt_cơ_bản_nối_dòng_gạch_nối_đáp_án_nhiều_chữ_và_giải_thích()
    {
        var txt = """
            Dòng mở đầu bị bỏ qua

            Q1:
            Dịch vụ Cross-
            Region hoạt động thế nào?
            A. Tự động sao lưu
            nhiều dòng
            B. Thủ công
            Correct Answer: A
            Explanation: Xem tài liệu
            chi tiết hơn.

            QUESTION 2
            Chọn hai đáp án đúng cho snake_case và s3:* và *nghiêng*:
            A) Một
            B) Hai
            C) Ba
            Answer: A, C
            """;
        var result = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(txt), "De-Mau.txt");
        Assert.Equal(ImportSourceFormat.Txt, result.SourceFormat);
        Assert.Equal("De-Mau", result.Suggestions.Title);
        Assert.Null(result.Suggestions.PassPercent);
        Assert.Null(result.Suggestions.TimeLimitMinutes);
        var section = Assert.Single(result.Sections);
        Assert.Equal("De-Mau", section.Title);
        Assert.Equal(2, section.Questions.Count);

        var q1 = section.Questions[0];
        Assert.Equal(QuestionType.Single, q1.Type);
        Assert.Equal("Dịch vụ Cross-Region hoạt động thế nào?", q1.Text);
        Assert.Equal("Tự động sao lưu nhiều dòng", q1.Options[0].Text);
        Assert.Equal([OptionId.Of("A")!.Value], q1.Correct);
        Assert.Equal("Xem tài liệu chi tiết hơn.", q1.Explanation);

        var q2 = section.Questions[1];
        Assert.Equal(QuestionType.Multiple, q2.Type);
        Assert.Contains(@"\*nghiêng\*", q2.Text, StringComparison.Ordinal);
        Assert.Equal([OptionId.Of("A")!.Value, OptionId.Of("C")!.Value], q2.Correct);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.TextBeforeFirstQuestion);

        // Chữ không có cú pháp Markdown hiệu lực giữ nguyên (không thoát thừa).
        var plainTxt = "Q1:\nDùng snake_case và s3:* ở đây\nA. Một\nB. Hai\nCorrect Answer: A\n";
        var plainResult = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(plainTxt), "plain.txt");
        Assert.Equal("Dùng snake_case và s3:* ở đây", plainResult.Sections[0].Questions[0].Text);
    }

    [Fact]
    public async Task Khối_câu_không_có_A_đánh_lại_lựa_chọn_và_đổi_đáp_án_theo_vị_trí()
    {
        var txt = """
            Q1:
            Câu bắt đầu từ B:
            B. Một
            C. Hai
            D. Ba
            E. Bốn
            Correct Answer: C
            """;
        var result = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(txt), "shift.txt");
        var q = Assert.Single(result.Sections[0].Questions);
        Assert.Equal("ABCD", string.Concat(q.Options.Select(o => o.Id.Letter)));
        Assert.Equal("Hai", q.Options[1].Text);
        Assert.Equal([OptionId.Of("B")!.Value], q.Correct);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == ImportIssueCode.OptionLabelsShifted);
        Assert.Equal(q.Id, entry.QuestionId);
    }

    [Fact]
    public async Task Câu_không_có_lựa_chọn_bị_bỏ_file_không_UTF8_hoặc_không_câu_nào_báo_lỗi()
    {
        var txt = """
            Q1:
            Câu hỏng không có lựa chọn
            Correct Answer: A

            Q2:
            Câu hợp lệ
            A. Một
            B. Hai
            Correct Answer: A
            """;
        var result = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(txt), "drop.txt");
        Assert.Equal(1, result.QuestionCount);
        Assert.Equal(1, result.Report.DroppedCount);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.NoOptions && e.QuestionId is null);

        await Assert.ThrowsAsync<ImportException.NotUtf8>(() => ExamImporter.ImportDataAsync([0xFF, 0xFE, 0x41, 0x00], "utf16.txt"));
        await Assert.ThrowsAsync<ImportException.NotUtf8>(() => ExamImporter.ImportDataAsync([0x41, 0x00, 0x42], "nul.txt"));
        var noQ = await Assert.ThrowsAsync<ImportException.NoQuestions>(() => ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes("Q1:\nChỉ có đề bài\n"), "empty.txt"));
        Assert.Equal(1, noQ.Dropped);
        await Assert.ThrowsAsync<ImportException.UnsupportedFileType>(() => ExamImporter.ImportDataAsync([], "test.pdf"));
    }

    [Fact]
    public async Task Mojibake_chỉ_tự_sửa_dãy_chắc_chắn_trừ_ký_tự_vô_hình_và_giữ_nguyên_chữ_Việt()
    {
        // â€™ -> ’ (tự sửa), â‚« -> ₫ (tự sửa), â€‹ -> U+200B (chỉ cảnh báo), Ã© -> é (chỉ cảnh báo), “CÓ” (giữ nguyên)
        var txt = "Q1:\nIt\u00E2\u20AC\u2122s 100\u00E2\u201A\u00AB \u00E2\u20AC\u2039 \u00C3\u00A9 \u201CC\u00D3\u201D\nA. Một\nB. Hai\nCorrect Answer: A\n";
        var result = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(txt), "moji.txt");
        var q = result.Sections[0].Questions[0];
        Assert.Contains("It\u2019s 100\u20AB", q.Text, StringComparison.Ordinal);
        Assert.Contains("\u00E2\u20AC\u2039", q.Text, StringComparison.Ordinal); // U+200B không tự sửa
        Assert.Contains("\u00C3\u00A9", q.Text, StringComparison.Ordinal);       // Ã© không tự sửa
        Assert.Contains("\u201CC\u00D3\u201D", q.Text, StringComparison.Ordinal); // “CÓ” giữ nguyên
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.MojibakeFixed);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.MojibakeSuspected);
    }

    [Fact]
    public void Báo_cáo_giữ_1000_mục_chi_tiết_mỗi_mã_phần_còn_lại_thành_tóm_tắt()
    {
        var builder = new ReportBuilder();
        for (var i = 1; i <= 1005; i++)
        {
            builder.Add(ImportIssueCode.MissingAnswer, new ImportLocation(i), new ImportIssueDetail.MissingAnswerLine());
        }
        var report = builder.MakeReport();
        Assert.Equal(1005, report.WarningCount);
        Assert.Equal(1001, report.Entries.Count);
        var summary = report.Entries[^1];
        Assert.True(summary.IsSummary);
        Assert.Equal(5, summary.Occurrences);
    }

    [Fact]
    public async Task Đề_import_ghi_ra_gói_và_đọc_lại_nghiêm_được()
    {
        var txt = "Q1:\n1 + 1 = ?\nA. 1\nB. 2\nCorrect Answer: B\n";
        var result = await ExamImporter.ImportDataAsync(Encoding.UTF8.GetBytes(txt), "toan.txt");
        var exam = result.BuildExam(new ImportConfirmation("Toán", "TOAN-1", 70, 30));
        Assert.Empty(ExamValidator.Validate(exam, new HashSet<string>()));
        var tmp = Path.Combine(Path.GetTempPath(), $"examsuite-imp-{Guid.NewGuid():N}.exam");
        try
        {
            ExamPackageWriter.WriteAtomically(exam, new Dictionary<string, ReadOnlyMemory<byte>>(), tmp);
            var read = ExamPackageReader.Read(tmp, ReadMode.Strict);
            Assert.Equal("Toán", read.Exam.Title);
            Assert.Equal("TOAN-1", read.Exam.Code);
            Assert.Single(read.Exam.AllQuestions);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
