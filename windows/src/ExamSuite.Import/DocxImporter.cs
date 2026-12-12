using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;

namespace ExamSuite.Import;

/// <summary>Chuyển file <c>.docx</c> thành đề theo docs/product/import.md, mục <c>.docx</c>.</summary>
internal static class DocxImporter
{
    private const string MainDocumentType = "/officeDocument";
    private const string NumberingType = "/numbering";
    private const string DefaultMainDocument = "word/document.xml";

    public static ImportResult Convert(
        Stream stream,
        string fileStem,
        ImportLimits limits,
        string sharedSectionTitle,
        ProgressReporter progress,
        CancellationToken ct)
    {
        using var archive = new DocxArchive(stream, limits);
        ct.ThrowIfCancellationRequested();

        var mainPart = DefaultMainDocument;
        if (ReadRelationships("_rels/.rels", archive, limits, ct) is { } rootRels)
        {
            var main = rootRels.Values.FirstOrDefault(r => r.Type.EndsWith(MainDocumentType, StringComparison.Ordinal) && !r.IsExternal);
            if (main is not null && PackagePath.Resolve(main.Target, "") is { } resolved) mainPart = resolved;
        }
        var documentData = archive.ReadPart(mainPart, limits.XmlPartBytes, ct) ?? throw new ImportException.NotADocx();
        var documentRels = ReadRelationships(PackagePath.RelationshipsOf(mainPart), archive, limits, ct) ?? new Dictionary<string, Relationship>(StringComparer.Ordinal);

        var numbering = NumberingDefinitions.Empty;
        var numRel = documentRels.Values.FirstOrDefault(r => r.Type.EndsWith(NumberingType, StringComparison.Ordinal) && !r.IsExternal);
        if (numRel is not null && PackagePath.Resolve(numRel.Target, mainPart) is { } numPath && archive.ReadPart(numPath, limits.XmlPartBytes, ct) is { } numData)
        {
            var numHandler = new NumberingHandler();
            LimitedXmlParser.Parse(numData, numPath, limits.MaxXmlDepth, numHandler, ct);
            numbering = numHandler.Definitions;
        }
        progress.Report(ImportPhase.Reading, 0.1);

        var docHandler = new DocumentHandler();
        LimitedXmlParser.Parse(documentData, mainPart, limits.MaxXmlDepth, docHandler, ct);
        ct.ThrowIfCancellationRequested();
        progress.Report(ImportPhase.Converting, 0.5);

        var images = new ImageResolver(archive, documentRels, mainPart, limits, ct);
        var parser = new DocxParser(fileStem, numbering, images, sharedSectionTitle, ct);
        parser.NoteInvalidNumbering();
        var blocks = docHandler.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i % 200 == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report(ImportPhase.Converting, 0.5 + 0.5 * i / Math.Max(blocks.Count, 1));
            }
            parser.Consume(blocks[i]);
        }
        parser.Finish();
        ct.ThrowIfCancellationRequested();
        if (parser.Assembler.IsEmpty) throw new ImportException.NoQuestions(parser.Report.Count(ImportIssueCode.NoOptions));

        return new ImportResult(
            ExamId: Guid.NewGuid(),
            Sections: parser.Assembler.Sections,
            Media: parser.Images.Media,
            Report: parser.Report.MakeReport(),
            Suggestions: parser.Suggestions,
            SourceFormat: ImportSourceFormat.Docx);
    }

    private static Dictionary<string, Relationship>? ReadRelationships(string path, DocxArchive archive, ImportLimits limits, CancellationToken ct)
    {
        if (archive.ReadPart(path, limits.XmlPartBytes, ct) is not { } data) return null;
        var handler = new RelationshipsHandler();
        LimitedXmlParser.Parse(data, path, limits.MaxXmlDepth, handler, ct);
        return handler.Relationships;
    }
}

internal sealed class ImageResolver(DocxArchive archive, Dictionary<string, Relationship> relationships, string mainPart, ImportLimits limits, CancellationToken ct)
{
    public abstract record Outcome
    {
        public sealed record Image(string Path) : Outcome;
        public sealed record Dropped(ImportIssueCode Code, ImportIssueDetail Detail) : Outcome;
    }

