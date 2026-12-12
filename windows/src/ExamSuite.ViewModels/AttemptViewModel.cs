using ExamSuite.Core.Attempt;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using ExamSuite.Data;

namespace ExamSuite.ViewModels;

/// <summary>Mức của đồng hồ Thi: bình thường, sắp hết (≤ 5 phút), gấp (≤ 1 phút) (exam-taking.md).</summary>
public enum ClockLevel
{
    Normal,
    Low,
    Critical,
}

/// <summary>Đúng/Sai trên một lựa chọn sau Kiểm tra đáp án.</summary>
public enum OptionMark
{
    None,
    Correct,
    Incorrect,
}

/// <summary>Một lựa chọn như hiện ở màn làm bài: nhãn A, B… theo <b>vị trí hiển thị</b>, không theo id gốc.</summary>
public sealed record OptionRow(int Position, OptionId OptionId, string Text, bool IsSelected, OptionMark Mark)
{
    public string Label => ((char)('A' + Position)).ToString();
}

/// <summary>Một ô của bảng câu hỏi: Đã làm / Chưa làm / Đánh dấu / Đang xem.</summary>
public sealed record QuestionCell(int Index, int Number, Guid SectionId, string SectionTitle, bool IsAnswered, bool IsFlagged, bool IsCurrent);

/// <summary>Sự kiện để giao diện báo: còn 5/1 phút (dải không chặn), hết giờ (chuyển ngay sang Rà soát khoá).</summary>
public abstract record AttemptNotice
{
    public sealed record MinutesLeft(int Minutes) : AttemptNotice;

    public sealed record TimeUp : AttemptNotice;
}

/// <summary>Lần thi vừa nộp: bản ghi đã lưu (hoặc lỗi khi lưu) và payload cho Kết quả, Xem lại.</summary>
public sealed record SubmittedAttempt(AttemptRecord Record, AttemptPayload Payload, Exception? SaveError);

/// <summary>
/// Cửa sổ làm bài (exam-taking.md): câu hiện tại, lựa chọn theo thứ tự của phiên, phím A–Z theo vị trí, đánh dấu, bảng câu
/// hỏi nhóm theo phần, đồng hồ (Thi đếm ngược ba mức, Luyện tập thời gian đã làm), Kiểm tra đáp án (Luyện tập), tạm dừng
/// che câu, Rà soát & nộp, lưu lần thi lúc nộp. Mọi luật thuộc <see cref="ExamSession"/> của lõi; lớp này chỉ trình bày và
/// gọi lệnh. Lệnh không hợp lệ ở trạng thái hiện tại bị bỏ qua (giao diện đã tắt nút tương ứng).
/// </summary>
public sealed class AttemptViewModel : ObservableObject
{
    private readonly LibraryStore? _store;
    private AnswerCheck? _lastCheck;

    public AttemptViewModel(ExamSession session, SessionRequest request, LibraryStore? store)
    {
        Session = session;
        Request = request;
        _store = store;
        // Dấu vân tay tính trước trên luồng nền (đề 2.000 câu), dùng lúc nộp.
        _ = Task.Run(() => session.Fingerprints);
    }

    public static AttemptViewModel Start(Exam exam, SessionRequest request, ISessionClock clock, LibraryStore? store)
    {
        var paper = ExamComposer.Compose(exam, request.Options);
        var session = ExamSession.Start(exam, paper, request.Mode, request.TimeLimitMinutes, request.CandidateName, clock);
        return new AttemptViewModel(session, request, store);
    }

    public ExamSession Session { get; }

    public SessionRequest Request { get; }

    public Exam Exam => Session.Exam;

    public SessionMode Mode => Session.Mode;

    public SessionPhase Phase => Session.Phase;

    public bool IsInProgress => Phase is SessionPhase.InProgress;

    public bool IsPaused => Phase is SessionPhase.Paused;

    public bool IsReviewing => Phase is SessionPhase.Reviewing;

    public bool IsReviewLocked => Phase is SessionPhase.Reviewing { Locked: true } or SessionPhase.TimeUp;

