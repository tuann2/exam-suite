using ExamSuite.Core.Model;

namespace ExamSuite.Import;

/// <summary>
/// Lựa chọn không bắt đầu từ A (import.md, phương án 12): đánh lại A, B, C… theo vị trí và đổi chữ đáp án theo vị trí.
/// </summary>
internal static class OptionRelettering
{
    public static int StartOffset(IReadOnlyList<OptionId> labels) =>
        labels.Count == 0 || labels.Any(l => l.Index == 0) ? 0 : labels[0].Index;

    public static (List<OptionId> Letters, List<OptionId> Unmatched) Remap(IReadOnlyList<OptionId> answer, int offset, int optionCount)
    {
        OptionId? Mapped(OptionId letter)
        {
            var index = letter.Index - offset;
            return index >= 0 && index < optionCount ? OptionId.At(index) : null;
        }
        var used = new HashSet<OptionId>();
        foreach (var a in answer)
        {
            if (Mapped(a) is { } m) used.Add(m);
        }
        var nextFree = optionCount;
        var letters = new List<OptionId>(answer.Count);
        var unmatched = new List<OptionId>();
        foreach (var letter in answer)
        {
            if (Mapped(letter) is { } id)
            {
                letters.Add(id);
                continue;
            }
            unmatched.Add(letter);
            if (letter.Index >= optionCount && used.Add(letter))
            {
                letters.Add(letter);
                continue;
            }
            while (OptionId.At(nextFree) is { } candidate && used.Contains(candidate)) nextFree++;
            var placeholder = OptionId.At(nextFree) ?? letter;
            letters.Add(placeholder);
            used.Add(placeholder);
            nextFree++;
        }
        return (letters, unmatched);
    }

    public static OptionShift Apply(ParsedQuestion question, int offset, int? firstLine = null)
    {
        var count = question.Options.Count;
        var originalFirst = OptionId.At(offset)?.Letter.ToString() ?? "?";
        var originalLast = OptionId.At(offset + count - 1)?.Letter.ToString() ?? "?";
        var newLast = OptionId.At(Math.Max(count - 1, 0))?.Letter.ToString() ?? "?";
        IReadOnlyList<OptionId>? before = null;
        IReadOnlyList<OptionId>? after = null;
        IReadOnlyList<OptionId> unmatched = [];
        if (question.Answer is { } answer)
        {
            before = answer;
            var (letters, missing) = Remap(answer, offset, count);
            question.Answer = letters;
            after = letters;
            unmatched = missing;
        }
        return new OptionShift(originalFirst, originalLast, newLast, firstLine, before, after, unmatched);
    }
}