    private const string MediaDirectory = "word/media/";
    private readonly Dictionary<string, Outcome> _cache = new(StringComparer.Ordinal);

    public Dictionary<string, byte[]> Media { get; } = new(StringComparer.Ordinal);

    public Outcome Resolve(string relationshipId)
    {
        if (_cache.TryGetValue(relationshipId, out var cached)) return cached;
        var outcome = Load(relationshipId);
        _cache[relationshipId] = outcome;
        return outcome;
    }

    private Outcome Load(string relationshipId)
    {
        if (!relationships.TryGetValue(relationshipId, out var rel) || rel.IsExternal || PackagePath.Resolve(rel.Target, mainPart) is not { } path)
            return new Outcome.Dropped(ImportIssueCode.ImageNotFound, new ImportIssueDetail.ExternalImage());
        if (!path.StartsWith(MediaDirectory, StringComparison.Ordinal))
            return new Outcome.Dropped(ImportIssueCode.ImageNotFound, new ImportIssueDetail.ImageOutsideMediaFolder());
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (!MediaNaming.AllowedExtensions.Contains(ext))
            return new Outcome.Dropped(ImportIssueCode.UnsupportedImageFormat, new ImportIssueDetail.UnsupportedImageFormat(ext.Length == 0 ? null : ext));
        byte[]? data;
        try
        {
            data = archive.ReadPart(path, limits.MediaEntryBytes, ct);
        }
        catch (ImportException.TooLarge e) when (e.What is ImportSizeLimit.DocxPart)
        {
            return new Outcome.Dropped(ImportIssueCode.ImageTooLarge, new ImportIssueDetail.ImageTooLarge(Path.GetFileName(path)));
        }
        if (data is null) return new Outcome.Dropped(ImportIssueCode.ImageNotFound, new ImportIssueDetail.MissingImage(Path.GetFileName(path)));
        var mediaPath = MediaNaming.PathFor(data, ext);
        Media[mediaPath] = data;
        return new Outcome.Image(mediaPath);
    }
}

internal sealed class FieldBuilder
{
    public enum Separator { Paragraph, Line }
    private sealed record Piece(Separator Sep, bool IsListItem, string Marker, IReadOnlyList<DocxRun> Runs);

    private readonly List<Piece> _pieces = [];

    public void Append(IReadOnlyList<DocxRun> runs, string marker = "", bool isListItem = false, Separator separator = Separator.Paragraph)
    {
        if (runs.All(r => TextNormalizer.IsBlank(r.Text))) return;
        if (isListItem && _pieces.Count > 0 && _pieces[^1].IsListItem) separator = Separator.Line;
        _pieces.Add(new Piece(separator, isListItem, marker, runs));
    }

    public string Render()
    {
        var plain = Joined(p => string.Concat(p.Runs.Select(r => r.Text)));
        var escape = TextNormalizer.NeedsMarkdownEscaping(plain);
        return Joined(p => RenderRuns(p.Runs, escape));
    }

    private string Joined(Func<Piece, string> body)
    {
        var o = new StringBuilder();
        for (var i = 0; i < _pieces.Count; i++)
        {
            if (i > 0) o.Append(_pieces[i].Sep == Separator.Line ? "\n" : "\n\n");
            o.Append(_pieces[i].Marker);
            o.Append(TextNormalizer.TrimWhitespace(body(_pieces[i])));
        }
        return o.ToString();
    }

