using ExamSuite.Core.Attempt;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Scoring;

namespace ExamSuite.Core.Review;

/// <summary>Bộ lọc của Xem lại bài (exam-taking.md): Đúng, Sai, Chưa làm chia hết các câu; Đã đánh dấu cắt ngang.</summary>
public enum ReviewFilter
{
    All,
    Incorrect,
    Unanswered,
    Flagged,
    Correct,
}

/// <summary>Câu so với lúc thi, theo dấu vân tay (exam-taking.md, Lịch sử thi).</summary>
public enum QuestionChange
{
    Unchanged,
    Edited,
    Deleted,
}

/// <summary>Mức xem lại của PDF kết quả (export-print.md; v1.1): đúng bộ lọc tương ứng của Xem lại.</summary>
public enum ReviewLevel
{
    None,
    IncorrectAndUnanswered,
    All,
}

/// <summary>
/// Một lựa chọn như hiện ở Xem lại. <c>IsCorrectAnswer</c> null khi không được hiện đáp án đúng (đề <c>hideAnswers</c>,
/// câu đã sửa). <c>Position</c> là vị trí hiển thị (nhãn A, B… theo vị trí).
/// </summary>
public sealed record ReviewOption(int Position, OptionId OptionId, string Text, bool IsSelected, bool? IsCorrectAnswer);

/// <summary>
/// Chi tiết một câu ở Xem lại. Câu đã xoá: <c>Text</c> null, <c>Options</c> rỗng. Câu đã sửa (<c>MarksHidden</c>): lựa
/// chọn <b>hiện tại</b> theo thứ tự file, không đánh dấu Bạn chọn/Đáp án đúng. <c>Outcome</c> luôn là kết quả lúc thi.
/// </summary>
public sealed record ReviewDetail(
    int Index,
    int Number,
    int Total,
    string SectionTitle,
    QuestionOutcome Outcome,
    bool IsFlagged,
    QuestionChange Change,
    string? Text,
    string? ImagePath,
    IReadOnlyList<ReviewOption> Options,
    string? Explanation)
{
    public bool MarksHidden => Change == QuestionChange.Edited;
}

/// <summary>
/// Luật của Xem lại bài, không chứa chữ giao diện, <b>một nơi duy nhất</b> cho màn Xem lại (v1) và PDF kết quả (v1.1;
/// quy tắc chống trùng số 2). Cùng luật với <c>AnswerReviewModel</c> của bản macOS và <c>ReviewItems</c> của Android:
/// nội dung câu lấy từ đề <b>hiện tại</b>; ẩn đáp án đúng và giải thích theo <c>hideAnswers</c> của đề hiện tại
/// (phương án 4); câu đã sửa: không đánh dấu lựa chọn, vẫn hiện giải thích hiện tại khi đề không ẩn đáp án (phương án 13,
/// 18); câu đã xoá: chỉ còn kết quả lúc thi.
/// </summary>
public sealed class ReviewItems
{
    private static readonly char[] Newlines = ['\n', '\u000B', '\u000C', '\r', '\u0085', '\u2028', '\u2029'];

    private readonly AttemptPayload _payload;
    private readonly Dictionary<Guid, Question> _questions = [];
    private readonly Dictionary<Guid, string> _sectionTitles = [];

    /// <param name="payload">Lần thi.</param>
    /// <param name="exam">Đề hiện tại (cùng id đề).</param>
    /// <param name="fingerprintsOfExam">
    /// Dấu vân tay đã tính <b>của chính đề này</b> (phiên vừa nộp: <c>ExamSession.Fingerprints</c>); thiếu câu nào thì tự
    /// tính. Đưa dấu vân tay của bản đề khác vào thì câu đã sửa thành không đổi (sai phương án 13, 18).
    /// </param>
    public ReviewItems(AttemptPayload payload, Exam exam, IReadOnlyDictionary<Guid, string>? fingerprintsOfExam = null)
    {
        _payload = payload;
        AnswersHidden = exam.HideAnswers;
        foreach (var q in exam.AllQuestions) _questions.TryAdd(q.Id, q);
        Changes = payload.Paper.Items.Select(item =>
        {
            if (!_questions.TryGetValue(item.QuestionId, out var question)) return QuestionChange.Deleted;
            var fingerprint = fingerprintsOfExam?.GetValueOrDefault(item.QuestionId) ?? QuestionFingerprint.Fingerprint(question);
            return fingerprint == payload.Fingerprints.GetValueOrDefault(item.QuestionId) ? QuestionChange.Unchanged : QuestionChange.Edited;
        }).ToList();
        foreach (var s in payload.Result.Sections) _sectionTitles.TryAdd(s.SectionId, s.Title);
    }

