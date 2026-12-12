using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExamSuite.Core.Model;

namespace ExamSuite.Import;

/// <summary>Chuyển file <c>.txt</c> thành đề theo docs/product/import.md, mục <c>.txt</c>.</summary>
internal static class TextImporter
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static ImportResult Convert(
        ReadOnlySpan<byte> data,
        string fileStem,
        ImportLimits limits,
        string sharedSectionTitle,
        ProgressReporter progress,
        CancellationToken ct)
    {
        if (data.Length > limits.TextBytes) throw new ImportException.TooLarge(ImportSizeLimit.Text, limits.TextBytes);
        var bytes = data;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) bytes = bytes[3..];
        if (bytes.IndexOf((byte)0) >= 0) throw new ImportException.NotUtf8();
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ImportException.NotUtf8();
        }

        var sectionTitle = TextNormalizer.Clean(fileStem).Length == 0 ? sharedSectionTitle : fileStem;
        var parser = new TextParser(sectionTitle);
        var lines = SplitLines(text);
        var total = Math.Max(lines.Count, 1);
        for (var i = 0; i < lines.Count; i++)
        {
            if (i % 500 == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report(ImportPhase.Converting, (double)i / total);
            }
            var (repaired, findings) = MojibakeRepair.Repair(lines[i]);
            parser.Consume(TextNormalizer.TrimWhitespace(repaired), i + 1, findings);
        }
        parser.Finish();
        ct.ThrowIfCancellationRequested();
        if (parser.Assembler.IsEmpty) throw new ImportException.NoQuestions(parser.Report.Count(ImportIssueCode.NoOptions));

        return new ImportResult(
            ExamId: Guid.NewGuid(),
            Sections: parser.Assembler.Sections,
            Media: new Dictionary<string, byte[]>(StringComparer.Ordinal),
            Report: parser.Report.MakeReport(),
            Suggestions: new ImportSuggestions(TextNormalizer.Clean(fileStem)),
            SourceFormat: ImportSourceFormat.Txt);
    }

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029')
            {
                lines.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                start = i + 1;
            }
        }
        lines.Add(text[start..]);
        return lines;
    }
}

internal sealed class TextParser(string sectionTitle)
{
    private enum State
    {
        Preamble,
        QuestionText,
        Options,
        Answer,
        Explanation,
    }

    public ExamAssembler Assembler { get; } = new();
    public ReportBuilder Report { get; } = new();

    private State _state = State.Preamble;
    private int? _preambleLine;
    private ParsedQuestion _question = new();
    private readonly List<string> _textLines = [];
    private readonly List<List<string>> _optionLines = [];
    private readonly List<string> _explanationLines = [];
    private int? _answerLine;
    private string _answerRaw = "";
    private bool _unrecognizedReported;
    private MojibakeRepair.Findings _mojibakeFindings = new();
    private int? _firstFixLine;
    private int? _firstSuspectLine;
    private readonly List<(string Line, int Number, MojibakeRepair.Findings Mojibake)> _pending = [];
    private int _optionStartOffset;
    private int? _firstOptionLine;

    public void Consume(string line, int lineNumber, MojibakeRepair.Findings? mojibake = null)
    {
        mojibake ??= new MojibakeRepair.Findings();
        if (Patterns.QuestionHead(line) is { } number)
        {
            if (_state == State.Preamble)
            {
                if (_preambleLine is { } pre)
                {
                    Report.Add(ImportIssueCode.TextBeforeFirstQuestion, new ImportLocation(Line: pre),
                        new ImportIssueDetail.TextBeforeFirstQuestion(pre, lineNumber - 1));
                }
            }
            else
            {
                FinishQuestion();
            }
            StartQuestion(number, lineNumber);
            return;
        }

        if (_state == State.Preamble)
        {
            if (line.Length > 0 && _preambleLine is null) _preambleLine = lineNumber;
            return;
        }
        _pending.Add((line, lineNumber, mojibake));
    }