    private static string RenderRuns(IReadOnlyList<DocxRun> runs, bool escape)
    {
        var merged = DocxParser.MergeRuns(runs);
        var texts = merged.Select(r => escape ? TextNormalizer.EscapeMarkdown(r.Text) : r.Text).ToList();
        var o = new StringBuilder();
        for (var i = 0; i < merged.Count; i++)
        {
            var run = merged[i];
            var text = texts[i];
            var delim = (run.Bold ? "**" : "") + (run.Italic ? "*" : "");
            var core = TextNormalizer.TrimWhitespace(text);
            if (delim.Length == 0 || core.Length == 0)
            {
                o.Append(text);
                continue;
            }
            var leadLen = 0;
            while (leadLen < text.Length && char.IsWhiteSpace(text[leadLen])) leadLen++;
            var trailStart = text.Length;
            while (trailStart > leadLen && char.IsWhiteSpace(text[trailStart - 1])) trailStart--;
            var leading = text[..leadLen];
            var trailing = text[trailStart..];

            char? before = leading.Length > 0 ? leading[^1] : (o.Length > 0 ? o[^1] : null);
            char? after = trailing.Length > 0 ? trailing[0] : texts.Skip(i + 1).FirstOrDefault(t => t.Length > 0)?[0];
            var outLead = "";
            var outTrail = "";
            if (before is { } b && IsWordChar(b) && core.Length > 0 && IsPunct(core[0]))
            {
                var k = 0;
                while (k < core.Length && IsPunct(core[k])) k++;
                outLead = core[..k];
                core = core[k..];
            }
            if (after is { } a && IsWordChar(a) && core.Length > 0 && IsPunct(core[^1]))
            {
                var k = core.Length;
                while (k > 0 && IsPunct(core[k - 1])) k--;
                outTrail = core[k..];
                core = core[..k];
            }
            o.Append(leading).Append(outLead);
            if (core.Length > 0) o.Append(delim).Append(core).Append(delim);
            o.Append(outTrail).Append(trailing);
        }
        return o.ToString();
    }

    private static bool IsPunct(char c) => char.IsPunctuation(c) || char.IsSymbol(c);
    private static bool IsWordChar(char c) => !char.IsWhiteSpace(c) && !IsPunct(c);
}

internal sealed class DocxParser(string fileStem, NumberingDefinitions numbering, ImageResolver images, string sharedSectionTitle, CancellationToken ct)
{
    private enum State { Header, QuestionText, Options, Answer, Explanation }
    private sealed record ListItem(bool IsOption, string Marker);
    private sealed record Unit(
        IReadOnlyList<DocxRun> Runs,
        string Plain,
        int LeadingWhitespace,
        bool IsTable,
        bool ContinuesParagraph,
        ListItem? List,
        IReadOnlyList<string> Images);

    public ImageResolver Images { get; } = images;
    public ExamAssembler Assembler { get; } = new();
    public ReportBuilder Report { get; } = new();

    private string? _title;
    private bool _titleDecided;
    private string? _code;
    private int? _passPercent;
    private int? _timeLimit;
    private string? _groupTitle;

    private State _state = State.Header;
    private ParsedQuestion _question = new();
    private string? _questionGroup;
    private string? _sectionValue;
    private FieldBuilder _text = new();
    private readonly List<FieldBuilder> _options = [];
    private FieldBuilder _explanation = new();
    private string? _answerRaw;
    private bool _unrecognizedReported;
    private MojibakeRepair.Findings _headerFixes = new();
    private MojibakeRepair.Findings _questionFixes = new();
    private readonly List<(Unit Unit, MojibakeRepair.Findings Fixes)> _pending = [];
    private int _optionStartOffset;
    private bool _textLabelOptions = true;
    private int _unitCount;
    private readonly Dictionary<int, Dictionary<int, int>> _counters = [];

    public ImportSuggestions Suggestions
    {
        get
        {
            var fallback = TextNormalizer.Clean(fileStem);
            var cleanTitle = _title is { } t ? TextNormalizer.Clean(t) : "";
            return new ImportSuggestions(cleanTitle.Length == 0 ? fallback : cleanTitle, _code, _passPercent, _timeLimit);
        }
    }

    public void NoteInvalidNumbering()
    {
        if (numbering.InvalidStartCount > 0)
            Report.Add(ImportIssueCode.InvalidNumbering, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidNumbering(numbering.InvalidStartCount));
    }

