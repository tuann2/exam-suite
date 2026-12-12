using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExamSuite.Core.Model;
using ExamSuite.Core.Validation;

namespace ExamSuite.Core.Packaging;

/// <summary>
/// Đọc file <c>.oef</c> của Open Exam Suite (bản Protobuf) và chuyển thành đề, theo hợp đồng ở docs/product/exam-format.md
/// (mục File <c>.oef</c>; ADR 0014), cùng kết quả với <c>OEFReader</c> của bản macOS và lõi Kotlin trên oracle
/// <c>fixtures/oef/</c>. Viết mới từ hợp đồng của repo này, không chép code của Open Exam Suite (ADR 0001).
/// <para>
/// W1 chỉ có <b>đọc nghiêm</b> (bản Học viên). Đọc dễ kèm ghi chú (Import đề… của bản Admin) thêm ở W4b.
/// Thứ tự kiểm: kích thước file → bản cũ (zip, BinaryFormatter) → dây Protobuf và giới hạn → trường lạ → ngưỡng đậu →
/// từng câu theo thứ tự file (số lựa chọn, chữ cái trùng, đáp án, ảnh) → còn câu nào không → <c>ExamValidator</c> không
/// báo lỗi mức error.
/// </para>
/// </summary>
public static class OefReader
{
    /// <summary>
    /// Đề đã chuyển và ghi chú (chỉ có khi đọc chế độ dễ). <c>Media</c>: đường dẫn ảnh → vùng byte của file nguồn (không chép).
    /// </summary>
    public sealed record Conversion(
        Exam Exam,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Media,
        IReadOnlyList<OefNote>? Notes = null,
        int? PassPercent = null,
        int? TimeLimitMinutes = null,
        IReadOnlyList<int>? QuestionsBeforeSection = null)
    {
        public IReadOnlyList<OefNote> AllNotes => Notes ?? [];

        /// <summary>Thứ tự (từ 1) của câu ở <paramref name="place"/> trong cả file (kể cả phần và câu bị bỏ).</summary>
        public int QuestionNumber(OefPlace place) =>
            (QuestionsBeforeSection is not null && place.Section < QuestionsBeforeSection.Count ? QuestionsBeforeSection[place.Section] : 0) + place.Question + 1;
    }

    /// <summary>Đọc file từ đĩa (mở chia sẻ ghi/xoá, đóng ngay), mặc định đọc nghiêm.</summary>
    public static Conversion Read(string path, OefLimits? limits = null) => Read(path, ReadMode.Strict, limits);

    public static Conversion Read(string path, ReadMode mode, OefLimits? limits = null)
    {
        var l = limits ?? OefLimits.Default;
        using var stream = ExamPackageReader.OpenShared(path);
        long size;
        try
        {
            size = stream.Length;
        }
        catch (IOException e)
        {
            throw new ExamFileError.Unreadable(e.Message);
        }
        if (size > l.FileBytes) throw new ExamFileError.Oef(new OefProblem.TooLarge(OefLimit.File, l.FileBytes));
        var bytes = new byte[size];
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (Exception e) when (e is IOException or EndOfStreamException)
        {
            throw new ExamFileError.Unreadable(e.Message);
        }
        return Convert(bytes, mode, l);
    }

    public static Conversion Convert(ReadOnlyMemory<byte> source, OefLimits? limits = null) => Convert(source, ReadMode.Strict, limits);

