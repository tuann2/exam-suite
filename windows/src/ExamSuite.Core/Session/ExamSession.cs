using System.Collections.Immutable;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Scoring;

namespace ExamSuite.Core.Session;

/// <summary>
/// Nguồn thời gian tiêm từ ngoài (docs/product/exam-session.md, mục Đồng hồ): <c>Now</c> chỉ để ghi mốc;
/// <c>UptimeSeconds</c> đơn điệu, không chạy khi máy ngủ, dùng cho mọi phép đo. Bản Windows:
/// <c>QueryUnbiasedInterruptTime</c> (ở tầng app).
/// </summary>
public interface ISessionClock
{
    DateTimeOffset Now();

    double UptimeSeconds();
}

public enum SessionMode
{
    Practice,
    Exam,
}

public static class SessionModes
{
    public static string Raw(this SessionMode mode) => mode == SessionMode.Practice ? "practice" : "exam";

    public static SessionMode? FromRaw(string raw) => raw switch
    {
        "practice" => SessionMode.Practice,
        "exam" => SessionMode.Exam,
        _ => null,
    };
}

public abstract record SessionPhase
{
    public sealed record InProgress : SessionPhase
    {
        public static readonly InProgress Instance = new();
    }

    public sealed record Paused : SessionPhase
    {
        public static readonly Paused Instance = new();
    }

    public sealed record TimeUp : SessionPhase
    {
        public static readonly TimeUp Instance = new();
    }

    public sealed record Reviewing(bool Locked) : SessionPhase;

    public sealed record Submitted : SessionPhase
    {
        public static readonly Submitted Instance = new();
    }
}

public enum PauseReason
{
    /// <summary>Người dùng bấm Tạm dừng.</summary>
    User,

    /// <summary>Máy sắp ngủ (macOS, Windows).</summary>
    SystemSleep,
}

public abstract record SessionEvent
{
    public sealed record Warning(int MinutesLeft) : SessionEvent;

    public sealed record TimeUp : SessionEvent
    {
        public static readonly TimeUp Instance = new();
    }
}

public enum SessionCommand
{
    Select,
    ClearAnswer,
    ToggleFlag,
    GoTo,
    Next,
    Previous,
    Pause,
    Resume,
    OpenReview,
    ReturnToAttempt,
    Submit,
    CheckAnswer,
}

public sealed record AnswerCheck(Guid QuestionId, QuestionOutcome Outcome, IReadOnlySet<OptionId> CorrectOptions, string? Explanation);

/// <summary>Lỗi của phiên; lệnh bị từ chối không đổi phiên, trừ phần ghi nhận đồng hồ (cảnh báo, hết giờ).</summary>
public abstract class SessionException(string message) : Exception(message)
{
    public sealed class PracticeNotAllowed() : SessionException("đề hideAnswers khoá Luyện tập"); // l10n-ignore

    public sealed class PaperExamMismatch(Guid paperExamId, Guid examId) : SessionException($"đề đã tạo {paperExamId} không thuộc đề {examId}"); // l10n-ignore

    public sealed class EmptyPaper() : SessionException("đề đã tạo không có câu"); // l10n-ignore

    public sealed class UnknownQuestion(Guid id) : SessionException($"câu {id} không thuộc đề") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }

    public sealed class DuplicateQuestion(Guid id) : SessionException($"câu {id} lặp") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }

    public sealed class InvalidTimeLimit(long minutes) : SessionException($"thời hạn {minutes} phút ngoài 1–600") // l10n-ignore
    {
        public long Minutes { get; } = minutes;
    }

    public sealed class InvalidCommand(SessionCommand command, SessionPhase phase) : SessionException($"{command} không hợp lệ ở {phase}") // l10n-ignore
    {
        public SessionCommand Command { get; } = command;
        public SessionPhase Phase { get; } = phase;
    }

    public sealed class UnavailableInMode(SessionCommand command, SessionMode mode) : SessionException($"{command} không có ở {mode}") // l10n-ignore
    {
        public SessionCommand Command { get; } = command;
        public SessionMode Mode { get; } = mode;
    }

    public sealed class IndexOutOfRange(int index, int count) : SessionException($"vị trí {index} ngoài 0..<{count}") // l10n-ignore
    {
        public int Index { get; } = index;
    }

    public sealed class UnknownOption(OptionId option) : SessionException($"lựa chọn {option} không thuộc câu") // l10n-ignore
    {
        public OptionId Option { get; } = option;
    }

    public sealed class AnswerLocked(Guid questionId) : SessionException($"đáp án câu {questionId} đã khoá") // l10n-ignore
    {
        public Guid QuestionId { get; } = questionId;
    }

    public sealed class NoAnswerToCheck(Guid questionId) : SessionException($"câu {questionId} chưa có đáp án") // l10n-ignore
    {
        public Guid QuestionId { get; } = questionId;
    }
}