    public void Consume(DocxBlock block)
    {
        switch (block.Content)
        {
            case DocxBlockContent.Table t:
            {
                var raw = string.Join("\n", t.Rows.Select(r => string.Join(" | ", r)));
                var (repaired, fixes) = MojibakeRepair.Repair(raw);
                var unit = new Unit([new DocxRun(repaired, false, false)], TextNormalizer.TrimWhitespace(repaired), 0, true, false, null, block.ImageRelationshipIds);
                Ingest(unit, fixes);
                break;
            }
            case DocxBlockContent.Paragraph p:
            {
                var list = p.NumId is { } nid ? MakeListItem(nid, p.Ilvl) : null;
                for (var i = 0; i < p.Lines.Count; i++)
                {
                    var fixes = new MojibakeRepair.Findings();
                    var runs = new List<DocxRun>();
                    foreach (var run in MergeRuns(p.Lines[i]))
                    {
                        var (repaired, f) = MojibakeRepair.Repair(run.Text);
                        fixes.AddRange(f);
                        runs.Add(new DocxRun(repaired, run.Bold, run.Italic));
                    }
                    var raw = string.Concat(runs.Select(r => r.Text));
                    var leading = 0;
                    while (leading < raw.Length && char.IsWhiteSpace(raw[leading])) leading++;
                    var unit = new Unit(runs, TextNormalizer.TrimWhitespace(raw), leading, false, i > 0, i == 0 ? list : null,
                        i == 0 ? block.ImageRelationshipIds : []);
                    Ingest(unit, fixes);
                }
                break;
            }
        }
    }

    private void Ingest(Unit unit, MojibakeRepair.Findings fixes)
    {
        var isHead = !unit.IsTable && unit.List is null && Patterns.DocxQuestionHead(unit.Plain) is not null;
        if (_state == State.Header || isHead)
        {
            ConsumeUnit(unit);
            RecordMojibake(fixes);
        }
        else
        {
            _pending.Add((unit, fixes));
        }
    }

    private static List<OptionId> OptionLabels(List<(Unit Unit, MojibakeRepair.Findings Fixes)> units)
    {
        var labels = new List<OptionId>();
        foreach (var (unit, _) in units)
        {
            if (unit.IsTable) continue;
            if (unit.List?.IsOption == true) return [];
            if (DocxLabels.Parse(unit.Plain) is not null) break;
            if (Patterns.OptionLabel(unit.Plain) is { } label) labels.Add(label.Letter);
        }
        return labels;
    }

    public static List<DocxRun> MergeRuns(IReadOnlyList<DocxRun> runs)
    {
        var merged = new List<DocxRun>(runs.Count);
        foreach (var run in runs)
        {
            if (merged.Count > 0 && merged[^1].Bold == run.Bold && merged[^1].Italic == run.Italic)
                merged[^1] = merged[^1] with { Text = merged[^1].Text + run.Text };
            else merged.Add(run);
        }
        return merged;
    }

    private void RecordMojibake(MojibakeRepair.Findings fixes)
    {
        if (fixes.IsEmpty) return;
        if (_state == State.Header) _headerFixes.AddRange(fixes);
        else _questionFixes.AddRange(fixes);
    }

    private void ReportMojibake(MojibakeRepair.Findings findings, ImportLocation location, Guid? questionId)
    {
        if (findings.Fixed.Count > 0)
            Report.Add(ImportIssueCode.MojibakeFixed, location, new ImportIssueDetail.MojibakeFixed(MojibakeRepair.Summary(findings.Fixed)), questionId);
        if (findings.Suspected.Count > 0)
            Report.Add(ImportIssueCode.MojibakeSuspected, location, new ImportIssueDetail.MojibakeSuspected(MojibakeRepair.Summary(findings.Suspected)), questionId);
    }

    private ListItem MakeListItem(int numId, int ilvl)
    {
        var level = numbering.GetLevel(numId, ilvl);
        if (!_counters.TryGetValue(numId, out var levels)) _counters[numId] = levels = [];
        var number = levels.TryGetValue(ilvl, out var cur) ? (cur < int.MaxValue ? cur + 1 : cur) : (level?.Start ?? 1);
        levels[ilvl] = number;
        foreach (var deeper in levels.Keys.Where(k => k > ilvl).ToList()) levels.Remove(deeper);

        var format = level?.Format ?? "bullet";
        var indent = new string(' ', Math.Clamp(ilvl, 0, 8) * 2);
        var marker = format switch
        {
            "bullet" => indent + "- ",
            "none" => indent,
            _ => indent + number.ToString(CultureInfo.InvariantCulture) + ". ",
        };
        return new ListItem(format == "upperLetter" && ilvl == 0, marker);
    }

