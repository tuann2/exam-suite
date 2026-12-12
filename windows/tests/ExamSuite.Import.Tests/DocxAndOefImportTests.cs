using System.IO.Compression;
using System.Text;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Tests;

namespace ExamSuite.Import.Tests;

public class DocxAndOefImportTests
{
    private static byte[] MakeDocx(string documentXml, string? numberingXml = null, string? relsXml = null, IReadOnlyDictionary<string, byte[]>? media = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                using var s = entry.Open();
                s.Write(bytes);
            }
            Add("word/document.xml", Encoding.UTF8.GetBytes(documentXml));
            if (numberingXml is not null) Add("word/numbering.xml", Encoding.UTF8.GetBytes(numberingXml));
            if (relsXml is not null) Add("word/_rels/document.xml.rels", Encoding.UTF8.GetBytes(relsXml));
            if (media is not null)
            {
                foreach (var (k, v) in media) Add(k, v);
            }
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task Nhập_docx_đầu_đề_danh_sách_chữ_hoa_phần_nhãn_dính_bảng_và_ảnh()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        byte[] emf = [1, 0, 0, 0];
        const string numbering = """
            <?xml version="1.0" encoding="utf-8"?>
            <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:abstractNum w:abstractNumId="1">
                <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="upperLetter"/></w:lvl>
              </w:abstractNum>
              <w:num w:numId="10"><w:abstractNumId w:val="1"/></w:num>
            </w:numbering>
            """;
        const string rels = """
            <?xml version="1.0" encoding="utf-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rNum" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering" Target="numbering.xml"/>
              <Relationship Id="rEmf" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="media/bad.emf"/>
              <Relationship Id="rPng" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="media/good.png"/>
            </Relationships>
            """;
        const string doc = """
            <?xml version="1.0" encoding="utf-8"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                        xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                        xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <w:body>
                <w:p><w:r><w:t>Đề mẫu Word</w:t></w:r></w:p>
                <w:p><w:r><w:t>Number: MAU-01 Passing Score: 725 Time Limit: 90 min</w:t></w:r></w:p>
                <w:p><w:r><w:t>Exam A</w:t></w:r></w:p>
                <w:p><w:r><w:t>QUESTION 1</w:t></w:r></w:p>
                <w:p>
                  <w:r><w:rPr><w:b/></w:rPr><w:t>Nội dung</w:t></w:r>
                  <w:r><w:t> câu hỏi</w:t></w:r>
                  <w:r><a:blip r:embed="rEmf"/><a:blip r:embed="rPng"/></w:r>
                </w:p>
                <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Cột 1</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Cột 2</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
                <w:p><w:pPr><w:numPr><w:ilvl w:val="0"/><w:numId w:val="10"/></w:numPr></w:pPr><w:r><w:t>Đáp án 1</w:t></w:r></w:p>
                <w:p><w:pPr><w:numPr><w:ilvl w:val="0"/><w:numId w:val="10"/></w:numPr></w:pPr><w:r><w:t>Đáp án 2</w:t></w:r></w:p>
                <w:p><w:r><w:t>Correct Answer: B Section: Phần mạng Explanation/Reference:</w:t></w:r></w:p>
                <w:p><w:r><w:t>Giải thích chi tiết.</w:t></w:r></w:p>
              </w:body>
            </w:document>
            """;
        var bytes = MakeDocx(doc, numbering, rels, new Dictionary<string, byte[]>
        {
            ["word/media/bad.emf"] = emf,
            ["word/media/good.png"] = png,
        });

        var result = await ExamImporter.ImportDataAsync(bytes, "word.docx");
        Assert.Equal("Đề mẫu Word", result.Suggestions.Title);
        Assert.Equal("MAU-01", result.Suggestions.Code);
        Assert.Equal(73, result.Suggestions.PassPercent); // 725 -> 73 nửa lên
        Assert.Equal(90, result.Suggestions.TimeLimitMinutes);

