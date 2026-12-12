using System.Globalization;
using ExamSuite.Core.Model;

namespace ExamSuite.Import;

public enum SourceUnit
{
    Line,
    Paragraph,
}

public sealed record MisplacedOption(OptionId Letter, int? Line);

public enum DocxPart
{
    Header,
    Options,
    Explanation,
    QuestionText,
}

public sealed record OptionShift(
    string OriginalFirst,
    string OriginalLast,
    string NewLast,
    int? FirstLine,
    IReadOnlyList<OptionId>? AnswerBefore,
    IReadOnlyList<OptionId>? AnswerAfter,
    IReadOnlyList<OptionId> Unmatched);

public sealed record MojibakePair(string Before, string After, int Count);

public sealed record MojibakeSummary(int Total, IReadOnlyList<MojibakePair> Pairs, int MoreKinds);

/// <summary>Chi tiết có mã của một mục báo cáo import.</summary>
public abstract record ImportIssueDetail
{
    public sealed record NoOptions(MisplacedOption? Misplaced) : ImportIssueDetail;
    public sealed record TextBeforeFirstQuestion(int FromLine, int ToLine) : ImportIssueDetail;
    public sealed record TextWithoutQuestions(int FromLine) : ImportIssueDetail;
    public sealed record TextAfterAnswerLine : ImportIssueDetail;
    public sealed record TextAfterAnswerParagraph : ImportIssueDetail;

    public sealed record OptionLabelOutOfOrder(SourceUnit Unit, OptionId Label, OptionId? Expected, OptionId AppendedTo) : ImportIssueDetail;
    public sealed record OptionLabelsShifted(OptionShift Shift) : ImportIssueDetail;
    public sealed record TooManyListOptions : ImportIssueDetail;
    public sealed record TooManyOptions(int Count) : ImportIssueDetail;

    public sealed record MissingAnswerLine : ImportIssueDetail;
    public sealed record MissingAnswerInFile : ImportIssueDetail;
    public sealed record UnreadableAnswer(string Value) : ImportIssueDetail;
    public sealed record UnreadableVceAnswer(string Raw) : ImportIssueDetail;
    public sealed record AnswerHasStrangeCharacters : ImportIssueDetail;
    public sealed record ConflictingAnswerLine(string Value, int KeptLine) : ImportIssueDetail;
    public sealed record ConflictingAnswer(string Value, string Kept) : ImportIssueDetail;
    public sealed record AnswerWithSeparators(string Raw, IReadOnlyList<OptionId> Letters) : ImportIssueDetail;
    public sealed record MultipleFlagMismatch(int Flag, int AnswerCount) : ImportIssueDetail;

    public sealed record InvalidDocxCode(string Number) : ImportIssueDetail;
    public sealed record InvalidVceCode(string Code) : ImportIssueDetail;
    public sealed record UnreadablePassingScore(string Raw) : ImportIssueDetail;
    public sealed record PassingScoreOutOfRange(int Score) : ImportIssueDetail;
    public sealed record UnreadableTimeLimit(string Raw) : ImportIssueDetail;
    public sealed record InvalidVceTimeLimit(int Value) : ImportIssueDetail;
    public sealed record InvalidNumbering(int Count) : ImportIssueDetail;
    public sealed record TableConverted : ImportIssueDetail;

    public sealed record ExtraImage : ImportIssueDetail;
    public sealed record ImageOutsideQuestionText(DocxPart Part) : ImportIssueDetail;
    public sealed record UnsupportedImageFormat(string? FileExtension) : ImportIssueDetail;
    public sealed record ExternalImage : ImportIssueDetail;
    public sealed record ImageOutsideMediaFolder : ImportIssueDetail;
    public sealed record MissingImage(string FileName) : ImportIssueDetail;
    public sealed record ImageTooLarge(string FileName) : ImportIssueDetail;

    public sealed record MojibakeFixed(MojibakeSummary Mojibake) : ImportIssueDetail;
    public sealed record MojibakeSuspected(MojibakeSummary Mojibake) : ImportIssueDetail;
    public sealed record AssumedEncoding(VceField Field, bool HasControlCharacters) : ImportIssueDetail;

    public sealed record UnsupportedQuestionType(int QuestionType) : ImportIssueDetail;
    public sealed record UnreadableQuestion(VceProblem? Problem) : ImportIssueDetail;
    public sealed record UnsupportedContent(VceField Field, IReadOnlyList<RvfSkip> Skipped) : ImportIssueDetail;
    public sealed record FormattingDropped(IReadOnlyList<VceField> Fields) : ImportIssueDetail;
    public sealed record MultipleGroups(int Count, string FallbackSection) : ImportIssueDetail;
    public sealed record UnnamedSection(int Id, string FallbackSection) : ImportIssueDetail;
    public sealed record UnknownSectionId(int Id, string FallbackSection) : ImportIssueDetail;

