using ExamSuite.Core.Attempt;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Review;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;

namespace ExamSuite.Core.Tests;

/// <summary>Phiên đã nộp cố định trên fixture <c>kien-thuc-chung</c>, dùng cho JSON mẫu payload và test Xem lại.</summary>
public static class AttemptSamples
{
    public static readonly Exam Exam = Repo.Exam("kien-thuc-chung");

    /// <summary>Luyện tập, xáo câu và đáp án, seed lớn hơn 2^63 (phải giữ đủ 64 bit); câu 1 đúng, câu 2 sai, đánh dấu câu 3.</summary>
    public static ExamSession Practice(FakeClock? clock = null)
    {
        clock ??= new FakeClock();
        var options = new CompositionOptions(QuestionSelection.All.Instance, true, true, 18_446_744_073_709_551_557UL);
        var s = ExamSession.Start(Exam, ExamComposer.Compose(Exam, options), SessionMode.Practice, null, "Nguyễn Văn A", clock);
        foreach (var id in s.CurrentQuestion.Correct) s.Select(id);
        s.CheckAnswer();
        s.Next();
        var wrong = s.CurrentQuestion.Options.Select(o => o.Id).First(id => !s.CurrentQuestion.CorrectSet.Contains(id));
        s.Select(wrong);
        s.Next();
        s.ToggleFlag();
        clock.Advance(125);
        s.OpenReview();
        s.Submit();
        return s;
    }

    public static AttemptPayload Payload(ExamSession? session = null)
    {
        session ??= Practice();
        return AttemptPayload.From(session, QuestionFingerprint.Fingerprints(session.Exam));
    }

    public static string Golden => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", "attempt-payload-v1.json"));
}

/// <summary>Payload lần thi riêng của Windows (QW6): JSON mẫu cố định, đọc lại, kiểm nhất quán như <c>AttemptRecord</c> bản macOS.</summary>
public class AttemptPayloadTests
{
    private static string Golden => AttemptSamples.Golden;

    [Fact]
    public void JSON_mẫu_cố_định_khoá_và_cách_ghi_không_đổi_ngầm() =>
        Assert.Equal(Golden, AttemptSamples.Payload().Encode());

    [Fact]
    public void Đọc_lại_JSON_mẫu_ra_đúng_payload_seed_giữ_đủ_64_bit()
    {
        var payload = AttemptPayload.Decode(Golden);
        Assert.Equal(Golden, payload.Encode());
        Assert.Equal(18_446_744_073_709_551_557UL, payload.Paper.Options.Seed);
        Assert.Contains("\"seed\":\"18446744073709551557\"", Golden, StringComparison.Ordinal);
    }

    [Fact]
    public void Chỉ_lưu_được_phiên_đã_nộp_thiếu_hay_sai_dạng_dấu_vân_tay_bị_từ_chối()
    {
        var s = AttemptSamples.Practice();
        var fps = QuestionFingerprint.Fingerprints(s.Exam);
        var first = s.Paper.QuestionIds[0];
        Assert.Throws<AttemptPayloadException.MissingFingerprint>(() => AttemptPayload.From(s, fps.Where(kv => kv.Key != first).ToDictionary()));
        Assert.Throws<AttemptPayloadException.InvalidFingerprint>(() => AttemptPayload.From(s, new Dictionary<Guid, string>(fps) { [first] = "ABC" }));
        var running = ExamSession.Start(s.Exam, s.Paper, SessionMode.Exam, null, "A", new FakeClock());
        Assert.Throws<AttemptPayloadException.SessionNotSubmitted>(() => AttemptPayload.From(running, fps));
    }

