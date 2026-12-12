using ExamSuite.Authoring.Draft;
using ExamSuite.Core.Validation;
using ExamSuite.Import;
using ExamSuite.UI.Infrastructure;

namespace ExamSuite.Admin;

/// <summary>Câu báo của Soạn đề dựng từ mã và đối số (không dùng câu tiếng Việt của lõi; như AuthoringMessages bản macOS).</summary>
public static class AdminMessages
{
    private static string N(long? value) => Loc.Culture.Number(value ?? 0);

    private static string Letters(IEnumerable<ExamSuite.Core.Model.OptionId> ids) => string.Join(", ", ids.Select(i => i.Letter.ToString()));

    /// <summary>Câu của một vấn đề kiểm đề (không kèm vị trí: thanh lỗi ghi vị trí riêng).</summary>
    public static string Issue(ValidationIssue issue)
    {
        var a = issue.Arguments;
        var option = a.OptionId?.Letter.ToString() ?? "";
        return issue.Code switch
        {
            IssueCode.TitleEmpty => AdminLoc.F("Issue.TitleEmpty", N(a.Limit)),
            IssueCode.TitleTooLong => AdminLoc.F("Issue.TitleTooLong", N(a.Value), N(a.Limit)),
            IssueCode.CodeInvalid => AdminLoc.F("Issue.CodeInvalid", a.Text ?? ""),
            IssueCode.PassPercentOutOfRange => AdminLoc.F("Issue.PassPercentOutOfRange", N(a.Value) + "%"),
            IssueCode.TimeLimitOutOfRange => AdminLoc.F("Issue.TimeLimitOutOfRange", N(a.Value)),
            IssueCode.InstructionsTooLong => AdminLoc.F("Issue.InstructionsTooLong", N(a.Value), N(a.Limit)),
            IssueCode.NoSections => AdminLoc.S("Issue.NoSections"),
            IssueCode.DuplicateID => AdminLoc.F("Issue.DuplicateID", a.Text ?? ""),
            IssueCode.DuplicateSectionTitle => AdminLoc.F("Issue.DuplicateSectionTitle", a.Text ?? ""),
            IssueCode.SectionHasNoQuestions => AdminLoc.S("Issue.SectionHasNoQuestions"),
            IssueCode.QuestionTextEmpty => AdminLoc.S("Issue.QuestionTextEmpty"),
            IssueCode.QuestionTextTooLong => AdminLoc.F("Issue.QuestionTextTooLong", N(a.Value), N(a.Limit)),
            IssueCode.ExplanationTooLong => AdminLoc.F("Issue.ExplanationTooLong", N(a.Value), N(a.Limit)),
            IssueCode.ImagePathInvalid => AdminLoc.F("Issue.ImagePathInvalid", a.Text ?? ""),
            IssueCode.ImageNotFound => AdminLoc.F("Issue.ImageNotFound", a.Text ?? ""),
            IssueCode.TooFewOptions => AdminLoc.F("Issue.TooFewOptions", N(a.Value), N(a.Limit)),
            IssueCode.TooManyOptions => AdminLoc.F("Issue.TooManyOptions", N(a.Value), N(a.Limit)),
            IssueCode.NoCorrectAnswer => AdminLoc.S("Issue.NoCorrectAnswer"),
            IssueCode.DuplicateCorrectAnswer => AdminLoc.F("Issue.DuplicateCorrectAnswer", Letters(a.OptionIdList)),
            IssueCode.CorrectAnswerNotInOptions => AdminLoc.F("Issue.CorrectAnswerNotInOptions", Letters(a.OptionIdList)),
            IssueCode.SingleHasMultipleCorrect => AdminLoc.F("Issue.SingleHasMultipleCorrect", N(a.Value), Letters(a.OptionIdList)),
            IssueCode.MultipleHasSingleCorrect => AdminLoc.S("Issue.MultipleHasSingleCorrect"),
            IssueCode.OptionIdOutOfOrder => AdminLoc.F("Issue.OptionIdOutOfOrder", option, a.ExpectedOptionId?.Letter.ToString() ?? ""),
            IssueCode.OptionTextEmpty => AdminLoc.F("Issue.OptionTextEmpty", option),
            IssueCode.OptionTextTooLong => AdminLoc.F("Issue.OptionTextTooLong", option, N(a.Value), N(a.Limit)),
            _ => AdminLoc.S("EditError.Generic"),
        };
    }