    public static Conversion Convert(ReadOnlyMemory<byte> source, ReadMode mode, OefLimits? limits = null)
    {
        var l = limits ?? OefLimits.Default;
        if (source.Length > l.FileBytes) throw new ExamFileError.Oef(new OefProblem.TooLarge(OefLimit.File, l.FileBytes));
        if (IsLegacy(source.Span[..Math.Min(LegacyHeaderBytes, source.Length)])) throw new ExamFileError.Oef(new OefProblem.LegacyFormat());
        var decoder = new WireDecoder(source, l);
        var raw = decoder.DecodeExam();
        if (mode == ReadMode.Strict && decoder.UnknownFields.Count > 0) throw new ExamFileError.Oef(new OefProblem.UnknownFields(decoder.UnknownFields));
        var converter = new Converter(raw, mode, l);
        if (mode == ReadMode.Lenient)
        {
            foreach (var f in decoder.UnknownFields) converter.AddNote(new OefNote.UnknownField(f));
        }
        return converter.Convert();
    }

    /// <summary>Số byte đầu cần để nhận ra <c>.oef</c> bản cũ (<see cref="IsLegacy"/>).</summary>
    public const int LegacyHeaderBytes = 17;

    /// <summary>
    /// <c>.oef</c> bản cũ: zip (v1, v2: XML và ảnh) hoặc header của .NET BinaryFormatter (MS-NRBF: bản ghi 0, root id,
    /// header id −1, phiên bản 1.0). Byte đầu 0 không thể mở một thông điệp Protobuf (số trường 0), nên không nhầm.
    /// </summary>
    public static bool IsLegacy(ReadOnlySpan<byte> head)
    {
        bool At(ReadOnlySpan<byte> h, int index, params byte[] expected) =>
            h.Length >= index + expected.Length && h.Slice(index, expected.Length).SequenceEqual(expected);
        if (At(head, 0, 0x50, 0x4B, 0x03, 0x04) || At(head, 0, 0x50, 0x4B, 0x05, 0x06)) return true;
        return head.Length >= LegacyHeaderBytes && head[0] == 0
            && At(head, 5, 0xFF, 0xFF, 0xFF, 0xFF) && At(head, 9, 1, 0, 0, 0) && At(head, 13, 0, 0, 0, 0);
    }

    // ---------- Id dẫn xuất ----------

