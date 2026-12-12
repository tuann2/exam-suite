using ExamSuite.Core.Model;

namespace ExamSuite.Import;

/// <summary>Một câu đã tách từ file gốc, trước khi chuẩn hoá thành <see cref="Question"/>.</summary>
internal sealed class ParsedQuestion
{
    public Guid Id { get; } = Guid.NewGuid();
    public int? Number { get; set; }
    public int? Line { get; set; }
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public List<OptionId>? Answer { get; set; }
    public string? Explanation { get; set; }
    public string SectionTitle { get; set; } = "";
    public string? Image { get; set; }
    public MisplacedOption? MisplacedOptionLabel { get; set; }

    public ImportLocation Location => new(Number, Line);
}

/// <summary>Gom mục báo cáo; mỗi mã giữ chi tiết 1.000 mục đầu, phần còn lại gộp thành một mục tóm tắt.</summary>
internal sealed class ReportBuilder
{
    public const int DetailedEntryLimit = 1_000;

    private readonly List<ImportReportEntry> _entries = [];
    private readonly Dictionary<ImportIssueCode, int> _totals = [];
    private readonly List<(ImportIssueCode Code, int Count, ImportReportEntry First)> _omitted = [];
    private readonly Dictionary<ImportIssueCode, int> _omittedIndex = [];
    private readonly Dictionary<Guid, List<int>> _indicesByQuestion = [];

    public void Add(ImportIssueCode code, ImportLocation location, ImportIssueDetail detail, Guid? question = null)
    {
        var total = _totals.GetValueOrDefault(code) + 1;
        _totals[code] = total;
        var entry = new ImportReportEntry(code, location, question, detail);
        if (total > DetailedEntryLimit)
        {
            if (_omittedIndex.TryGetValue(code, out var idx))
            {
                var cur = _omitted[idx];
                _omitted[idx] = (cur.Code, cur.Count + 1, cur.First);
            }
            else
            {
                _omittedIndex[code] = _omitted.Count;
                _omitted.Add((code, 1, entry));
            }
            return;
        }
        if (question is { } qid)
        {
            if (!_indicesByQuestion.TryGetValue(qid, out var list)) _indicesByQuestion[qid] = list = [];
            list.Add(_entries.Count);
        }
        _entries.Add(entry);
    }

    public int Count(ImportIssueCode code) => _totals.GetValueOrDefault(code);

    public void Detach(Guid questionId)
    {
        if (_indicesByQuestion.Remove(questionId, out var indices))
        {
            foreach (var i in indices) _entries[i] = _entries[i] with { QuestionId = null };
        }
        for (var i = 0; i < _omitted.Count; i++)
        {
            if (_omitted[i].First.QuestionId == questionId)
            {
                var cur = _omitted[i];
                _omitted[i] = (cur.Code, cur.Count, cur.First with { QuestionId = null });
            }
        }
    }

    public ImportReport MakeReport()
    {
        var all = new List<ImportReportEntry>(_entries.Count + _omitted.Count);
        all.AddRange(_entries);
        foreach (var (code, count, first) in _omitted)
        {
            if (count == 1)
            {
                all.Add(first);
                continue;
            }
            all.Add(new ImportReportEntry(
                code, ImportLocation.StartOfFile, null,
                new ImportIssueDetail.Summary(code, count, DetailedEntryLimit),
                Occurrences: count, IsSummary: true));
        }
        return new ImportReport(all);
    }
}

/// <summary>Dựng các phần và câu của đề từ <see cref="ParsedQuestion"/> theo đúng quy tắc import.md.</summary>
internal sealed class ExamAssembler
{
    private readonly List<(Guid Id, string Title, List<Question> Questions)> _sections = [];
    private readonly Dictionary<string, int> _sectionIndex = new(StringComparer.Ordinal);

    public IReadOnlyList<ExamSection> Sections => _sections.Select(s => new ExamSection(s.Id, s.Title, s.Questions)).ToList();

    public bool IsEmpty => _sections.Count == 0;

    public void Add(ParsedQuestion parsed, ReportBuilder report)
    {
        if (parsed.Options.Count == 0)
        {
            report.Detach(parsed.Id);
            report.Add(ImportIssueCode.NoOptions, parsed.Location, new ImportIssueDetail.NoOptions(parsed.MisplacedOptionLabel));
            return;
        }
        var options = parsed.Options.Select((text, index) => new ExamOption(OptionId.At(index)!.Value, TextNormalizer.Clean(text))).ToList();
        var correct = parsed.Answer ?? [];
        var rawExplanation = parsed.Explanation is { } e ? TextNormalizer.Clean(e) : "";
        var question = new Question(
            Id: parsed.Id,
            Type: correct.Count >= 2 ? QuestionType.Multiple : QuestionType.Single,
            Text: TextNormalizer.Clean(parsed.Text),
            Image: parsed.Image,
            Options: options,
            Correct: correct,
            Explanation: rawExplanation.Length == 0 ? null : rawExplanation);
        var title = TextNormalizer.Clean(parsed.SectionTitle);
        if (_sectionIndex.TryGetValue(title, out var index))
        {
            _sections[index].Questions.Add(question);
        }
        else
        {
            _sectionIndex[title] = _sections.Count;
            _sections.Add((Guid.NewGuid(), title, [question]));
        }
    }
}

/// <summary>Đọc dòng đáp án <c>A</c>, <c>A,C</c>, <c>A C</c>, <c>AC</c>; null nếu rỗng hoặc có ký tự lạ.</summary>
internal static class AnswerParser
{
    public static List<OptionId>? Parse(string raw)
    {
        var letters = new List<OptionId>();
        foreach (var c in raw)
        {
            if (c == ',' || char.IsWhiteSpace(c)) continue;
            if (OptionId.Of(c.ToString()) is not { } id) return null;
            letters.Add(id);
        }
        return letters.Count == 0 ? null : letters;
    }
}