    /// <summary>Vị trí + câu, cho thanh lỗi và trợ năng.</summary>
    public static string IssueWithLocation(ValidationIssue issue)
    {
        var place = Messages.Location(issue.Location);
        if (place.Length > 0) place = char.ToUpper(place[0], Loc.Culture.Culture) + place[1..];
        return place + ": " + Issue(issue);
    }

    private static string MiB(long bytes) => (bytes / (double)(1 << 20)).ToString("0.#", Loc.Culture.Culture);

    public static string EditError(ExamEditException e) => e.Code switch
    {
        ExamEditErrorCode.TooManyOptions => AdminLoc.S("EditError.TooManyOptions"),
        ExamEditErrorCode.UnsupportedImageType => AdminLoc.F("EditError.UnsupportedImageType", e.Text ?? ""),
        ExamEditErrorCode.ImageTooLarge => AdminLoc.F("EditError.ImageTooLarge", MiB(e.Value), MiB(e.Limit)),
        ExamEditErrorCode.PackageTooLarge => AdminLoc.F("EditError.PackageTooLarge", MiB(e.Limit)),
        ExamEditErrorCode.TooManyImages => AdminLoc.F("EditError.TooManyImages", Loc.Culture.Number(e.Limit)),
        ExamEditErrorCode.MediaNameCollision => AdminLoc.F("EditError.MediaNameCollision", e.Text ?? ""),
        _ => AdminLoc.S("EditError.Generic"),
    };

    public static string ImportError(ImportException e) => e switch
    {
        ImportException.UnsupportedFileType u => AdminLoc.F("Import.ErrUnsupported", u.Extension),
        ImportException.NotUtf8 => AdminLoc.S("Import.ErrNotUtf8"),
        ImportException.NotADocx or ImportException.CorruptedPart => AdminLoc.S("Import.ErrNotDocx"),
        ImportException.InvalidXml => AdminLoc.S("Import.ErrXmlFailed"),
        ImportException.TooDeep d => AdminLoc.F("Import.ErrXmlTooDeep", N(d.Limit)),
        ImportException.TooLarge t => t.What switch
        {
            ImportSizeLimit.DocxEntryCount => AdminLoc.F("Import.ErrTooManyEntries", N(t.Limit)),
            ImportSizeLimit.DocxTotalSize => AdminLoc.F("Import.ErrUncompressedTooLarge", MiB(t.Limit)),
            ImportSizeLimit.DocxPart => AdminLoc.F("Import.ErrEntryTooLarge", MiB(t.Limit)),
            _ => AdminLoc.F("Import.ErrFileTooLarge", MiB(t.Limit)),
        },
        ImportException.NoQuestions n when n.Dropped > 0 => AdminLoc.F("Import.ErrAllDropped", N(n.Dropped)),
        ImportException.NoQuestions => AdminLoc.S("Import.ErrNoQuestions"),
        ImportException.UnreadableVce v => v.Problem switch
        {
            VceProblem.NoQuestions => AdminLoc.S("Import.ErrNoQuestions"),
            VceProblem.NoUsableQuestions u => AdminLoc.F("Import.ErrAllDropped", N(u.Total)),
            _ => AdminLoc.S("Import.ErrVceInvalid"),
        },
        ImportException.UnreadableOef o => Messages.Error(new ExamSuite.Core.Packaging.ExamFileError.Oef(o.Problem)),
        ImportException.UnreadableFile r => r.Problem switch
        {
            ImportReadProblem.CannotOpen c => AdminLoc.F("Import.ErrCannotOpen", c.FileName),
            ImportReadProblem.System s => AdminLoc.F("Import.ErrReadFailed", s.Description),
            _ => AdminLoc.S("EditError.Generic"),
        },
        _ => AdminLoc.S("EditError.Generic"),
    };