    public bool AnswersHidden { get; }

    public IReadOnlyList<QuestionChange> Changes { get; }

    public int QuestionCount => _payload.Paper.Items.Count;

    public QuestionOutcome Outcome(int index) =>
        _payload.Result.Outcomes.TryGetValue(_payload.Paper.Items[index].QuestionId, out var o) ? o : QuestionOutcome.Unanswered;

    public bool IsFlagged(int index) => _payload.Flagged.Contains(_payload.Paper.Items[index].QuestionId);

    public bool Matches(int index, ReviewFilter filter) => filter switch
    {
        ReviewFilter.All => true,
        ReviewFilter.Incorrect => Outcome(index) == QuestionOutcome.Incorrect,
        ReviewFilter.Unanswered => Outcome(index) == QuestionOutcome.Unanswered,
        ReviewFilter.Correct => Outcome(index) == QuestionOutcome.Correct,
        ReviewFilter.Flagged => IsFlagged(index),
        _ => false,
    };

    /// <summary>Vị trí (trong thứ tự phiên) các câu thuộc bộ lọc.</summary>
    public IReadOnlyList<int> Indices(ReviewFilter filter) => Enumerable.Range(0, QuestionCount).Where(i => Matches(i, filter)).ToList();

    public int Count(ReviewFilter filter) => Indices(filter).Count;

    /// <summary>Câu theo mức xem lại của PDF: Câu sai và chưa làm = bộ lọc Sai + Chưa làm, theo thứ tự phiên.</summary>
    public IReadOnlyList<int> Indices(ReviewLevel level) => level switch
    {
        ReviewLevel.None => [],
        ReviewLevel.IncorrectAndUnanswered => Enumerable.Range(0, QuestionCount).Where(i => Outcome(i) != QuestionOutcome.Correct).ToList(),
        _ => Enumerable.Range(0, QuestionCount).ToList(),
    };

    /// <summary>Dòng đầu (không rỗng) của nội dung câu, cho danh sách; null nếu câu đã xoá.</summary>
    public string? Preview(int index) =>
        _questions.TryGetValue(_payload.Paper.Items[index].QuestionId, out var q)
            ? q.Text.Split(Newlines).FirstOrDefault(line => line.Length > 0) ?? ""
            : null;

    public ReviewDetail Detail(int index)
    {
        var item = _payload.Paper.Items[index];
        var selected = _payload.Answers.GetValueOrDefault(item.QuestionId) ?? (IReadOnlySet<OptionId>)new HashSet<OptionId>();
        var change = Changes[index];
        _questions.TryGetValue(item.QuestionId, out var question);
        IReadOnlyList<ReviewOption> options;
        if (question is null)
        {
            options = [];
        }
        else if (change == QuestionChange.Edited)
        {
            options = question.Options.Select((o, position) => new ReviewOption(position, o.Id, o.Text, false, null)).ToList();
        }
        else
        {
            var texts = new Dictionary<OptionId, string>();
            foreach (var o in question.Options) texts.TryAdd(o.Id, o.Text);
            var correct = question.CorrectSet;
            options = item.OptionOrder.Select((id, position) => new ReviewOption(
                position, id, texts.GetValueOrDefault(id) ?? "", selected.Contains(id), AnswersHidden ? null : correct.Contains(id))).ToList();
        }
        return new ReviewDetail(
            Index: index,
            Number: index + 1,
            Total: QuestionCount,
            SectionTitle: _sectionTitles.GetValueOrDefault(item.SectionId) ?? "",
            Outcome: Outcome(index),
            IsFlagged: _payload.Flagged.Contains(item.QuestionId),
            Change: change,
            Text: question?.Text,
            ImagePath: question?.Image,
            Options: options,
            Explanation: question is null || AnswersHidden ? null : question.Explanation);
    }

    /// <summary>"Luyện lại câu sai" từ Xem lại: câu sai và chưa làm còn trong đề, theo thứ tự phiên; rỗng nếu đề ẩn đáp án.</summary>
    public IReadOnlyList<Guid> PracticeIncorrectIds() =>
        AnswersHidden ? [] : _payload.Result.IncorrectOrUnansweredIds.Where(_questions.ContainsKey).ToList();
}
