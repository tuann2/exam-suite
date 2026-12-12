using System.Globalization;
using System.Text;
using ExamSuite.Core.Model;

namespace ExamSuite.Core.Validation;

public enum IssueSeverity
{
    Error,
    Warning,
}

/// <summary>Vị trí của vấn đề; chỉ số từ 0, theo thứ tự trong file.</summary>
public abstract record IssueLocation
{
    public sealed record ExamLevel : IssueLocation
    {
        public static readonly ExamLevel Instance = new();
    }

    public sealed record Section(int Index, Guid Id) : IssueLocation;

    public sealed record QuestionAt(int SectionIndex, int QuestionIndex, Guid Id) : IssueLocation;

    public sealed record OptionAt(int SectionIndex, int QuestionIndex, int OptionIndex, Guid QuestionId) : IssueLocation;
}

/// <summary>Mã vấn đề ổn định, cùng tên với <c>IssueCode</c> của bản macOS; mỗi mã một mức độ cố định.</summary>
public enum IssueCode
{
    TitleEmpty,
    TitleTooLong,
    CodeInvalid,
    PassPercentOutOfRange,
    TimeLimitOutOfRange,
    InstructionsTooLong,
    NoSections,
    DuplicateID,
    SectionHasNoQuestions,
    DuplicateSectionTitle,
    QuestionTextEmpty,
    QuestionTextTooLong,
    ExplanationTooLong,
    ImagePathInvalid,
    ImageNotFound,
    TooFewOptions,
    TooManyOptions,
    NoCorrectAnswer,
    DuplicateCorrectAnswer,
    CorrectAnswerNotInOptions,
    SingleHasMultipleCorrect,
    MultipleHasSingleCorrect,
    OptionIdOutOfOrder,
    OptionTextEmpty,
    OptionTextTooLong,
}

public static class IssueCodes
{
    public static IssueSeverity Severity(this IssueCode code) =>
        code is IssueCode.DuplicateSectionTitle or IssueCode.MultipleHasSingleCorrect ? IssueSeverity.Warning : IssueSeverity.Error;

    /// <summary>Tên mã như <c>IssueCode</c> của bản macOS (<c>DuplicateID</c> → <c>duplicateID</c>), cho oracle.</summary>
    public static string SwiftName(this IssueCode code)
    {
        var name = code.ToString();
        if (code == IssueCode.OptionIdOutOfOrder) return "optionIDOutOfOrder";
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}

/// <summary>Giá trị cụ thể của vấn đề để giao diện dựng câu (cùng <c>IssueArguments</c> bản macOS).</summary>
public sealed record IssueArguments(
    string? Text = null,
    long? Value = null,
    int? Limit = null,
    OptionId? OptionId = null,
    OptionId? ExpectedOptionId = null,
    IReadOnlyList<OptionId>? OptionIds = null,
    IssueLocation? FirstLocation = null)
{
    public static readonly IssueArguments None = new();

    public IReadOnlyList<OptionId> OptionIdList => OptionIds ?? [];
}

public sealed record ValidationIssue(IssueCode Code, IssueLocation Location, IssueArguments Arguments)
{
    public IssueSeverity Severity => Code.Severity();
}

/// <summary>
/// Kiểm một <see cref="Exam"/> đã giải mã: ràng buộc của schema mà model biểu diễn được và ràng buộc liên trường của
/// docs/product/exam-format.md. Cùng kết luận và cùng thứ tự vấn đề với <c>ExamValidator</c> của bản macOS và lõi Kotlin
/// (đề → phần → câu → lựa chọn). Không kiểm <c>formatVersion</c> và trường lạ (việc của bộ đọc gói).
/// </summary>
public static class ExamValidator
{
    public const int TitleMaxLength = 200;
    public const int InstructionsMaxLength = 4000;
    public const int QuestionTextMaxLength = 10_000;
    public const int ExplanationMaxLength = 10_000;
    public const int OptionCountMin = 2;
    public const int OptionCountMax = 26;
    public const int OptionTextMaxLength = 4000;

