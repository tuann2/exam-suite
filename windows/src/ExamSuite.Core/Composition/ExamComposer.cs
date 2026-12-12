using ExamSuite.Core.Model;

namespace ExamSuite.Core.Composition;

/// <summary>
/// SplitMix64 tự cài đặt (docs/product/scoring.md, mục "Bộ sinh số ngẫu nhiên và thứ tự tiêu thụ"); cùng chuỗi số với
/// <c>SeededGenerator</c> của bản macOS và Android (vector: fixtures/vectors/composer.json). Mọi phép tính modulo 2^64.
/// </summary>
public sealed class SeededGenerator(ulong seed)
{
    private const ulong Gamma = 0x9E3779B97F4A7C15UL;
    private const ulong Mix1 = 0xBF58476D1CE4E5B9UL;
    private const ulong Mix2 = 0x94D049BB133111EBUL;

    private ulong _state = seed;

    public ulong Next()
    {
        unchecked
        {
            _state += Gamma;
            var z = _state;
            z = (z ^ (z >> 30)) * Mix1;
            z = (z ^ (z >> 27)) * Mix2;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Số nguyên đều trong <c>0 ..&lt; bound</c> bằng rejection sampling: <c>threshold = 2^64 mod bound</c>.</summary>
    public long NextInt(long bound)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bound);
        var b = (ulong)bound;
        var threshold = unchecked(0UL - b) % b;
        while (true)
        {
            var r = Next();
            if (r >= threshold) return (long)(r % b);
        }
    }

    /// <summary>Fisher–Yates (Durstenfeld): <c>i</c> từ <c>Count - 1</c> xuống 1, <c>j = NextInt(i + 1)</c>. 0–1 phần tử không tiêu thụ số.</summary>
    public void Shuffle<T>(IList<T> items)
    {
        if (items.Count <= 1) return;
        for (var i = items.Count - 1; i >= 1; i--)
        {
            var j = (int)NextInt(i + 1);
            if (i != j) (items[i], items[j]) = (items[j], items[i]);
        }
    }
}

/// <summary>Cách chọn câu cho một phiên (màn Trước khi thi).</summary>
public abstract record QuestionSelection
{
    public sealed record All : QuestionSelection
    {
        public static readonly All Instance = new();
    }

    /// <summary>Chỉ các phần này, giữ thứ tự phần và câu trong file.</summary>
    public sealed record Sections(IReadOnlySet<Guid> Ids) : QuestionSelection
    {
        public bool Equals(Sections? other) => other is not null && Ids.SetEquals(other.Ids);

        public override int GetHashCode() => Ids.Count;
    }

    /// <summary>N câu ngẫu nhiên trên toàn đề.</summary>
    public sealed record Random(int Count) : QuestionSelection;

    /// <summary>"Luyện lại câu sai": đúng các câu này theo thứ tự truyền vào; trùng id giữ lần đầu.</summary>
    public sealed record Questions(IReadOnlyList<Guid> Ids) : QuestionSelection
    {
        public bool Equals(Questions? other) => other is not null && Ids.SequenceEqual(other.Ids);

        public override int GetHashCode() => Ids.Count;
    }
}

/// <summary>Tuỳ chọn tạo đề; cùng đề + cùng tuỳ chọn (kể cả seed 64 bit không dấu) ⇒ cùng <see cref="ExamPaper"/>.</summary>
public sealed record CompositionOptions(QuestionSelection Selection, bool ShuffleQuestions, bool ShuffleOptions, ulong Seed);

/// <summary>Một câu của đề đã tạo: phần gốc (chấm theo phần) và thứ tự <b>hiển thị</b> các id lựa chọn gốc.</summary>
public sealed record PaperItem(Guid QuestionId, Guid SectionId, IReadOnlyList<OptionId> OptionOrder);