    public bool IsSubmitted => Phase is SessionPhase.Submitted;

    public PauseReason? PauseReason => Session.PauseReason;

    public int QuestionCount => Session.QuestionCount;

    public int CurrentIndex => Session.CurrentIndex;

    public int CurrentNumber => CurrentIndex + 1;

    public Question CurrentQuestion => Session.CurrentQuestion;

    public string CurrentSectionTitle => Exam.Sections.FirstOrDefault(s => s.Id == Session.CurrentItem.SectionId)?.Title ?? "";

    public bool IsMultiple => CurrentQuestion.Type == QuestionType.Multiple;

    /// <summary>"Chọn N đáp án": N = số đáp án đúng của câu (multiple).</summary>
    public int RequiredCount => CurrentQuestion.CorrectSet.Count;

    public bool IsCurrentFlagged => Session.Flagged.Contains(Session.CurrentItem.QuestionId);

    public bool IsCurrentChecked => Session.CheckedQuestionIds.Contains(Session.CurrentItem.QuestionId);

    /// <summary>Kết quả Kiểm tra đáp án của câu hiện tại (null nếu chưa kiểm).</summary>
    public AnswerCheck? CurrentCheck => IsCurrentChecked && _lastCheck?.QuestionId == Session.CurrentItem.QuestionId ? _lastCheck : IsCurrentChecked ? Recheck() : null;

    private AnswerCheck? Recheck()
    {
        var q = CurrentQuestion;
        var selected = Session.Answers.GetValueOrDefault(q.Id);
        return selected is null ? null : new AnswerCheck(q.Id, Scorer.Outcome(q, selected), q.CorrectSet, q.Explanation);
    }

    public IReadOnlyList<OptionRow> Options
    {
        get
        {
            var q = CurrentQuestion;
            var texts = q.Options.ToDictionary(o => o.Id, o => o.Text);
            var selected = Session.Answers.GetValueOrDefault(q.Id);
            var check = CurrentCheck;
            return Session.CurrentItem.OptionOrder.Select((id, position) =>
            {
                var isSelected = selected?.Contains(id) ?? false;
                var mark = check is null ? OptionMark.None
                    : check.CorrectOptions.Contains(id) ? OptionMark.Correct
                    : isSelected ? OptionMark.Incorrect
                    : OptionMark.None;
                return new OptionRow(position, id, texts.GetValueOrDefault(id) ?? "", isSelected, mark);
            }).ToList();
        }
    }

    public bool CanCheckAnswer =>
        Mode == SessionMode.Practice && IsInProgress && !IsCurrentChecked && Session.IsAnswered(Session.CurrentItem.QuestionId);

    public int AnsweredCount => QuestionCount - Session.UnansweredCount;

    public int UnansweredCount => Session.UnansweredCount;

    public int FlaggedCount => Session.FlaggedCount;

    public IReadOnlyList<QuestionCell> Cells
    {
        get
        {
            var titles = Exam.Sections.ToDictionary(s => s.Id, s => s.Title);
            return Session.Paper.Items.Select((item, i) => new QuestionCell(
                i, i + 1, item.SectionId, titles.GetValueOrDefault(item.SectionId) ?? "",
                Session.IsAnswered(item.QuestionId), Session.Flagged.Contains(item.QuestionId), i == CurrentIndex)).ToList();
        }
    }

    public IReadOnlyList<int> UnansweredIndices => Cells.Where(c => !c.IsAnswered).Select(c => c.Index).ToList();

    public IReadOnlyList<int> FlaggedIndices => Cells.Where(c => c.IsFlagged).Select(c => c.Index).ToList();

    /// <summary>Nộp khi còn câu chưa làm thì hỏi "Còn N câu chưa làm. Vẫn nộp?" (mặc định Quay lại).</summary>
    public bool SubmitNeedsConfirmation => UnansweredCount > 0;

    /// <summary>Thi: thời gian còn lại; Luyện tập: thời gian đã làm.</summary>
    public string ClockText => Session.Remaining is { } left ? InterfaceCulture.Clock(left) : InterfaceCulture.Elapsed(Session.Elapsed);

