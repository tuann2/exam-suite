using ExamSuite.Core.Model;

namespace ExamSuite.Authoring.Draft;

/// <summary>Vị trí một câu: chỉ số phần và chỉ số câu trong phần, từ 0, theo thứ tự trong file.</summary>
public readonly record struct QuestionPath(int Section, int Question);

/// <summary>Thuộc tính cấp đề sửa được (authoring.md, Thuộc tính đề). <c>Id</c>, <c>FormatVersion</c> không sửa ở đây.</summary>
public sealed record ExamProperties(string Title, string? Code, long PassPercent, long TimeLimitMinutes, bool HideAnswers, string? Instructions)
{
    public static ExamProperties Of(Exam exam) =>
        new(exam.Title, exam.Code, exam.PassPercent, exam.TimeLimitMinutes, exam.HideAnswers, exam.Instructions);
}

/// <summary>
/// Một thay đổi nguyên thuỷ trên đề đang soạn. <see cref="ExamDraft.Apply"/> thực hiện nó và trả về thay đổi ngược; áp thay
/// đổi ngược đưa đề về đúng trạng thái trước (Hoàn tác), áp thay đổi ngược của nó là Làm lại. Địa chỉ theo <b>chỉ số</b>
/// (không theo id) để luôn rõ ràng kể cả với đề đọc dễ có id trùng. Thay đổi trong một câu (nội dung, lựa chọn, đáp án
/// đúng, loại, ảnh, giải thích) đều là <see cref="ReplaceQuestion"/>: thay đổi ngược là bản chụp đúng câu đó.
/// </summary>
public abstract record ExamEdit
{
    public sealed record SetProperties(ExamProperties Properties) : ExamEdit;

    public sealed record InsertSection(ExamSection Section, int Index) : ExamEdit;

    public sealed record RemoveSection(int Index) : ExamEdit;

    public sealed record SetSectionTitle(string Title, int Index) : ExamEdit;

    /// <summary>Phần mới ở vị trí i là phần cũ ở vị trí <c>Order[i]</c>.</summary>
    public sealed record PermuteSections(IReadOnlyList<int> Order) : ExamEdit;

    public sealed record InsertQuestion(Question Question, QuestionPath At) : ExamEdit;

    public sealed record RemoveQuestion(QuestionPath At) : ExamEdit;

    /// <summary>Chuyển một câu (giữ id). <c>To</c> là vị trí cuối cùng, tính trên phần đích sau khi đã gỡ câu khỏi chỗ cũ.</summary>
    public sealed record MoveQuestion(QuestionPath From, QuestionPath To) : ExamEdit;

    /// <summary>Câu mới ở vị trí i của phần là câu cũ ở vị trí <c>Order[i]</c>.</summary>
    public sealed record PermuteQuestions(int Section, IReadOnlyList<int> Order) : ExamEdit;

    public sealed record ReplaceQuestion(Question Question, QuestionPath At) : ExamEdit;

    /// <summary>Thêm byte ảnh dưới đường dẫn <c>media/…</c>. Đã có cùng đường dẫn cùng byte thì không làm gì; khác byte thì lỗi.</summary>
    public sealed record InsertMedia(string Path, byte[] Data) : ExamEdit;

    public sealed record RemoveMedia(string Path) : ExamEdit;

    /// <summary>Áp lần lượt; lỗi giữa chừng thì đề giữ nguyên như trước cả nhóm.</summary>
    public sealed record Group(IReadOnlyList<ExamEdit> Edits) : ExamEdit;

    /// <summary>Thay đổi không làm gì (thay đổi ngược của thao tác không đổi đề).</summary>
    public static readonly ExamEdit None = new Group([]);

    /// <summary>Chắc chắn không đổi đề (nhóm rỗng, hoặc chỉ gồm nhóm rỗng).</summary>
    public bool IsEmpty => this is Group g && g.Edits.All(e => e.IsEmpty);
}

/// <summary>Mã lỗi khi sửa đề (giao diện dựng câu báo theo mã và đối số; không có câu tiếng Việt ở đây).</summary>
public enum ExamEditErrorCode
{
    SectionNotFound,
    QuestionNotFound,
    InvalidSectionIndex,
    InvalidQuestionPath,
    InvalidOptionIndex,
    InvalidPermutation,
    /// <summary>Đã có 26 lựa chọn (A–Z).</summary>
    TooManyOptions,
    /// <summary>Đuôi ảnh không thuộc png, jpg, jpeg, gif, webp, heic. <c>Text</c>: đuôi.</summary>
    UnsupportedImageType,
    /// <summary>Ảnh lớn hơn giới hạn mỗi ảnh. <c>Value</c>: số byte, <c>Limit</c>: giới hạn.</summary>
    ImageTooLarge,
    /// <summary>Thêm ảnh làm tổng dung lượng gói vượt giới hạn đọc. <c>Limit</c>: giới hạn.</summary>
    PackageTooLarge,
    /// <summary>Thêm ảnh làm số entry của gói vượt giới hạn đọc. <c>Limit</c>: giới hạn.</summary>
    TooManyImages,
    /// <summary>Đường dẫn ảnh đã có với nội dung khác: không ghi đè. <c>Text</c>: đường dẫn.</summary>
    MediaNameCollision,
}

/// <summary>Lỗi khi sửa đề; thao tác lỗi không đổi đề.</summary>
public sealed class ExamEditException(ExamEditErrorCode code, string? text = null, long value = 0, long limit = 0)
    : Exception(code.ToString() + (text is null ? "" : ": " + text))
{
    public ExamEditErrorCode Code { get; } = code;

    public string? Text { get; } = text;

    public long Value { get; } = value;

    public long Limit { get; } = limit;
}