    [Fact]
    public void PayloadVersion_kiểm_trước_mọi_trường()
    {
        Assert.Equal(2, Assert.Throws<AttemptPayloadException.UnsupportedVersion>(() => AttemptPayload.Decode("{\"payloadVersion\":2,\"cấu trúc\":\"mới\"}")).Found);
        foreach (var bad in new[] { "{\"payloadVersion\":0}", "{\"mode\":\"exam\"}", "không phải JSON", "[1]" })
        {
            Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode(bad));
        }
    }

    [Theory]
    [InlineData("\"mode\":\"practice\"", "\"mode\":\"thi\"")]
    [InlineData("\"mode\":\"practice\",", "")]
    [InlineData("\"payloadVersion\":1,", "\"payloadVersion\":1,\"lạ\":1,")]
    [InlineData("\"seed\":\"18446744073709551557\"", "\"seed\":\"18446744073709551616\"")]
    [InlineData("\"seed\":\"18446744073709551557\"", "\"seed\":\"+18446744073709551557\"")]
    [InlineData("\"optionOrder\":[\"C\",\"A\",\"B\"]", "\"optionOrder\":[\"C\",\"A\",\"A\"]")]
    [InlineData("\"total\":5", "\"total\":\"5\"")]
    [InlineData("\"passed\":", "\"passed\":\"x\",\"_\":")]
    public void JSON_sai_kiểu_thiếu_khoá_khoá_lạ_mã_lặp_seed_sai_thì_Malformed(string old, string replacement)
    {
        Assert.Contains(old, Golden, StringComparison.Ordinal);
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode(Golden.Replace(old, replacement, StringComparison.Ordinal)));
    }

    [Fact]
    public void Khoá_UUID_trùng_khác_hoa_thường_thì_Malformed()
    {
        var answered = AttemptSamples.Payload().Answers.Keys.First().ToString();
        var old = $"\"{answered}\":";
        Assert.Contains(old, Golden, StringComparison.Ordinal);
        var bad = Golden.Replace(old, $"\"{answered.ToUpperInvariant()}\":[\"A\"],\"{answered}\":", StringComparison.Ordinal);
        Assert.Throws<AttemptPayloadException.Malformed>(() => AttemptPayload.Decode(bad));
    }

    [Fact]
    public void Mâu_thuẫn_giữa_đề_đã_tạo_đáp_án_kết_quả_và_dấu_vân_tay_thì_Inconsistent()
    {
        var p = AttemptSamples.Payload();
        var first = p.Paper.QuestionIds[0];
        IReadOnlySet<OptionId> Letters(string text) => text.Select(c => OptionId.Of(c.ToString())!.Value).ToHashSet();
        Dictionary<Guid, IReadOnlySet<OptionId>> With(Guid id, IReadOnlySet<OptionId> set) => new(p.Answers) { [id] = set };
        var cases = new[]
        {
            p with { TimeLimitMinutes = 30 },
            p with { Mode = SessionMode.Exam, TimeLimitMinutes = 30 },
            p with { CheckedQuestionIds = p.CheckedQuestionIds.Append(p.Paper.QuestionIds[^1]).ToHashSet() },
            p with { Answers = With(first, new HashSet<OptionId>()) },
            p with { Answers = With(p.Paper.QuestionIds[4], Letters("Z")) },
            p with { Flagged = p.Flagged.Append(Build.Id(5)).ToHashSet() },
            p with { Fingerprints = p.Fingerprints.Where(kv => kv.Key != first).ToDictionary() },
            p with { Result = p.Result with { Correct = p.Result.Correct + 1 } },
            p with { Result = p.Result with { Passed = !p.Result.Passed } },
            p with { Result = p.Result with { Outcomes = new Dictionary<Guid, QuestionOutcome>(p.Result.Outcomes) { [first] = QuestionOutcome.Unanswered } } },
            p with { Result = p.Result with { QuestionIds = p.Result.QuestionIds.Reverse().ToList() } },
        };
        for (var i = 0; i < cases.Length; i++)
        {
            Assert.True(cases[i].ConsistencyProblem() is not null, $"ca {i}");
            Assert.Throws<AttemptPayloadException.Inconsistent>(() => AttemptPayload.Decode(cases[i].Encode()));
        }
        Assert.Null(p.ConsistencyProblem());
    }

    [Fact]
    public void Phiên_Thi_lưu_thời_hạn_không_có_Kiểm_tra_đáp_án_đọc_lại_được()
    {
        var exam = AttemptSamples.Exam;
        var s = ExamSession.Start(exam, ExamComposer.Compose(exam, new CompositionOptions(new QuestionSelection.Random(3), false, false, 9)),
            SessionMode.Exam, 20, "B", new FakeClock());
        s.OpenReview();
        s.Submit();
        var payload = AttemptSamples.Payload(s);
        Assert.Equal(payload.Encode(), AttemptPayload.Decode(payload.Encode()).Encode());
        Assert.Equal(20, payload.TimeLimitMinutes);
    }
}

/// <summary>Luật Xem lại bài (exam-taking.md; phương án 4, 13, 18), một nơi cho màn Xem lại và PDF v1.1.</summary>
public class ReviewItemsTests
{
    private readonly AttemptPayload _payload = AttemptSamples.Payload();
    private readonly Exam _exam = AttemptSamples.Exam;

    private IReadOnlyList<Guid> Ids => _payload.Paper.QuestionIds;

    private Exam MapQuestions(Func<Question, Question?> map) =>
        _exam with { Sections = _exam.Sections.Select(s => s with { Questions = s.Questions.Select(map).OfType<Question>().ToList() }).ToList() };

    [Fact]
    public void Bộ_lọc_Đúng_Sai_Chưa_làm_chia_hết_các_câu_Đã_đánh_dấu_cắt_ngang()
    {
        var r = new ReviewItems(_payload, _exam);
        Assert.Equal([0], r.Indices(ReviewFilter.Correct));
        Assert.Equal([1], r.Indices(ReviewFilter.Incorrect));
        Assert.Equal([2, 3, 4], r.Indices(ReviewFilter.Unanswered));
        Assert.Equal([2], r.Indices(ReviewFilter.Flagged));
        Assert.Equal(5, r.Count(ReviewFilter.All));
        Assert.Equal([1, 2, 3, 4], r.Indices(ReviewLevel.IncorrectAndUnanswered));
        Assert.Empty(r.Indices(ReviewLevel.None));
    }