    private static readonly HashSet<string> ImageExtensions = ["png", "jpg", "jpeg", "gif", "webp", "heic"];

    /// <summary>25 code point <c>White_Space</c> (exam-format.md; khoá <c>whiteSpace</c> của fixtures/expected-verdicts.json).</summary>
    private static readonly HashSet<int> WhiteSpace = BuildWhiteSpace();

    private static HashSet<int> BuildWhiteSpace()
    {
        var set = new HashSet<int>();
        for (var c = 0x09; c <= 0x0D; c++) set.Add(c);
        set.Add(0x20);
        set.Add(0x85);
        set.Add(0xA0);
        set.Add(0x1680);
        for (var c = 0x2000; c <= 0x200A; c++) set.Add(c);
        set.Add(0x2028);
        set.Add(0x2029);
        set.Add(0x202F);
        set.Add(0x205F);
        set.Add(0x3000);
        return set;
    }

    /// <param name="exam">Đề cần kiểm.</param>
    /// <param name="availableMedia">null = không kiểm ảnh có trong gói; khác null = tập <c>media/…</c> có trong gói.</param>
    public static IReadOnlyList<ValidationIssue> Validate(Exam exam, IReadOnlySet<string>? availableMedia = null)
    {
        var issues = new List<ValidationIssue>();
        var seenIds = new Dictionary<Guid, IssueLocation>();
        void Add(IssueCode code, IssueLocation location, IssueArguments? arguments = null) =>
            issues.Add(new ValidationIssue(code, location, arguments ?? IssueArguments.None));
        IssueLocation? Register(Guid id, IssueLocation location)
        {
            if (seenIds.TryGetValue(id, out var first)) return first;
            seenIds[id] = location;
            return null;
        }

        var examLevel = IssueLocation.ExamLevel.Instance;
        Register(exam.Id, examLevel);
        CheckTitle(exam.Title, examLevel, Add);
        if (exam.Code is { } code && !IsValidCode(code)) Add(IssueCode.CodeInvalid, examLevel, new IssueArguments(Text: code));
        if (exam.PassPercent is < 0 or > 100) Add(IssueCode.PassPercentOutOfRange, examLevel, new IssueArguments(Value: exam.PassPercent));
        if (exam.TimeLimitMinutes is < 1 or > 600) Add(IssueCode.TimeLimitOutOfRange, examLevel, new IssueArguments(Value: exam.TimeLimitMinutes));
        if (exam.Instructions is { } instructions)
        {
            var length = TextLength(instructions);
            if (length > InstructionsMaxLength)
            {
                Add(IssueCode.InstructionsTooLong, examLevel, new IssueArguments(Value: length, Limit: InstructionsMaxLength));
            }
        }
        if (exam.Sections.Count == 0) Add(IssueCode.NoSections, examLevel);

        var seenTitles = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var si = 0; si < exam.Sections.Count; si++)
        {
            var section = exam.Sections[si];
            var sectionLocation = new IssueLocation.Section(si, section.Id);
            if (Register(section.Id, sectionLocation) is { } firstSection)
            {
                Add(IssueCode.DuplicateID, sectionLocation, new IssueArguments(Text: section.Id.ToString(), FirstLocation: firstSection));
            }
            CheckTitle(section.Title, sectionLocation, Add);
            // Swift so khoá String theo tương đương chuẩn và lowercased() luôn ra σ: chuẩn hoá NFC, đổi Σ, rồi chữ thường.
            var key = Trimmed(section.Title).Normalize(NormalizationForm.FormC).Replace('Σ', 'σ').ToLowerInvariant();
            if (key.Length > 0)
            {
                if (seenTitles.TryGetValue(key, out var first))
                {
                    Add(IssueCode.DuplicateSectionTitle, sectionLocation, new IssueArguments(
                        Text: Trimmed(section.Title),
                        FirstLocation: new IssueLocation.Section(first, exam.Sections[first].Id)));
                }
                else
                {
                    seenTitles[key] = si;
                }
            }
            if (section.Questions.Count == 0) Add(IssueCode.SectionHasNoQuestions, sectionLocation);

            for (var qi = 0; qi < section.Questions.Count; qi++)
            {
                var question = section.Questions[qi];
                var qLocation = new IssueLocation.QuestionAt(si, qi, question.Id);
                if (Register(question.Id, qLocation) is { } firstQuestion)
                {
                    Add(IssueCode.DuplicateID, qLocation, new IssueArguments(Text: question.Id.ToString(), FirstLocation: firstQuestion));
                }
                CheckQuestion(question, qLocation, availableMedia, Add);
                for (var oi = 0; oi < question.Options.Count; oi++)
                {
                    var option = question.Options[oi];
                    var oLocation = new IssueLocation.OptionAt(si, qi, oi, question.Id);
                    var expected = OptionId.At(oi);
                    if (expected is { } e && option.Id != e)
                    {
                        Add(IssueCode.OptionIdOutOfOrder, oLocation, new IssueArguments(OptionId: option.Id, ExpectedOptionId: e));
                    }
                    var length = TextLength(option.Text);
                    if (IsBlank(option.Text))
                    {
                        Add(IssueCode.OptionTextEmpty, oLocation, new IssueArguments(OptionId: option.Id));
                    }
                    else if (length > OptionTextMaxLength)
                    {
                        Add(IssueCode.OptionTextTooLong, oLocation, new IssueArguments(Value: length, Limit: OptionTextMaxLength, OptionId: option.Id));
                    }
                }
            }
        }
        return issues;
    }

