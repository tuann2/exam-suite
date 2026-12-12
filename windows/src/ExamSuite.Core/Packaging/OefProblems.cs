using System.Globalization;

namespace ExamSuite.Core.Packaging;

// Lỗi có mã của bộ đọc `.oef` (docs/product/exam-format.md, mục File `.oef`), cùng các case của `OEFProblem` bản macOS.
// `LogMessage` là câu tiếng Việt cho nhật ký và test; giao diện dựng câu từ case và tham số (`.resw`).

/// <summary>Vị trí của một câu trong file <c>.oef</c>: thứ tự phần và câu trong phần, đếm từ 0 theo file (kể cả phần và câu bị bỏ).</summary>
public sealed record OefPlace(int Section, int Question)
{
    /// <summary>"phần 2, câu 3": đếm từ 1, tiếng Việt cho nhật ký và test.</summary>
    public string LogDescription =>
        $"phần {(Section + 1).ToString(CultureInfo.InvariantCulture)}, câu {(Question + 1).ToString(CultureInfo.InvariantCulture)}"; // l10n-ignore

    /// <summary>Dạng của oracle (<c>0/1</c>).</summary>
    public string Oracle => $"{Section.ToString(CultureInfo.InvariantCulture)}/{Question.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>Giới hạn khi đọc <c>.oef</c>, chống file dựng có chủ đích. Mặc định theo trần của gói <c>.exam</c>.</summary>
public sealed record OefLimits
{
    public OefLimits(long? fileBytes = null, long? imageBytes = null, long? textBytes = null, int elementCount = 500_000, int listedItems = 20)
    {
        FileBytes = fileBytes ?? ExamPackageLimits.Default.TotalUncompressedBytes;
        ImageBytes = imageBytes ?? ExamPackageLimits.Default.MediaEntryBytes;
        TextBytes = textBytes ?? ExamPackageLimits.Default.ManifestBytes;
        ElementCount = elementCount;
        ListedItems = Math.Max(1, listedItems);
    }

    /// <summary>Kích thước file tối đa, byte (bằng tổng giải nén của gói <c>.exam</c>).</summary>
    public long FileBytes { get; }

    /// <summary>Kích thước tối đa của mỗi ảnh, byte.</summary>
    public long ImageBytes { get; }

    /// <summary>Tổng độ dài (byte UTF-8) của mọi chuỗi tối đa (bằng trần <c>exam.json</c>); kiểm trước khi kiểm UTF-8.</summary>
    public long TextBytes { get; }

    /// <summary>Tổng số phần, câu, lựa chọn và đáp án (phần tử của Answers) tối đa.</summary>
    public int ElementCount { get; }

    /// <summary>Số mục giữ lại trong danh sách của câu báo; ít nhất 1.</summary>
    public int ListedItems { get; }

    public static readonly OefLimits Default = new();
}

/// <summary>Giới hạn nào của <see cref="OefLimits"/> bị vượt; <c>Raw</c> cùng tên với bản macOS.</summary>
public enum OefLimit
{
    File,
    Text,
    Elements,
}

/// <summary>Vì sao file <c>.oef</c> không đọc được (<see cref="ExamFileError.Oef"/>).</summary>
public abstract record OefProblem
{
    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>.oef</c> bản cũ của Open Exam Suite (zip + XML, hoặc BinaryFormatter của .NET).</summary>
    public sealed record LegacyFormat : OefProblem;

    /// <summary>Dây Protobuf hỏng hoặc file không phải <c>.oef</c>. <c>Offset</c>: vị trí byte (từ 0) nơi phát hiện.</summary>
    public sealed record Malformed(long Offset) : OefProblem;

    /// <summary>File không có câu hỏi nào (sau khi bỏ phần không có câu).</summary>
    public sealed record NoQuestions : OefProblem;

    /// <summary>Vượt giới hạn của <see cref="OefLimits"/>. <c>Value</c>: byte hoặc số phần tử.</summary>
    public sealed record TooLarge(OefLimit Limit, long Value) : OefProblem;

    /// <summary>Ảnh của câu vượt <see cref="OefLimits.ImageBytes"/>.</summary>
    public sealed record ImageTooLarge(OefPlace Place, long Limit) : OefProblem;

    /// <summary>Trường không có trong định dạng đã biết, dạng <c>sections[0].questions[2].#9</c>.</summary>
    public sealed record UnknownFields(IReadOnlyList<string> Paths) : OefProblem
    {
        public bool Equals(UnknownFields? other) => other is not null && Paths.SequenceEqual(other.Paths);

        public override int GetHashCode() => Paths.Count;
    }

    /// <summary>Ngưỡng đậu không phải số trong thang 0–1000.</summary>
    public sealed record PassmarkOutOfRange : OefProblem;

    /// <summary>Ảnh không thuộc png, jpg, gif, webp, heic (nhận theo byte đầu).</summary>
    public sealed record UnsupportedImage(OefPlace Place) : OefProblem;

    /// <summary>Câu có quá 26 lựa chọn. <c>Count</c>: số lựa chọn trong file.</summary>
    public sealed record TooManyOptions(OefPlace Place, int Count) : OefProblem;

    /// <summary>Hai lựa chọn của một câu cùng chữ cái. <c>Letter</c>: chữ cái (hoặc <c>U+XXXX</c>).</summary>
    public sealed record DuplicateOptionLetter(OefPlace Place, string Letter) : OefProblem;