    private ImportLocation CurrentLocation => _state == State.Header ? ImportLocation.StartOfFile : _question.Location;
    private Guid? CurrentQuestionId => _state == State.Header ? null : _question.Id;

    private void ConsumeUnit(Unit unit)
    {
        if (++_unitCount % 256 == 0) ct.ThrowIfCancellationRequested();
        if (unit.IsTable) Report.Add(ImportIssueCode.TableConverted, CurrentLocation, new ImportIssueDetail.TableConverted(), CurrentQuestionId);

        if (!unit.IsTable && unit.List is null && Patterns.DocxQuestionHead(unit.Plain) is { } number)
        {
            if (_state != State.Header) FinishQuestion();
            StartQuestion(number);
            PlaceImages(unit.Images, inQuestionText: true);
            return;
        }

        if (!unit.IsTable && unit.List is null && _state != State.QuestionText && Patterns.IsGroupHeading(unit.Plain))
        {
            _groupTitle = unit.Plain;
            PlaceImages(unit.Images, inQuestionText: false);
            return;
        }

        if (_state == State.Header)
        {
            if (!unit.IsTable) ReadHeader(unit.Plain);
            PlaceImages(unit.Images, inQuestionText: false);
            return;
        }

        if (!unit.IsTable && DocxLabels.Parse(unit.Plain) is { } parsedLabels && ApplyLabels(parsedLabels.Labels))
        {
            if (_state == State.Explanation && parsedLabels.RemainderOffset < unit.Plain.Length)
                _explanation.Append(DropChars(unit.LeadingWhitespace + parsedLabels.RemainderOffset, unit.Runs));
            PlaceImages(unit.Images, inQuestionText: false);
            return;
        }

        switch (_state)
        {
            case State.QuestionText or State.Options:
            {
                var expected = OptionId.At(_optionStartOffset + _options.Count);
                var textLabel = unit.IsTable || !_textLabelOptions ? null : Patterns.OptionLabel(unit.Plain);
                if (unit.List?.IsOption == true)
                {
                    if (_options.Count < 26)
                    {
                        StartOption(unit.Runs);
                        PlaceImages(unit.Images, inQuestionText: false);
                        return;
                    }
                    Report.Add(ImportIssueCode.TooManyOptions, CurrentLocation, new ImportIssueDetail.TooManyListOptions(), CurrentQuestionId);
                }
                else if (textLabel is { } tl && expected is { } exp && tl.Letter == exp)
                {
                    StartOption(DropChars(unit.LeadingWhitespace + tl.PrefixLength, unit.Runs));
                    PlaceImages(unit.Images, inQuestionText: false);
                    return;
                }
                else if (textLabel is { } tl2 && _state == State.QuestionText)
                {
                    _question.MisplacedOptionLabel ??= new MisplacedOption(tl2.Letter, null);
                }
                else if (textLabel is { } tl3 && _state == State.Options)
                {
                    var prev = OptionId.At(_optionStartOffset + _options.Count - 1)!.Value;
                    Report.Add(ImportIssueCode.OptionLabelOutOfOrder, CurrentLocation,
                        new ImportIssueDetail.OptionLabelOutOfOrder(SourceUnit.Paragraph, tl3.Letter, expected, prev), CurrentQuestionId);
                }
                if (_state == State.Options)
                {
                    _options[^1].Append(unit.Runs, unit.List?.Marker ?? "", unit.List is not null, FieldBuilder.Separator.Line);
                    PlaceImages(unit.Images, inQuestionText: false);
                }
                else
                {
                    _text.Append(unit.Runs, unit.List?.Marker ?? "", unit.List is not null,
                        unit.ContinuesParagraph ? FieldBuilder.Separator.Line : FieldBuilder.Separator.Paragraph);
                    PlaceImages(unit.Images, inQuestionText: true);
                }
                break;
            }
            case State.Answer:
                if (unit.Plain.Length > 0 && !_unrecognizedReported)
                {
                    _unrecognizedReported = true;
                    Report.Add(ImportIssueCode.UnrecognizedText, CurrentLocation, new ImportIssueDetail.TextAfterAnswerParagraph(), CurrentQuestionId);
                }
                PlaceImages(unit.Images, inQuestionText: false);
                break;
            case State.Explanation:
                _explanation.Append(unit.Runs, unit.List?.Marker ?? "", unit.List is not null,
                    unit.ContinuesParagraph ? FieldBuilder.Separator.Line : FieldBuilder.Separator.Paragraph);
                PlaceImages(unit.Images, inQuestionText: false);
                break;
        }
    }

