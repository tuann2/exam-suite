using ExamSuite.Core.Attempt;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Review;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using ExamSuite.Data;

namespace ExamSuite.ViewModels;

/// <summary>Một dòng Theo phần của Kết quả. Phần 0/0: "Không có câu", không có thanh.</summary>
public sealed record SectionRow(string Title, int Correct, int Total, int Percent, bool IsWeakest)
{
    public bool IsEmpty => Total == 0;
}

/// <summary>
/// Màn Kết quả (exam-taking.md): Đậu/Trượt, "72% · 720/1000", thanh có vạch ngưỡng, thông tin lần thi, so với lần trước
/// cùng đề cùng chế độ, Theo phần với phần yếu nhất. Dùng cho lần vừa nộp và lần mở từ Lịch sử thi.
/// </summary>
public sealed class ResultsViewModel
{
    public ResultsViewModel(AttemptRecord record, AttemptPayload? payload, AttemptRecord? previousSameMode)
    {
        Record = record;
        Payload = payload;
        if (previousSameMode is { } prev) PercentChange = record.Percent - prev.Percent;
        if (payload is not null)
        {
            var sections = payload.Result.Sections;
            var withQuestions = sections.Where(s => s.Total > 0).ToList();
            SectionScore? weakest = null;
            if (withQuestions.Count >= 2)
            {
                // % so sánh là % hiển thị (chia lấy phần nguyên); bằng nhau thì phần đứng trước.
                foreach (var s in withQuestions)
                {
                    if (weakest is null || Scorer.Percent(s.Correct, s.Total) < Scorer.Percent(weakest.Correct, weakest.Total)) weakest = s;
                }
            }
            Sections = sections.Select(s => new SectionRow(s.Title, s.Correct, s.Total, Scorer.Percent(s.Correct, s.Total), ReferenceEquals(s, weakest))).ToList();
        }
    }

    public AttemptRecord Record { get; }

    /// <summary>Null khi chi tiết lần thi không đọc được (payload hỏng hay của bản mới hơn): vẫn hiện điểm tổng.</summary>
    public AttemptPayload? Payload { get; }

    public bool Passed => Record.Passed;

    public int Percent => Record.Percent;

    public int Score1000 => Record.Score1000;

    public int PassPercent => Payload?.Result.PassPercent ?? 0;

    public int Correct => Record.Correct;

    public int Total => Record.Total;

    public SessionMode Mode => SessionModes.FromRaw(Record.Mode) ?? SessionMode.Practice;

    public int? TimeLimitMinutes => Payload?.TimeLimitMinutes;

    /// <summary>Chênh lệch % so với lần trước cùng đề cùng chế độ; null khi không có lần trước.</summary>
    public int? PercentChange { get; }

    public IReadOnlyList<SectionRow> Sections { get; } = [];

    /// <summary>Làm lại: lựa chọn của lần vừa làm (seed mới khi Bắt đầu); null nếu không đọc được chi tiết.</summary>
    public SessionRequest? RetakeRequest =>
        Payload is { } p ? new SessionRequest(p.Mode, p.Paper.Options, p.TimeLimitMinutes, Record.CandidateName) : null;