    private static void CheckTitle(string title, IssueLocation location, Action<IssueCode, IssueLocation, IssueArguments?> add)
    {
        if (IsBlank(title)) add(IssueCode.TitleEmpty, location, new IssueArguments(Limit: TitleMaxLength));
        else if (TextLength(title) > TitleMaxLength) add(IssueCode.TitleTooLong, location, new IssueArguments(Value: TextLength(title), Limit: TitleMaxLength));
    }

    private static void CheckQuestion(
        Question question,
        IssueLocation location,
        IReadOnlySet<string>? availableMedia,
        Action<IssueCode, IssueLocation, IssueArguments?> add)
    {
        var length = TextLength(question.Text);
        if (IsBlank(question.Text)) add(IssueCode.QuestionTextEmpty, location, null);
        else if (length > QuestionTextMaxLength) add(IssueCode.QuestionTextTooLong, location, new IssueArguments(Value: length, Limit: QuestionTextMaxLength));
        if (question.Explanation is { } explanation && TextLength(explanation) > ExplanationMaxLength)
        {
            add(IssueCode.ExplanationTooLong, location, new IssueArguments(Value: TextLength(explanation), Limit: ExplanationMaxLength));
        }
        if (question.Image is { } image)
        {
            if (!IsValidImagePath(image)) add(IssueCode.ImagePathInvalid, location, new IssueArguments(Text: image));
            else if (availableMedia is not null && !availableMedia.Contains(image)) add(IssueCode.ImageNotFound, location, new IssueArguments(Text: image));
        }
        var count = question.Options.Count;
        if (count < OptionCountMin) add(IssueCode.TooFewOptions, location, new IssueArguments(Value: count, Limit: OptionCountMin));
        else if (count > OptionCountMax) add(IssueCode.TooManyOptions, location, new IssueArguments(Value: count, Limit: OptionCountMax));
        var correct = question.Correct;
        if (correct.Count == 0) add(IssueCode.NoCorrectAnswer, location, null);
        var seen = new HashSet<OptionId>();
        var duplicates = new List<OptionId>();
        foreach (var id in correct)
        {
            if (!seen.Add(id) && !duplicates.Contains(id)) duplicates.Add(id);
        }
        if (duplicates.Count > 0) add(IssueCode.DuplicateCorrectAnswer, location, new IssueArguments(OptionIds: duplicates));
        var optionIds = question.Options.Select(o => o.Id).ToHashSet();
        var missing = new List<OptionId>();
        foreach (var id in correct)
        {
            if (!optionIds.Contains(id) && !missing.Contains(id)) missing.Add(id);
        }
        if (missing.Count > 0) add(IssueCode.CorrectAnswerNotInOptions, location, new IssueArguments(OptionIds: missing));
        if (question.Type == QuestionType.Single && correct.Count > 1)
        {
            add(IssueCode.SingleHasMultipleCorrect, location, new IssueArguments(Value: correct.Count, OptionIds: correct.ToList()));
        }
        else if (question.Type == QuestionType.Multiple && seen.Count == 1)
        {
            add(IssueCode.MultipleHasSingleCorrect, location, null);
        }
    }