    public ClockLevel ClockLevel => Session.Remaining switch
    {
        null => ClockLevel.Normal,
        <= 60 => ClockLevel.Critical,
        <= 300 => ClockLevel.Low,
        _ => ClockLevel.Normal,
    };

    /// <summary>Có đáp án nào chưa nộp (đóng cửa sổ hay thoát app thì hỏi "Bỏ bài?").</summary>
    public bool HasUnsubmittedWork => !IsSubmitted;

    // ---------- Lệnh ----------

    /// <summary>Phím A–Z: chọn/bỏ chọn lựa chọn ở vị trí đó; vượt số lựa chọn thì bỏ qua.</summary>
    public void SelectPosition(int position)
    {
        var order = Session.CurrentItem.OptionOrder;
        if (position < 0 || position >= order.Count) return;
        Run(() => Session.Select(order[position]));
    }

    public void Next() => Run(Session.Next);

    public void Previous() => Run(Session.Previous);

    public void GoTo(int index) => Run(() => Session.GoTo(index));

    public void ToggleFlag() => Run(Session.ToggleFlag);

    public void ClearAnswer() => Run(Session.ClearAnswer);

    public void CheckAnswer() => Run(() => _lastCheck = Session.CheckAnswer());

    public void Pause(Core.Session.PauseReason reason = Core.Session.PauseReason.User) => Run(() => Session.Pause(reason));

    public void Resume() => Run(Session.Resume);

    public void TogglePause()
    {
        if (IsPaused) Resume();
        else Pause();
    }

    public void OpenReview() => Run(Session.OpenReview);

    public void ReturnToAttempt(int? index = null) => Run(() => Session.ReturnToAttempt(index));

    /// <summary>Gọi định kỳ (mỗi giây) từ giao diện: cập nhật đồng hồ, trả sự kiện cần báo. Hết giờ chuyển ngay sang Rà soát khoá.</summary>
    public IReadOnlyList<AttemptNotice> Tick()
    {
        var notices = new List<AttemptNotice>();
        foreach (var e in Session.Tick())
        {
            switch (e)
            {
                case SessionEvent.Warning w:
                    notices.Add(new AttemptNotice.MinutesLeft(w.MinutesLeft));
                    break;
                case SessionEvent.TimeUp:
                    notices.Add(new AttemptNotice.TimeUp());
                    break;
            }
        }
        if (Phase is SessionPhase.TimeUp)
        {
            try
            {
                Session.OpenReview();
            }
            catch (SessionException)
            {
            }
        }
        OnAllPropertiesChanged();
        return notices;
    }

    /// <summary>Nộp bài: chấm, tạo payload, lưu vào Lịch sử thi. Lưu không được thì vẫn trả kết quả kèm lỗi (exam-taking.md, Kết quả).</summary>
    public SubmittedAttempt? Submit()
    {
        try
        {
            Session.Submit();
        }
        catch (SessionException)
        {
            OnAllPropertiesChanged();
            return null;
        }
        var payload = AttemptPayload.From(Session, Session.Fingerprints);
        var result = Session.Result!;
        var record = new AttemptRecord(
            Guid.NewGuid(), Exam.Id, Exam.Title, Session.CandidateName, Mode.Raw(), Session.StartedAt,
            Session.SubmittedAt ?? Session.StartedAt, Session.Elapsed, result.Score1000, result.Percent, result.Passed,
            result.Total, result.Correct, payload.Encode());
        Exception? error = null;
        try
        {
            _store?.SaveAttempt(record);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            error = e;
        }
        OnAllPropertiesChanged();
        return new SubmittedAttempt(record, payload, error);
    }

    private void Run(Action command)
    {
        try
        {
            command();
        }
        catch (SessionException)
        {
            // Giao diện tắt nút ở trạng thái không hợp lệ; phím tắt tới muộn (vd. ngay lúc hết giờ) thì bỏ qua.
        }
        OnAllPropertiesChanged();
    }
}