    private void Process(string line, int lineNumber, MojibakeRepair.Findings mojibake)
    {
        if (mojibake.Fixed.Count > 0 && _firstFixLine is null) _firstFixLine = lineNumber;
        if (mojibake.Suspected.Count > 0 && _firstSuspectLine is null) _firstSuspectLine = lineNumber;
        _mojibakeFindings.AddRange(mojibake);

        if (Patterns.AnswerValue(line) is { } value && !(_state == State.Explanation && _answerLine is not null))
        {
            RecordAnswer(value, lineNumber);
            if (_state != State.Explanation) _state = State.Answer;
            return;
        }

        if (_state != State.Explanation && Patterns.ExplanationValue(line) is { } rest)
        {
            _state = State.Explanation;
            _explanationLines.Add(rest);
            return;
        }

        switch (_state)
        {
            case State.QuestionText or State.Options:
                if (Patterns.OptionLabel(line) is { } label)
                {
                    var expected = OptionId.At(_optionStartOffset + _optionLines.Count);
                    if (expected is { } exp && label.Letter == exp)
                    {
                        if (_optionLines.Count == 0) _firstOptionLine = lineNumber;
                        _optionLines.Add([label.Remainder]);
                        _state = State.Options;
                        return;
                    }
                    if (_state == State.QuestionText && _question.MisplacedOptionLabel is null)
                    {
                        _question.MisplacedOptionLabel = new MisplacedOption(label.Letter, lineNumber);
                    }
                    if (_state == State.Options)
                    {
                        var previous = OptionId.At(_optionStartOffset + _optionLines.Count - 1)!.Value;
                        Report.Add(ImportIssueCode.OptionLabelOutOfOrder, new ImportLocation(_question.Number, lineNumber),
                            new ImportIssueDetail.OptionLabelOutOfOrder(SourceUnit.Line, label.Letter, expected, previous), _question.Id);
                    }
                }
                if (_state == State.Options) _optionLines[^1].Add(line);
                else _textLines.Add(line);
                break;
            case State.Answer:
                if (line.Length > 0 && !_unrecognizedReported)
                {
                    _unrecognizedReported = true;
                    Report.Add(ImportIssueCode.UnrecognizedText, new ImportLocation(_question.Number, lineNumber),
                        new ImportIssueDetail.TextAfterAnswerLine(), _question.Id);
                }
                break;
            case State.Explanation:
                _explanationLines.Add(line);
                break;
        }
    }

    public void Finish()
    {
        if (_state == State.Preamble)
        {
            if (_preambleLine is { } pre)
            {
                Report.Add(ImportIssueCode.TextBeforeFirstQuestion, new ImportLocation(Line: pre),
                    new ImportIssueDetail.TextWithoutQuestions(pre));
            }
            return;
        }
        FinishQuestion();
    }

    private void StartQuestion(int number, int line)
    {
        _question = new ParsedQuestion { Number = number, Line = line, SectionTitle = sectionTitle };
        _textLines.Clear();
        _optionLines.Clear();
        _explanationLines.Clear();
        _answerLine = null;
        _answerRaw = "";
        _unrecognizedReported = false;
        _mojibakeFindings = new MojibakeRepair.Findings();
        _firstFixLine = null;
        _firstSuspectLine = null;
        _pending.Clear();
        _optionStartOffset = 0;
        _firstOptionLine = null;
        _state = State.QuestionText;
    }

    private static List<OptionId> OptionLabels(List<(string Line, int Number, MojibakeRepair.Findings Mojibake)> lines)
    {
        var labels = new List<OptionId>();
        foreach (var entry in lines)
        {
            if (Patterns.AnswerValue(entry.Line) is not null || Patterns.ExplanationValue(entry.Line) is not null) break;
            if (Patterns.OptionLabel(entry.Line) is { } label) labels.Add(label.Letter);
        }
        return labels;
    }

    private void RecordAnswer(string value, int lineNumber)
    {
        var location = new ImportLocation(_question.Number, lineNumber);
        if (_answerLine is { } first)
        {
            if (Patterns.Compact(value) != Patterns.Compact(_answerRaw))
            {
                Report.Add(ImportIssueCode.ConflictingAnswer, location,
                    new ImportIssueDetail.ConflictingAnswerLine(value, first), _question.Id);
            }
            return;
        }
        _answerLine = lineNumber;
        _answerRaw = value;
        if (AnswerParser.Parse(value) is { } letters) _question.Answer = letters;
        else Report.Add(ImportIssueCode.AnswerUnreadable, location, new ImportIssueDetail.UnreadableAnswer(value), _question.Id);
    }

