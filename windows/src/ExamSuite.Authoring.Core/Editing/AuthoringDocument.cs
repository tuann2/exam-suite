using ExamSuite.Authoring.Draft;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;

namespace ExamSuite.Authoring.Editing;

/// <summary>
/// Một đề mở trong cửa sổ soạn đề (authoring.md): đề đang soạn, lịch sử Hoàn tác, file đang gắn (chưa lưu lần nào thì
/// không có), trạng thái đã sửa. Không giao diện; cửa sổ gọi <see cref="Perform"/> cho mỗi thao tác sửa.
/// </summary>
public sealed class AuthoringDocument
{
    private long _savedStateId;
    private bool _forcedDirty;

    private AuthoringDocument(ExamDraft draft, string? filePath, bool forcedDirty)
    {
        Draft = draft;
        FilePath = filePath;
        _forcedDirty = forcedDirty;
        History.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public ExamDraft Draft { get; }

    public UndoHistory History { get; } = new();

    /// <summary>File <c>.exam</c> đang gắn; <c>null</c> khi đề chưa lưu lần nào (Đề mới, kết quả Import đề…).</summary>
    public string? FilePath { get; private set; }

    /// <summary>Định danh của cửa sổ soạn đề (thư mục nháp khôi phục); khác id đề, vì cùng một đề có thể mở hai lần.</summary>
    public Guid DocumentId { get; private init; } = Guid.NewGuid();

    /// <summary>Có thay đổi chưa lưu: trạng thái khác lúc lưu gần nhất, hoặc đề chưa có file mà đã có nội dung đáng giữ.</summary>
    public bool IsDirty => _forcedDirty || History.StateId != _savedStateId;

    /// <summary>Đề hiện tại hoặc lịch sử thay đổi (Hoàn tác/Làm lại/Perform).</summary>
    public event EventHandler? Changed;

    public Exam Exam => Draft.Exam;

    public static AuthoringDocument New(DefaultContentNames? names = null) => new(ExamDraft.NewExam(names), null, forcedDirty: false);

    /// <summary>Đề chưa có file với nội dung có sẵn (kết quả Import đề…): coi là đã sửa để đóng thì hỏi lưu.</summary>
    public static AuthoringDocument Unsaved(Exam exam, IReadOnlyDictionary<string, byte[]> media) => new(new ExamDraft(exam, media), null, forcedDirty: true);

    /// <summary>
    /// Mở file <c>.exam</c> để sửa, đọc <b>dễ</b> (exam-format.md): đề có lỗi vẫn mở được. Lỗi gói (không phải zip, JSON hỏng,
    /// cần app mới hơn…) → <see cref="ExamFileError"/>.
    /// </summary>
    public static AuthoringDocument Open(string path, ExamPackageLimits? limits = null)
    {
        var (package, media) = ExamPackageReader.ReadWithMedia(path, ReadMode.Lenient, limits);
        return new AuthoringDocument(new ExamDraft(package.Exam, media), Path.GetFullPath(path), forcedDirty: false);
    }

    /// <summary>Nháp khôi phục: nội dung của nháp, gắn với file gốc (nếu có), luôn coi là đã sửa.</summary>
    internal static AuthoringDocument Recovered(Guid documentId, string draftPath, string? originalPath)
    {
        var (package, media) = ExamPackageReader.ReadWithMedia(draftPath, ReadMode.Lenient);
        return new AuthoringDocument(new ExamDraft(package.Exam, media), originalPath, forcedDirty: true) { DocumentId = documentId };
    }

    public IReadOnlyList<ValidationIssue> Validate() => Draft.Validate();

    /// <summary>
    /// Chạy một thao tác sửa và ghi vào lịch sử Hoàn tác. <paramref name="coalesceKey"/>: khoá của ô đang gõ (gộp đoạn gõ);
    /// thao tác cấu trúc truyền <c>null</c>. Thao tác lỗi (<see cref="ExamEditException"/>) không đổi đề, ném tiếp.
    /// </summary>
    public ExamEdit Perform(Func<ExamDraft, ExamEdit> operation, string? coalesceKey = null)
    {
        if (coalesceKey is null) History.BreakCoalescing();
        var inverse = operation(Draft);
        History.Record(inverse, coalesceKey);
        return inverse;
    }

    public ExamEdit? Undo() => History.Undo(Draft);

    public ExamEdit? Redo() => History.Redo(Draft);

    /// <summary>
    /// Lưu vào <paramref name="path"/> (mặc định file đang gắn): ghi file tạm cạnh file đích rồi thay (không để lại file nửa
    /// chừng; file đích cũ giữ nguyên khi lỗi). Lưu xong thì gắn với file đó và hết trạng thái đã sửa.
    /// </summary>
    public void Save(string? path = null)
    {
        var target = path ?? FilePath ?? throw new InvalidOperationException("Đề chưa có file: cần Lưu thành."); // l10n-ignore
        var (exam, media) = Draft.ForSaving();
        ExamPackageWriter.WriteAtomically(exam, media, target);
        FilePath = Path.GetFullPath(target);
        _savedStateId = History.StateId;
        _forcedDirty = false;
        History.BreakCoalescing();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static readonly HashSet<string> ReservedNames = new(
        new[] { "CON", "PRN", "AUX", "NUL" }.Concat(Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), "LPT" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) })),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Tên gợi ý cho Lưu thành: tên đề bỏ ký tự không hợp lệ trong tên file Windows, tối đa 120 ký tự (không cắt đôi cặp
    /// surrogate), không trùng tên thiết bị của Windows (CON, NUL, COM1…).
    /// </summary>
    public string SuggestedFileName()
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var name = new string(Exam.Title.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim();
        if (name.Length > 120) name = name[..(char.IsHighSurrogate(name[119]) ? 119 : 120)];
        name = name.Trim().TrimEnd('.').Trim();
        if (name.Length == 0 || ReservedNames.Contains(name)) name = "exam";
        return name + "." + ExamFormat.FileExtension;
    }
}
