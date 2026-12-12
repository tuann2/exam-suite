using System.Buffers.Binary;
using System.Text;
using ExamSuite.Core.Validation;

namespace ExamSuite.Import;

/// <summary>Chuyển file <c>.vce</c> (biến thể magic <c>85 A8 02 01</c>, ADR 0009, import.md mục <c>.vce</c>) thành đề.</summary>
internal static class VceImporter
{
    internal static readonly byte[] Magic = [0x85, 0xA8, 0x02, 0x01];
    internal const int TrailerLength = 12;
    internal const int SupportedQuestionType = 5;
    internal const int MinimumQuestionBytes = 13;
    private const int CancellationStride = 4_096;

    public static ImportResult Convert(
        byte[] bytes,
        string fileStem,
        ImportLimits limits,
        string sharedSectionTitle,
        ProgressReporter progress,
        CancellationToken ct)
    {
        if (bytes.LongLength > limits.VceBytes) throw new ImportException.TooLarge(ImportSizeLimit.Vce, limits.VceBytes);
        VceFile file;
        try
        {
            file = VceFile.Parse(bytes, ct);
        }
        catch (VceFormatException e)
        {
            throw new ImportException.UnreadableVce(e.Problem);
        }
        ct.ThrowIfCancellationRequested();
        progress.Report(ImportPhase.Reading, 0.1);

        var converter = new VceConverter(file, fileStem, sharedSectionTitle, ct);
        var total = Math.Max(file.Questions.Count, 1);
        for (var i = 0; i < file.Questions.Count; i++)
        {
            if (i % 16 == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report(ImportPhase.Converting, 0.1 + 0.9 * i / total);
            }
            converter.ConvertQuestion(i + 1, file.Questions[i]);
        }
        ct.ThrowIfCancellationRequested();
        if (converter.Assembler.IsEmpty) throw new ImportException.UnreadableVce(converter.NoQuestionsProblem(file.Questions.Count));

        return new ImportResult(
            ExamId: Guid.NewGuid(),
            Sections: converter.Assembler.Sections,
            Media: new Dictionary<string, byte[]>(StringComparer.Ordinal),
            Report: converter.Report.MakeReport(),
            Suggestions: converter.Suggestions,
            SourceFormat: ImportSourceFormat.Vce);
    }

    internal sealed record VceFile(
        byte[] Bytes,
        byte[] Code,
        byte[] Title,
        int PassingScore,
        int TimeLimit,
        IReadOnlyList<(int Id, byte[] Name)> Sections,
        IReadOnlyList<byte[]> GroupNames,
        IReadOnlyList<(int Start, int Length)> Questions)
    {
        public static VceFile Parse(byte[] bytes, CancellationToken ct)
        {
            if (bytes.Length < Magic.Length) throw new VceFormatException(bytes.Length == 0 ? new VceProblem.Empty() : new VceProblem.TooShort());
            if (!bytes.AsSpan(0, 4).SequenceEqual(Magic)) throw new VceFormatException(new VceProblem.UnknownMagic());
            if (bytes.Length < Magic.Length + TrailerLength) throw VceFormatException.Truncated(VceField.FileEnd);

            var trailer = bytes.Length - TrailerLength;
            var declaredSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(trailer, 4));
            if (declaredSize != bytes.Length) throw new VceFormatException(new VceProblem.SizeMismatch(declaredSize, bytes.Length));
            var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(bytes.Length - 4, 4));
            if (ImportCrc32.Compute(bytes.AsSpan(0, bytes.Length - 8)) != storedCrc)
                throw new VceFormatException(new VceProblem.ChecksumMismatch());

            var reader = new VceByteReader(bytes, Magic.Length, trailer);
            reader.Skip(1, VceField.FileHeader);
            var code = reader.XStr(VceField.Code);
            var title = reader.XStr(VceField.Title);
            var passingScore = reader.I32(VceField.PassingScore);
            var timeLimit = reader.I32(VceField.TimeLimit);
            _ = reader.Blob(VceField.ExamVersion);
            reader.Skip(32, VceField.Dates);
            reader.Skip(6, VceField.FileHeader);
            _ = reader.Blob(VceField.FileHeader);
            _ = reader.Blob(VceField.ExamDescription);