    /// <summary>Lần trước cùng đề cùng chế độ, nộp trước lần này (theo thứ tự SubmittedAt, StartedAt, Id như bản macOS).</summary>
    public static AttemptRecord? PreviousSameMode(IEnumerable<AttemptRecord> attemptsOfExam, AttemptRecord current) =>
        attemptsOfExam
            .Where(a => a.Id != current.Id && a.ExamId == current.ExamId && a.Mode == current.Mode && IsOlderThan(a, current))
            .OrderByDescending(a => a.SubmittedAt)
            .ThenByDescending(a => a.StartedAt)
            .ThenBy(a => a.Id.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();

    private static bool IsOlderThan(AttemptRecord candidate, AttemptRecord current)
    {
        if (candidate.SubmittedAt != current.SubmittedAt) return candidate.SubmittedAt < current.SubmittedAt;
        if (candidate.StartedAt != current.StartedAt) return candidate.StartedAt < current.StartedAt;
        return string.CompareOrdinal(candidate.Id.ToString(), current.Id.ToString()) > 0;
    }

    /// <summary>Đọc chi tiết lần thi và đối chiếu với tóm tắt; hỏng, bản mới hơn hay lệch tóm tắt thì null (phương án 12).</summary>
    public static AttemptPayload? TryDecode(AttemptRecord record)
    {
        try
        {
            var payload = AttemptPayload.Decode(record.Payload);
            var r = payload.Result;
            if (payload.ExamId != record.ExamId
                || payload.Mode.Raw() != record.Mode
                || r.Correct != record.Correct
                || r.Total != record.Total
                || r.Score1000 != record.Score1000
                || r.Percent != record.Percent
                || r.Passed != record.Passed)
            {
                return null;
            }
            return payload;
        }
        catch (AttemptPayloadException)
        {
            return null;
        }
    }
}

/// <summary>Một dòng của danh sách Xem lại bài.</summary>
public sealed record ReviewRow(int Index, int Number, QuestionOutcome Outcome, bool IsFlagged, QuestionChange Change, string? Preview);

/// <summary>
/// Xem lại bài (exam-taking.md): bộ lọc Tất cả / Sai / Chưa làm / Đã đánh dấu / Đúng kèm số lượng, câu trước/sau trong bộ
/// lọc, chi tiết từ <see cref="ReviewItems"/> của lõi (một nơi cho Xem lại và PDF; ẩn đáp án theo <c>hideAnswers</c> của
/// đề hiện tại; câu đã sửa không đánh dấu; câu đã xoá).
/// </summary>
public sealed class ReviewViewModel : ObservableObject
{
    private readonly ReviewItems _items;
    private ReviewFilter _filter;
    private int _selected;

    public ReviewViewModel(AttemptPayload payload, Exam exam, IReadOnlyDictionary<Guid, string>? fingerprints = null, ReviewFilter filter = ReviewFilter.All)
    {
        _items = new ReviewItems(payload, exam, fingerprints);
        Exam = exam;
        _filter = filter;
        _selected = _items.Indices(filter).FirstOrDefault(-1);
    }

    public Exam Exam { get; }

    public bool AnswersHidden => _items.AnswersHidden;

    public ReviewFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            var indices = _items.Indices(value);
            _selected = indices.Contains(_selected) ? _selected : indices.FirstOrDefault(-1);
            OnAllPropertiesChanged();
        }
    }

    public int Count(ReviewFilter filter) => _items.Count(filter);

    public IReadOnlyList<ReviewRow> Rows =>
        _items.Indices(Filter).Select(i => new ReviewRow(i, i + 1, _items.Outcome(i), _items.IsFlagged(i), _items.Changes[i], _items.Preview(i))).ToList();

    /// <summary>Vị trí (thứ tự phiên) của câu đang xem; −1 khi bộ lọc rỗng.</summary>
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value)) OnAllPropertiesChanged();
        }
    }

    public ReviewDetail? Detail => _selected >= 0 ? _items.Detail(_selected) : null;

    public bool CanGoNext => NeighbourIn(+1) is not null;

    public bool CanGoPrevious => NeighbourIn(-1) is not null;

    public void GoNext()
    {
        if (NeighbourIn(+1) is { } i) SelectedIndex = i;
    }

    public void GoPrevious()
    {
        if (NeighbourIn(-1) is { } i) SelectedIndex = i;
    }

    private int? NeighbourIn(int step)
    {
        var indices = _items.Indices(Filter);
        var at = indices.ToList().IndexOf(_selected);
        var next = at + step;
        return at >= 0 && next >= 0 && next < indices.Count ? indices[next] : null;
    }

    /// <summary>Luyện lại câu sai: câu sai và chưa làm còn trong đề; rỗng khi không còn hoặc đề ẩn đáp án.</summary>
    public IReadOnlyList<Guid> PracticeIncorrectIds => _items.PracticeIncorrectIds();
}