    private void FinishQuestion()
    {
        var lines = _pending.ToList();
        _pending.Clear();
        _optionStartOffset = OptionRelettering.StartOffset(OptionLabels(lines));
        foreach (var entry in lines) Process(entry.Line, entry.Number, entry.Mojibake);

        _question.Text = TextNormalizer.MarkdownFromPlain(TextNormalizer.JoinLines(_textLines));
        _question.Options = _optionLines.Select(o => TextNormalizer.MarkdownFromPlain(TextNormalizer.JoinLines(o))).ToList();
        if (_optionStartOffset > 0 && _question.Options.Count > 0)
        {
            var shift = OptionRelettering.Apply(_question, _optionStartOffset, _firstOptionLine);
            Report.Add(ImportIssueCode.OptionLabelsShifted, new ImportLocation(_question.Number, _firstOptionLine),
                new ImportIssueDetail.OptionLabelsShifted(shift), _question.Id);
        }
        var explanation = TextNormalizer.JoinLines(_explanationLines);
        _question.Explanation = explanation.Length == 0 ? null : TextNormalizer.MarkdownFromPlain(explanation);
        if (_mojibakeFindings.Fixed.Count > 0)
        {
            Report.Add(ImportIssueCode.MojibakeFixed, new ImportLocation(_question.Number, _firstFixLine),
                new ImportIssueDetail.MojibakeFixed(MojibakeRepair.Summary(_mojibakeFindings.Fixed)), _question.Id);
        }
        if (_mojibakeFindings.Suspected.Count > 0)
        {
            Report.Add(ImportIssueCode.MojibakeSuspected, new ImportLocation(_question.Number, _firstSuspectLine),
                new ImportIssueDetail.MojibakeSuspected(MojibakeRepair.Summary(_mojibakeFindings.Suspected)), _question.Id);
        }
        if (_answerLine is null && _question.Options.Count > 0)
        {
            Report.Add(ImportIssueCode.MissingAnswer, _question.Location, new ImportIssueDetail.MissingAnswerLine(), _question.Id);
        }
        Assembler.Add(_question, Report);
    }
}

/// <summary>Mẫu dòng/đoạn dùng chung cho txt và docx (luôn dùng \A...\z và CultureInvariant).</summary>
internal static partial class Patterns
{
    [GeneratedRegex(@"\A(?:Q(\d{1,9}):|QUESTION[ \t\u00A0]+(\d{1,9}))\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuestionHeadRegex();

    [GeneratedRegex(@"\AQUESTION[ \t\u00A0]+(\d{1,9})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DocxQuestionHeadRegex();

    [GeneratedRegex(@"\AExam[ \t]+[A-Z]\z", RegexOptions.CultureInvariant)]
    private static partial Regex GroupHeadingRegex();

    [GeneratedRegex(@"\A([A-Z])[.)](?:\s+|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex OptionLabelRegex();

    [GeneratedRegex(@"\A(?:Correct[ \t]+)?Answer[ \t]*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnswerRegex();

    [GeneratedRegex(@"\AExplanation[ \t]*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExplanationRegex();

    public static int? QuestionHead(string line)
    {
        var m = QuestionHeadRegex().Match(line);
        if (!m.Success) return null;
        var digits = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static int? DocxQuestionHead(string plain)
    {
        var m = DocxQuestionHeadRegex().Match(plain);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static bool IsGroupHeading(string plain) => GroupHeadingRegex().IsMatch(plain);

    public static (OptionId Letter, string Remainder, int PrefixLength)? OptionLabel(string line)
    {
        var m = OptionLabelRegex().Match(line);
        if (!m.Success || OptionId.Of(m.Groups[1].Value) is not { } letter) return null;
        return (letter, TextNormalizer.TrimWhitespace(line[m.Length..]), m.Length);
    }

    public static string? AnswerValue(string line)
    {
        var m = AnswerRegex().Match(line);
        return m.Success ? TextNormalizer.TrimWhitespace(line[m.Length..]) : null;
    }

    public static string? ExplanationValue(string line)
    {
        var m = ExplanationRegex().Match(line);
        return m.Success ? TextNormalizer.TrimWhitespace(line[m.Length..]) : null;
    }

    public static string Compact(string s) => new(s.Where(c => c != ',' && !char.IsWhiteSpace(c)).ToArray());
}