/// <summary>Trạng thái so sánh được của phiên (mọi thứ trừ đồng hồ tiêm vào); test "lệnh bị từ chối giữ nguyên phiên" so hai giá trị này.</summary>
public sealed record SessionState(
    SessionPhase Phase,
    int CurrentIndex,
    ImmutableDictionary<Guid, ImmutableSortedSet<OptionId>> Answers,
    ImmutableHashSet<Guid> Flagged,
    ImmutableHashSet<Guid> CheckedQuestionIds,
    PauseReason? PauseReason,
    ScoreResult? Result,
    DateTimeOffset? SubmittedAt,
    double Accumulated,
    double? RunningSince,
    SessionPhase? PhaseBeforePause,
    ImmutableHashSet<int> IssuedWarnings,
    ImmutableList<SessionEvent> PendingEvents);

/// <summary>
/// Phiên thi: máy trạng thái theo docs/product/exam-session.md (thẩm quyền), cùng hành vi với <c>ExamSession</c> của bản
/// macOS và Android. Không Timer, không luồng nền: mỗi lệnh đọc đồng hồ một lần; giao diện gọi <see cref="Tick"/> định kỳ.
/// Mọi lệnh đối chiếu đồng hồ trước, kể cả lệnh rồi bị từ chối: cảnh báo đã tới mốc được ghi nhận; đã quá giờ thì phiên
/// sang <c>TimeUp</c> và chính lệnh bị từ chối với phase <c>TimeUp</c>. Sự kiện ghi nhận lúc đó trả ở <c>Tick</c> kế tiếp.
/// Bản Windows theo macOS: không có phiên dở (đóng cửa sổ khi chưa nộp thì hỏi Bỏ bài?).
/// </summary>
public sealed class ExamSession
{
    public const int TimeLimitMin = 1;
    public const int TimeLimitMax = 600;
    public static readonly IReadOnlyList<int> WarningMinutes = [5, 1];

    private readonly ISessionClock _clock;
    private readonly IReadOnlyDictionary<Guid, Question> _questionsById;
    private readonly Lazy<IReadOnlyDictionary<Guid, string>> _fingerprints;
    private SessionState _s;

