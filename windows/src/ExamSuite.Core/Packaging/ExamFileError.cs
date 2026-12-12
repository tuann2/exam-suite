using System.Globalization;
using ExamSuite.Core.Validation;

namespace ExamSuite.Core.Packaging;

/// <summary>Vì sao <c>exam.json</c> không hợp lệ (cùng các case của <c>JSONProblem</c> bản macOS). Giao diện dựng câu từ case và tham số.</summary>
public abstract record JsonProblem
{
    public sealed record NotUtf8 : JsonProblem;

    /// <summary>Không phân tích được; <c>Detail</c> là mô tả kỹ thuật, chỉ cho nhật ký.</summary>
    public sealed record Unparsable(string Detail) : JsonProblem;

    public sealed record RootNotObject : JsonProblem;

    public sealed record MissingFormatVersion : JsonProblem;

    public sealed record FormatVersionNotInteger : JsonProblem;

    /// <summary>Chỉ chế độ nghiêm: dấu phẩy thừa trước <c>}</c>/<c>]</c>; đường dẫn object/mảng, gốc là <c>&lt;gốc&gt;</c>.</summary>
    public sealed record TrailingCommas(IReadOnlyList<string> Paths) : JsonProblem;

    public sealed record MissingKey(string Path, string Key) : JsonProblem;

    /// <summary>Sai kiểu; <c>ExpectedType</c> là tên kỹ thuật (Int, String, Bool, UUID, Array, Object), không dịch.</summary>
    public sealed record TypeMismatch(string Path, string ExpectedType) : JsonProblem;

    /// <summary><c>null</c> ở chỗ cần giá trị.</summary>
    public sealed record ValueMissing(string Path, string ExpectedType) : JsonProblem;

    /// <summary>Giá trị không hợp lệ (UUID sai, mã lựa chọn sai, loại câu lạ, số không phải số nguyên); <c>Detail</c> kỹ thuật.</summary>
    public sealed record InvalidValue(string Path, string Detail) : JsonProblem;
}

public enum MigrationProblem
{
    MissingStep,
}

/// <summary>
/// Lỗi đọc gói <c>.exam</c> hay file <c>.oef</c> (cùng các case của <c>ExamFileError</c> bản macOS). Mỗi case có mã
/// (<see cref="Code"/>) và tham số để giao diện dựng câu bằng <c>.resw</c>; <c>Message</c> tiếng Việt chỉ cho nhật ký và
/// test, không lên giao diện.
/// </summary>
public abstract class ExamFileError : Exception
{
    private ExamFileError(string log) : base(log)
    {
    }

    /// <summary>Mã ổn định của case, cùng tên với case của bản macOS (<c>notAZipArchive</c>, <c>invalidJSON</c>…).</summary>
    public abstract string Code { get; }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string List(IReadOnlyList<string> paths) => string.Join(", ", paths);

    public sealed class NotAZipArchive() : ExamFileError("không đọc được dạng zip") // l10n-ignore
    {
        public override string Code => "notAZipArchive";
    }

    public sealed class MissingManifest() : ExamFileError("thiếu exam.json ở gốc gói") // l10n-ignore
    {
        public override string Code => "missingManifest";
    }

    public sealed class CorruptedEntry(string path) : ExamFileError($"không giải nén được {path}") // l10n-ignore
    {
        public string Path { get; } = path;
        public override string Code => "corruptedEntry";
    }

    public sealed class InvalidJson(JsonProblem problem) : ExamFileError($"exam.json không hợp lệ: {problem}") // l10n-ignore
    {
        public JsonProblem Problem { get; } = problem;
        public override string Code => "invalidJSON";
    }

    public sealed class UnsupportedVersion(long found, long supported)
        : ExamFileError($"đề cần app mới hơn (v{N(found)}, app hiểu tới v{N(supported)})") // l10n-ignore
    {
        public long Found { get; } = found;
        public long Supported { get; } = supported;
        public override string Code => "unsupportedVersion";
    }

