using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using static ExamSuite.Core.Tests.Build;

namespace ExamSuite.Core.Tests;

/// <summary>Tình huống theo docs/product/exam-session.md và danh sách của <c>ExamSessionTests</c> bản macOS (bản Windows không có phiên dở).</summary>
public class SessionTests
{
    private readonly FakeClock _clock = new();

    private readonly Exam _exam = Build.Exam(
        [
            Section(1, Question(1, correct: "B"), Question(2, QuestionType.Multiple, correct: "AC")),
            Section(2, Question(3, correct: "A", optionCount: 3)),
        ],
        timeLimitMinutes: 10);

    private ExamPaper Paper(Exam? e = null) =>
        ExamComposer.Compose(e ?? _exam, new CompositionOptions(QuestionSelection.All.Instance, false, false, 1));

    private ExamSession Start(SessionMode mode = SessionMode.Exam, int? minutes = null, Exam? e = null) =>
        ExamSession.Start(e ?? _exam, Paper(e), mode, minutes, "Nguyễn Văn A", _clock);

    private Guid QuestionId(int index) => _exam.AllQuestions.ElementAt(index).Id;

    /// <summary>Lệnh bị từ chối không đổi phiên, trừ phần ghi nhận đồng hồ (cảnh báo, sự kiện chờ, hết giờ).</summary>
    private static T Rejects<T>(ExamSession s, Action<ExamSession> command) where T : SessionException
    {
        var before = s.State;
        var error = Assert.Throws<T>(() => command(s));
        Assert.Equal(before with { PendingEvents = s.State.PendingEvents, IssuedWarnings = s.State.IssuedWarnings }, s.State);
        return error;
    }

    // ---------- Tạo phiên ----------