    private ExamSession(
        Exam exam, ExamPaper paper, SessionMode mode, int? timeLimitMinutes, string candidateName, DateTimeOffset startedAt,
        ISessionClock clock, IReadOnlyDictionary<Guid, Question> questionsById, SessionState state)
    {
        Exam = exam;
        Paper = paper;
        Mode = mode;
        TimeLimitMinutes = timeLimitMinutes;
        CandidateName = candidateName;
        StartedAt = startedAt;
        _clock = clock;
        _questionsById = questionsById;
        _s = state;
        _fingerprints = new Lazy<IReadOnlyDictionary<Guid, string>>(
            () => paper.Items.ToDictionary(i => i.QuestionId, i => QuestionFingerprint.Fingerprint(Question(i))),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public Exam Exam { get; }
    public ExamPaper Paper { get; }
    public SessionMode Mode { get; }

    /// <summary>Thời hạn (phút) của phiên Thi; null ở Luyện tập.</summary>
    public int? TimeLimitMinutes { get; }

    public string CandidateName { get; }

    /// <summary>Giờ hệ thống lúc tạo phiên; chỉ để ghi lại.</summary>
    public DateTimeOffset StartedAt { get; }

    public SessionPhase Phase => _s.Phase;
    public int CurrentIndex => _s.CurrentIndex;
    public IReadOnlyDictionary<Guid, ImmutableSortedSet<OptionId>> Answers => _s.Answers;
    public IReadOnlySet<Guid> Flagged => _s.Flagged;
    public IReadOnlySet<Guid> CheckedQuestionIds => _s.CheckedQuestionIds;
    public PauseReason? PauseReason => _s.PauseReason;
    public ScoreResult? Result => _s.Result;
    public DateTimeOffset? SubmittedAt => _s.SubmittedAt;

    /// <summary>Toàn bộ trạng thái so sánh được (cho test).</summary>
    public SessionState State => _s;

    public PaperItem CurrentItem => Paper.Items[_s.CurrentIndex];
    public Question CurrentQuestion => Question(CurrentItem);

    public Question Question(PaperItem item) => _questionsById[item.QuestionId];

    public int QuestionCount => Paper.Items.Count;

    /// <summary>
    /// Dấu vân tay các câu của phiên theo id, tính một lần (đề không đổi trong phiên): payload lần thi và Xem lại dùng
    /// chung. An toàn giữa các luồng (chỉ đọc đề), nên app gọi trước trên luồng nền với đề lớn.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> Fingerprints => _fingerprints.Value;

    public bool IsAnswered(Guid questionId) => _s.Answers.TryGetValue(questionId, out var set) && set.Count > 0;

    public int UnansweredCount => Paper.Items.Count(i => !IsAnswered(i.QuestionId));

    public int FlaggedCount => _s.Flagged.Count;

    public bool IsClockRunning => _s.RunningSince is not null;

    /// <summary>Thời gian đã làm, giây; Thi không vượt thời hạn.</summary>
    public double Elapsed => ElapsedAt(_clock.UptimeSeconds());

    /// <summary>Thời gian còn lại, giây, không âm; null ở Luyện tập.</summary>
    public double? Remaining => TimeLimit is { } limit ? Math.Max(0.0, limit - Elapsed) : null;

    /// <summary>"Luyện lại câu sai": câu sai/chưa làm theo thứ tự phiên, không xáo; null nếu chưa nộp, hết câu sai hay đề <c>hideAnswers</c>.</summary>
    public CompositionOptions? PracticeIncorrectOptions(ulong seed)
    {
        if (_s.Result is not { } result || Exam.HideAnswers) return null;
        var ids = result.IncorrectOrUnansweredIds;
        if (ids.Count == 0) return null;
        return new CompositionOptions(new QuestionSelection.Questions(ids), ShuffleQuestions: false, ShuffleOptions: false, Seed: seed);
    }

    /// <summary>"Làm lại": giữ cách chọn câu và xáo, thay seed (truyền seed cũ để tái hiện đúng đề).</summary>
    public CompositionOptions RetakeOptions(ulong seed) => Paper.Options with { Seed = seed };

    // ---------- Lệnh: trả lời, đánh dấu, điều hướng ----------

    public void Select(OptionId option)
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.Select, _s.Phase is SessionPhase.InProgress);
        var q = CurrentQuestion;
        if (_s.CheckedQuestionIds.Contains(q.Id)) throw new SessionException.AnswerLocked(q.Id);
        if (q.Options.All(o => o.Id != option)) throw new SessionException.UnknownOption(option);
        var answers = _s.Answers;
        if (q.Type == QuestionType.Single)
        {
            answers = answers.SetItem(q.Id, [option]);
        }
        else
        {
            var set = answers.TryGetValue(q.Id, out var current) ? current : [];
            set = set.Contains(option) ? set.Remove(option) : set.Add(option);
            answers = set.Count == 0 ? answers.Remove(q.Id) : answers.SetItem(q.Id, set);
        }
        _s = _s with { Answers = answers };
    }