    public void Finish()
    {
        if (_state == State.Header)
        {
            ReportMojibake(_headerFixes, ImportLocation.StartOfFile, null);
            _headerFixes = new MojibakeRepair.Findings();
        }
        else FinishQuestion();
    }

    private void StartQuestion(int number)
    {
        if (_state == State.Header)
        {
            ReportMojibake(_headerFixes, ImportLocation.StartOfFile, null);
            _headerFixes = new MojibakeRepair.Findings();
        }
        _question = new ParsedQuestion { Number = number };
        _questionGroup = _groupTitle;
        _sectionValue = null;
        _text = new FieldBuilder();
        _options.Clear();
        _explanation = new FieldBuilder();
        _answerRaw = null;
        _unrecognizedReported = false;
        _questionFixes = new MojibakeRepair.Findings();
        _pending.Clear();
        _optionStartOffset = 0;
        _textLabelOptions = true;
        _state = State.QuestionText;
    }

    private void StartOption(IReadOnlyList<DocxRun> runs)
    {
        var field = new FieldBuilder();
        field.Append(runs);
        _options.Add(field);
        _state = State.Options;
    }

    private void FinishQuestion()
    {
        var units = _pending.ToList();
        _pending.Clear();
        _textLabelOptions = !units.Any(u => u.Unit.List?.IsOption == true);
        _optionStartOffset = OptionRelettering.StartOffset(OptionLabels(units));
        foreach (var (unit, fixes) in units)
        {
            ConsumeUnit(unit);
            RecordMojibake(fixes);
        }

        _question.Text = _text.Render();
        _question.Options = _options.Select(o => o.Render()).ToList();
        if (_optionStartOffset > 0 && _question.Options.Count > 0)
        {
            var shift = OptionRelettering.Apply(_question, _optionStartOffset);
            Report.Add(ImportIssueCode.OptionLabelsShifted, _question.Location, new ImportIssueDetail.OptionLabelsShifted(shift), _question.Id);
        }
        var exp = _explanation.Render();
        _question.Explanation = exp.Length == 0 ? null : exp;
        _question.SectionTitle = _sectionValue is { Length: > 0 } sv && !string.Equals(sv, "(none)", StringComparison.OrdinalIgnoreCase)
            ? sv
            : _questionGroup ?? sharedSectionTitle;
        ReportMojibake(_questionFixes, _question.Location, _question.Id);
        if (_answerRaw is null && _question.Options.Count > 0)
            Report.Add(ImportIssueCode.MissingAnswer, _question.Location, new ImportIssueDetail.MissingAnswerLine(), _question.Id);
        Assembler.Add(_question, Report);
    }

    private bool ApplyLabels(IReadOnlyList<DocxLabels.Label> labels)
    {
        if (_state == State.Explanation && _answerRaw is not null)
        {
            foreach (var l in labels)
            {
                if (l is DocxLabels.Label.Answer a && Patterns.Compact(a.Value) != Patterns.Compact(_answerRaw)) return false;
            }
        }
        foreach (var l in labels)
        {
            switch (l)
            {
                case DocxLabels.Label.Answer a:
                    RecordAnswer(a.Value);
                    if (_state is State.QuestionText or State.Options) _state = State.Answer;
                    break;
                case DocxLabels.Label.Section s:
                    _sectionValue ??= TextNormalizer.TrimWhitespace(s.Value);
                    if (_state is State.QuestionText or State.Options) _state = State.Answer;
                    break;
                case DocxLabels.Label.Explanation:
                    _state = State.Explanation;
                    break;
            }
        }
        return true;
    }

    private void RecordAnswer(string value)
    {
        if (_answerRaw is not null)
        {
            if (Patterns.Compact(value) != Patterns.Compact(_answerRaw))
                Report.Add(ImportIssueCode.ConflictingAnswer, _question.Location, new ImportIssueDetail.ConflictingAnswer(value, _answerRaw), _question.Id);
            return;
        }
        _answerRaw = value;
        if (AnswerParser.Parse(value) is { } letters) _question.Answer = letters;
        else Report.Add(ImportIssueCode.AnswerUnreadable, _question.Location, new ImportIssueDetail.UnreadableAnswer(value), _question.Id);
    }

