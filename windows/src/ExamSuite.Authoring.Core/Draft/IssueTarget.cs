using ExamSuite.Core.Validation;

namespace ExamSuite.Authoring.Draft;

/// <summary>
/// Một dòng trên cây đề, định danh <b>theo vị trí</b>: đề đọc dễ có thể có id trùng (exam-format.md, ràng buộc 1), nên id
/// không đủ để chọn đúng dòng.
/// </summary>
public abstract record TreeRow
{
    public sealed record ExamRow : TreeRow
    {
        public static readonly ExamRow Instance = new();
    }

    public sealed record SectionRow(int Index) : TreeRow;

    public sealed record QuestionRow(QuestionPath Path) : TreeRow;

    public static TreeRow Exam => ExamRow.Instance;
}

/// <summary>Trường trong trình soạn mà một vấn đề trỏ tới (thanh lỗi đưa tiêu điểm tới đó).</summary>
public enum IssueField
{
    Title,
    Code,
    PassPercent,
    TimeLimitMinutes,
    Instructions,
    /// <summary>Danh sách phần (đề chưa có phần).</summary>
    Sections,
    /// <summary>Danh sách câu của phần (phần chưa có câu).</summary>
    Questions,
    /// <summary>Id trùng: không có ô id; sửa bằng Cấp id mới hoặc xoá, theo vị trí.</summary>
    Id,
    /// <summary>Nội dung câu, hoặc nội dung lựa chọn khi có <see cref="IssueTarget.OptionIndex"/>.</summary>
    Text,
    Image,
    Explanation,
    Options,
    Correct,
    OptionId,
}

/// <summary>Chỗ trên cửa sổ soạn đề của một vấn đề: dòng trên cây đề, trường, và lựa chọn (nếu có).</summary>
public sealed record IssueTarget(TreeRow Row, IssueField Field, int? OptionIndex = null)
{
    public static IssueTarget Of(ValidationIssue issue)
    {
        var field = FieldFor(issue.Code);
        return issue.Location switch
        {
            IssueLocation.Section s => new IssueTarget(new TreeRow.SectionRow(s.Index), field),
            IssueLocation.QuestionAt q => new IssueTarget(new TreeRow.QuestionRow(new QuestionPath(q.SectionIndex, q.QuestionIndex)), field),
            IssueLocation.OptionAt o => new IssueTarget(new TreeRow.QuestionRow(new QuestionPath(o.SectionIndex, o.QuestionIndex)), field, o.OptionIndex),
            _ => new IssueTarget(TreeRow.Exam, field),
        };
    }

    public static IssueField FieldFor(IssueCode code) => code switch
    {
        IssueCode.TitleEmpty or IssueCode.TitleTooLong or IssueCode.DuplicateSectionTitle => IssueField.Title,
        IssueCode.CodeInvalid => IssueField.Code,
        IssueCode.PassPercentOutOfRange => IssueField.PassPercent,
        IssueCode.TimeLimitOutOfRange => IssueField.TimeLimitMinutes,
        IssueCode.InstructionsTooLong => IssueField.Instructions,
        IssueCode.NoSections => IssueField.Sections,
        IssueCode.DuplicateID => IssueField.Id,
        IssueCode.SectionHasNoQuestions => IssueField.Questions,
        IssueCode.QuestionTextEmpty or IssueCode.QuestionTextTooLong or IssueCode.OptionTextEmpty or IssueCode.OptionTextTooLong => IssueField.Text,
        IssueCode.ExplanationTooLong => IssueField.Explanation,
        IssueCode.ImagePathInvalid or IssueCode.ImageNotFound => IssueField.Image,
        IssueCode.TooFewOptions or IssueCode.TooManyOptions => IssueField.Options,
        IssueCode.NoCorrectAnswer or IssueCode.DuplicateCorrectAnswer or IssueCode.CorrectAnswerNotInOptions
            or IssueCode.SingleHasMultipleCorrect or IssueCode.MultipleHasSingleCorrect => IssueField.Correct,
        IssueCode.OptionIdOutOfOrder => IssueField.OptionId,
        _ => IssueField.Title,
    };
}

/// <summary>Vấn đề gom theo dòng cây đề (theo vị trí); vấn đề của lựa chọn tính vào dòng câu chứa nó.</summary>
public sealed class IssueIndex
{
    private readonly Dictionary<TreeRow, List<ValidationIssue>> _byRow = [];

    public IssueIndex(IReadOnlyList<ValidationIssue> issues)
    {
        Issues = issues;
        foreach (var issue in issues)
        {
            var row = IssueTarget.Of(issue).Row;
            if (!_byRow.TryGetValue(row, out var list)) _byRow[row] = list = [];
            list.Add(issue);
        }
    }

    public static readonly IssueIndex Empty = new([]);

    public IReadOnlyList<ValidationIssue> Issues { get; }

    public IReadOnlyList<ValidationIssue> For(TreeRow row) => _byRow.TryGetValue(row, out var list) ? list : [];

    public int ErrorCount => Issues.Count(i => i.Severity == IssueSeverity.Error);

    public int WarningCount => Issues.Count(i => i.Severity == IssueSeverity.Warning);

    public static IssueSeverity? WorstSeverity(IReadOnlyList<ValidationIssue> issues) =>
        issues.Any(i => i.Severity == IssueSeverity.Error) ? IssueSeverity.Error : issues.Count == 0 ? null : IssueSeverity.Warning;
}
