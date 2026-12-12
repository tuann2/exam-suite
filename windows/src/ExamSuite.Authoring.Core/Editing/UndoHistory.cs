using ExamSuite.Authoring.Draft;

namespace ExamSuite.Authoring.Editing;

/// <summary>
/// Lịch sử Hoàn tác / Làm lại của một đề đang soạn (authoring.md, mục Lưu, hoàn tác): mỗi bước là thay đổi ngược. Gõ chữ
/// gộp theo đoạn gõ: các thay đổi liên tiếp cùng <c>coalesceKey</c> (cùng một ô) gộp làm một bước, giữ bản chụp cũ nhất;
/// thao tác cấu trúc, đổi ô, Hoàn tác hay <see cref="BreakCoalescing"/> đóng đoạn gõ.
/// </summary>
public sealed class UndoHistory
{
    private sealed record Step(ExamEdit Inverse, long StateId);

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private string? _openKey;
    private long _nextId = 1;

    /// <summary>Định danh trạng thái hiện tại của đề (0 là trạng thái lúc mở); đổi mỗi khi nội dung đổi.</summary>
    public long StateId => _undo.Count == 0 ? 0 : _undo[^1].StateId;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public event EventHandler? Changed;

    /// <summary>Ghi một bước. Thay đổi rỗng bỏ qua. Cùng <paramref name="coalesceKey"/> với bước đang mở thì gộp.</summary>
    public void Record(ExamEdit inverse, string? coalesceKey = null)
    {
        if (inverse.IsEmpty) return;
        _redo.Clear();
        if (coalesceKey is not null && coalesceKey == _openKey && _undo.Count > 0 && IsSnapshot(_undo[^1].Inverse) && _undo[^1].Inverse.GetType() == inverse.GetType())
        {
            // Bản chụp cũ nhất đã đủ đưa ô về trước đoạn gõ; chỉ đổi định danh trạng thái (nội dung đã khác).
            _undo[^1] = _undo[^1] with { StateId = _nextId++ };
        }
        else
        {
            _undo.Add(new Step(inverse, _nextId++));
            _openKey = coalesceKey;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void BreakCoalescing() => _openKey = null;

    /// <summary>Hoàn tác bước gần nhất trên <paramref name="draft"/>; trả thay đổi đã áp (để giao diện chọn lại dòng).</summary>
    public ExamEdit? Undo(ExamDraft draft) => Move(draft, _undo, _redo);

    public ExamEdit? Redo(ExamDraft draft) => Move(draft, _redo, _undo);

    private ExamEdit? Move(ExamDraft draft, List<Step> from, List<Step> to)
    {
        _openKey = null;
        if (from.Count == 0) return null;
        var step = from[^1];
        var reverse = draft.Apply(step.Inverse);
        from.RemoveAt(from.Count - 1);
        // Bước ở ngăn kia mang định danh của trạng thái mà nó dựng lại (Làm lại) hoặc vừa dựng (Hoàn tác về sau).
        to.Add(new Step(reverse, step.StateId));
        Changed?.Invoke(this, EventArgs.Empty);
        return step.Inverse;
    }

    private static bool IsSnapshot(ExamEdit edit) => edit is ExamEdit.ReplaceQuestion or ExamEdit.SetProperties or ExamEdit.SetSectionTitle;
}