    private void ReadHeader(string plain)
    {
        if (plain.Length == 0) return;
        var header = HeaderFields.Parse(plain);
        if (!_titleDecided)
        {
            _titleDecided = true;
            if (!header.HasLabel) _title = plain;
        }
        if (header.Number is { } number)
        {
            if (ExamValidator.IsValidCode(number)) _code ??= number;
            else Report.Add(ImportIssueCode.InvalidCode, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidDocxCode(number));
        }
        if (header.PassingScore is { } rawScore)
        {
            if (HeaderFields.BoundedInt(rawScore) is { } score && HeaderFields.PassPercent(score) is { } pct) _passPercent ??= pct;
            else Report.Add(ImportIssueCode.InvalidPassingScore, ImportLocation.StartOfFile, new ImportIssueDetail.UnreadablePassingScore(rawScore));
        }
        if (header.TimeLimit is { } rawTime)
        {
            if (HeaderFields.BoundedInt(rawTime) is { } minutes) _timeLimit ??= minutes;
            else Report.Add(ImportIssueCode.InvalidTimeLimit, ImportLocation.StartOfFile, new ImportIssueDetail.UnreadableTimeLimit(rawTime));
        }
    }

    private void PlaceImages(IReadOnlyList<string> ids, bool inQuestionText)
    {
        foreach (var id in ids)
        {
            var loc = CurrentLocation;
            var qid = CurrentQuestionId;
            if (!inQuestionText || _state != State.QuestionText)
            {
                var part = _state switch
                {
                    State.Header => DocxPart.Header,
                    State.Options => DocxPart.Options,
                    State.Answer or State.Explanation => DocxPart.Explanation,
                    _ => DocxPart.QuestionText,
                };
                Report.Add(ImportIssueCode.ImageOutsideQuestionText, loc, new ImportIssueDetail.ImageOutsideQuestionText(part), qid);
                continue;
            }
            if (_question.Image is not null)
            {
                Report.Add(ImportIssueCode.ExtraImage, loc, new ImportIssueDetail.ExtraImage(), qid);
                continue;
            }
            switch (Images.Resolve(id))
            {
                case ImageResolver.Outcome.Image img:
                    _question.Image = img.Path;
                    break;
                case ImageResolver.Outcome.Dropped d:
                    Report.Add(d.Code, loc, d.Detail, qid);
                    break;
            }
        }
    }

    private static List<DocxRun> DropChars(int count, IReadOnlyList<DocxRun> runs)
    {
        var remaining = count;
        var outRuns = new List<DocxRun>(runs.Count);
        foreach (var run in runs)
        {
            if (remaining <= 0) outRuns.Add(run);
            else if (run.Text.Length <= remaining) remaining -= run.Text.Length;
            else
            {
                outRuns.Add(run with { Text = run.Text[remaining..] });
                remaining = 0;
            }
        }
        return outRuns;
    }
}

internal static partial class DocxLabels
{
    public abstract record Label
    {
        public sealed record Answer(string Value) : Label;
        public sealed record Section(string Value) : Label;
        public sealed record Explanation : Label;
    }