    /// <summary>Độ dài theo code point, như JSON Schema <c>minLength</c>/<c>maxLength</c> (exam-format.md).</summary>
    public static int TextLength(string s)
    {
        var n = 0;
        foreach (var _ in s.EnumerateRunes()) n++;
        return n;
    }

    /// <summary>Rỗng hoặc toàn code point <c>White_Space</c> (không gồm U+200B, U+FEFF, U+001C–U+001F).</summary>
    public static bool IsBlank(string s)
    {
        foreach (var r in s.EnumerateRunes())
        {
            if (!WhiteSpace.Contains(r.Value)) return false;
        }
        return true;
    }

    public static bool IsWhiteSpace(int codePoint) => WhiteSpace.Contains(codePoint);

    /// <summary>Bỏ code point <c>White_Space</c> ở hai đầu.</summary>
    public static string Trimmed(string s)
    {
        var start = 0;
        while (start < s.Length)
        {
            Rune.DecodeFromUtf16(s.AsSpan(start), out var r, out var used);
            if (!WhiteSpace.Contains(r.Value)) break;
            start += used;
        }
        var end = s.Length;
        while (end > start)
        {
            Rune.DecodeLastFromUtf16(s.AsSpan(start, end - start), out var r, out var used);
            if (!WhiteSpace.Contains(r.Value)) break;
            end -= used;
        }
        return s[start..end];
    }

    /// <summary><c>^[A-Za-z0-9._-]{1,32}$</c>, khớp cả chuỗi.</summary>
    public static bool IsValidCode(string code) =>
        TextLength(code) is >= 1 and <= 32 && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    /// <summary><c>^media/[a-f0-9]{16,64}\.(png|jpg|jpeg|gif|webp|heic)$</c>, khớp cả chuỗi.</summary>
    public static bool IsValidImagePath(string path)
    {
        const string prefix = "media/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var name = path[prefix.Length..];
        var dot = name.LastIndexOf('.');
        if (dot < 0) return false;
        var hash = name[..dot];
        return hash.Length is >= 16 and <= 64
            && hash.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9')
            && ImageExtensions.Contains(name[(dot + 1)..]);
    }

    internal static string Describe(this IssueLocation location) => location switch
    {
        IssueLocation.ExamLevel => "đề", // l10n-ignore
        IssueLocation.Section s => $"phần {(s.Index + 1).ToString(CultureInfo.InvariantCulture)}", // l10n-ignore
        IssueLocation.QuestionAt q => $"phần {(q.SectionIndex + 1).ToString(CultureInfo.InvariantCulture)}, câu {(q.QuestionIndex + 1).ToString(CultureInfo.InvariantCulture)}", // l10n-ignore
        IssueLocation.OptionAt o => $"phần {(o.SectionIndex + 1).ToString(CultureInfo.InvariantCulture)}, câu {(o.QuestionIndex + 1).ToString(CultureInfo.InvariantCulture)}, lựa chọn {(o.OptionIndex + 1).ToString(CultureInfo.InvariantCulture)}", // l10n-ignore
        _ => location.ToString(),
    };
}