            var sectionCount = reader.I32(VceField.SectionCount);
            if (sectionCount < 0 || sectionCount > reader.Remaining / 8)
                throw new VceFormatException(new VceProblem.InvalidSectionCount(sectionCount));
            var sections = new List<(int Id, byte[] Name)>(sectionCount);
            for (var i = 0; i < sectionCount; i++)
            {
                if (i % CancellationStride == 0) ct.ThrowIfCancellationRequested();
                var id = reader.I32(VceField.SectionId);
                sections.Add((id, reader.XStr(VceField.SectionName)));
            }

            var groupCount = reader.I32(VceField.GroupCount);
            if (groupCount < 0 || groupCount > reader.Remaining / 5)
                throw new VceFormatException(new VceProblem.InvalidGroupCount(groupCount));
            var groupNames = new List<byte[]>(groupCount);
            for (var i = 0; i < groupCount; i++)
            {
                if (i % CancellationStride == 0) ct.ThrowIfCancellationRequested();
                reader.Skip(1, VceField.Group);
                groupNames.Add(reader.XStr(VceField.GroupName));
            }

            var questionCount = reader.I32(VceField.QuestionCount);
            if (questionCount < 0 || questionCount > reader.Remaining / MinimumQuestionBytes)
                throw new VceFormatException(new VceProblem.InvalidQuestionCount(questionCount));
            var questions = new List<(int Start, int Length)>(questionCount);
            for (var i = 0; i < questionCount; i++)
            {
                if (i % 256 == 0) ct.ThrowIfCancellationRequested();
                var size = reader.I32(new VceField.QuestionSize(i + 1));
                if (size < 0 || size > reader.Remaining)
                    throw VceFormatException.BadLength(new VceField.QuestionRecord(i + 1), size);
                var start = reader.Position;
                reader.Skip(size, new VceField.QuestionRecord(i + 1));
                questions.Add((start, size));
            }
            if (!reader.IsAtEnd) throw new VceFormatException(new VceProblem.TrailingBytes(reader.Remaining));

