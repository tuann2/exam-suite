using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Data;

/// <summary>Kết luận khi đọc một file đề.</summary>
public enum VerdictKind
{
    /// <summary>Đọc được theo chế độ của bản app.</summary>
    Ready,

    /// <summary>Đọc dễ được nhưng đọc nghiêm thất bại (Học viên: Đề có lỗi; Admin: Có lỗi).</summary>
    FailsStrict,

    /// <summary>Không đọc được kể cả ở chế độ dễ.</summary>
    Corrupt,

    /// <summary><c>formatVersion</c> lớn hơn app hiểu.</summary>
    NeedsNewerApp,
}

/// <summary>Kết quả đọc một file: kết luận, lý do (khi không Sẵn sàng), id đề và thông tin thẻ khi đọc được ít nhất ở chế độ dễ.</summary>
public sealed record Inspection(VerdictKind Verdict, FileProblem? Problem, Guid? ExamId, ExamSummary? Summary, FileFacts? Facts)
{
    /// <summary>Trạng thái trên thẻ theo bản app.</summary>
    public EntryStatus StatusFor(AppVariant variant) => Verdict switch
    {
        VerdictKind.Ready => EntryStatus.Ready,
        VerdictKind.FailsStrict => new EntryStatus(variant == AppVariant.Admin ? EntryStatusKind.ReadableWithIssues : EntryStatusKind.Invalid, Problem),
        VerdictKind.NeedsNewerApp => new EntryStatus(EntryStatusKind.NeedsNewerApp, Problem),
        _ => new EntryStatus(EntryStatusKind.Corrupt, Problem),
    };

    /// <summary>Thêm được vào Thư viện: bản Học viên chỉ đề Sẵn sàng (library.md phương án 2), bản Admin cả đề có lỗi.</summary>
    public bool IsAcceptedBy(AppVariant variant) =>
        Verdict == VerdictKind.Ready || (variant == AppVariant.Admin && Verdict == VerdictKind.FailsStrict);
}

/// <summary>
/// Đọc và phân loại file đề như <c>ExamFileInspector</c> của bản macOS: đọc nghiêm trước, được thì Sẵn sàng. Không được
/// thì đọc dễ: được → "đọc dễ được, đọc nghiêm thất bại", lý do là lỗi của lần đọc nghiêm; không được → File hỏng hoặc
/// Cần app mới hơn. Lỗi mà đọc dễ chắc chắn cũng gặp thì không đọc lại. File <c>.oef</c> (W2) chỉ có đọc nghiêm: lỗi
/// mà đọc dễ có thể qua được phân loại "đọc nghiêm thất bại" không kèm id đề (đọc dễ <c>.oef</c> đến ở W4b).
/// </summary>
public static class ExamFileInspector
{
    public static Inspection Inspect(string path)
    {
        var facts = FileFacts.Of(path);
        if (facts is null)
        {
            return new Inspection(VerdictKind.Corrupt, new FileProblem(FileProblemKind.FileNotFound, FileName: System.IO.Path.GetFileName(path)), null, null, null);
        }
        if (ExamSourceReader.IsOef(path)) return InspectOef(path, facts);
        ExamFileError strictError;
        try
        {
            var package = ExamPackageReader.Read(path, ReadMode.Strict);
            return new Inspection(VerdictKind.Ready, null, package.Exam.Id, ExamSummary.Of(package.Exam, package.MediaPaths.Count), facts);
        }
        catch (ExamFileError e)
        {
            strictError = e;
        }
        if (!LenientMightSucceed(strictError)) return Unreadable(strictError, facts);
        try
        {
            var package = ExamPackageReader.Read(path, ReadMode.Lenient);
            return new Inspection(VerdictKind.FailsStrict, Reason(strictError), package.Exam.Id, ExamSummary.Of(package.Exam, package.MediaPaths.Count), facts);
        }
        catch (ExamFileError e)
        {
            return Unreadable(e, facts);
        }
    }

    private static Inspection InspectOef(string path, FileFacts facts)
    {
        try
        {
            var conversion = OefReader.Read(path);
            return new Inspection(VerdictKind.Ready, null, conversion.Exam.Id, ExamSummary.Of(conversion.Exam, conversion.Media.Count), facts);
        }
        catch (ExamFileError e)
        {
            return LenientMightSucceed(e)
                ? new Inspection(VerdictKind.FailsStrict, Reason(e), null, null, facts)
                : Unreadable(e, facts);
        }
    }

    private static Inspection Unreadable(ExamFileError error, FileFacts facts) =>
        error is ExamFileError.UnsupportedVersion
            ? new Inspection(VerdictKind.NeedsNewerApp, FileProblem.From(error), null, null, facts)
            : new Inspection(VerdictKind.Corrupt, FileProblem.From(error), null, null, facts);

    /// <summary>Lỗi kiểm đề chỉ giữ số lỗi và lỗi đầu (đề 2.000 câu có thể có hàng nghìn lỗi), như <c>FileProblemReason</c> bản macOS.</summary>
    private static FileProblem Reason(ExamFileError error) => error switch
    {
        ExamFileError.ValidationFailed { Issues.Count: > 1 } v =>
            new FileProblem(FileProblemKind.Package, new ExamFileError.ValidationFailed([v.Issues[0]]), ErrorCount: v.Issues.Count),
        ExamFileError.ValidationFailed { Issues.Count: 1 } v =>
            new FileProblem(FileProblemKind.Package, v, ErrorCount: 1),
        _ => FileProblem.From(error),
    };

    /// <summary>
    /// <c>false</c> với lỗi xảy ra trước mọi bước chỉ có ở chế độ nghiêm (zip hỏng, phiên bản, quá lớn…): đọc dễ sẽ gặp
    /// đúng lỗi đó. Cùng bảng với <c>ExamFileInspector.lenientMightSucceed</c> của bản macOS.
    /// </summary>
    public static bool LenientMightSucceed(ExamFileError error) => error switch
    {
        ExamFileError.InvalidJson or ExamFileError.UnknownFields or ExamFileError.DuplicateJsonKeys or ExamFileError.NullValues
            or ExamFileError.MissingMedia or ExamFileError.InvalidMediaPath or ExamFileError.ValidationFailed => true,
        ExamFileError.Oef { Problem: OefProblem.UnknownFields or OefProblem.PassmarkOutOfRange or OefProblem.UnsupportedImage
            or OefProblem.ImageTooLarge or OefProblem.TooManyOptions or OefProblem.DuplicateOptionLetter or OefProblem.AnswerNotInOptions } => true,
        _ => false,
    };

    /// <summary>Đề đọc nghiêm từ file của Thư viện cho phiên thi (cả <c>.exam</c> lẫn <c>.oef</c>).</summary>
    public static Exam ReadForSession(string path) => ExamSourceReader.ReadStrict(path).Exam;
}