    [GeneratedRegex(@"\A(Correct[ \t]+Answer|Answer|Section)[ \t]*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ValueLabelRegex();

    [GeneratedRegex(@"\A(?:Explanation[ \t]*/[ \t]*Reference[ \t]*:|Explanation[ \t]*:|Explanation(?=\s*\z|\s+(?:Correct[ \t]+Answer|Answer|Section|Explanation)\b))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExplanationLabelRegex();

    [GeneratedRegex(@"\A(?:(?:Correct[ \t]+Answer|Answer|Section)[ \t]*:|Explanation(?:[ \t]*/[ \t]*Reference)?[ \t]*:|Explanation(?=\s|\z))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabelStartRegex();

    public static (List<Label> Labels, int RemainderOffset)? Parse(string plain)
    {
        var labels = new List<Label>();
        var index = 0;
        while (index < plain.Length)
        {
            var rest = plain[index..];
            var vm = ValueLabelRegex().Match(rest);
            if (vm.Success)
            {
                var valueStart = index + vm.Length;
                var valueEnd = NextLabelStart(plain, valueStart);
                var value = TextNormalizer.TrimWhitespace(plain[valueStart..valueEnd]);
                var name = vm.Groups[1].Value.ToLowerInvariant();
                labels.Add(name == "section" ? new Label.Section(value) : new Label.Answer(value));
                index = valueEnd;
            }
            else if (ExplanationLabelRegex().Match(rest) is { Success: true } em)
            {
                labels.Add(new Label.Explanation());
                index += em.Length;
            }
            else break;

            while (index < plain.Length && char.IsWhiteSpace(plain[index])) index++;
        }
        return labels.Count == 0 ? null : (labels, index);
    }

    private static int NextLabelStart(string plain, int start)
    {
        int? wsStart = null;
        for (var i = start; i < plain.Length; i++)
        {
            if (char.IsWhiteSpace(plain[i])) wsStart ??= i;
            else
            {
                if (wsStart is { } ws && LabelStartRegex().IsMatch(plain[i..])) return ws;
                wsStart = null;
            }
        }
        return plain.Length;
    }
}

internal sealed record HeaderFields(string? Number, string? PassingScore, string? TimeLimit, bool HasLabel)
{
    public static HeaderFields Parse(string plain)
    {
        var hasLabel = LabelAt(plain, 0, ["number"]) is not null
            || LabelAt(plain, 0, ["passing", "score"]) is not null
            || LabelAt(plain, 0, ["time", "limit"]) is not null;

        string? number = FirstLabel(plain, ["number"], requireValue: true) is { } ns ? Token(plain, ns) : null;
        string? score = FirstLabel(plain, ["passing", "score"], requireValue: false) is { } ps ? Token(plain, ps) : null;
        string? time = null;
        if (FirstLabel(plain, ["time", "limit"], requireValue: false) is { } ts)
        {
            var end = ts;
            while (end < plain.Length && plain[end] is >= '0' and <= '9') end++;
            var unit = end;
            while (unit < plain.Length && plain[unit] is ' ' or '\t') unit++;
            var hasMin = end > ts && unit + 3 <= plain.Length && plain.AsSpan(unit, 3).Equals("min", StringComparison.OrdinalIgnoreCase);
            time = hasMin ? plain[ts..end] : Token(plain, ts);
        }
        return new HeaderFields(number, score, time, hasLabel);
    }

    private static int? FirstLabel(string s, string[] words, bool requireValue)
    {
        var first = words[0][0];
        for (var i = 0; i < s.Length; i++)
        {
            if (char.ToLowerInvariant(s[i]) != first) continue;
            if (i > 0 && (char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '_')) continue;
            if (LabelAt(s, i, words) is not { } start) continue;
            if (requireValue && (start >= s.Length || char.IsWhiteSpace(s[start]))) continue;
            return start;
        }
        return null;
    }

    private static int? LabelAt(string s, int index, string[] words)
    {
        var i = index;
        int SkipBlanks()
        {
            var from = i;
            while (i < s.Length && s[i] is ' ' or '\t') i++;
            return i - from;
        }
        for (var w = 0; w < words.Length; w++)
        {
            if (w > 0 && SkipBlanks() == 0) return null;
            foreach (var ch in words[w])
            {
                if (i >= s.Length || char.ToLowerInvariant(s[i]) != ch) return null;
                i++;
            }
        }
        SkipBlanks();
        if (i >= s.Length || s[i] != ':') return null;
        i++;
        SkipBlanks();
        return i;
    }

    private static string Token(string s, int start)
    {
        var end = start;
        while (end < s.Length && !char.IsWhiteSpace(s[end])) end++;
        return s[start..end];
    }

    public static int? BoundedInt(string raw) =>
        raw.Length is >= 1 and <= 6 && raw.All(c => c is >= '0' and <= '9') && int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static int? PassPercent(int score)
    {
        var pct = score > 100 ? (score + 5) / 10 : score;
        return pct is >= 0 and <= 100 ? pct : null;
    }
}
