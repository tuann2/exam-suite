using ExamSuite.Core.Model;

namespace ExamSuite.Core.Scoring;

public enum QuestionOutcome
{
    Correct,
    Incorrect,
    Unanswered,
}

public sealed record SectionScore(Guid SectionId, string Title, int Total, int Correct);

/// <summary>Kết quả chấm cả phiên; chỉ tạo bằng <see cref="Scorer.Score"/> (hoặc đọc lại từ payload đã kiểm).</summary>
public sealed record ScoreResult(
    int Total,
    int Correct,
    int Score1000,
    int Percent,
    int PassPercent,
    bool Passed,
    IReadOnlyList<SectionScore> Sections,
    IReadOnlyDictionary<Guid, QuestionOutcome> Outcomes,
    IReadOnlyList<Guid> QuestionIds)
{
    /// <summary>Câu sai hoặc chưa làm, theo thứ tự phiên ("Luyện lại câu sai").</summary>
    public IReadOnlyList<Guid> IncorrectOrUnansweredIds =>
        QuestionIds.Where(id => !Outcomes.TryGetValue(id, out var o) || o != QuestionOutcome.Correct).ToList();
}

public abstract class ScoringException(string message) : Exception(message)
{
    public sealed class UnknownQuestion(Guid id) : ScoringException($"câu {id} không có trong đề") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }

    public sealed class DuplicateQuestion(Guid id) : ScoringException($"câu {id} lặp trong phiên") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }
}

/// <summary>Chấm điểm theo docs/product/scoring.md (thẩm quyền); cùng kết quả với <c>Scorer</c> của bản macOS và Android.</summary>
public static class Scorer
{
    public static QuestionOutcome Outcome(Question question, IReadOnlySet<OptionId>? selected)
    {
        if (selected is null || selected.Count == 0) return QuestionOutcome.Unanswered;
        var optionIds = question.Options.Select(o => o.Id).ToHashSet();
        if (!selected.All(optionIds.Contains)) return QuestionOutcome.Incorrect;
        var correct = question.CorrectSet;
        var isCorrect = question.Type switch
        {
            QuestionType.Single => selected.Count == 1 && selected.SetEquals(correct),
            _ => selected.SetEquals(correct),
        };
        return isCorrect ? QuestionOutcome.Correct : QuestionOutcome.Incorrect;
    }

    /// <summary><c>total &lt;= 0 ? 0 : correct * 1000 / total</c>, chia lấy phần nguyên.</summary>
    public static int Score1000(int correct, int total) => total <= 0 ? 0 : correct * 1000 / total;

    /// <summary><c>total &lt;= 0 ? 0 : correct * 100 / total</c>, chỉ để hiển thị.</summary>
    public static int Percent(int correct, int total) => total <= 0 ? 0 : correct * 100 / total;

    public static bool IsPassed(int score1000, int passPercent) => score1000 >= passPercent * 10;

    /// <summary>
    /// Chấm cả phiên. Câu ngoài <paramref name="questionIds"/> bị bỏ qua. Kiểm theo thứ tự phiên, ném lỗi gặp đầu:
    /// <c>DuplicateQuestion</c>, <c>UnknownQuestion</c>. Id câu trùng trong đề (đề sai) thì lấy lần xuất hiện đầu.
    /// </summary>
    public static ScoreResult Score(Exam exam, IReadOnlyList<Guid> questionIds, IReadOnlyDictionary<Guid, IReadOnlySet<OptionId>> answers)
    {
        var index = new Dictionary<Guid, (Question Question, int Section)>();
        for (var s = 0; s < exam.Sections.Count; s++)
        {
            foreach (var q in exam.Sections[s].Questions) index.TryAdd(q.Id, (q, s));
        }
        var seen = new HashSet<Guid>();
        var outcomes = new Dictionary<Guid, QuestionOutcome>();
        var totals = new int[exam.Sections.Count];
        var corrects = new int[exam.Sections.Count];
        var correct = 0;
        foreach (var id in questionIds)
        {
            if (!seen.Add(id)) throw new ScoringException.DuplicateQuestion(id);
            if (!index.TryGetValue(id, out var entry)) throw new ScoringException.UnknownQuestion(id);
            var result = Outcome(entry.Question, answers.GetValueOrDefault(id));
            outcomes[id] = result;
            totals[entry.Section] += 1;
            if (result == QuestionOutcome.Correct)
            {
                correct += 1;
                corrects[entry.Section] += 1;
            }
        }
        var total = questionIds.Count;
        var s1000 = Score1000(correct, total);
        // Đề đã qua kiểm có passPercent 0–100; ép int để phép so sánh như bản macOS.
        var passPercent = (int)Math.Clamp(exam.PassPercent, int.MinValue, int.MaxValue);
        return new ScoreResult(
            Total: total,
            Correct: correct,
            Score1000: s1000,
            Percent: Percent(correct, total),
            PassPercent: passPercent,
            Passed: IsPassed(s1000, passPercent),
            Sections: exam.Sections.Select((section, s) => new SectionScore(section.Id, section.Title, totals[s], corrects[s])).ToList(),
            Outcomes: outcomes,
            QuestionIds: questionIds.ToList());
    }
}
