using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Data;

/// <summary>Bản app: Học viên đọc nghiêm, Admin đọc dễ (exam-format.md; ADR 0003).</summary>
public enum AppVariant
{
    Student,
    Admin,
}

/// <summary>Thông tin thẻ đề lưu trong kho, để Thư viện hiện ngay khi mở app trước khi kiểm xong file (library.md).</summary>
public sealed record ExamSummary(
    string Title,
    string? Code,
    int QuestionCount,
    int SectionCount,
    int ImageCount,
    int TimeLimitMinutes,
    int PassPercent,
    bool HideAnswers,
    long FormatVersion)
{
    public static ExamSummary Of(Exam exam, int imageCount) => new(
        exam.Title,
        exam.Code,
        exam.QuestionCount,
        exam.Sections.Count,
        imageCount,
        (int)Math.Clamp(exam.TimeLimitMinutes, int.MinValue, int.MaxValue),
        (int)Math.Clamp(exam.PassPercent, int.MinValue, int.MaxValue),
        exam.HideAnswers,
        exam.FormatVersion);
}

/// <summary>Kích thước và thời gian sửa file lần đọc trước: khác thì đọc lại (library.md, Làm mới trạng thái).</summary>
public sealed record FileFacts(long Size, DateTime LastWriteUtc)
{
    public static FileFacts? Of(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileFacts(info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>Một mục thư viện như lưu trong kho: file đề tham chiếu tại chỗ bằng đường dẫn đầy đủ (QW5).</summary>
public sealed record LibraryEntry(
    Guid ExamId,
    string Path,
    bool IsSample,
    DateTimeOffset AddedAt,
    FileFacts? Facts,
    ExamSummary Summary)
{
    public bool IsOef => ExamSourceReader.IsOef(Path);
}

/// <summary>Vì sao một file đề không dùng được như bình thường (lý do có mã; giao diện dựng câu từ đó).</summary>
/// <param name="ErrorCount">Lỗi kiểm đề: tổng số lỗi mức error (<c>Error</c> chỉ giữ lỗi đầu).</param>
public sealed record FileProblem(FileProblemKind Kind, ExamFileError? Error = null, string? FileName = null, int ErrorCount = 0)
{
    public static FileProblem From(ExamFileError error) => new(FileProblemKind.Package, error);
}

public enum FileProblemKind
{
    /// <summary>Lỗi đọc gói hay <c>.oef</c> (kể cả lỗi kiểm đề, không đọc được từ đĩa): xem <see cref="FileProblem.Error"/>.</summary>
    Package,

    /// <summary>File chọn không có ở đường dẫn đó.</summary>
    FileNotFound,

    /// <summary>Không phải file đề (đuôi khác <c>.exam</c>, <c>.oef</c>).</summary>
    NotExamFile,

    /// <summary>Đề mẫu đi kèm app không đọc hay ghi được.</summary>
    SampleUnavailable,
}

/// <summary>Trạng thái của một mục thư viện (bảng trạng thái trong docs/product/library.md).</summary>
public enum EntryStatusKind
{
    Ready,
    Checking,
    Missing,
    Corrupt,
    NeedsNewerApp,

    /// <summary>Đề có lỗi (bản Học viên): đọc nghiêm thất bại.</summary>
    Invalid,

    /// <summary>Có lỗi (bản Admin): đọc dễ được nhưng bản Học viên sẽ từ chối.</summary>
    ReadableWithIssues,
}

public sealed record EntryStatus(EntryStatusKind Kind, FileProblem? Problem = null)
{
    public static readonly EntryStatus Ready = new(EntryStatusKind.Ready);
    public static readonly EntryStatus Checking = new(EntryStatusKind.Checking);
    public static readonly EntryStatus Missing = new(EntryStatusKind.Missing);

    /// <summary>Thuộc bộ lọc Sẵn sàng; chỉ đề Sẵn sàng mới bật Luyện tập/Thi.</summary>
    public bool IsReady => Kind == EntryStatusKind.Ready;

    /// <summary>Thuộc bộ lọc Có vấn đề: mọi trạng thái trừ Sẵn sàng và Đang kiểm tra.</summary>
    public bool HasProblem => Kind is not (EntryStatusKind.Ready or EntryStatusKind.Checking);
}

/// <summary>Một lần thi đã nộp, lưu trong kho (exam-taking.md, Dữ liệu một lần thi); chi tiết ở <c>Payload</c> (AttemptPayload).</summary>
public sealed record AttemptRecord(
    Guid Id,
    Guid ExamId,
    string ExamTitle,
    string CandidateName,
    string Mode,
    DateTimeOffset StartedAt,
    DateTimeOffset SubmittedAt,
    double ElapsedSeconds,
    int Score1000,
    int Percent,
    bool Passed,
    int Total,
    int Correct,
    string Payload);