    [Fact]
    public void Câu_không_đổi_lựa_chọn_theo_thứ_tự_đã_hiện_Bạn_chọn_Đáp_án_đúng_giải_thích()
    {
        var d = new ReviewItems(_payload, _exam).Detail(1);
        Assert.Equal(QuestionChange.Unchanged, d.Change);
        Assert.Equal(_payload.Paper.Items[1].OptionOrder, d.Options.Select(o => o.OptionId).ToList());
        Assert.True(_payload.Answers[Ids[1]].SetEquals(d.Options.Where(o => o.IsSelected).Select(o => o.OptionId)));
        Assert.True(_exam.FindQuestion(Ids[1])!.CorrectSet.SetEquals(d.Options.Where(o => o.IsCorrectAnswer == true).Select(o => o.OptionId)));
        Assert.Equal(_exam.FindQuestion(Ids[1])!.Explanation, d.Explanation);
        Assert.Equal([0, 1, 2, 3], d.Options.Select(o => o.Position).ToList());
    }

    [Fact]
    public void Đề_hideAnswers_không_lộ_đáp_án_đúng_và_giải_thích_không_Luyện_lại_câu_sai()
    {
        var r = new ReviewItems(_payload, _exam with { HideAnswers = true });
        var d = r.Detail(1);
        Assert.All(d.Options, o => Assert.Null(o.IsCorrectAnswer));
        Assert.Contains(d.Options, o => o.IsSelected);
        Assert.Null(d.Explanation);
        Assert.Equal(QuestionOutcome.Incorrect, d.Outcome);
        Assert.Empty(r.PracticeIncorrectIds());
    }

    [Fact]
    public void Câu_đã_sửa_sau_lần_thi_lựa_chọn_hiện_tại_không_đánh_dấu_vẫn_hiện_giải_thích_hiện_tại()
    {
        var edited = MapQuestions(q => q.Id == Ids[1] ? q with { Text = q.Text + " (sửa)", Explanation = "Giải thích mới" } : q);
        var r = new ReviewItems(_payload, edited);
        Assert.Equal(QuestionChange.Edited, r.Changes[1]);
        var d = r.Detail(1);
        Assert.True(d.MarksHidden);
        Assert.Equal(edited.FindQuestion(Ids[1])!.Options.Select(o => o.Id).ToList(), d.Options.Select(o => o.OptionId).ToList());
        Assert.DoesNotContain(d.Options, o => o.IsSelected || o.IsCorrectAnswer is not null);
        Assert.Equal(QuestionOutcome.Incorrect, d.Outcome);
        Assert.Equal("Giải thích mới", d.Explanation);
        Assert.Null(new ReviewItems(_payload, edited with { HideAnswers = true }).Detail(1).Explanation);
    }

    [Fact]
    public void Dấu_vân_tay_đã_tính_được_dùng_thay_vì_tính_lại()
    {
        Assert.Equal(new ReviewItems(_payload, _exam).Changes, new ReviewItems(_payload, _exam, QuestionFingerprint.Fingerprints(_exam)).Changes);
        var r = new ReviewItems(_payload, _exam, new Dictionary<Guid, string> { [Ids[1]] = new string('0', 64) });
        Assert.Equal(QuestionChange.Edited, r.Changes[1]);
        Assert.Equal([QuestionChange.Unchanged], r.Changes.Where(c => c != QuestionChange.Edited).Distinct().ToList());
    }

    [Fact]
    public void Câu_đã_xoá_chỉ_còn_kết_quả_lúc_thi_Luyện_lại_câu_sai_chỉ_lấy_câu_còn_trong_đề()
    {
        var removed = MapQuestions(q => q.Id == Ids[3] ? null : q);
        var r = new ReviewItems(_payload, removed);
        var d = r.Detail(3);
        Assert.Equal(QuestionChange.Deleted, d.Change);
        Assert.Null(d.Text);
        Assert.Empty(d.Options);
        Assert.Null(r.Preview(3));
        Assert.Equal([Ids[1], Ids[2], Ids[4]], r.PracticeIncorrectIds());
        Assert.Equal(QuestionOutcome.Unanswered, d.Outcome);
    }

    [Theory]
    [InlineData('\u2028')]
    [InlineData('\u0085')]
    [InlineData('\r')]
    public void Dòng_xem_trước_tách_theo_mọi_ký_tự_xuống_dòng_như_Swift(char separator)
    {
        var changed = MapQuestions(q => q.Id == Ids[0] ? q with { Text = "Dòng một" + separator + "Dòng hai" } : q);
        Assert.Equal("Dòng một", new ReviewItems(_payload, changed).Preview(0));
    }
}