    public static string ImportLocation(ImportLocation location)
    {
        var parts = new List<string>(2);
        if (location.QuestionNumber is { } q) parts.Add(AdminLoc.F("Import.LocQuestion", N(q)));
        if (location.Line is { } l) parts.Add(AdminLoc.F("Import.LocLine", N(l)));
        return parts.Count == 0 ? AdminLoc.S("Import.LocFile") : string.Join(", ", parts);
    }

    public static string ImportEntry(ImportReportEntry entry) => entry.Detail switch
    {
        ImportIssueDetail.Summary s => AdminLoc.F("Import.Detail.SummarySuffix", N(s.Count)),
        ImportIssueDetail.NoOptions => AdminLoc.S("Import.Detail.NoOptions"),
        ImportIssueDetail.MissingAnswerLine or ImportIssueDetail.MissingAnswerInFile => AdminLoc.S("Import.Detail.MissingAnswer"),
        ImportIssueDetail.UnreadableAnswer a => AdminLoc.F("Import.Detail.UnreadableAnswer", a.Value),
        ImportIssueDetail.UnreadableVceAnswer a => AdminLoc.F("Import.Detail.UnreadableAnswer", a.Raw),
        ImportIssueDetail.AnswerHasStrangeCharacters => AdminLoc.F("Import.Detail.UnreadableAnswer", "?"),
        ImportIssueDetail.ConflictingAnswerLine c => AdminLoc.F("Import.Detail.ConflictingAnswer", c.Value),
        ImportIssueDetail.ConflictingAnswer c => AdminLoc.F("Import.Detail.ConflictingAnswer", c.Value),
        ImportIssueDetail.AnswerWithSeparators a => AdminLoc.F("Import.Detail.AnswerFormatWarning", a.Raw),
        ImportIssueDetail.MultipleFlagMismatch m => AdminLoc.F("Import.Detail.MultiFlagMismatch", N(m.Flag), N(m.AnswerCount)),
        ImportIssueDetail.OptionLabelsShifted s => AdminLoc.F("Import.Detail.ReletteredOptions", s.Shift.OriginalFirst),
        ImportIssueDetail.OptionLabelOutOfOrder o => AdminLoc.F("Import.Detail.OptionOutOfOrder", o.Label.Letter.ToString(), o.AppendedTo.Letter.ToString()),
        ImportIssueDetail.TooManyListOptions => AdminLoc.S("Import.Detail.TooManyListOptions"),
        ImportIssueDetail.TooManyOptions t => AdminLoc.F("Import.Detail.TooManyOptions", N(t.Count)),
        ImportIssueDetail.MojibakeFixed f => AdminLoc.F("Import.Detail.MojibakeRepaired", N(f.Mojibake.Total)),
        ImportIssueDetail.MojibakeSuspected s => AdminLoc.F("Import.Detail.MojibakeSuspected", N(s.Mojibake.Total)),
        ImportIssueDetail.AssumedEncoding => AdminLoc.S("Import.Detail.NonUtf8Bytes"),
        ImportIssueDetail.TextBeforeFirstQuestion or ImportIssueDetail.TextWithoutQuestions or ImportIssueDetail.TextAfterAnswerLine or ImportIssueDetail.TextAfterAnswerParagraph => AdminLoc.F("Import.Detail.StrayText", "…"),
        ImportIssueDetail.ExtraImage => AdminLoc.F("Import.Detail.ExtraImages", N(1)),
        ImportIssueDetail.ImageOutsideQuestionText => AdminLoc.S("Import.Detail.ImageOutsideQuestion"),
        ImportIssueDetail.UnsupportedImageFormat u => AdminLoc.F("Import.Detail.UnsupportedImage", u.FileExtension ?? ""),
        ImportIssueDetail.ExternalImage => AdminLoc.S("Import.Detail.ExternalImage"),
        ImportIssueDetail.ImageOutsideMediaFolder => AdminLoc.S("Import.Detail.ImageOutsideMedia"),
        ImportIssueDetail.MissingImage m => AdminLoc.F("Import.Detail.MissingImage", m.FileName),
        ImportIssueDetail.ImageTooLarge or ImportIssueDetail.OefImageTooLarge => AdminLoc.F("Import.Detail.ImageTooLarge", "50+", "50"),
        ImportIssueDetail.TableConverted => AdminLoc.S("Import.Detail.TableConverted"),
        ImportIssueDetail.InvalidNumbering n => AdminLoc.F("Import.Detail.InvalidNumbering", N(n.Count)),
        ImportIssueDetail.InvalidDocxCode c => AdminLoc.F("Import.Detail.InvalidCode", c.Number),
        ImportIssueDetail.InvalidVceCode c => AdminLoc.F("Import.Detail.InvalidCode", c.Code),
        ImportIssueDetail.InvalidOefCode c => AdminLoc.F("Import.Detail.InvalidCode", c.Code),
        ImportIssueDetail.UnreadablePassingScore p => AdminLoc.F("Import.Detail.InvalidPassingScore", p.Raw),
        ImportIssueDetail.PassingScoreOutOfRange p => AdminLoc.F("Import.Detail.InvalidPassingScore", N(p.Score)),
        ImportIssueDetail.OefPassmarkOutOfRange => AdminLoc.F("Import.Detail.InvalidPassingScore", "—"),
        ImportIssueDetail.UnreadableTimeLimit t => AdminLoc.F("Import.Detail.InvalidTimeLimit", t.Raw),
        ImportIssueDetail.InvalidVceTimeLimit t => AdminLoc.F("Import.Detail.InvalidTimeLimit", N(t.Value)),
        ImportIssueDetail.InvalidOefTimeLimit t => AdminLoc.F("Import.Detail.InvalidTimeLimit", N(t.Value)),
        ImportIssueDetail.UnsupportedQuestionType u => AdminLoc.F("Import.Detail.UnsupportedQuestionType", N(u.QuestionType)),
        ImportIssueDetail.UnreadableQuestion u => u.Problem is VceProblem.BlockCountMismatch b
            ? AdminLoc.F("Import.Detail.UnexpectedQuestionLayout", N(b.Options), N(b.Blocks))
            : AdminLoc.S("Import.Detail.UnreadableQuestion"),
        ImportIssueDetail.UnsupportedContent => AdminLoc.S("Import.Detail.UnsupportedRvf"),
        ImportIssueDetail.FormattingDropped => AdminLoc.S("Import.Detail.FormattingDropped"),
        ImportIssueDetail.MultipleGroups m => AdminLoc.F("Import.Detail.MultipleGroups", N(m.Count)),
        ImportIssueDetail.UnnamedSection u => AdminLoc.F("Import.Detail.UntitledSection", u.FallbackSection),
        ImportIssueDetail.UnknownSectionId u => AdminLoc.F("Import.Detail.UntitledSection", u.FallbackSection),
        ImportIssueDetail.OefUnknownField f => AdminLoc.F("Import.Detail.UnknownField", f.Path),
        ImportIssueDetail.OefEmptySection s => AdminLoc.F("Import.Detail.EmptySection", N(s.Section)),
        ImportIssueDetail.OefUntitledSection s => AdminLoc.F("Import.Detail.UntitledSection", s.FallbackSection),
        ImportIssueDetail.OefDuplicateOptionLetter d => AdminLoc.F("Import.Detail.DuplicateOption", d.Letter),
        ImportIssueDetail.OefAnswerNotInOptions a => AdminLoc.F("Import.Detail.AnswerNotInOptions", string.Join(", ", a.Letters)),
        _ => AdminLoc.S("Import.ReportWarning"),
    };
}