    [Fact]
    public void Thi_bắt_đầu_ngay_đang_làm_câu_đầu_đồng_hồ_chạy_thời_hạn_mặc_định_của_đề()
    {
        var s = Start();
        Assert.IsType<SessionPhase.InProgress>(s.Phase);
        Assert.Equal(0, s.CurrentIndex);
        Assert.True(s.IsClockRunning);
        Assert.Equal(10, s.TimeLimitMinutes);
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero), s.StartedAt);
    }

    [Fact]
    public void Luyện_tập_không_đếm_ngược_Thi_đổi_được_thời_hạn_trong_1_tới_600()
    {
        Assert.Null(Start(SessionMode.Practice, minutes: 5).TimeLimitMinutes);
        Assert.Null(Start(SessionMode.Practice).Remaining);
        Assert.Equal(45, Start(minutes: 45).TimeLimitMinutes);
        foreach (var bad in new[] { 0, 601 }) Assert.Equal(bad, Assert.Throws<SessionException.InvalidTimeLimit>(() => Start(minutes: bad)).Minutes);
        var outOfRange = _exam with { TimeLimitMinutes = 0 };
        Assert.Throws<SessionException.InvalidTimeLimit>(() => Start(e: outOfRange));
        Start(SessionMode.Practice, e: outOfRange);
    }

    [Fact]
    public void HideAnswers_khoá_Luyện_tập_nhưng_vẫn_thi_được()
    {
        var hidden = _exam with { HideAnswers = true };
        Assert.Throws<SessionException.PracticeNotAllowed>(() => Start(SessionMode.Practice, e: hidden));
        Start(e: hidden);
    }

    [Fact]
    public void Đề_đã_tạo_cho_đề_khác_rỗng_có_câu_lạ_hay_câu_trùng_bị_từ_chối()
    {
        var p = Paper();
        Assert.Throws<SessionException.PaperExamMismatch>(() => ExamSession.Start(_exam, p with { ExamId = Id(1) }, SessionMode.Exam, null, "A", _clock));
        Assert.Throws<SessionException.EmptyPaper>(() => ExamSession.Start(_exam, p with { Items = [] }, SessionMode.Exam, null, "A", _clock));
        var stranger = new PaperItem(Id(77), Id(1), [Opt('A')]);
        Assert.Throws<SessionException.UnknownQuestion>(() => ExamSession.Start(_exam, p with { Items = [.. p.Items, stranger] }, SessionMode.Exam, null, "A", _clock));
        Assert.Throws<SessionException.DuplicateQuestion>(() => ExamSession.Start(_exam, p with { Items = [.. p.Items, p.Items[0]] }, SessionMode.Exam, null, "A", _clock));
    }

    // ---------- Trả lời, đánh dấu, điều hướng ----------

    [Fact]
    public void Single_thay_đáp_án_multiple_bật_tắt_tắt_hết_là_chưa_trả_lời()
    {
        var s = Start();
        s.Select(Opt('A'));
        s.Select(Opt('B'));
        s.Select(Opt('B'));
        Assert.Equal([Opt('B')], s.Answers[QuestionId(0)]);
        s.Next();
        s.Select(Opt('A'));
        s.Select(Opt('C'));
        s.Select(Opt('A'));
        Assert.Equal([Opt('C')], s.Answers[QuestionId(1)]);
        s.Select(Opt('C'));
        Assert.False(s.Answers.ContainsKey(QuestionId(1)));
        Assert.Equal(2, s.UnansweredCount);
    }

    [Fact]
    public void Lựa_chọn_không_thuộc_câu_bị_từ_chối_xoá_đáp_án_đáp_án_theo_id_gốc()
    {
        var shuffled = ExamComposer.Compose(_exam, new CompositionOptions(QuestionSelection.All.Instance, false, true, 3));
        var s = ExamSession.Start(_exam, shuffled, SessionMode.Exam, null, "A", _clock);
        Rejects<SessionException.UnknownOption>(s, x => x.Select(Opt('Z')));
        var original = s.CurrentItem.OptionOrder[^1];
        s.Select(original);
        Assert.Equal([original], s.Answers[s.CurrentItem.QuestionId]);
        s.ClearAnswer();
        Assert.False(s.IsAnswered(s.CurrentItem.QuestionId));
    }

    [Fact]
    public void Đánh_dấu_bật_tắt_điều_hướng_ở_biên_đứng_yên_GoTo_ngoài_khoảng_bị_từ_chối()
    {
        var s = Start();
        s.ToggleFlag();
        Assert.Equal(1, s.FlaggedCount);
        s.ToggleFlag();
        Assert.Equal(0, s.FlaggedCount);
        s.Previous();
        Assert.Equal(0, s.CurrentIndex);
        s.GoTo(2);
        s.Next();
        Assert.Equal(2, s.CurrentIndex);
        Assert.Equal(3, Rejects<SessionException.IndexOutOfRange>(s, x => x.GoTo(3)).Index);
    }

    [Fact]
    public void Lệnh_sai_trạng_thái_ném_InvalidCommand_và_giữ_nguyên_phiên()
    {
        foreach (var mode in new[] { SessionMode.Exam, SessionMode.Practice })
        {
            var s = Start(mode);
            Rejects<SessionException.InvalidCommand>(s, x => x.Resume());
            Rejects<SessionException.InvalidCommand>(s, x => x.Submit());
            Rejects<SessionException.InvalidCommand>(s, x => x.ReturnToAttempt());
            s.Pause(PauseReason.User);
            foreach (var cmd in new Action<ExamSession>[]
            {
                x => x.Select(Opt('A')), x => x.ClearAnswer(), x => x.ToggleFlag(), x => x.Next(), x => x.Previous(), x => x.GoTo(0),
                x => x.OpenReview(), x => x.Pause(PauseReason.User),
            })
            {
                Rejects<SessionException.InvalidCommand>(s, cmd);
            }
        }
    }

    [Fact]
    public void Đích_của_các_chuyển_trạng_thái_hợp_lệ_quay_lại_tới_thẳng_một_câu_nộp_từ_rà_soát()
    {
        var s = Start();
        s.OpenReview();
        Assert.Equal(new SessionPhase.Reviewing(false), s.Phase);
        s.Pause(PauseReason.User);
        Assert.IsType<SessionPhase.Paused>(s.Phase);
        s.Resume();
        Assert.Equal(new SessionPhase.Reviewing(false), s.Phase);
        s.ReturnToAttempt(2);
        Assert.IsType<SessionPhase.InProgress>(s.Phase);
        Assert.Equal(2, s.CurrentIndex);
        s.OpenReview();
        s.Submit();
        Assert.IsType<SessionPhase.Submitted>(s.Phase);
        Assert.Equal(_clock.Wall, s.SubmittedAt);
    }

    // ---------- Kiểm tra đáp án ----------

    [Fact]
    public void Kiểm_tra_đáp_án_hiện_đúng_sai_và_giải_thích_rồi_khoá_câu_gọi_lại_cùng_kết_quả()
    {
        var s = Start(SessionMode.Practice);
        s.Select(Opt('A'));
        var check = s.CheckAnswer();
        Assert.Equal(QuestionOutcome.Incorrect, check.Outcome);
        Assert.Equal([Opt('B')], check.CorrectOptions);
        Assert.Equal("Giải thích 1", check.Explanation);
        var again = s.CheckAnswer();
        Assert.Equal(check.Outcome, again.Outcome);
        Rejects<SessionException.AnswerLocked>(s, x => x.Select(Opt('B')));
        Rejects<SessionException.AnswerLocked>(s, x => x.ClearAnswer());
        s.ToggleFlag();
    }

    [Fact]
    public void Không_kiểm_được_câu_chưa_trả_lời_chỉ_khi_đang_làm_không_có_ở_Thi()
    {
        var p = Start(SessionMode.Practice);
        Rejects<SessionException.NoAnswerToCheck>(p, x => x.CheckAnswer());
        p.Select(Opt('B'));
        p.OpenReview();
        Rejects<SessionException.InvalidCommand>(p, x => x.CheckAnswer());
        var e = Start();
        e.Select(Opt('B'));
        Assert.Equal(SessionMode.Exam, Rejects<SessionException.UnavailableInMode>(e, x => x.CheckAnswer()).Mode);
    }

    // ---------- Đồng hồ ----------

    [Fact]
    public void Tạm_dừng_không_trừ_giờ_Luyện_tập_cũng_dừng_đo_rà_soát_vẫn_tính_giờ()
    {
        var s = Start();
        _clock.Advance(60);
        s.Pause(PauseReason.User);
        _clock.Advance(500);
        Assert.Equal(60.0, s.Elapsed);
        Assert.False(s.IsClockRunning);
        s.Resume();
        _clock.Advance(30);
        s.OpenReview();
        _clock.Advance(30);
        Assert.Equal(120.0, s.Elapsed);
        var p = Start(SessionMode.Practice);
        _clock.Advance(10);
        p.Pause(PauseReason.User);
        _clock.Advance(100);
        p.Resume();
        _clock.Advance(5);
        Assert.Equal(15.0, p.Elapsed);
    }

    [Fact]
    public void Tạm_dừng_lâu_hơn_thời_hạn_không_gây_hết_giờ_và_không_phát_cảnh_báo()
    {
        var s = Start(minutes: 1);
        s.Pause(PauseReason.User);
        _clock.Advance(3_600);
        Assert.Empty(s.Tick());
        Assert.IsType<SessionPhase.Paused>(s.Phase);
    }

    [Fact]
    public void Máy_ngủ_tạm_dừng_giờ_ngủ_không_bị_trừ_thức_dậy_vẫn_tạm_dừng_ngủ_khi_rà_soát_quay_về_rà_soát()
    {
        var s = Start();
        _clock.Advance(10);
        s.Pause(PauseReason.SystemSleep);
        _clock.Advance(10_000);
        Assert.Equal(PauseReason.SystemSleep, s.PauseReason);
        Assert.IsType<SessionPhase.Paused>(s.Phase);
        Assert.Equal(10.0, s.Elapsed);
        s.Resume();
        Assert.Null(s.PauseReason);
        s.OpenReview();
        s.Pause(PauseReason.SystemSleep);
        s.Resume();
        Assert.Equal(new SessionPhase.Reviewing(false), s.Phase);
    }

    [Fact]
    public void Tick_mỗi_giây_phát_cảnh_báo_5_phút_1_phút_hết_giờ_mỗi_cái_đúng_một_lần()
    {
        var s = Start(minutes: 6);
        var events = new List<(int, SessionEvent)>();
        for (var second = 1; second <= 400; second++)
        {
            _clock.Advance(1);
            foreach (var e in s.Tick()) events.Add((second, e));
        }
        Assert.Equal([(60, new SessionEvent.Warning(5)), (300, new SessionEvent.Warning(1)), (360, SessionEvent.TimeUp.Instance)], events);
        Assert.Equal(360.0, s.Elapsed);
    }

    [Fact]
    public void Tick_thưa_nhảy_qua_mốc_vẫn_phát_đủ_theo_thứ_tự_đã_hết_giờ_chỉ_phát_TimeUp()
    {
        var a = Start(minutes: 10);
        _clock.Advance(9.5 * 60);
        Assert.Equal([new SessionEvent.Warning(5), new SessionEvent.Warning(1)], a.Tick());
        Assert.Empty(a.Tick());
        var b = Start(minutes: 10);
        _clock.Advance(11 * 60);
        Assert.Equal([SessionEvent.TimeUp.Instance], b.Tick());
        var c = Start(minutes: 10);
        _clock.Advance(6 * 60);
        Assert.Equal([new SessionEvent.Warning(5)], c.Tick());
        _clock.Advance(1);
        Assert.Empty(c.Tick());
        _clock.Advance(3 * 60);
        Assert.Equal([new SessionEvent.Warning(1)], c.Tick());
    }

    [Fact]
    public void Thời_hạn_ngắn_chỉ_cảnh_báo_các_mốc_nhỏ_hơn_thời_hạn()
    {
        var five = Start(minutes: 5);
        _clock.Advance(4.5 * 60);
        Assert.Equal([new SessionEvent.Warning(1)], five.Tick());
        var one = Start(minutes: 1);
        _clock.Advance(59);
        Assert.Empty(one.Tick());
    }

    [Fact]
    public void Tạm_dừng_không_làm_mất_hay_lặp_cảnh_báo()
    {
        var s = Start(minutes: 10);
        _clock.Advance(5 * 60 + 1);
        s.Pause(PauseReason.User);
        Assert.Equal([new SessionEvent.Warning(5)], s.Tick());
        _clock.Advance(600);
        s.Resume();
        Assert.Empty(s.Tick());
    }

    [Fact]
    public void Hết_giờ_rà_soát_khoá_không_sửa_đáp_án_không_quay_lại_không_tạm_dừng_rồi_nộp()
    {
        var s = Start(minutes: 1);
        _clock.Advance(61);
        Assert.Equal([SessionEvent.TimeUp.Instance], s.Tick());
        Assert.IsType<SessionPhase.TimeUp>(s.Phase);
        Rejects<SessionException.InvalidCommand>(s, x => x.Select(Opt('A')));
        Rejects<SessionException.InvalidCommand>(s, x => x.Pause(PauseReason.User));
        s.OpenReview();
        Assert.Equal(new SessionPhase.Reviewing(true), s.Phase);
        Rejects<SessionException.InvalidCommand>(s, x => x.ReturnToAttempt());
        Rejects<SessionException.InvalidCommand>(s, x => x.Pause(PauseReason.User));
        s.Submit();
        Assert.Equal(60.0, s.Elapsed);
    }

    [Fact]
    public void Hết_giờ_khi_đang_rà_soát_chưa_khoá_cũng_chuyển_TimeUp()
    {
        var s = Start(minutes: 1);
        s.OpenReview();
        _clock.Advance(70);
        Assert.Equal([SessionEvent.TimeUp.Instance], s.Tick());
        Assert.IsType<SessionPhase.TimeUp>(s.Phase);
    }

    [Fact]
    public void Lệnh_sau_thời_hạn_khi_tick_chưa_chạy_bị_từ_chối_với_phase_TimeUp_kể_cả_OpenReview()
    {
        var s = Start(minutes: 1);
        _clock.Advance(61);
        var error = Assert.Throws<SessionException.InvalidCommand>(() => s.Select(Opt('B')));
        Assert.IsType<SessionPhase.TimeUp>(error.Phase);
        Assert.Empty(s.Answers);
        var t = Start(minutes: 1);
        _clock.Advance(61);
        var review = Assert.Throws<SessionException.InvalidCommand>(() => t.OpenReview());
        Assert.Equal(SessionCommand.OpenReview, review.Command);
        Assert.IsType<SessionPhase.TimeUp>(review.Phase);
        Assert.Equal([SessionEvent.TimeUp.Instance], t.Tick());
        t.OpenReview();
        Assert.Equal(new SessionPhase.Reviewing(true), t.Phase);
    }

    [Fact]
    public void Cảnh_báo_phát_hiện_trong_lúc_chạy_lệnh_kể_cả_lệnh_bị_từ_chối_được_giữ_tới_tick_kế_tiếp()
    {
        var s = Start(minutes: 10);
        _clock.Advance(5 * 60 + 1);
        s.Next();
        _clock.Advance(4 * 60 + 1);
        Assert.Throws<SessionException.InvalidCommand>(() => s.Resume());
        Assert.Equal([new SessionEvent.Warning(5), new SessionEvent.Warning(1)], s.Tick());
    }

    [Fact]
    public void Luyện_tập_không_hết_giờ_sau_khi_nộp_tick_không_trả_sự_kiện_còn_chờ()
    {
        var p = Start(SessionMode.Practice);
        _clock.Advance(100_000);
        Assert.Empty(p.Tick());
        var s = Start(minutes: 10);
        _clock.Advance(5 * 60 + 1);
        s.OpenReview();
        s.Submit();
        Assert.Empty(s.Tick());
    }

    [Fact]
    public void Lùi_giờ_hệ_thống_không_đổi_thời_gian_đã_làm_mốc_ghi_lại_dùng_giờ_hệ_thống()
    {
        var s = Start();
        _clock.Advance(30);
        _clock.Wall = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(30.0, s.Elapsed);
        s.OpenReview();
        s.Submit();
        Assert.Equal(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), s.SubmittedAt);
    }

    [Fact]
    public void Đồng_hồ_không_đơn_điệu_thì_khoảng_đang_chạy_không_âm()
    {
        var s = Start();
        _clock.Uptime -= 100;
        Assert.Equal(0.0, s.Elapsed);
    }

    // ---------- Nộp, Làm lại, Luyện lại câu sai ----------

    [Fact]
    public void Nộp_ra_ScoreResult_đúng_như_Scorer_dừng_đồng_hồ()
    {
        var s = Start();
        s.Select(Opt('B'));
        s.OpenReview();
        _clock.Advance(5);
        s.Submit();
        var expected = Scorer.Score(_exam, s.Paper.QuestionIds, s.Answers.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<OptionId>)kv.Value));
        Assert.Equal(expected.Score1000, s.Result!.Score1000);
        Assert.Equal(expected.Correct, s.Result.Correct);
        Assert.Equal(expected.Outcomes, s.Result.Outcomes);
        Assert.False(s.IsClockRunning);
    }

    [Fact]
    public void Luyện_lại_câu_sai_theo_thứ_tự_phiên_không_xáo_null_khi_đúng_hết_hoặc_hideAnswers()
    {
        var s = Start(SessionMode.Practice);
        s.Select(Opt('B'));
        s.OpenReview();
        s.Submit();
        var options = s.PracticeIncorrectOptions(9)!;
        Assert.Equal(new QuestionSelection.Questions(s.Paper.QuestionIds.Skip(1).ToList()), options.Selection);
        Assert.False(options.ShuffleQuestions);
        Assert.False(options.ShuffleOptions);
        Assert.Equal(9UL, options.Seed);
        Assert.Null(Start().PracticeIncorrectOptions(1));
        var all = Start(SessionMode.Practice);
        all.Select(Opt('B'));
        all.Next();
        all.Select(Opt('A'));
        all.Select(Opt('C'));
        all.Next();
        all.Select(Opt('A'));
        all.OpenReview();
        all.Submit();
        Assert.Null(all.PracticeIncorrectOptions(1));
        var hidden = Start(e: _exam with { HideAnswers = true });
        hidden.OpenReview();
        hidden.Submit();
        Assert.Null(hidden.PracticeIncorrectOptions(1));
    }

    [Fact]
    public void Làm_lại_giữ_cách_chọn_câu_và_xáo_thay_seed_seed_cũ_tái_hiện_đúng_đề()
    {
        var options = new CompositionOptions(new QuestionSelection.Random(2), true, true, 42);
        var s = ExamSession.Start(_exam, ExamComposer.Compose(_exam, options), SessionMode.Exam, null, "A", _clock);
        Assert.Equal(options with { Seed = 7 }, s.RetakeOptions(7));
        var again = ExamComposer.Compose(_exam, s.RetakeOptions(42));
        Assert.Equal(s.Paper.QuestionIds, again.QuestionIds);
        Assert.Equal(s.Paper.Items.Select(i => string.Concat(i.OptionOrder)), again.Items.Select(i => string.Concat(i.OptionOrder)));
    }

    // ---------- Bảng lệnh × trạng thái (exam-session.md, mục Lệnh) ----------

    private static readonly (string Name, Action<ExamSession> Run)[] EveryCommand =
    [
        ("select", x => x.Select(Opt('A'))), ("clearAnswer", x => x.ClearAnswer()), ("toggleFlag", x => x.ToggleFlag()),
        ("goTo", x => x.GoTo(0)), ("next", x => x.Next()), ("previous", x => x.Previous()), ("pause", x => x.Pause(PauseReason.User)),
        ("resume", x => x.Resume()), ("openReview", x => x.OpenReview()), ("returnToAttempt", x => x.ReturnToAttempt()),
        ("submit", x => x.Submit()),
    ];

    private static void AssertAllowed(Func<ExamSession> make, IReadOnlySet<string> allowed)
    {
        foreach (var (name, run) in EveryCommand)
        {
            var session = make();
            var before = session.State;
            Exception? error = null;
            try
            {
                run(session);
            }
            catch (Exception e)
            {
                error = e;
            }
            if (allowed.Contains(name))
            {
                Assert.True(error is null, $"{name} phải hợp lệ ở {before.Phase}: {error}");
            }
            else
            {
                Assert.True(error is SessionException.InvalidCommand, $"{name} phải bị từ chối ở {before.Phase}");
                Assert.Equal(before, session.State);
            }
        }
    }

    [Fact]
    public void Rà_soát_chưa_khoá_chỉ_nhận_tạm_dừng_quay_lại_làm_bài_nộp() =>
        AssertAllowed(() => { var s = Start(); s.OpenReview(); return s; }, new HashSet<string> { "pause", "returnToAttempt", "submit" });

    [Fact]
    public void Hết_giờ_chỉ_nhận_mở_rà_soát() =>
        AssertAllowed(() => { var s = Start(minutes: 1); _clock.Advance(61); s.Tick(); return s; }, new HashSet<string> { "openReview" });

    [Fact]
    public void Rà_soát_khoá_chỉ_nhận_nộp() =>
        AssertAllowed(() => { var s = Start(minutes: 1); _clock.Advance(61); s.Tick(); s.OpenReview(); return s; }, new HashSet<string> { "submit" });

    [Fact]
    public void Sau_khi_nộp_mọi_lệnh_bị_từ_chối_kể_cả_Kiểm_tra_đáp_án()
    {
        AssertAllowed(() => { var s = Start(); s.OpenReview(); s.Submit(); return s; }, new HashSet<string>());
        var p = Start(SessionMode.Practice);
        p.OpenReview();
        p.Submit();
        Assert.Throws<SessionException.InvalidCommand>(() => p.CheckAnswer());
    }

    [Fact]
    public void Đang_làm_nhận_mọi_lệnh_trừ_tiếp_tục_quay_lại_làm_bài_nộp() =>
        AssertAllowed(Start, EveryCommand.Select(c => c.Name).Except(["resume", "returnToAttempt", "submit"]).ToHashSet());

    private ExamSession Start() => Start(SessionMode.Exam);
}
