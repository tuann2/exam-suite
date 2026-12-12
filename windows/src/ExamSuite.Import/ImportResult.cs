using System.Globalization;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;

namespace ExamSuite.Import;

/// <summary>
/// Kết quả chuyển đổi một file <c>.txt</c>/<c>.docx</c>/<c>.vce</c>/<c>.oef</c> thành đề (docs/product/import.md).
/// Chưa phải <see cref="Exam"/> hoàn chỉnh: tiêu đề, mã đề, ngưỡng đậu và thời gian do người dùng xác nhận trong hộp
/// thoại (import.md, Luồng bước 3), nên đề chỉ dựng qua <see cref="BuildExam"/> sau khi có <see cref="ImportConfirmation"/>.
/// </summary>
public sealed record ImportResult(
    Guid ExamId,
    IReadOnlyList<ExamSection> Sections,
    IReadOnlyDictionary<string, byte[]> Media,
    ImportReport Report,
    ImportSuggestions Suggestions,
    ImportSourceFormat SourceFormat,
    string? Instructions = null,
    bool HideAnswers = false)
{
    public int QuestionCount => Sections.Sum(s => s.Questions.Count);

    /// <summary>Dựng đề hoàn chỉnh từ giá trị người dùng đã xác nhận; tiêu đề/mã chuẩn hoá NFC, mã rỗng thành null.</summary>
    public Exam BuildExam(ImportConfirmation confirmation)
    {
        var rawCode = confirmation.Code is { } c ? TextNormalizer.Clean(c) : "";
        var code = rawCode.Length == 0 ? null : rawCode;
        return new Exam(
            FormatVersion: Exam.CurrentFormatVersion,
            Id: ExamId,
            Title: TextNormalizer.Clean(confirmation.Title),
            Code: code,
            PassPercent: confirmation.PassPercent,
            TimeLimitMinutes: confirmation.TimeLimitMinutes,
            HideAnswers: HideAnswers,
            Instructions: Instructions,
            Sections: Sections);
    }
}

/// <summary>Giá trị người dùng xác nhận trong hộp thoại Import đề.</summary>
public sealed record ImportConfirmation(string Title, string? Code, int PassPercent, int TimeLimitMinutes);

/// <summary>Giá trị gợi ý lấy từ file; null = file không có, hộp thoại để trống và bắt nhập.</summary>
public sealed record ImportSuggestions(string Title, string? Code = null, int? PassPercent = null, int? TimeLimitMinutes = null);

public enum ImportSourceFormat
{
    Txt,
    Docx,
    Vce,
    Oef,
}

public static class ImportSourceFormats
{
    public static readonly IReadOnlyList<string> SupportedExtensions = ["txt", "docx", "vce", "oef"];

    public static ImportSourceFormat? FromExtension(string? extension) =>
        extension?.TrimStart('.').ToLowerInvariant() switch
        {
            "txt" => ImportSourceFormat.Txt,
            "docx" => ImportSourceFormat.Docx,
            "vce" => ImportSourceFormat.Vce,
            "oef" => ImportSourceFormat.Oef,
            _ => null,
        };
}

public enum ImportSeverity
{
    Dropped,
    Warning,
}

/// <summary>Mã ổn định của từng loại mục báo cáo import.</summary>
public enum ImportIssueCode
{
    NoOptions,
    TextBeforeFirstQuestion,
    OptionLabelOutOfOrder,
    OptionLabelsShifted,
    MissingAnswer,
    AnswerUnreadable,
    ConflictingAnswer,
    UnrecognizedText,
    InvalidCode,
    InvalidPassingScore,
    InvalidTimeLimit,
    ExtraImage,
    ImageOutsideQuestionText,
    UnsupportedImageFormat,
    ImageNotFound,
    ImageTooLarge,
    InvalidNumbering,
    TableConverted,
    TooManyOptions,
    MojibakeFixed,
    MojibakeSuspected,
    UnsupportedQuestionType,
    UnreadableQuestion,
    UnsupportedContent,
    FormattingDropped,
    MultipleGroups,
    UnexpectedAnswerFormat,
    UnknownSection,
    AssumedEncoding,
    UnknownField,
    EmptySection,
    UntitledSection,
    DuplicateOptionLetter,
    AnswerNotInOptions,
}

public static class ImportIssueCodes
{
    public static ImportSeverity Severity(this ImportIssueCode code) => code switch
    {
        ImportIssueCode.NoOptions or ImportIssueCode.UnsupportedQuestionType or ImportIssueCode.UnreadableQuestion => ImportSeverity.Dropped,
        _ => ImportSeverity.Warning,
    };
}

/// <summary>Vị trí trong file gốc.</summary>
public sealed record ImportLocation(int? QuestionNumber = null, int? Line = null)
{
    public static readonly ImportLocation StartOfFile = new();