        var sec = Assert.Single(result.Sections);
        Assert.Equal("Phần mạng", sec.Title);
        var q = Assert.Single(sec.Questions);
        Assert.Contains("**Nội dung** câu hỏi", q.Text, StringComparison.Ordinal);
        Assert.Contains("Cột 1 | Cột 2", q.Text, StringComparison.Ordinal);
        Assert.Equal([OptionId.Of("B")!.Value], q.Correct);
        Assert.Equal("Giải thích chi tiết.", q.Explanation);
        Assert.NotNull(q.Image);
        Assert.Equal(png, result.Media[q.Image!]);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.UnsupportedImageFormat);
        Assert.Contains(result.Report.Entries, e => e.Code == ImportIssueCode.TableConverted);
    }

    [Fact]
    public async Task Docx_chống_DoS_độ_sâu_giới_hạn_CRC_path_traversal_và_huỷ()
    {
        const string dtd = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE foo [<!ENTITY x "boom">]>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body/></w:document>
            """;
        var err = await Assert.ThrowsAsync<ImportException.InvalidXml>(() => ExamImporter.ImportDataAsync(MakeDocx(dtd), "dtd.docx"));
        Assert.IsType<XmlProblem.DeclaresDtd>(err.Detail);
        await Assert.ThrowsAsync<ImportException.NotADocx>(() => ExamImporter.ImportDataAsync("không phải zip"u8.ToArray(), "bad.docx"));

        // XML lồng sâu vượt MaxXmlDepth
        var deep = "<?xml version=\"1.0\" encoding=\"utf-8\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
            + string.Concat(Enumerable.Repeat("<a/>", 0))
            + string.Concat(Enumerable.Repeat("<x>", 20)) + string.Concat(Enumerable.Repeat("</x>", 20))
            + "</w:document>";
        await Assert.ThrowsAsync<ImportException.TooDeep>(() =>
            ExamImporter.ImportDataAsync(MakeDocx(deep), "deep.docx", limits: ImportLimits.Default with { MaxXmlDepth = 10 }));

        // Vượt giới hạn XmlPartBytes và TotalUncompressedBytes
        const string smallDoc = """
            <?xml version="1.0" encoding="utf-8"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
              <w:p><w:r><w:t>QUESTION 1</w:t></w:r></w:p>
              <w:p><w:r><w:t>Body?</w:t></w:r></w:p>
              <w:p><w:r><w:t>A. Mot</w:t></w:r></w:p>
              <w:p><w:r><w:t>B. Hai</w:t></w:r></w:p>
              <w:p><w:r><w:t>Answer: A</w:t></w:r></w:p>
            </w:body></w:document>
            """;
        var smallZip = MakeDocx(smallDoc);
        var tooBigPart = await Assert.ThrowsAsync<ImportException.TooLarge>(() =>
            ExamImporter.ImportDataAsync(smallZip, "part.docx", limits: ImportLimits.Default with { XmlPartBytes = 64 }));
        Assert.IsType<ImportSizeLimit.DocxPart>(tooBigPart.What);

        var tooBigTotal = await Assert.ThrowsAsync<ImportException.TooLarge>(() =>
            ExamImporter.ImportDataAsync(smallZip, "total.docx", limits: ImportLimits.Default with { TotalUncompressedBytes = 64 }));
        Assert.IsType<ImportSizeLimit.DocxTotalSize>(tooBigTotal.What);

        var tooMany = await Assert.ThrowsAsync<ImportException.TooLarge>(() =>
            ExamImporter.ImportDataAsync(smallZip, "entries.docx", limits: ImportLimits.Default with { EntryCount = 0 }));
        Assert.IsType<ImportSizeLimit.DocxEntryCount>(tooMany.What);

        // Lựa chọn dạng văn bản A./B. + path traversal trong .rels (bị bỏ an toàn)
        const string traversalRels = """
            <?xml version="1.0" encoding="utf-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="../../etc/passwd"/>
            </Relationships>
            """;
        const string docWithVml = """
            <?xml version="1.0" encoding="utf-8"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                        xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                        xmlns:v="urn:schemas-microsoft-com:vml">
              <w:body>
                <w:p><w:r><w:t>QUESTION 1</w:t></w:r></w:p>
                <w:p><w:r><w:t>Cau co anh ngoai</w:t></w:r><w:r><v:imagedata id="Picture 1" r:id="rId1"/></w:r></w:p>
                <w:p><w:r><w:t>A. Mot</w:t></w:r></w:p>
                <w:p><w:r><w:t>B. Hai</w:t></w:r></w:p>
                <w:p><w:r><w:t>Answer: B</w:t></w:r></w:p>
              </w:body>
            </w:document>
            """;
        var travResult = await ExamImporter.ImportDataAsync(MakeDocx(docWithVml, relsXml: traversalRels), "trav.docx");
        Assert.Equal(1, travResult.QuestionCount);
        Assert.Empty(travResult.Media);
        Assert.Contains(travResult.Report.Entries, e => e.Code == ImportIssueCode.ImageNotFound);

        // Huỷ bằng CancellationToken
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExamImporter.ImportDataAsync(smallZip, "cancel.docx", ct: cts.Token));
    }

    [Fact]
    public async Task Import_oef_trùng_id_với_bản_Học_viên_và_đọc_dễ_ghi_đủ_báo_cáo()
    {
        var basicPath = Path.Combine(Repo.Fixtures, "oef", "co-ban.oef");
        var strict = OefReader.Read(basicPath, ReadMode.Strict);
        var imported = await ExamImporter.ImportFileAsync(basicPath);
        Assert.Equal(ImportSourceFormat.Oef, imported.SourceFormat);
        Assert.Equal(strict.Exam.Id, imported.ExamId);
        Assert.Equal(strict.Exam.Title, imported.Suggestions.Title);
        Assert.Equal(strict.Exam.Code, imported.Suggestions.Code);
        Assert.Equal((int)strict.Exam.PassPercent, imported.Suggestions.PassPercent);
        Assert.Equal((int)strict.Exam.TimeLimitMinutes, imported.Suggestions.TimeLimitMinutes);
        Assert.Empty(imported.Report.Entries);

        // Chế độ dễ: nhiều hơn 26 lựa chọn, ảnh BMP, câu không lựa chọn, phần không tên
        var tooMany = await ExamImporter.ImportFileAsync(Path.Combine(Repo.Fixtures, "oef", "qua-26-lua-chon.oef"));
        Assert.Contains(tooMany.Report.Entries, e => e.Code == ImportIssueCode.TooManyOptions);

        var bmp = await ExamImporter.ImportFileAsync(Path.Combine(Repo.Fixtures, "oef", "anh-bmp.oef"));
        Assert.Contains(bmp.Report.Entries, e => e.Code == ImportIssueCode.UnsupportedImageFormat);

        var untitled = await ExamImporter.ImportFileAsync(Path.Combine(Repo.Fixtures, "oef", "phan-khong-ten.oef"), sharedSectionTitle: "General");
        Assert.Equal("General", untitled.Sections[0].Title);
        Assert.Contains(untitled.Report.Entries, e => e.Code == ImportIssueCode.UntitledSection);

        // Bản cũ và file cắt cụt bị từ chối bằng UnreadableOef
        var legacy = await Assert.ThrowsAsync<ImportException.UnreadableOef>(() => ExamImporter.ImportFileAsync(Path.Combine(Repo.Fixtures, "oef", "ban-cu-zip.oef")));
        Assert.IsType<OefProblem.LegacyFormat>(legacy.Problem);
        var cut = await Assert.ThrowsAsync<ImportException.UnreadableOef>(() => ExamImporter.ImportFileAsync(Path.Combine(Repo.Fixtures, "oef", "cat-cut.oef")));
        Assert.IsType<OefProblem.Malformed>(cut.Problem);
    }
}
