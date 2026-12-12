using ExamSuite.Authoring.Draft;
using ExamSuite.Core.Validation;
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
}
