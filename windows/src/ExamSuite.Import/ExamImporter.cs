namespace ExamSuite.Import;

/// <summary>
/// Import đề từ <c>.txt</c>, <c>.docx</c>, <c>.vce</c> và <c>.oef</c> (docs/product/import.md; ADR 0003, 0009, 0014).
/// Không giao diện; chạy trên luồng nền qua <see cref="Task.Run"/>, báo tiến độ và hỗ trợ huỷ bằng <see cref="CancellationToken"/>.
/// </summary>
public static class ExamImporter
{
    public static Task<ImportResult> ImportFileAsync(
        string path,
        ImportLimits? limits = null,
        string sharedSectionTitle = ImportDefaults.SharedSectionTitle,
        Action<ImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).TrimStart('.');
        var format = ImportSourceFormats.FromExtension(ext) ?? throw new ImportException.UnsupportedFileType(ext);
        var stem = Path.GetFileNameWithoutExtension(path);
        var l = limits ?? ImportLimits.Default;
        return Task.Run(() =>
        {
            var reporter = new ProgressReporter(progress);
            reporter.Report(ImportPhase.Reading, 0);
            ImportResult result = format switch
            {
                ImportSourceFormat.Txt => TextImporter.Convert(ReadBytes(path, l.TextBytes, ImportSizeLimit.Text), stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Docx => DocxImporter.Convert(OpenRead(path), stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Vce => VceImporter.Convert(ReadBytes(path, l.VceBytes, ImportSizeLimit.Vce), stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Oef => OefImporter.Convert(ReadBytes(path, l.OefBytes, ImportSizeLimit.Oef), stem, l, sharedSectionTitle, reporter, ct),
                _ => throw new ImportException.UnsupportedFileType(ext),
            };
            reporter.Report(ImportPhase.Finished, 1);
            return result;
        }, ct);
    }

    public static Task<ImportResult> ImportDataAsync(
        byte[] data,
        string fileName,
        ImportLimits? limits = null,
        string sharedSectionTitle = ImportDefaults.SharedSectionTitle,
        Action<ImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.');
        var format = ImportSourceFormats.FromExtension(ext) ?? throw new ImportException.UnsupportedFileType(ext);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var l = limits ?? ImportLimits.Default;
        return Task.Run(() =>
        {
            var reporter = new ProgressReporter(progress);
            reporter.Report(ImportPhase.Reading, 0);
            ImportResult result = format switch
            {
                ImportSourceFormat.Txt => TextImporter.Convert(data, stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Docx => DocxImporter.Convert(new MemoryStream(data, writable: false), stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Vce => VceImporter.Convert(data, stem, l, sharedSectionTitle, reporter, ct),
                ImportSourceFormat.Oef => OefImporter.Convert(data, stem, l, sharedSectionTitle, reporter, ct),
                _ => throw new ImportException.UnsupportedFileType(ext),
            };
            reporter.Report(ImportPhase.Finished, 1);
            return result;
        }, ct);
    }

    private static FileStream OpenRead(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ImportException.UnreadableFile(new ImportReadProblem.System(e.Message));
        }
    }

    private static byte[] ReadBytes(string path, long limit, ImportSizeLimit what)
    {
        using var stream = OpenRead(path);
        long size;
        try
        {
            size = stream.Length;
        }
        catch (IOException e)
        {
            throw new ImportException.UnreadableFile(new ImportReadProblem.System(e.Message));
        }
        if (size > limit) throw new ImportException.TooLarge(what, limit);
        var bytes = new byte[size];
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (Exception e) when (e is IOException or EndOfStreamException)
        {
            throw new ImportException.UnreadableFile(new ImportReadProblem.System(e.Message));
        }
        return bytes;
    }
}