    public string LogDescription // l10n-ignore
    {
        get
        {
            var parts = new List<string>(2);
            if (QuestionNumber is { } q) parts.Add("câu " + q.ToString(CultureInfo.InvariantCulture)); // l10n-ignore
            if (Line is { } l) parts.Add("dòng " + l.ToString(CultureInfo.InvariantCulture)); // l10n-ignore
            return parts.Count == 0 ? "đầu file" : string.Join(", ", parts); // l10n-ignore
        }
    }
}

/// <summary>Một mục của báo cáo import.</summary>
public sealed record ImportReportEntry(
    ImportIssueCode Code,
    ImportLocation Location,
    Guid? QuestionId,
    ImportIssueDetail Detail,
    int Occurrences = 1,
    bool IsSummary = false)
{
    public ImportSeverity Severity => Code.Severity();
}

/// <summary>Báo cáo import: mỗi mã giữ chi tiết 1.000 mục đầu, phần còn lại gộp thành một mục tóm tắt.</summary>
public sealed record ImportReport(IReadOnlyList<ImportReportEntry> Entries)
{
    public static readonly ImportReport Empty = new([]);

    public int DroppedCount => Entries.Where(e => e.Severity == ImportSeverity.Dropped).Sum(e => e.Occurrences);

    public int WarningCount => Entries.Where(e => e.Severity == ImportSeverity.Warning).Sum(e => e.Occurrences);
}

public enum ImportPhase
{
    Reading,
    Converting,
    Finished,
}

public sealed record ImportProgress(ImportPhase Phase, double FractionCompleted);

internal sealed class ProgressReporter(Action<ImportProgress>? handler)
{
    private double _last = -1.0;

    public void Report(ImportPhase phase, double fraction)
    {
        var value = Math.Min(Math.Max(fraction, _last), 1.0);
        _last = value;
        handler?.Invoke(new ImportProgress(phase, value));
    }
}

/// <summary>Giới hạn khi import, chống file bất thường và zip bomb (import.md, Giới hạn).</summary>
public sealed record ImportLimits(
    long TextBytes = 32L << 20,
    long XmlPartBytes = 128L << 20,
    long MediaEntryBytes = 50L << 20,
    long TotalUncompressedBytes = 1L << 30,
    int EntryCount = 20_000,
    int MaxXmlDepth = 128,
    long VceBytes = 64L << 20,
    long OefBytes = 1L << 30)
{
    public static readonly ImportLimits Default = new();
}

public static class ImportDefaults
{
    public const string SharedSectionTitle = "Phần chung"; // l10n-ignore
}

/// <summary>Lỗi file không đọc được hoặc không có câu nào; giao diện dựng câu báo theo case và tham số.</summary>
public abstract class ImportException(string logMessage) : Exception(logMessage)
{
    public sealed class UnsupportedFileType(string extension)
        : ImportException($"Không import được file \".{extension}\".") // l10n-ignore
    {
        public string Extension { get; } = extension;
    }

    public sealed class UnreadableFile(ImportReadProblem problem)
        : ImportException("Không đọc được file: " + problem.LogMessage) // l10n-ignore
    {
        public ImportReadProblem Problem { get; } = problem;
    }

    public sealed class NotUtf8()
        : ImportException("File .txt phải mã hoá UTF-8.") // l10n-ignore
    {
    }

    public sealed class NotADocx()
        : ImportException("File không phải tài liệu Word .docx hợp lệ.") // l10n-ignore
    {
    }

    public sealed class CorruptedPart(string partPath)
        : ImportException("Không giải nén được " + partPath) // l10n-ignore
    {
        public string PartPath { get; } = partPath;
    }

    public sealed class InvalidXml(string partPath, XmlProblem detail)
        : ImportException($"XML hỏng ở {partPath}: {detail.LogMessage}") // l10n-ignore
    {
        public string PartPath { get; } = partPath;
        public XmlProblem Detail { get; } = detail;
    }

    public sealed class TooLarge(ImportSizeLimit what, long limit)
        : ImportException($"Vượt giới hạn ở {what.LogName} ({limit.ToString(CultureInfo.InvariantCulture)})") // l10n-ignore
    {
        public ImportSizeLimit What { get; } = what;
        public long Limit { get; } = limit;
    }

    public sealed class TooDeep(string partPath, int limit)
        : ImportException($"XML lồng quá {limit.ToString(CultureInfo.InvariantCulture)} cấp ở {partPath}") // l10n-ignore
    {
        public string PartPath { get; } = partPath;
        public int Limit { get; } = limit;
    }

    public sealed class NoQuestions(int dropped)
        : ImportException($"Không có câu hỏi nào dùng được (bỏ {dropped.ToString(CultureInfo.InvariantCulture)} câu).") // l10n-ignore
    {
        public int Dropped { get; } = dropped;
    }

    public sealed class UnreadableVce(VceProblem problem)
        : ImportException("File .vce không đọc được: " + problem.LogMessage) // l10n-ignore
    {
        public VceProblem Problem { get; } = problem;
    }

    public sealed class UnreadableOef(OefProblem problem)
        : ImportException("File .oef không đọc được: " + problem.LogMessage) // l10n-ignore
    {
        public OefProblem Problem { get; } = problem;
    }
}