    /// <summary>UUID phiên bản 8 (RFC 9562) từ 16 byte đầu của SHA-256(UTF-8 của <paramref name="name"/>).</summary>
    internal static Guid DerivedId(string name)
    {
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        b[6] = (byte)((b[6] & 0x0F) | 0x80);
        b[8] = (byte)((b[8] & 0x3F) | 0x80);
        return new Guid(b.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>Id đề: mã (rỗng khi không có hoặc sai mẫu) và tiêu đề sau khi chuẩn hoá, ngăn bằng U+0000.</summary>
    internal static Guid ExamId(string? code, string title) => DerivedId($"oef-exam\0{code ?? ""}\0{title}");

    /// <summary>Id phần thứ <paramref name="section"/> theo vị trí trong file (đếm từ 0, kể cả phần bị bỏ).</summary>
    public static Guid SectionId(Guid exam, int section) =>
        DerivedId($"{exam}/s{section.ToString(CultureInfo.InvariantCulture)}");

    public static Guid QuestionId(Guid exam, int section, int question) =>
        DerivedId($"{exam}/s{section.ToString(CultureInfo.InvariantCulture)}/q{question.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>
    /// Ngưỡng đậu thang 1000 → phần trăm, làm tròn gần nhất, nửa lên (725 → 73; như Passing Score của import.md); null khi
    /// không phải số trong 0–1000. <c>Math.round</c> của Java là floor(x + 0,5): dùng đúng công thức đó.
    /// </summary>
    internal static int? PassPercent(double passmark) =>
        double.IsFinite(passmark) && passmark >= 0.0 && passmark <= 1000.0 ? (int)Math.Floor(passmark / 10 + 0.5) : null;

    // ---------- Chuỗi ----------

    /// <summary>Ký tự được thoát bằng <c>\</c> trong chữ trơn của <c>.oef</c> (QO7 của plan-oef.md); <c>&amp;</c> không thoát.</summary>
    private const string MarkdownSpecials = "\\`*_[]<>~";

    /// <summary>NFC rồi bỏ code point <c>White_Space</c> ở hai đầu (cùng định nghĩa khoảng trắng với <c>ExamValidator</c>).</summary>
    internal static string Clean(string s) => ExamValidator.Trimmed(s.Normalize(NormalizationForm.FormC));

    /// <summary>Chữ trơn → Markdown cơ bản hiển thị đúng chữ gốc.</summary>
    internal static string Markdown(string plain)
    {
        var o = new StringBuilder();
        foreach (var c in Clean(plain))
        {
            if (MarkdownSpecials.Contains(c, StringComparison.Ordinal)) o.Append('\\');
            o.Append(c);
        }
        return o.ToString();
    }

    /// <summary>Chữ cái của lựa chọn/đáp án để hiện trong câu báo: ký tự in được ASCII giữ nguyên, khác thì <c>U+XXXX</c>.</summary>
    internal static string LetterName(ulong value) =>
        value is >= 0x21 and <= 0x7E
            ? ((char)value).ToString()
            : "U+" + value.ToString("X", CultureInfo.InvariantCulture).PadLeft(4, '0');

    // ---------- Ảnh ----------

    private static readonly HashSet<string> HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx"];

    /// <summary>Đuôi ảnh theo byte đầu (PNG, JPEG, GIF, WebP, HEIC); null với loại khác.</summary>
    internal static string? ImageExtension(ReadOnlySpan<byte> data)
    {
        var head = data[..Math.Min(12, data.Length)];
        bool StartsWith(ReadOnlySpan<byte> h, params byte[] bytes) => h.Length >= bytes.Length && h[..bytes.Length].SequenceEqual(bytes);
        string Ascii(ReadOnlySpan<byte> h, int from, int count) => Encoding.Latin1.GetString(h.Slice(from, count));
        if (StartsWith(head, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return "png";
        if (StartsWith(head, 0xFF, 0xD8, 0xFF)) return "jpg";
        if (head.Length >= 6 && Ascii(head, 0, 6) is "GIF87a" or "GIF89a") return "gif";
        if (head.Length >= 12 && Ascii(head, 0, 4) == "RIFF" && Ascii(head, 8, 4) == "WEBP") return "webp";
        if (head.Length >= 12 && Ascii(head, 4, 4) == "ftyp" && HeicBrands.Contains(Ascii(head, 8, 4))) return "heic";
        return null;
    }

    // ---------- Giải mã dây ----------

    private sealed class RawOption
    {
        public ulong Letter;
        public string Text = "";
    }

    private sealed class RawQuestion
    {
        public string Text = "";
        public ByteRange? Image;
        public ulong Answer;
        public bool IsMultipleChoice;
        public readonly List<ulong> Answers = [];
        public readonly List<RawOption> Options = [];
        public string Explanation = "";
    }

    private sealed class RawSection
    {
        public string Title = "";
        public readonly List<RawQuestion> Questions = [];
    }

    private sealed class RawExam(ReadOnlyMemory<byte> source)
    {
        public ReadOnlyMemory<byte> Source { get; } = source;
        public string Title = "";
        public string Code = "";
        public double Passmark;
        public int TimeLimit;
        public string Instructions = "";
        public bool HideAnswers;
        public readonly List<RawSection> Sections = [];
    }

    private static string I(int i) => i.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Dây Protobuf → <c>RawExam</c>. Trường không lặp xuất hiện nhiều lần: giá trị vô hướng lấy lần cuối, thông điệp
    /// (Properties) gộp, như luật của Protobuf. Trường đã biết sai kiểu dây là dây hỏng.
    /// </summary>
    private sealed class WireDecoder(ReadOnlyMemory<byte> bytes, OefLimits limits)
    {
        public readonly List<string> UnknownFields = [];
        private readonly HashSet<string> _seenUnknown = new(StringComparer.Ordinal);
        private int _elements;
        private long _textBytes;

        public RawExam DecodeExam()
        {
            var exam = new RawExam(bytes);
            var reader = new ProtobufReader(bytes, 0, bytes.Length);
            while (reader.NextTag() is { } tag)
            {
                switch (tag.Field)
                {
                    case 1:
                        DecodeProperties(reader.Nested(Message(tag, reader)), exam);
                        break;
                    case 2:
                        var nested = reader.Nested(Message(tag, reader));
                        Count();
                        exam.Sections.Add(DecodeSection(nested, $"sections[{I(exam.Sections.Count)}]"));
                        break;
                    default:
                        Unknown(tag, reader, "");
                        break;
                }
            }
            return exam;
        }

        private void DecodeProperties(ProtobufReader reader, RawExam exam)
        {
            while (reader.NextTag() is { } tag)
            {
                switch (tag.Field)
                {
                    case 1: exam.Title = String(tag, reader); break;
                    case 2: exam.Code = String(tag, reader); break;
                    case 3: Varint(tag, reader); break; // Version: số phiên bản đề của người soạn, `.exam` không có.
                    case 4:
                        if (tag.WireType != ProtobufReader.WireType.Fixed64) throw Malformed(tag.Offset);
                        exam.Passmark = BitConverter.UInt64BitsToDouble(reader.ReadFixed64());
                        break;
                    case 5: exam.TimeLimit = unchecked((int)Varint(tag, reader)); break; // 32 bit thấp, có dấu.
                    case 6: exam.Instructions = String(tag, reader); break;
                    case 7: exam.HideAnswers = Varint(tag, reader) != 0; break;
                    default: Unknown(tag, reader, "properties."); break;
                }
            }
        }

        private RawSection DecodeSection(ProtobufReader reader, string path)
        {
            var section = new RawSection();
            while (reader.NextTag() is { } tag)
            {
                switch (tag.Field)
                {
                    case 1:
                        section.Title = String(tag, reader);
                        break;
                    case 2:
                        var nested = reader.Nested(Message(tag, reader));
                        Count();
                        section.Questions.Add(DecodeQuestion(nested, $"{path}.questions[{I(section.Questions.Count)}]"));
                        break;
                    default:
                        Unknown(tag, reader, path + ".");
                        break;
                }
            }
            return section;
        }

        private RawQuestion DecodeQuestion(ProtobufReader reader, string path)
        {
            var question = new RawQuestion();
            while (reader.NextTag() is { } tag)
            {
                switch (tag.Field)
                {
                    case 1: Varint(tag, reader); break; // No: số thứ tự, không dùng.
                    case 2: question.Text = String(tag, reader); break;
                    case 3: question.Image = Message(tag, reader); break;
                    case 4: question.Answer = Varint(tag, reader); break;
                    case 5: question.IsMultipleChoice = Varint(tag, reader) != 0; break;
                    case 6:
                        // Answers: char lặp, nhận cả dạng packed lẫn từng phần tử; mỗi đáp án tính vào giới hạn số phần tử.
                        if (tag.WireType == ProtobufReader.WireType.LengthDelimited)
                        {
                            var packed = reader.Nested(reader.ReadLengthDelimited());
                            while (!packed.IsAtEnd)
                            {
                                Count();
                                question.Answers.Add(packed.ReadVarint());
                            }
                        }
                        else
                        {
                            if (tag.WireType != ProtobufReader.WireType.Varint) throw Malformed(tag.Offset);
                            Count();
                            question.Answers.Add(reader.ReadVarint());
                        }
                        break;
                    case 7:
                        var nested = reader.Nested(Message(tag, reader));
                        Count();
                        question.Options.Add(DecodeOption(nested, $"{path}.options[{I(question.Options.Count)}]"));
                        break;
                    case 8: question.Explanation = String(tag, reader); break;
                    default: Unknown(tag, reader, path + "."); break;
                }
            }
            return question;
        }

        private RawOption DecodeOption(ProtobufReader reader, string path)
        {
            var option = new RawOption();
            while (reader.NextTag() is { } tag)
            {
                switch (tag.Field)
                {
                    case 1: option.Letter = Varint(tag, reader); break;
                    case 2: option.Text = String(tag, reader); break;
                    default: Unknown(tag, reader, path + "."); break;
                }
            }
            return option;
        }

        /// <summary>Trường độ dài (thông điệp con, ảnh): vùng byte.</summary>
        private static ByteRange Message(ProtobufReader.Tag tag, ProtobufReader reader)
        {
            if (tag.WireType != ProtobufReader.WireType.LengthDelimited) throw Malformed(tag.Offset);
            return reader.ReadLengthDelimited();
        }

        private string String(ProtobufReader.Tag tag, ProtobufReader reader)
        {
            var span = Message(tag, reader);
            _textBytes += span.Size;
            if (_textBytes > limits.TextBytes) throw new ExamFileError.Oef(new OefProblem.TooLarge(OefLimit.Text, limits.TextBytes));
            return reader.String(span);
        }

        private static ulong Varint(ProtobufReader.Tag tag, ProtobufReader reader)
        {
            if (tag.WireType != ProtobufReader.WireType.Varint) throw Malformed(tag.Offset);
            return reader.ReadVarint();
        }

        private void Count()
        {
            _elements += 1;
            if (_elements > limits.ElementCount) throw new ExamFileError.Oef(new OefProblem.TooLarge(OefLimit.Elements, limits.ElementCount));
        }

        private void Unknown(ProtobufReader.Tag tag, ProtobufReader reader, string path)
        {
            reader.Skip(tag.WireType);
            if (UnknownFields.Count >= limits.ListedItems) return;
            var fieldPath = $"{path}#{I(tag.Field)}";
            if (_seenUnknown.Add(fieldPath)) UnknownFields.Add(fieldPath);
        }

        private static ExamFileError Malformed(int offset) => new ExamFileError.Oef(new OefProblem.Malformed(offset));
    }

    // ---------- Chuyển thành đề ----------

    private sealed class Converter(RawExam raw, ReadMode mode, OefLimits limits)
    {
        private const int MaxOptions = 26;
        private readonly Dictionary<string, ReadOnlyMemory<byte>> _media = new(StringComparer.Ordinal);
        private readonly List<OefNote> _notes = [];

        private bool Strict => mode == ReadMode.Strict;

        public void AddNote(OefNote note)
        {
            if (!Strict) _notes.Add(note);
        }

        public Conversion Convert()
        {
            var title = Clean(raw.Title);
            var cleanedCode = Clean(raw.Code);
            string? code;
            if (cleanedCode.Length == 0)
            {
                code = null;
            }
            else if (ExamValidator.IsValidCode(cleanedCode))
            {
                code = cleanedCode;
            }
            else
            {
                code = null;
                AddNote(new OefNote.InvalidCode(cleanedCode));
            }

            var passPercent = PassPercent(raw.Passmark);
            if (passPercent is null)
            {
                if (Strict) throw Oef(new OefProblem.PassmarkOutOfRange());
                AddNote(new OefNote.PassmarkOutOfRange());
            }
            int? timeLimit = raw.TimeLimit is >= 1 and <= 600 ? raw.TimeLimit : null;
            if (timeLimit is null) AddNote(new OefNote.TimeLimitOutOfRange(raw.TimeLimit));

            var examId = ExamId(code, title);
            var sections = new List<ExamSection>();
            for (var sectionIndex = 0; sectionIndex < raw.Sections.Count; sectionIndex++)
            {
                var rawSection = raw.Sections[sectionIndex];
                if (rawSection.Questions.Count == 0)
                {
                    AddNote(new OefNote.EmptySection(sectionIndex));
                    continue;
                }
                var sectionTitle = Clean(rawSection.Title);
                var firstQuestionNote = _notes.Count;
                var questions = new List<Question>();
                for (var questionIndex = 0; questionIndex < rawSection.Questions.Count; questionIndex++)
                {
                    var converted = ConvertQuestion(
                        rawSection.Questions[questionIndex],
                        new OefPlace(sectionIndex, questionIndex),
                        QuestionId(examId, sectionIndex, questionIndex));
                    if (converted is not null) questions.Add(converted);
                }
                if (questions.Count == 0) continue;
                if (sectionTitle.Length == 0 && !Strict) _notes.Insert(firstQuestionNote, new OefNote.UntitledSection(sectionIndex));
                sections.Add(new ExamSection(SectionId(examId, sectionIndex), sectionTitle, questions));
            }
            if (sections.Count == 0) throw Oef(new OefProblem.NoQuestions());

            var instructions = Markdown(raw.Instructions);
            var exam = new Exam(
                FormatVersion: Exam.CurrentFormatVersion,
                Id: examId,
                Title: title,
                Code: code,
                PassPercent: passPercent ?? 0,
                TimeLimitMinutes: raw.TimeLimit,
                HideAnswers: raw.HideAnswers,
                Instructions: instructions.Length == 0 ? null : instructions,
                Sections: sections);
            if (Strict)
            {
                var errors = ExamValidator.Validate(exam, _media.Keys.ToHashSet(StringComparer.Ordinal))
                    .Where(i => i.Severity == IssueSeverity.Error).ToList();
                if (errors.Count > 0) throw new ExamFileError.ValidationFailed(errors);
            }
            var before = new List<int>(raw.Sections.Count);
            var total = 0;
            foreach (var s in raw.Sections)
            {
                before.Add(total);
                total += s.Questions.Count;
            }
            return new Conversion(exam, _media, _notes, passPercent, timeLimit, before);
        }

        private Question? ConvertQuestion(RawQuestion q, OefPlace place, Guid id)
        {
            var type = q.IsMultipleChoice ? QuestionType.Multiple : QuestionType.Single;
            if (q.Options.Count == 0)
            {
                if (!Strict)
                {
                    AddNote(new OefNote.NoOptions(place));
                    return null;
                }
                // Bản Học viên: giữ để ExamValidator báo; không xét đáp án và ảnh.
                return new Question(id, type, Markdown(q.Text), null, [], [], null);
            }
            if (q.Options.Count > MaxOptions)
            {
                if (Strict) throw Oef(new OefProblem.TooManyOptions(place, q.Options.Count));
                AddNote(new OefNote.TooManyOptions(place, q.Options.Count));
            }
            var texts = q.Options.Take(MaxOptions).Select(o => Markdown(o.Text)).ToList();
            if (q.Options.Count > MaxOptions)
            {
                var parts = new List<string> { texts[MaxOptions - 1] };
                parts.AddRange(q.Options.Skip(MaxOptions).Select(o => Markdown(o.Text)));
                texts[MaxOptions - 1] = string.Join("\n", parts.Where(p => p.Length > 0));
            }

            // Chữ cái → vị trí lựa chọn đầu tiên mang chữ đó; lựa chọn nối vào Z mang vị trí của Z.
            var position = new Dictionary<ulong, int>();
            var duplicates = new List<ulong>();
            var duplicated = new HashSet<ulong>();
            for (var index = 0; index < q.Options.Count; index++)
            {
                var letter = q.Options[index].Letter;
                if (!position.TryAdd(letter, Math.Min(index, MaxOptions - 1)) && duplicated.Add(letter))
                {
                    duplicates.Add(letter);
                }
            }
            foreach (var d in duplicates)
            {
                var name = LetterName(d);
                if (Strict) throw Oef(new OefProblem.DuplicateOptionLetter(place, name));
                AddNote(new OefNote.DuplicateOptionLetter(place, name));
            }

            IReadOnlyList<ulong> letters = q.IsMultipleChoice ? q.Answers : q.Answer == 0 ? [] : [q.Answer];
            var correct = new SortedSet<int>();
            var unmatched = new List<string>();
            var unmatchedLetters = new HashSet<ulong>();
            foreach (var letter in letters)
            {
                if (position.TryGetValue(letter, out var index)) correct.Add(index);
                else if (unmatched.Count < limits.ListedItems && unmatchedLetters.Add(letter)) unmatched.Add(LetterName(letter));
            }
            if (unmatched.Count > 0)
            {
                if (Strict) throw Oef(new OefProblem.AnswerNotInOptions(place, unmatched));
                AddNote(new OefNote.AnswerNotInOptions(place, unmatched));
            }

            string? imagePath = null;
            if (q.Image is { Size: > 0 } span)
            {
                if (span.Size > limits.ImageBytes)
                {
                    if (Strict) throw Oef(new OefProblem.ImageTooLarge(place, limits.ImageBytes));
                    AddNote(new OefNote.ImageTooLarge(place, limits.ImageBytes));
                }
                else
                {
                    var data = raw.Source.Slice(span.Start, span.Size);
                    if (ImageExtension(data.Span) is { } ext)
                    {
                        var path = MediaNaming.PathFor(data.Span, ext);
                        _media[path] = data;
                        imagePath = path;
                    }
                    else
                    {
                        if (Strict) throw Oef(new OefProblem.UnsupportedImage(place));
                        AddNote(new OefNote.UnsupportedImage(place));
                    }
                }
            }

            var explanation = Markdown(q.Explanation);
            return new Question(
                Id: id,
                Type: type,
                Text: Markdown(q.Text),
                Image: imagePath,
                Options: texts.Select((t, i) => new ExamOption(OptionId.At(i)!.Value, t)).ToList(),
                Correct: correct.Select(i => OptionId.At(i)!.Value).ToList(),
                Explanation: explanation.Length == 0 ? null : explanation);
        }

        private static ExamFileError Oef(OefProblem problem) => new ExamFileError.Oef(problem);
    }
}

/// <summary>
/// Loại file đề theo đuôi (Windows có tên file đầy đủ; khác Android nhận diện theo nội dung): <c>.oef</c> đọc bằng
/// <see cref="OefReader"/>, còn lại đọc như gói <c>.exam</c> (cùng <c>ExamSourceReader</c> của bản macOS).
/// </summary>
public static class ExamSourceReader
{
    public static bool IsOef(string path) =>
        string.Equals(Path.GetExtension(path), "." + ExamFormat.OefExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Đọc nghiêm một file đề của Thư viện bản Học viên: <c>.exam</c> hay <c>.oef</c>.</summary>
    public static (Exam Exam, IReadOnlySet<string> MediaPaths) ReadStrict(string path)
    {
        if (IsOef(path))
        {
            var conversion = OefReader.Read(path);
            return (conversion.Exam, conversion.Media.Keys.ToHashSet(StringComparer.Ordinal));
        }
        var package = ExamPackageReader.Read(path, ReadMode.Strict);
        return (package.Exam, package.MediaPaths);
    }

    /// <summary>Byte của một ảnh trong file đề (<c>.oef</c> đọc lại cả file; ảnh không giữ trong bộ nhớ giữa hai lần xem).</summary>
    public static byte[] ReadMedia(string path, string mediaPath)
    {
        if (!MediaNaming.IsValidPath(mediaPath)) throw new ExamFileError.InvalidMediaPath([mediaPath]);
        if (!IsOef(path)) return ExamPackageReader.ReadMedia(path, mediaPath);
        var conversion = OefReader.Read(path);
        return conversion.Media.TryGetValue(mediaPath, out var data) ? data.ToArray() : throw new ExamFileError.MissingMedia([mediaPath]);
    }
}