    public sealed class InvalidVersion(long version) : ExamFileError($"formatVersion không hợp lệ: {N(version)}") // l10n-ignore
    {
        public long Version { get; } = version;
        public override string Code => "invalidVersion";
    }

    public sealed class UnknownFields(IReadOnlyList<string> paths) : ExamFileError($"trường lạ: {List(paths)}") // l10n-ignore
    {
        public IReadOnlyList<string> Paths { get; } = paths;
        public override string Code => "unknownFields";
    }

    public sealed class DuplicateJsonKeys(IReadOnlyList<string> paths) : ExamFileError($"khoá trùng: {List(paths)}") // l10n-ignore
    {
        public IReadOnlyList<string> Paths { get; } = paths;
        public override string Code => "duplicateJSONKeys";
    }

    public sealed class NullValues(IReadOnlyList<string> paths) : ExamFileError($"giá trị null: {List(paths)}") // l10n-ignore
    {
        public IReadOnlyList<string> Paths { get; } = paths;
        public override string Code => "nullValues";
    }

    public sealed class MissingMedia(IReadOnlyList<string> paths) : ExamFileError($"thiếu ảnh: {List(paths)}") // l10n-ignore
    {
        public IReadOnlyList<string> Paths { get; } = paths;
        public override string Code => "missingMedia";
    }

    public sealed class InvalidMediaPath(IReadOnlyList<string> paths) : ExamFileError($"đường dẫn ảnh sai: {List(paths)}") // l10n-ignore
    {
        public IReadOnlyList<string> Paths { get; } = paths;
        public override string Code => "invalidMediaPath";
    }

    /// <summary>Các vấn đề mức error theo thứ tự kiểm đề trả về (không gồm warning).</summary>
    public sealed class ValidationFailed(IReadOnlyList<ValidationIssue> issues) : ExamFileError($"đề có {N(issues.Count)} lỗi") // l10n-ignore
    {
        public IReadOnlyList<ValidationIssue> Issues { get; } = issues;
        public override string Code => "validationFailed";
    }

    public sealed class DuplicateEntry(string path) : ExamFileError($"nhiều entry cùng tên {path}") // l10n-ignore
    {
        public string Path { get; } = path;
        public override string Code => "duplicateEntry";
    }

    public sealed class TooLarge(string entry, long limit) : ExamFileError($"vượt giới hạn ở {entry} (tối đa {N(limit)})") // l10n-ignore
    {
        public string Entry { get; } = entry;
        public long Limit { get; } = limit;
        public override string Code => "tooLarge";
    }

    public sealed class TooDeep(int limit) : ExamFileError($"lồng quá {N(limit)} cấp") // l10n-ignore
    {
        public int Limit { get; } = limit;
        public override string Code => "tooDeep";
    }

    public sealed class MigrationFailed(long from, MigrationProblem reason)
        : ExamFileError($"không chuyển được từ v{N(from)}: {reason}") // l10n-ignore
    {
        public long From { get; } = from;
        public MigrationProblem Reason { get; } = reason;
        public override string Code => "migrationFailed";
    }

    /// <summary>File <c>.oef</c> của Open Exam Suite không đọc được (<see cref="OefReader"/>).</summary>
    public sealed class Oef(OefProblem problem) : ExamFileError($"File .oef không đọc được: {problem.LogMessage}") // l10n-ignore
    {
        public OefProblem Problem { get; } = problem;
        public override string Code => "oef";
    }

    /// <summary>Không đọc được file từ đĩa (quyền, file bị khoá, ổ rút ra); <c>Detail</c> kỹ thuật cho nhật ký.</summary>
    public sealed class Unreadable(string detail) : ExamFileError($"không đọc được file: {detail}") // l10n-ignore
    {
        public string Detail { get; } = detail;
        public override string Code => "unreadable";
    }
}