    /// <summary>Đáp án không khớp chữ cái của lựa chọn nào trong câu.</summary>
    public sealed record AnswerNotInOptions(OefPlace Place, IReadOnlyList<string> Letters) : OefProblem
    {
        public bool Equals(AnswerNotInOptions? other) => other is not null && Place == other.Place && Letters.SequenceEqual(other.Letters);

        public override int GetHashCode() => Place.GetHashCode();
    }

    public static string RawName(OefLimit limit) => limit switch
    {
        OefLimit.File => "file",
        OefLimit.Text => "text",
        _ => "elements",
    };

    /// <summary>Câu tiếng Việt (nhật ký, test), phần sau "File .oef không đọc được: ".</summary>
    public string LogMessage => this switch // l10n-ignore
    {
        LegacyFormat => "file .oef bản cũ (trước Open Exam Suite 4). Mở file bằng Open Exam Suite rồi lưu lại để có bản mới.", // l10n-ignore
        Malformed m => $"dữ liệu hỏng ở byte {N(m.Offset)}, hoặc file không phải đề của Open Exam Suite.", // l10n-ignore
        NoQuestions => "file không có câu hỏi nào.", // l10n-ignore
        TooLarge { Limit: OefLimit.File } t => $"file vượt giới hạn {N(t.Value)} byte.", // l10n-ignore
        TooLarge { Limit: OefLimit.Text } t => $"phần chữ của file vượt giới hạn {N(t.Value)} byte.", // l10n-ignore
        TooLarge t => $"file có quá {N(t.Value)} phần, câu, lựa chọn và đáp án.", // l10n-ignore
        ImageTooLarge i => $"ảnh của {i.Place.LogDescription} vượt giới hạn {N(i.Limit)} byte.", // l10n-ignore
        UnknownFields u => $"file có trường không được hỗ trợ: {string.Join(", ", u.Paths)}.", // l10n-ignore
        PassmarkOutOfRange => "ngưỡng đậu không nằm trong thang 0–1000.", // l10n-ignore
        UnsupportedImage u => $"ảnh của {u.Place.LogDescription} không thuộc loại được hỗ trợ (png, jpg, gif, webp, heic).", // l10n-ignore
        TooManyOptions t => $"{t.Place.LogDescription} có {N(t.Count)} lựa chọn (tối đa 26).", // l10n-ignore
        DuplicateOptionLetter d => $"{d.Place.LogDescription} có hai lựa chọn cùng chữ {d.Letter}.", // l10n-ignore
        AnswerNotInOptions a => $"đáp án {string.Join(", ", a.Letters)} của {a.Place.LogDescription} không khớp lựa chọn nào.", // l10n-ignore
        _ => ToString(),
    };
}

/// <summary>
/// Chỗ bộ đọc <c>.oef</c> đã sửa hoặc bỏ khi đọc ở chế độ dễ (<see cref="ReadMode.Lenient"/>, bản Admin: báo cáo import),
/// cùng các case của <c>OEFNote</c> bản macOS và oracle <c>fixtures/oef/expected.json</c>.
/// </summary>
public abstract record OefNote
{
    public sealed record UnknownField(string Path) : OefNote;
    public sealed record InvalidCode(string Value) : OefNote;
    public sealed record PassmarkOutOfRange : OefNote;
    public sealed record TimeLimitOutOfRange(int Value) : OefNote;
    public sealed record EmptySection(int Section) : OefNote;
    public sealed record UntitledSection(int Section) : OefNote;
    public sealed record NoOptions(OefPlace Place) : OefNote;
    public sealed record TooManyOptions(OefPlace Place, int Count) : OefNote;
    public sealed record DuplicateOptionLetter(OefPlace Place, string Letter) : OefNote;
    public sealed record AnswerNotInOptions(OefPlace Place, IReadOnlyList<string> Letters) : OefNote
    {
        public bool Equals(AnswerNotInOptions? other) => other is not null && Place == other.Place && Letters.SequenceEqual(other.Letters);
        public override int GetHashCode() => Place.GetHashCode();
    }
    public sealed record UnsupportedImage(OefPlace Place) : OefNote;
    public sealed record ImageTooLarge(OefPlace Place, long Limit) : OefNote;

    /// <summary>Chuỗi mã của oracle <c>fixtures/oef/expected.json</c> (mục <c>lenient.notes</c>).</summary>
    public string Oracle => this switch
    {
        UnknownField u => "unknownField:" + u.Path,
        InvalidCode c => "invalidCode:" + c.Value,
        PassmarkOutOfRange => "passmarkOutOfRange",
        TimeLimitOutOfRange t => "timeLimitOutOfRange:" + t.Value.ToString(CultureInfo.InvariantCulture),
        EmptySection e => "emptySection:" + e.Section.ToString(CultureInfo.InvariantCulture),
        UntitledSection u => "untitledSection:" + u.Section.ToString(CultureInfo.InvariantCulture),
        NoOptions n => "noOptions:" + n.Place.Oracle,
        TooManyOptions t => "tooManyOptions:" + t.Place.Oracle + ":" + t.Count.ToString(CultureInfo.InvariantCulture),
        DuplicateOptionLetter d => "duplicateOptionLetter:" + d.Place.Oracle + ":" + d.Letter,
        AnswerNotInOptions a => "answerNotInOptions:" + a.Place.Oracle + ":" + string.Join(",", a.Letters),
        UnsupportedImage u => "unsupportedImage:" + u.Place.Oracle,
        ImageTooLarge i => "imageTooLarge:" + i.Place.Oracle,
        _ => ToString(),
    };
}