    public void ClearAnswer()
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.ClearAnswer, _s.Phase is SessionPhase.InProgress);
        var id = CurrentItem.QuestionId;
        if (_s.CheckedQuestionIds.Contains(id)) throw new SessionException.AnswerLocked(id);
        _s = _s with { Answers = _s.Answers.Remove(id) };
    }

    /// <summary>Được cả khi đáp án đã khoá sau Kiểm tra đáp án.</summary>
    public void ToggleFlag()
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.ToggleFlag, _s.Phase is SessionPhase.InProgress);
        var id = CurrentItem.QuestionId;
        _s = _s with { Flagged = _s.Flagged.Contains(id) ? _s.Flagged.Remove(id) : _s.Flagged.Add(id) };
    }

    public void GoTo(int index)
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.GoTo, _s.Phase is SessionPhase.InProgress);
        if (index < 0 || index >= Paper.Items.Count) throw new SessionException.IndexOutOfRange(index, Paper.Items.Count);
        _s = _s with { CurrentIndex = index };
    }

    /// <summary>Ở câu cuối thì đứng yên.</summary>
    public void Next()
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.Next, _s.Phase is SessionPhase.InProgress);
        _s = _s with { CurrentIndex = Math.Min(_s.CurrentIndex + 1, Paper.Items.Count - 1) };
    }

    /// <summary>Ở câu đầu thì đứng yên.</summary>
    public void Previous()
    {
        SyncClock(_clock.UptimeSeconds());
        Require(SessionCommand.Previous, _s.Phase is SessionPhase.InProgress);
        _s = _s with { CurrentIndex = Math.Max(_s.CurrentIndex - 1, 0) };
    }

    /// <summary>Chỉ Luyện tập, khi đang làm: chấm câu hiện tại và khoá đáp án câu đó; gọi lại trả cùng kết quả.</summary>
    public AnswerCheck CheckAnswer()
    {
        SyncClock(_clock.UptimeSeconds());
        if (Mode != SessionMode.Practice) throw new SessionException.UnavailableInMode(SessionCommand.CheckAnswer, Mode);
        Require(SessionCommand.CheckAnswer, _s.Phase is SessionPhase.InProgress);
        var q = CurrentQuestion;
        if (!_s.Answers.TryGetValue(q.Id, out var selected) || selected.Count == 0) throw new SessionException.NoAnswerToCheck(q.Id);
        _s = _s with { CheckedQuestionIds = _s.CheckedQuestionIds.Add(q.Id) };
        return new AnswerCheck(q.Id, Scorer.Outcome(q, selected), q.CorrectSet, q.Explanation);
    }

    // ---------- Tạm dừng ----------

    public void Pause(PauseReason reason)
    {
        var t = _clock.UptimeSeconds();
        SyncClock(t);
        Require(SessionCommand.Pause, _s.Phase is SessionPhase.InProgress or SessionPhase.Reviewing { Locked: false });
        _s = _s with { PhaseBeforePause = _s.Phase, PauseReason = reason };
        SetPhase(SessionPhase.Paused.Instance, t);
    }

    public void Resume()
    {
        var t = _clock.UptimeSeconds();
        SyncClock(t);
        Require(SessionCommand.Resume, _s.Phase is SessionPhase.Paused);
        var target = _s.PhaseBeforePause ?? SessionPhase.InProgress.Instance;
        _s = _s with { PhaseBeforePause = null, PauseReason = null };
        SetPhase(target, t);
    }

    // ---------- Rà soát và nộp ----------

    public void OpenReview()
    {
        var t = _clock.UptimeSeconds();
        if (SyncClock(t)) throw new SessionException.InvalidCommand(SessionCommand.OpenReview, _s.Phase);
        switch (_s.Phase)
        {
            case SessionPhase.InProgress:
                SetPhase(new SessionPhase.Reviewing(false), t);
                break;
            case SessionPhase.TimeUp:
                SetPhase(new SessionPhase.Reviewing(true), t);
                break;
            default:
                throw new SessionException.InvalidCommand(SessionCommand.OpenReview, _s.Phase);
        }
    }

    public void ReturnToAttempt(int? index = null)
    {
        var t = _clock.UptimeSeconds();
        SyncClock(t);
        Require(SessionCommand.ReturnToAttempt, _s.Phase is SessionPhase.Reviewing { Locked: false });
        if (index is { } i)
        {
            if (i < 0 || i >= Paper.Items.Count) throw new SessionException.IndexOutOfRange(i, Paper.Items.Count);
            _s = _s with { CurrentIndex = i };
        }
        SetPhase(SessionPhase.InProgress.Instance, t);
    }

    public void Submit()
    {
        var t = _clock.UptimeSeconds();
        SyncClock(t);
        if (_s.Phase is not SessionPhase.Reviewing) throw new SessionException.InvalidCommand(SessionCommand.Submit, _s.Phase);
        var answers = _s.Answers.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<OptionId>)kv.Value);
        var scored = Scorer.Score(Exam, Paper.QuestionIds, answers);
        SetPhase(SessionPhase.Submitted.Instance, t);
        _s = _s with { Result = scored, SubmittedAt = _clock.Now(), PendingEvents = [] };
    }

    // ---------- Đồng hồ ----------

    /// <summary>Sự kiện mới theo thứ tự; không bao giờ ném. Tick thưa nhảy qua mốc vẫn phát đủ (5 rồi 1); đã hết giờ thì chỉ <c>TimeUp</c>.</summary>
    public IReadOnlyList<SessionEvent> Tick()
    {
        SyncClock(_clock.UptimeSeconds());
        var events = _s.PendingEvents;
        _s = _s with { PendingEvents = [] };
        return events;
    }

    private double? TimeLimit => TimeLimitMinutes is { } m ? m * 60.0 : null;

    private double ElapsedAt(double t)
    {
        var raw = RawElapsedAt(t);
        return TimeLimit is { } limit ? Math.Min(raw, limit) : raw;
    }

    private double RawElapsedAt(double t) =>
        _s.RunningSince is { } since ? _s.Accumulated + Math.Max(0.0, t - since) : _s.Accumulated;

    private static bool ClockRuns(SessionPhase phase) => phase is SessionPhase.InProgress or SessionPhase.Reviewing { Locked: false };

    private void SetPhase(SessionPhase newPhase, double t)
    {
        var shouldRun = ClockRuns(newPhase);
        if (shouldRun && _s.RunningSince is null) _s = _s with { RunningSince = t };
        else if (!shouldRun && _s.RunningSince is not null) _s = _s with { Accumulated = ElapsedAt(t), RunningSince = null };
        _s = _s with { Phase = newPhase };
    }

    /// <summary>Thi, đồng hồ chạy: phát cảnh báo chưa phát, chuyển <c>TimeUp</c> nếu hết giờ. Trả true nếu lần này chuyển sang <c>TimeUp</c>.</summary>
    private bool SyncClock(double t)
    {
        if (TimeLimit is not { } limit || _s.RunningSince is null) return false;
        var used = RawElapsedAt(t);
        if (used >= limit)
        {
            _s = _s with
            {
                Accumulated = limit,
                RunningSince = null,
                Phase = SessionPhase.TimeUp.Instance,
                PendingEvents = _s.PendingEvents.Add(SessionEvent.TimeUp.Instance),
            };
            return true;
        }
        var left = limit - used;
        foreach (var minutes in WarningMinutes)
        {
            if (_s.IssuedWarnings.Contains(minutes)) continue;
            var threshold = minutes * 60.0;
            if (limit > threshold && left <= threshold)
            {
                _s = _s with
                {
                    IssuedWarnings = _s.IssuedWarnings.Add(minutes),
                    PendingEvents = _s.PendingEvents.Add(new SessionEvent.Warning(minutes)),
                };
            }
        }
        return false;
    }

    private void Require(SessionCommand command, bool allowed)
    {
        if (!allowed) throw new SessionException.InvalidCommand(command, _s.Phase);
    }

    /// <summary>
    /// Tạo phiên và bắt đầu ngay: <c>InProgress</c>, câu đầu, đồng hồ chạy. Lỗi kiểm theo thứ tự: <c>PaperExamMismatch</c>,
    /// <c>EmptyPaper</c>, <c>PracticeNotAllowed</c>, <c>UnknownQuestion</c>, <c>DuplicateQuestion</c>, <c>InvalidTimeLimit</c>.
    /// </summary>
    /// <param name="timeLimitMinutes">Thời hạn Thi người dùng đổi; null → của đề. Bỏ qua ở Luyện tập.</param>
    public static ExamSession Start(
        Exam exam, ExamPaper paper, SessionMode mode, int? timeLimitMinutes, string candidateName, ISessionClock clock)
    {
        if (paper.ExamId != exam.Id) throw new SessionException.PaperExamMismatch(paper.ExamId, exam.Id);
        if (paper.Items.Count == 0) throw new SessionException.EmptyPaper();
        if (mode == SessionMode.Practice && exam.HideAnswers) throw new SessionException.PracticeNotAllowed();
        var lookup = new Dictionary<Guid, Question>();
        foreach (var q in exam.AllQuestions) lookup.TryAdd(q.Id, q);
        var seen = new HashSet<Guid>();
        var used = new Dictionary<Guid, Question>();
        foreach (var item in paper.Items)
        {
            if (!lookup.TryGetValue(item.QuestionId, out var q)) throw new SessionException.UnknownQuestion(item.QuestionId);
            if (!seen.Add(item.QuestionId)) throw new SessionException.DuplicateQuestion(item.QuestionId);
            used[q.Id] = q;
        }
        int? minutes = null;
        if (mode == SessionMode.Exam)
        {
            var value = timeLimitMinutes ?? exam.TimeLimitMinutes;
            if (value is < TimeLimitMin or > TimeLimitMax) throw new SessionException.InvalidTimeLimit(value);
            minutes = (int)value;
        }
        var now = clock.Now();
        var t = clock.UptimeSeconds();
        var state = new SessionState(
            Phase: SessionPhase.InProgress.Instance,
            CurrentIndex: 0,
            Answers: ImmutableDictionary<Guid, ImmutableSortedSet<OptionId>>.Empty,
            Flagged: [],
            CheckedQuestionIds: [],
            PauseReason: null,
            Result: null,
            SubmittedAt: null,
            Accumulated: 0.0,
            RunningSince: t,
            PhaseBeforePause: null,
            IssuedWarnings: [],
            PendingEvents: []);
        return new ExamSession(exam, paper, mode, minutes, candidateName, now, clock, used, state);
    }
}
