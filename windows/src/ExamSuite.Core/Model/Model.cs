using System.Text.RegularExpressions;

namespace ExamSuite.Core.Model;

/// <summary>Loại câu hỏi (docs/product/exam-format.md). <c>single</c>: đúng một đáp án; <c>multiple</c>: đúng toàn bộ tập đáp án.</summary>
public enum QuestionType
{
    Single,
    Multiple,
}

public static class QuestionTypes
{
    public static string Raw(this QuestionType type) => type == QuestionType.Single ? "single" : "multiple";

    public static QuestionType? FromRaw(string raw) => raw switch
    {
        "single" => QuestionType.Single,
        "multiple" => QuestionType.Multiple,
        _ => null,
    };
}

/// <summary>
/// Mã lựa chọn: đúng một chữ cái in hoa A–Z, theo thứ tự trong <c>options</c>. Chấm điểm so theo mã này, không theo vị
/// trí hiển thị. So sánh theo chữ cái (A &lt; B).
/// </summary>
public readonly record struct OptionId : IComparable<OptionId>
{
    private OptionId(char letter) => Letter = letter;

    public char Letter { get; }

    /// <summary>Vị trí 0-based (A → 0).</summary>
    public int Index => Letter - 'A';

    public int CompareTo(OptionId other) => Letter.CompareTo(other.Letter);

    public override string ToString() => Letter.ToString();

    /// <summary>Null nếu không phải đúng một chữ cái ASCII A–Z.</summary>
    public static OptionId? Of(string text) =>
        text.Length == 1 && text[0] is >= 'A' and <= 'Z' ? new OptionId(text[0]) : null;

    /// <summary>Mã ở vị trí <paramref name="index"/> (0 → A, …, 25 → Z); null nếu ngoài khoảng.</summary>
    public static OptionId? At(int index) => index is >= 0 and <= 25 ? new OptionId((char)('A' + index)) : null;

    public static bool operator <(OptionId left, OptionId right) => left.CompareTo(right) < 0;

    public static bool operator >(OptionId left, OptionId right) => left.CompareTo(right) > 0;

    public static bool operator <=(OptionId left, OptionId right) => left.CompareTo(right) <= 0;

    public static bool operator >=(OptionId left, OptionId right) => left.CompareTo(right) >= 0;
}

/// <summary>Một lựa chọn của câu hỏi; <c>Text</c> là Markdown cơ bản.</summary>
public sealed record ExamOption(OptionId Id, string Text);

/// <summary>Câu hỏi. Thứ tự <c>Options</c> là thứ tự gốc; xáo đáp án là việc của phiên thi, không đổi dữ liệu này.</summary>
public sealed record Question(
    Guid Id,
    QuestionType Type,
    string Text,
    string? Image,
    IReadOnlyList<ExamOption> Options,
    IReadOnlyList<OptionId> Correct,
    string? Explanation)
{
    public IReadOnlySet<OptionId> CorrectSet => Correct.ToHashSet();
}

/// <summary>Một phần (section) của đề.</summary>
public sealed record ExamSection(Guid Id, string Title, IReadOnlyList<Question> Questions);

/// <summary>
/// Đề thi: nội dung của <c>exam.json</c> (schema/exam-v1.schema.json). Số nguyên đọc từ file giữ kiểu <c>long</c> như
/// bộ giải mã Swift (Int 64 bit) để kiểm đề báo đúng giá trị ngoài khoảng. So sánh cấu trúc hai đề: so
/// <c>ExamPackageWriter.Manifest</c> của chúng (record so danh sách theo tham chiếu).
/// </summary>
public sealed record Exam(
    long FormatVersion,
    Guid Id,
    string Title,
    string? Code,
    long PassPercent,
    long TimeLimitMinutes,
    bool HideAnswers,
    string? Instructions,
    IReadOnlyList<ExamSection> Sections)
{
    public const long CurrentFormatVersion = 1;

    /// <summary>Mọi câu theo thứ tự trong file.</summary>
    public IEnumerable<Question> AllQuestions => Sections.SelectMany(s => s.Questions);

    public int QuestionCount => Sections.Sum(s => s.Questions.Count);

    /// <summary>Câu theo id; id trùng (đề sai) thì lấy lần xuất hiện đầu.</summary>
    public Question? FindQuestion(Guid id) => AllQuestions.FirstOrDefault(q => q.Id == id);

    /// <summary>Phần chứa câu có id đã cho.</summary>
    public ExamSection? SectionContaining(Guid questionId) =>
        Sections.FirstOrDefault(s => s.Questions.Any(q => q.Id == questionId));
}

/// <summary>
/// UUID theo đúng cách bộ giải mã Swift nhận (<c>UUID(uuidString:)</c>): 8-4-4-4-12 chữ số hex, hoa hay thường, không
/// ngoặc, không khoảng trắng. <c>Guid.Parse</c> dễ dãi hơn (nhận ngoặc, không gạch) nên chỉ gọi sau khi khớp mẫu.
/// </summary>
public static partial class StrictUuid
{
    [GeneratedRegex(@"\A[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static Guid? Parse(string text) =>
        Pattern().IsMatch(text) ? Guid.ParseExact(text, "D") : null;
}
