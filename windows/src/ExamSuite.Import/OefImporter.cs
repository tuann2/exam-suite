using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Import;

/// <summary>Import file <c>.oef</c> của Open Exam Suite (import.md mục <c>.oef</c>, ADR 0014): dùng <see cref="OefReader"/> chế độ dễ.</summary>
internal static class OefImporter
{
    public static ImportResult Convert(
        ReadOnlyMemory<byte> data,
        string fileStem,
        ImportLimits limits,
        string sharedSectionTitle,
        ProgressReporter progress,
        CancellationToken ct)
    {
        if (data.Length > limits.OefBytes) throw new ImportException.TooLarge(ImportSizeLimit.Oef, limits.OefBytes);
        ct.ThrowIfCancellationRequested();
        progress.Report(ImportPhase.Converting, 0.1);
        var readerLimits = new OefLimits(fileBytes: limits.OefBytes, imageBytes: limits.MediaEntryBytes, textBytes: limits.TextBytes);
        OefReader.Conversion conversion;
        try
        {
            conversion = OefReader.Convert(data, ReadMode.Lenient, readerLimits);
        }
        catch (ExamFileError.Oef e)
        {
            throw new ImportException.UnreadableOef(e.Problem);
        }
        ct.ThrowIfCancellationRequested();

        var exam = conversion.Exam;
        var sections = exam.Sections.Select(s => s.Title.Length == 0 ? s with { Title = sharedSectionTitle } : s).ToList();
        var media = conversion.Media.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        var report = new ReportBuilder();
        foreach (var note in conversion.AllNotes) Add(note, report, conversion, sharedSectionTitle);

        return new ImportResult(
            ExamId: exam.Id,
            Sections: sections,
            Media: media,
            Report: report.MakeReport(),
            Suggestions: new ImportSuggestions(
                Title: exam.Title.Length == 0 ? TextNormalizer.Clean(fileStem) : exam.Title,
                Code: exam.Code,
                PassPercent: conversion.PassPercent,
                TimeLimitMinutes: conversion.TimeLimitMinutes),
            SourceFormat: ImportSourceFormat.Oef,
            Instructions: exam.Instructions,
            HideAnswers: exam.HideAnswers);
    }

    private static void Add(OefNote note, ReportBuilder report, OefReader.Conversion conversion, string sharedSectionTitle)
    {
        var examId = conversion.Exam.Id;
        (ImportLocation Location, Guid? QuestionId) At(OefPlace place, bool kept = true) =>
            (new ImportLocation(QuestionNumber: conversion.QuestionNumber(place)), kept ? OefReader.QuestionId(examId, place.Section, place.Question) : null);

        switch (note)
        {
            case OefNote.UnknownField u:
                report.Add(ImportIssueCode.UnknownField, ImportLocation.StartOfFile, new ImportIssueDetail.OefUnknownField(u.Path));
                break;
            case OefNote.InvalidCode c:
                report.Add(ImportIssueCode.InvalidCode, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidOefCode(c.Value));
                break;
            case OefNote.PassmarkOutOfRange:
                report.Add(ImportIssueCode.InvalidPassingScore, ImportLocation.StartOfFile, new ImportIssueDetail.OefPassmarkOutOfRange());
                break;
            case OefNote.TimeLimitOutOfRange t:
                report.Add(ImportIssueCode.InvalidTimeLimit, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidOefTimeLimit(t.Value));
                break;
            case OefNote.EmptySection e:
                report.Add(ImportIssueCode.EmptySection, ImportLocation.StartOfFile, new ImportIssueDetail.OefEmptySection(e.Section + 1));
                break;
            case OefNote.UntitledSection u:
                report.Add(ImportIssueCode.UntitledSection, ImportLocation.StartOfFile, new ImportIssueDetail.OefUntitledSection(u.Section + 1, sharedSectionTitle));
                break;
            case OefNote.NoOptions n:
            {
                var (loc, _) = At(n.Place, kept: false);
                report.Add(ImportIssueCode.NoOptions, loc, new ImportIssueDetail.NoOptions(null));
                break;
            }
            case OefNote.TooManyOptions t:
            {
                var (loc, id) = At(t.Place);
                report.Add(ImportIssueCode.TooManyOptions, loc, new ImportIssueDetail.TooManyOptions(t.Count), id);
                break;
            }
            case OefNote.DuplicateOptionLetter d:
            {
                var (loc, id) = At(d.Place);
                report.Add(ImportIssueCode.DuplicateOptionLetter, loc, new ImportIssueDetail.OefDuplicateOptionLetter(d.Letter), id);
                break;
            }
            case OefNote.AnswerNotInOptions a:
            {
                var (loc, id) = At(a.Place);
                report.Add(ImportIssueCode.AnswerNotInOptions, loc, new ImportIssueDetail.OefAnswerNotInOptions(a.Letters), id);
                break;
            }
            case OefNote.UnsupportedImage u:
            {
                var (loc, id) = At(u.Place);
                report.Add(ImportIssueCode.UnsupportedImageFormat, loc, new ImportIssueDetail.UnsupportedImageFormat(null), id);
                break;
            }
            case OefNote.ImageTooLarge i:
            {
                var (loc, id) = At(i.Place);
                report.Add(ImportIssueCode.ImageTooLarge, loc, new ImportIssueDetail.OefImageTooLarge(), id);
                break;
            }
        }
    }
}