    public sealed record OefUnknownField(string Path) : ImportIssueDetail;
    public sealed record InvalidOefCode(string Code) : ImportIssueDetail;
    public sealed record OefPassmarkOutOfRange : ImportIssueDetail;
    public sealed record InvalidOefTimeLimit(int Value) : ImportIssueDetail;
    public sealed record OefEmptySection(int Section) : ImportIssueDetail;
    public sealed record OefUntitledSection(int Section, string FallbackSection) : ImportIssueDetail;
    public sealed record OefDuplicateOptionLetter(string Letter) : ImportIssueDetail;
    public sealed record OefAnswerNotInOptions(IReadOnlyList<string> Letters) : ImportIssueDetail;
    public sealed record OefImageTooLarge : ImportIssueDetail;

    public sealed record Summary(ImportIssueCode Code, int Count, int Limit) : ImportIssueDetail;
}

/// <summary>Trường của file <c>.vce</c> nêu trong lỗi cấu trúc, cảnh báo mã hoá và nội dung RVF.</summary>
public abstract record VceField
{
    public sealed record Simple(VceFieldKind Kind) : VceField;
    public sealed record SectionNameWithId(int Id) : VceField;
    public sealed record GroupNameNumber(int Number) : VceField;
    public sealed record QuestionSize(int Number) : VceField;
    public sealed record QuestionRecord(int Number) : VceField;
    public sealed record Option(int Index) : VceField;
    public sealed record LengthOf(VceField Inner) : VceField;

    public static readonly VceField FileHeader = new Simple(VceFieldKind.FileHeader);
    public static readonly VceField FileEnd = new Simple(VceFieldKind.FileEnd);
    public static readonly VceField Code = new Simple(VceFieldKind.Code);
    public static readonly VceField Title = new Simple(VceFieldKind.Title);
    public static readonly VceField PassingScore = new Simple(VceFieldKind.PassingScore);
    public static readonly VceField TimeLimit = new Simple(VceFieldKind.TimeLimit);
    public static readonly VceField ExamVersion = new Simple(VceFieldKind.ExamVersion);
    public static readonly VceField Dates = new Simple(VceFieldKind.Dates);
    public static readonly VceField ExamDescription = new Simple(VceFieldKind.ExamDescription);
    public static readonly VceField SectionCount = new Simple(VceFieldKind.SectionCount);
    public static readonly VceField SectionId = new Simple(VceFieldKind.SectionId);
    public static readonly VceField SectionName = new Simple(VceFieldKind.SectionName);
    public static readonly VceField GroupCount = new Simple(VceFieldKind.GroupCount);
    public static readonly VceField Group = new Simple(VceFieldKind.Group);
    public static readonly VceField GroupName = new Simple(VceFieldKind.GroupName);
    public static readonly VceField QuestionCount = new Simple(VceFieldKind.QuestionCount);
    public static readonly VceField QuestionHeader = new Simple(VceFieldKind.QuestionHeader);
    public static readonly VceField QuestionSection = new Simple(VceFieldKind.QuestionSection);
    public static readonly VceField QuestionType = new Simple(VceFieldKind.QuestionType);
    public static readonly VceField QuestionContent = new Simple(VceFieldKind.QuestionContent);
    public static readonly VceField Answer = new Simple(VceFieldKind.Answer);
    public static readonly VceField OptionCount = new Simple(VceFieldKind.OptionCount);
    public static readonly VceField QuestionEnd = new Simple(VceFieldKind.QuestionEnd);
    public static readonly VceField CaseTitle = new Simple(VceFieldKind.CaseTitle);
    public static readonly VceField ContentBlock = new Simple(VceFieldKind.ContentBlock);
    public static readonly VceField QuestionText = new Simple(VceFieldKind.QuestionText);
    public static readonly VceField Explanation = new Simple(VceFieldKind.Explanation);
    public static readonly VceField QuestionAnsiText = new Simple(VceFieldKind.QuestionAnsiText);
}

public enum VceFieldKind
{
    FileHeader,
    FileEnd,
    Code,
    Title,
    PassingScore,
    TimeLimit,
    ExamVersion,
    Dates,
    ExamDescription,
    SectionCount,
    SectionId,
    SectionName,
    GroupCount,
    Group,
    GroupName,
    QuestionCount,
    QuestionHeader,
    QuestionSection,
    QuestionType,
    QuestionContent,
    Answer,
    OptionCount,
    QuestionEnd,
    CaseTitle,
    ContentBlock,
    QuestionText,
    Explanation,
    QuestionAnsiText,
}

/// <summary>Vì sao file <c>.vce</c> hoặc bản ghi câu không đọc được.</summary>
public abstract record VceProblem
{
    public sealed record Empty : VceProblem;
    public sealed record TooShort : VceProblem;
    public sealed record UnknownMagic : VceProblem;
    public sealed record Truncated(VceField Field) : VceProblem;
    public sealed record SizeMismatch(long Declared, long Actual) : VceProblem;
    public sealed record ChecksumMismatch : VceProblem;
    public sealed record BadLength(VceField Field, int Length) : VceProblem;
    public sealed record BadString(VceField Field) : VceProblem;
    public sealed record InvalidSectionCount(int Count) : VceProblem;
    public sealed record InvalidGroupCount(int Count) : VceProblem;
    public sealed record InvalidQuestionCount(int Count) : VceProblem;
    public sealed record TrailingBytes(int Count) : VceProblem;
    public sealed record QuestionTrailingBytes(int Count) : VceProblem;
    public sealed record BlockCountMismatch(int Blocks, int Options) : VceProblem;
    public sealed record NoQuestions : VceProblem;
    public sealed record NoUsableQuestions(int Total, int? UnsupportedType, int? Unreadable, int? NoOptions) : VceProblem;

