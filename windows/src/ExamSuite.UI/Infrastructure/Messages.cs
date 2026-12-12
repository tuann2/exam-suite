using ExamSuite.Core.Packaging;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using ExamSuite.Core.Validation;
using ExamSuite.Data;

namespace ExamSuite.UI.Infrastructure;

/// <summary>Câu báo dựng từ mã và tham số (không hiện câu tiếng Việt của lõi/dữ liệu; như ErrorMessages bản macOS).</summary>
public static class Messages
{
    public static string Status(EntryStatusKind kind) => kind switch
    {
        EntryStatusKind.Ready => Loc.S("Status.Ready"),
        EntryStatusKind.Checking => Loc.S("Status.Checking"),
        EntryStatusKind.Missing => Loc.S("Status.Missing"),
        EntryStatusKind.Corrupt => Loc.S("Status.Corrupt"),
        EntryStatusKind.NeedsNewerApp => Loc.S("Status.NeedsNewerApp"),
        EntryStatusKind.Invalid => Loc.S("Status.Invalid"),
        _ => Loc.S("Status.ReadableWithIssues"),
    };

    /// <summary>Biểu tượng Segoe Fluent Icons của trạng thái (luôn đi kèm chữ, không chỉ dựa vào màu).</summary>
    public static string StatusGlyph(EntryStatusKind kind) => kind switch
    {
        EntryStatusKind.Ready => "",
        EntryStatusKind.Checking => "",
        EntryStatusKind.Missing => "",
        EntryStatusKind.NeedsNewerApp => "",
        _ => "",
    };

    public static string Problem(FileProblem? problem) => problem switch
    {
        null => "",
        { Kind: FileProblemKind.NotExamFile } => Loc.F("Error.NotExamFile", problem.FileName ?? ""),
        { Kind: FileProblemKind.FileNotFound } => Loc.F("Error.FileNotFound", problem.FileName ?? ""),
        { Kind: FileProblemKind.SampleUnavailable } => Loc.F("Error.SampleUnavailable", problem.FileName ?? ""),
        { Error: ExamFileError.ValidationFailed v } => Loc.F("Error.ValidationFailed", Loc.Culture.Number(Math.Max(problem.ErrorCount, v.Issues.Count)), v.Issues.Count > 0 ? Location(v.Issues[0].Location) : ""),
        { Error: { } e } => Error(e),
        _ => Loc.S("Error.Generic"),
    };

    public static string Error(ExamFileError error) => error switch
    {
        ExamFileError.Unreadable => Loc.S("Error.Unreadable"),
        ExamFileError.NotAZipArchive => Loc.S("Error.NotAZipArchive"),
        ExamFileError.MissingManifest => Loc.S("Error.MissingManifest"),
        ExamFileError.CorruptedEntry c => Loc.F("Error.CorruptedEntry", c.Path),
        ExamFileError.InvalidJson => Loc.S("Error.InvalidJson"),
        ExamFileError.UnsupportedVersion u => Loc.F("Error.UnsupportedVersion", u.Found),
        ExamFileError.InvalidVersion => Loc.S("Error.InvalidVersion"),
        ExamFileError.UnknownFields u => Loc.F("Error.UnknownFields", Short(u.Paths)),
        ExamFileError.DuplicateJsonKeys d => Loc.F("Error.DuplicateJsonKeys", Short(d.Paths)),
        ExamFileError.NullValues n => Loc.F("Error.NullValues", Short(n.Paths)),
        ExamFileError.MissingMedia m => Loc.F("Error.MissingMedia", Short(m.Paths)),
        ExamFileError.InvalidMediaPath m => Loc.F("Error.InvalidMediaPath", Short(m.Paths)),
        ExamFileError.ValidationFailed v => Loc.F("Error.ValidationFailed", Loc.Culture.Number(v.Issues.Count), v.Issues.Count > 0 ? Location(v.Issues[0].Location) : ""),
        ExamFileError.DuplicateEntry d => Loc.F("Error.DuplicateEntry", d.Path),
        ExamFileError.TooLarge => Loc.S("Error.TooLarge"),
        ExamFileError.TooDeep => Loc.S("Error.TooDeep"),
        ExamFileError.MigrationFailed => Loc.S("Error.MigrationFailed"),
        ExamFileError.Oef { Problem: OefProblem.LegacyFormat } => Loc.S("Error.OefLegacy"),
        ExamFileError.Oef { Problem: OefProblem.Malformed } => Loc.S("Error.OefMalformed"),
        ExamFileError.Oef { Problem: OefProblem.NoQuestions } => Loc.S("Error.OefNoQuestions"),
        ExamFileError.Oef o => Loc.F("Error.OefProblem", OefDetail(o.Problem)),
        _ => Loc.S("Error.Generic"),
    };

    private static string OefDetail(OefProblem problem) => problem switch
    {
        OefProblem.TooManyOptions t => Location(t.Place) + " · 26",
        OefProblem.DuplicateOptionLetter d => Location(d.Place) + " · " + d.Letter,
        OefProblem.AnswerNotInOptions a => Location(a.Place) + " · " + string.Join(", ", a.Letters),
        OefProblem.UnsupportedImage u => Location(u.Place),
        OefProblem.ImageTooLarge i => Location(i.Place),
        OefProblem.UnknownFields u => Short(u.Paths),
        _ => "",
    };

    private static string Location(OefPlace place) => Loc.F("Location.Question", place.Section + 1, place.Question + 1);

    public static string Location(IssueLocation location) => location switch
    {
        IssueLocation.Section s => Loc.F("Location.Section", s.Index + 1),
        IssueLocation.QuestionAt q => Loc.F("Location.Question", q.SectionIndex + 1, q.QuestionIndex + 1),
        IssueLocation.OptionAt o => Loc.F("Location.Option", o.SectionIndex + 1, o.QuestionIndex + 1, o.OptionIndex + 1),
        _ => Loc.S("Location.Exam"),
    };

    private static string Short(IReadOnlyList<string> items) => string.Join(", ", items.Take(3)) + (items.Count > 3 ? ", …" : "");

    public static string Mode(SessionMode mode) => mode == SessionMode.Practice ? Loc.S("Mode.Practice") : Loc.S("Mode.Exam");

    public static string Mode(string raw) => Mode(SessionModes.FromRaw(raw) ?? SessionMode.Practice);

    public static string Outcome(QuestionOutcome outcome) => outcome switch
    {
        QuestionOutcome.Correct => Loc.S("Outcome.Correct"),
        QuestionOutcome.Incorrect => Loc.S("Outcome.Incorrect"),
        _ => Loc.S("Outcome.Unanswered"),
    };

    public static string OutcomeGlyph(QuestionOutcome outcome) => outcome switch
    {
        QuestionOutcome.Correct => "",
        QuestionOutcome.Incorrect => "",
        _ => "",
    };
}