public sealed record ExamPaper(Guid ExamId, CompositionOptions Options, IReadOnlyList<PaperItem> Items)
{
    public IReadOnlyList<Guid> QuestionIds => Items.Select(i => i.QuestionId).ToList();
}

public abstract class CompositionException(string message) : Exception(message)
{
    public sealed class NoQuestions() : CompositionException("lựa chọn ra 0 câu"); // l10n-ignore

    public sealed class CountOutOfRange(int requested, int available) : CompositionException($"N={requested} ngoài 1…{available}") // l10n-ignore
    {
        public int Requested { get; } = requested;
        public int Available { get; } = available;
    }

    public sealed class UnknownSection(Guid id) : CompositionException($"phần {id} không thuộc đề") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }

    public sealed class UnknownQuestion(Guid id) : CompositionException($"câu {id} không thuộc đề") // l10n-ignore
    {
        public Guid Id { get; } = id;
    }
}

/// <summary>
/// Chọn câu và xáo (scoring.md). Một <see cref="SeededGenerator"/> cho cả lần tạo, tiêu thụ theo thứ tự: (1) <c>Random</c>:
/// Fisher–Yates toàn bộ câu, lấy N câu đầu; (2) xáo câu; (3) xáo đáp án từng câu theo thứ tự cuối. Bước không bật không
/// tiêu thụ số. Đổi thứ tự này làm seed đã lưu ra đề khác (rủi ro cao).
/// </summary>
public static class ExamComposer
{
    public static ExamPaper Compose(Exam exam, CompositionOptions options)
    {
        var generator = new SeededGenerator(options.Seed);
        var picked = Select(exam, options.Selection, generator);
        if (picked.Count == 0) throw new CompositionException.NoQuestions();
        if (options.ShuffleQuestions) generator.Shuffle(picked);
        var items = new List<PaperItem>(picked.Count);
        foreach (var (question, sectionId) in picked)
        {
            var order = question.Options.Select(o => o.Id).ToList();
            if (options.ShuffleOptions) generator.Shuffle(order);
            items.Add(new PaperItem(question.Id, sectionId, order));
        }
        return new ExamPaper(exam.Id, options, items);
    }

    private static List<(Question Question, Guid SectionId)> Entries(IEnumerable<ExamSection> sections) =>
        sections.SelectMany(s => s.Questions.Select(q => (q, s.Id))).ToList();

    private static List<(Question Question, Guid SectionId)> Select(Exam exam, QuestionSelection selection, SeededGenerator generator)
    {
        switch (selection)
        {
            case QuestionSelection.Sections s:
                var known = exam.Sections.Select(x => x.Id).ToHashSet();
                // Báo id lạ nhỏ nhất theo chuỗi để lỗi ổn định (cùng bản macOS).
                var unknown = s.Ids.Where(id => !known.Contains(id)).Select(id => id.ToString()).Order(StringComparer.Ordinal).FirstOrDefault();
                if (unknown is not null) throw new CompositionException.UnknownSection(Guid.Parse(unknown));
                return Entries(exam.Sections.Where(x => s.Ids.Contains(x.Id)));
            case QuestionSelection.Random r:
                var all = Entries(exam.Sections);
                if (r.Count < 1 || r.Count > all.Count) throw new CompositionException.CountOutOfRange(r.Count, all.Count);
                generator.Shuffle(all);
                return all.Take(r.Count).ToList();
            case QuestionSelection.Questions q:
                var lookup = new Dictionary<Guid, (Question, Guid)>();
                foreach (var entry in Entries(exam.Sections)) lookup.TryAdd(entry.Question.Id, entry);
                var seen = new HashSet<Guid>();
                var result = new List<(Question, Guid)>();
                foreach (var id in q.Ids)
                {
                    if (!lookup.TryGetValue(id, out var entry)) throw new CompositionException.UnknownQuestion(id);
                    if (seen.Add(id)) result.Add(entry);
                }
                return result;
            default:
                return Entries(exam.Sections);
        }
    }
}