    public string LogMessage => this switch // l10n-ignore
    {
        Empty => "file rỗng", // l10n-ignore
        TooShort => "file quá ngắn", // l10n-ignore
        UnknownMagic => "mã nhận dạng đầu file lạ", // l10n-ignore
        Truncated => "file bị cắt cụt", // l10n-ignore
        SizeMismatch s => $"kích thước ({s.Declared.ToString(CultureInfo.InvariantCulture)} != {s.Actual.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        ChecksumMismatch => "sai CRC-32", // l10n-ignore
        BadLength b => $"độ dài không hợp lệ ({b.Length.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        BadString => "chuỗi không đúng dạng", // l10n-ignore
        InvalidSectionCount c => $"số phần không hợp lệ ({c.Count.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        InvalidGroupCount c => $"số nhóm không hợp lệ ({c.Count.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        InvalidQuestionCount c => $"số câu không hợp lệ ({c.Count.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        TrailingBytes t => $"còn {t.Count.ToString(CultureInfo.InvariantCulture)} byte thừa", // l10n-ignore
        QuestionTrailingBytes t => $"bản ghi câu còn {t.Count.ToString(CultureInfo.InvariantCulture)} byte thừa", // l10n-ignore
        BlockCountMismatch m => $"số khối ({m.Blocks.ToString(CultureInfo.InvariantCulture)}) != lựa chọn ({m.Options.ToString(CultureInfo.InvariantCulture)})", // l10n-ignore
        NoQuestions => "không có câu hỏi nào", // l10n-ignore
        NoUsableQuestions n => $"không có câu hỏi nào dùng được ({n.Total.ToString(CultureInfo.InvariantCulture)} câu bị bỏ)", // l10n-ignore
        _ => ToString(),
    };
}

public enum RvfSkipItemKind
{
    UnknownData,
    NegativeLineCount,
    DocumentProperties,
    TextMissingFields,
    HexUnicodeText,
    UnsupportedTextStorage,
    TextShorterThanDeclared,
    NonText,
}

public enum RvfSkipCauseKind
{
    None,
    FewerLinesThanSpecification,
    BlockEndedEarly,
    CrossedNextRecord,
}

public sealed record RvfSkip(
    RvfSkipItemKind Item,
    int ItemArgument = 0,
    RvfSkipCauseKind Cause = RvfSkipCauseKind.None,
    int CauseArgument = 0,
    bool Stopped = false);

public abstract record ImportReadProblem
{
    public sealed record System(string Description) : ImportReadProblem;
    public sealed record CannotOpen(string FileName) : ImportReadProblem;

    public string LogMessage => this switch // l10n-ignore
    {
        System s => s.Description,
        CannotOpen c => "không mở được " + c.FileName, // l10n-ignore
        _ => ToString(),
    };
}

public abstract record XmlProblem
{
    public sealed record DeclaresDtd : XmlProblem;
    public sealed record DeclaresEntity : XmlProblem;
    public sealed record Parser(string? Description) : XmlProblem;

    public string LogMessage => this switch // l10n-ignore
    {
        DeclaresDtd => "có khai báo DTD/thực thể", // l10n-ignore
        DeclaresEntity => "có khai báo thực thể", // l10n-ignore
        Parser p => p.Description ?? "lỗi không rõ", // l10n-ignore
        _ => ToString(),
    };
}

public abstract record ImportSizeLimit
{
    public sealed record TextFile : ImportSizeLimit;
    public sealed record VceFile : ImportSizeLimit;
    public sealed record OefFile : ImportSizeLimit;
    public sealed record DocxEntryCount : ImportSizeLimit;
    public sealed record DocxTotalSize : ImportSizeLimit;
    public sealed record DocxPart(string Path) : ImportSizeLimit;

    public static readonly ImportSizeLimit Text = new TextFile();
    public static readonly ImportSizeLimit Vce = new VceFile();
    public static readonly ImportSizeLimit Oef = new OefFile();
    public static readonly ImportSizeLimit Entries = new DocxEntryCount();
    public static readonly ImportSizeLimit Total = new DocxTotalSize();

    public string LogName => this switch // l10n-ignore
    {
        TextFile => "file .txt",
        VceFile => "file .vce",
        OefFile => "file .oef",
        DocxEntryCount => "số entry trong file .docx", // l10n-ignore
        DocxTotalSize => "tổng giải nén của file .docx", // l10n-ignore
        DocxPart p => p.Path,
        _ => ToString(),
    };
}