            return new VceFile(bytes, code, title, passingScore, timeLimit, sections, groupNames, questions);
        }
    }

    private sealed class VceConverter
    {
        private readonly VceFile _file;
        private readonly Dictionary<int, string> _sectionNames;
        private readonly HashSet<int> _sectionIds;
        private readonly HashSet<string> _sectionTitles;
        private readonly string _fallbackSection;
        private readonly Dictionary<ImportIssueCode, int> _droppedByCode = [];

        public ExamAssembler Assembler { get; } = new();
        public ReportBuilder Report { get; } = new();
        public ImportSuggestions Suggestions { get; }

        public VceConverter(VceFile file, string fileStem, string sharedSectionTitle, CancellationToken ct)
        {
            _file = file;
            var headerFindings = new MojibakeRepair.Findings();
            var assumed = new List<(VceField What, bool HasControl)>();

            string DecodeText(byte[] raw, VceField what)
            {
                var (decoded, nonAscii) = Windows1252.Decode(raw);
                if (nonAscii) assumed.Add((what, ContainsC1Control(decoded)));
                var (repaired, f) = MojibakeRepair.Repair(decoded);
                headerFindings.AddRange(f);
                return TextNormalizer.Clean(repaired);
            }

            var title = DecodeText(file.Title, VceField.Title);
            var rawCode = DecodeText(file.Code, VceField.Code);
            string? code = null;
            if (rawCode.Length > 0)
            {
                if (ExamValidator.IsValidCode(rawCode)) code = rawCode;
                else Report.Add(ImportIssueCode.InvalidCode, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidVceCode(rawCode));
            }
            int? passPercent = null;
            if (file.PassingScore is >= 0 and <= 999_999 && HeaderFields.PassPercent(file.PassingScore) is { } pct) passPercent = pct;
            else Report.Add(ImportIssueCode.InvalidPassingScore, ImportLocation.StartOfFile, new ImportIssueDetail.PassingScoreOutOfRange(file.PassingScore));

            int? timeLimit = null;
            if (file.TimeLimit is >= 0 and <= 999_999) timeLimit = file.TimeLimit;
            else Report.Add(ImportIssueCode.InvalidTimeLimit, ImportLocation.StartOfFile, new ImportIssueDetail.InvalidVceTimeLimit(file.TimeLimit));

            var fallbackStem = TextNormalizer.Clean(fileStem);
            Suggestions = new ImportSuggestions(title.Length == 0 ? fallbackStem : title, code, passPercent, timeLimit);

            var names = new Dictionary<int, string>();
            var ids = new HashSet<int>();
            for (var i = 0; i < file.Sections.Count; i++)
            {
                if (i % CancellationStride == 0) ct.ThrowIfCancellationRequested();
                var sec = file.Sections[i];
                if (!ids.Add(sec.Id)) continue;
                var name = DecodeText(sec.Name, new VceField.SectionNameWithId(sec.Id));
                if (name.Length > 0) names[sec.Id] = name;
            }
            _sectionNames = names;
            _sectionIds = ids;
            _sectionTitles = new HashSet<string>(names.Values, StringComparer.Ordinal);

            var groups = new List<string>(file.GroupNames.Count);
            for (var i = 0; i < file.GroupNames.Count; i++)
            {
                if (i % CancellationStride == 0) ct.ThrowIfCancellationRequested();
                groups.Add(DecodeText(file.GroupNames[i], new VceField.GroupNameNumber(i + 1)));
            }
            var named = groups.Where(g => g.Length > 0).ToList();
            _fallbackSection = named.Count == 1 ? named[0] : sharedSectionTitle;
            if (groups.Count > 1)
                Report.Add(ImportIssueCode.MultipleGroups, ImportLocation.StartOfFile, new ImportIssueDetail.MultipleGroups(groups.Count, _fallbackSection));

            foreach (var (what, hasControl) in assumed)
                Report.Add(ImportIssueCode.AssumedEncoding, ImportLocation.StartOfFile, new ImportIssueDetail.AssumedEncoding(what, hasControl));
            AddMojibake(headerFindings, ImportLocation.StartOfFile, null);
        }

        public VceProblem NoQuestionsProblem(int total)
        {
            if (total <= 0) return new VceProblem.NoQuestions();
            int? Get(ImportIssueCode c) => _droppedByCode.TryGetValue(c, out var v) ? v : null;
            return new VceProblem.NoUsableQuestions(total, Get(ImportIssueCode.UnsupportedQuestionType), Get(ImportIssueCode.UnreadableQuestion), Get(ImportIssueCode.NoOptions));
        }

        private void Drop(ImportIssueCode code, ImportLocation loc, ImportIssueDetail detail)
        {
            _droppedByCode[code] = _droppedByCode.GetValueOrDefault(code) + 1;
            Report.Add(code, loc, detail);
        }

        public void ConvertQuestion(int number, (int Start, int Length) record)
        {
            var location = new ImportLocation(QuestionNumber: number);
            var reader = new VceByteReader(_file.Bytes, record.Start, record.Start + record.Length);
            byte multiFlag;
            int sectionId;
            List<ReadOnlyMemory<byte>> blocks;
            byte[] answerBytes;
            try
            {
                multiFlag = reader.U8(VceField.QuestionHeader);
                sectionId = reader.I32(VceField.QuestionSection);
                var type = reader.I32(VceField.QuestionType);
                if (type != SupportedQuestionType)
                {
                    Drop(ImportIssueCode.UnsupportedQuestionType, location, new ImportIssueDetail.UnsupportedQuestionType(type));
                    return;
                }
                reader.Skip(4, VceField.QuestionHeader);
                var content = VceMask.Unmask(reader.Blob(VceField.QuestionContent).Span);
                answerBytes = VceMask.Unmask(reader.Blob(VceField.Answer).Span);
                var optionCount = reader.I32(VceField.OptionCount);
                reader.Skip(3, VceField.QuestionEnd);
                _ = reader.Blob(VceField.CaseTitle);
                if (!reader.IsAtEnd) throw new VceFormatException(new VceProblem.QuestionTrailingBytes(reader.Remaining));
                blocks = SplitBlocks(content);
                if (blocks.Count < 2 || blocks.Count - 2 != optionCount)
                    throw new VceFormatException(new VceProblem.BlockCountMismatch(blocks.Count, optionCount));
            }
            catch (VceFormatException e)
            {
                Drop(ImportIssueCode.UnreadableQuestion, location, new ImportIssueDetail.UnreadableQuestion(e.Problem));
                return;
            }

            var question = new ParsedQuestion { Number = number };
            var findings = new MojibakeRepair.Findings();
            var notes = new List<(VceField Field, IReadOnlyList<RvfSkip> Skipped)>();
            var assumedEncoding = false;
            var controlCharacters = false;
            var formattedParts = new List<VceField>();

            List<string> ReadField(ReadOnlyMemory<byte> block, VceField name)
            {
                var rvf = RvfReader.Read(block.Span);
                if (rvf.AssumedEncoding) assumedEncoding = true;
                if (rvf.DroppedFormatting) formattedParts.Add(name);
                if (rvf.Skipped.Count > 0) notes.Add((name, rvf.Skipped));
                var list = new List<string>(rvf.Paragraphs.Count);
                foreach (var p in rvf.Paragraphs)
                {
                    if (rvf.AssumedEncoding && ContainsC1Control(p)) controlCharacters = true;
                    var (repaired, f) = MojibakeRepair.Repair(p);
                    findings.AddRange(f);
                    var trimmed = TextNormalizer.TrimWhitespace(repaired);
                    if (trimmed.Length > 0) list.Add(trimmed);
                }
                return list;
            }

            question.Text = TextNormalizer.MarkdownFromPlain(string.Join("\n\n", ReadField(blocks[0], VceField.QuestionText)));
            var options = new List<string>();
            for (var i = 1; i < blocks.Count - 1; i++)
            {
                var optIdx = i - 1;
                var text = TextNormalizer.MarkdownFromPlain(string.Join("\n", ReadField(blocks[i], new VceField.Option(optIdx))));
                if (optIdx < 26) options.Add(text);
                else if (text.Length > 0) options[25] = options[25].Length == 0 ? text : options[25] + "\n" + text;
            }
            if (options.Count == 26 && blocks.Count - 2 > 26)
                Report.Add(ImportIssueCode.TooManyOptions, location, new ImportIssueDetail.TooManyOptions(blocks.Count - 2), question.Id);
            question.Options = options;

            var expParagraphs = StripLabels(ReadField(blocks[^1], VceField.Explanation), _sectionTitles);
            var explanation = TextNormalizer.MarkdownFromPlain(string.Join("\n\n", expParagraphs));
            question.Explanation = explanation.Length == 0 ? null : explanation;

            if (_sectionNames.TryGetValue(sectionId, out var secName))
            {
                question.SectionTitle = secName;
            }
            else
            {
                question.SectionTitle = _fallbackSection;
                if (_sectionIds.Contains(sectionId))
                    Report.Add(ImportIssueCode.UnknownSection, location, new ImportIssueDetail.UnnamedSection(sectionId, _fallbackSection), question.Id);
                else if (sectionId != -1)
                    Report.Add(ImportIssueCode.UnknownSection, location, new ImportIssueDetail.UnknownSectionId(sectionId, _fallbackSection), question.Id);
            }

            var answerEmpty = ReadAnswer(answerBytes, multiFlag, question);

            foreach (var (field, skipped) in notes)
                Report.Add(ImportIssueCode.UnsupportedContent, location, new ImportIssueDetail.UnsupportedContent(field, skipped), question.Id);
            if (formattedParts.Count > 0)
                Report.Add(ImportIssueCode.FormattingDropped, location, new ImportIssueDetail.FormattingDropped(formattedParts), question.Id);
            if (assumedEncoding)
                Report.Add(ImportIssueCode.AssumedEncoding, location, new ImportIssueDetail.AssumedEncoding(VceField.QuestionAnsiText, controlCharacters), question.Id);
            AddMojibake(findings, location, question.Id);

            if (question.Options.Count > 0 && question.Answer is null && answerEmpty)
                Report.Add(ImportIssueCode.MissingAnswer, location, new ImportIssueDetail.MissingAnswerInFile(), question.Id);
            if (question.Options.Count == 0) _droppedByCode[ImportIssueCode.NoOptions] = _droppedByCode.GetValueOrDefault(ImportIssueCode.NoOptions) + 1;
            Assembler.Add(question, Report);
        }

        private bool ReadAnswer(byte[] bytes, byte multiFlag, ParsedQuestion question)
        {
            var loc = question.Location;
            if (!bytes.All(b => b is >= 0x20 and <= 0x7E))
            {
                Report.Add(ImportIssueCode.AnswerUnreadable, loc, new ImportIssueDetail.AnswerHasStrangeCharacters(), question.Id);
                return false;
            }
            var raw = Encoding.ASCII.GetString(bytes);
            if (TextNormalizer.IsBlank(raw)) return true;
            if (AnswerParser.Parse(raw) is not { } letters)
            {
                Report.Add(ImportIssueCode.AnswerUnreadable, loc, new ImportIssueDetail.UnreadableVceAnswer(raw), question.Id);
                return false;
            }
            question.Answer = letters;
            if (raw.Any(c => c == ',' || char.IsWhiteSpace(c)))
                Report.Add(ImportIssueCode.UnexpectedAnswerFormat, loc, new ImportIssueDetail.AnswerWithSeparators(raw, letters), question.Id);
            if (multiFlag > 1 || (multiFlag == 1) != (letters.Count >= 2))
                Report.Add(ImportIssueCode.UnexpectedAnswerFormat, loc, new ImportIssueDetail.MultipleFlagMismatch(multiFlag, letters.Count), question.Id);
            return false;
        }

        private void AddMojibake(MojibakeRepair.Findings findings, ImportLocation loc, Guid? questionId)
        {
            if (findings.Fixed.Count > 0)
                Report.Add(ImportIssueCode.MojibakeFixed, loc, new ImportIssueDetail.MojibakeFixed(MojibakeRepair.Summary(findings.Fixed)), questionId);
            if (findings.Suspected.Count > 0)
                Report.Add(ImportIssueCode.MojibakeSuspected, loc, new ImportIssueDetail.MojibakeSuspected(MojibakeRepair.Summary(findings.Suspected)), questionId);
        }

        private static List<ReadOnlyMemory<byte>> SplitBlocks(byte[] content)
        {
            var reader = new VceByteReader(content);
            var blocks = new List<ReadOnlyMemory<byte>>();
            while (!reader.IsAtEnd) blocks.Add(reader.Blob(VceField.ContentBlock));
            return blocks;
        }

        private static bool ContainsC1Control(string text)
        {
            foreach (var r in text.EnumerateRunes())
            {
                if (r.Value is >= 0x80 and <= 0x9F) return true;
            }
            return false;
        }

        private static List<string> StripLabels(List<string> paragraphs, HashSet<string> sectionTitles)
        {
            bool IsRepeated(DocxLabels.Label label) => label switch
            {
                DocxLabels.Label.Explanation => true,
                DocxLabels.Label.Answer => false,
                DocxLabels.Label.Section s => TextNormalizer.Clean(s.Value) is var name
                    && (name.Length == 0 || string.Equals(name, "(none)", StringComparison.OrdinalIgnoreCase) || sectionTitles.Contains(name)),
                _ => false,
            };
            var i = 0;
            while (i < paragraphs.Count && DocxLabels.Parse(paragraphs[i]) is { } parsed && parsed.Labels.All(IsRepeated))
            {
                var rem = TextNormalizer.TrimWhitespace(paragraphs[i][parsed.RemainderOffset..]);
                if (rem.Length > 0)
                {
                    var result = new List<string>(paragraphs.Count - i) { rem };
                    for (var k = i + 1; k < paragraphs.Count; k++) result.Add(paragraphs[k]);
                    return result;
                }
                i++;
            }
            return paragraphs.GetRange(i, paragraphs.Count - i);
        }
    }
}
