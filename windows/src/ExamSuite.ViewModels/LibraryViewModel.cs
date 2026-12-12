using System.Collections.ObjectModel;
using System.Globalization;
using ExamSuite.Data;

namespace ExamSuite.ViewModels;

/// <summary>Cách sắp xếp Thư viện (library.md): Gần đây, Tên (thứ tự tiếng Việt), Điểm lần trước.</summary>
public enum LibrarySort
{
    Recent,
    Name,
    LastScore,
}

/// <summary>Một dòng của Thư viện: mục trong kho, trạng thái của lần đọc này, lần thi gần nhất.</summary>
public sealed class LibraryItem(LibraryEntry entry, EntryStatus status, AttemptRecord? lastAttempt) : ObservableObject
{
    private LibraryEntry _entry = entry;
    private EntryStatus _status = status;
    private AttemptRecord? _lastAttempt = lastAttempt;

    public LibraryEntry Entry
    {
        get => _entry;
        set
        {
            if (Set(ref _entry, value)) OnAllPropertiesChanged();
        }
    }

    public EntryStatus Status
    {
        get => _status;
        set
        {
            if (Set(ref _status, value)) OnAllPropertiesChanged();
        }
    }

    public AttemptRecord? LastAttempt
    {
        get => _lastAttempt;
        set
        {
            if (Set(ref _lastAttempt, value)) OnAllPropertiesChanged();
        }
    }

    public Guid ExamId => Entry.ExamId;

    public string Title => Entry.Summary.Title;

    public string? Code => Entry.Summary.Code;

    /// <summary>Luyện tập/Thi chỉ bật khi đề Sẵn sàng (exam-taking.md phương án 5).</summary>
    public bool CanStart => Status.IsReady;

    /// <summary>Practice bị khoá ở đề <c>hideAnswers</c>.</summary>
    public bool CanPractice => CanStart && !Entry.Summary.HideAnswers;

    /// <summary>Mốc của sắp xếp Gần đây: lần thi hoặc lần thêm gần nhất.</summary>
    public DateTimeOffset RecentAt => LastAttempt is { } a && a.SubmittedAt > Entry.AddedAt ? a.SubmittedAt : Entry.AddedAt;
}

/// <summary>Báo cáo sau Thêm đề…: những file thêm được, đã có, cần hỏi Dùng file mới, và không thêm được kèm lý do.</summary>
public sealed record AddReport(
    IReadOnlyList<LibraryItem> Added,
    IReadOnlyList<LibraryItem> AlreadyInLibrary,
    IReadOnlyList<AddOutcome.SameExamDifferentFile> Conflicts,
    IReadOnlyList<AddOutcome.Rejected> Rejected)
{
    /// <summary>Đề nên được chọn sau khi thêm (đề thêm hay đã có đầu tiên).</summary>
    public LibraryItem? Selection => Added.FirstOrDefault() ?? AlreadyInLibrary.FirstOrDefault();
}

/// <summary>
/// Thư viện của bản app (docs/product/library.md, windows.md): danh sách đề với trạng thái, tìm không dấu, sắp xếp,
/// Thêm đề (một hay nhiều file), trùng id, Tìm file…, xoá có Hoàn tác, làm mới khi mở app và khi cửa sổ được kích hoạt
/// lại, Lịch sử thi. Việc đọc file chạy trên luồng nền (<see cref="Task.Run(Action)"/>); cập nhật danh sách sau
/// <c>await</c> nên chạy trên luồng giao diện của WinUI.
/// </summary>
public sealed class LibraryViewModel : ObservableObject
{
    private readonly LibraryStore _store;
    private readonly List<LibraryItem> _all = [];
    private readonly Dictionary<Guid, int> _revisions = [];
    private string _query = "";
    private LibrarySort _sort;
    private (RemovedEntry Removed, EntryStatus Status)? _lastRemoved;

    private int BumpRevision(Guid examId)
    {
        var next = _revisions.GetValueOrDefault(examId) + 1;
        _revisions[examId] = next;
        return next;
    }

    public LibraryViewModel(LibraryStore store)
    {
        _store = store;
        _sort = Enum.TryParse<LibrarySort>(store.Setting(SettingKeys.LibrarySort), out var s) ? s : LibrarySort.Recent;
    }

    public LibraryStore Store => _store;

    public ObservableCollection<LibraryItem> Visible { get; } = [];

    public ObservableCollection<AttemptRecord> History { get; } = [];

    public IReadOnlyList<LibraryItem> All => _all;

    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value)) ApplyView();
        }
    }

    public LibrarySort Sort
    {
        get => _sort;
        set
        {
            if (!Set(ref _sort, value)) return;
            _store.SetSetting(SettingKeys.LibrarySort, value.ToString());
            ApplyView();
        }
    }

    public bool ShowWelcome => _store.Setting(SettingKeys.WelcomeDismissed) != "1" && _all.Any(i => i.Entry.IsSample);

    public void DismissWelcome()
    {
        _store.SetSetting(SettingKeys.WelcomeDismissed, "1");
        OnPropertyChanged(nameof(ShowWelcome));
    }

    public bool CanUndoRemove => _lastRemoved is not null;

    /// <summary>Nạp mục từ kho (hiện ngay thông tin thẻ đã lưu, trạng thái Đang kiểm tra) và Lịch sử thi.</summary>
    public void Load()
    {
        var latest = _store.LatestAttempts();
        _all.Clear();
        _revisions.Clear();
        foreach (var e in _store.Entries()) _all.Add(new LibraryItem(e, EntryStatus.Checking, latest.GetValueOrDefault(e.ExamId)));
        ReloadHistory();
        ApplyView();
        OnPropertyChanged(nameof(ShowWelcome));
    }

    /// <summary>Làm mới trạng thái mọi mục trên luồng nền (khi mở app, khi cửa sổ Thư viện được kích hoạt lại).</summary>
    public async Task RefreshAllAsync()
    {
        var snapshot = _all.Select(i => (Item: i, Original: i.Entry, i.Status, Revision: _revisions.GetValueOrDefault(i.ExamId))).ToList();
        var results = await Task.Run(() => snapshot.Select(s => (s.Item, s.Original, s.Revision, Result: _store.Refresh(s.Original, s.Status))).ToList()).ConfigureAwait(true);
        foreach (var (item, original, revision, (entry, status)) in results)
        {
            if (!_all.Contains(item) || item.Entry != original || _revisions.GetValueOrDefault(item.ExamId) != revision) continue;
            item.Entry = entry;
            item.Status = status;
        }
        ApplyView();
    }

    /// <summary>Thêm một hay nhiều file (Thêm đề…, kéo thả, mở từ File Explorer).</summary>
    public async Task<AddReport> AddFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var outcomes = await Task.Run(() => list.Select(p => _store.Add(p)).ToList()).ConfigureAwait(true);
        var added = new List<LibraryItem>();
        var already = new List<LibraryItem>();
        var conflicts = new List<AddOutcome.SameExamDifferentFile>();
        var rejected = new List<AddOutcome.Rejected>();
        foreach (var outcome in outcomes)
        {
            switch (outcome)
            {
                case AddOutcome.Added a:
                    var item = new LibraryItem(a.Entry, a.Status, _store.LatestAttempts().GetValueOrDefault(a.Entry.ExamId));
                    _all.Add(item);
                    BumpRevision(a.Entry.ExamId);
                    added.Add(item);
                    break;
                case AddOutcome.AlreadyInLibrary a:
                    if (Find(a.Entry.ExamId) is { } existing)
                    {
                        existing.Entry = a.Entry;
                        if (a.Status is { } status) existing.Status = status;
                        BumpRevision(a.Entry.ExamId);
                        already.Add(existing);
                    }
                    break;
                case AddOutcome.SameExamDifferentFile c:
                    conflicts.Add(c);
                    break;
                case AddOutcome.Rejected r:
                    if (r.ExistingExamId is { } existingId && r.ExistingStatus is { } existingStatus && Find(existingId) is { } affected)
                    {
                        if (_store.Entry(existingId) is { } fresh) affected.Entry = fresh;
                        affected.Status = existingStatus;
                        BumpRevision(existingId);
                    }
                    rejected.Add(r);
                    break;
            }
        }
        ApplyView();
        return new AddReport(added, already, conflicts, rejected);
    }

    /// <summary>Người dùng chọn Dùng file mới cho một đề đã có từ file khác.</summary>
    public LibraryItem? UseNewFile(AddOutcome.SameExamDifferentFile conflict)
    {
        var entry = _store.UseNewFile(conflict);
        if (Find(entry.ExamId) is not { } item) return null;
        item.Entry = entry;
        item.Status = conflict.Inspection.StatusFor(_store.Variant);
        BumpRevision(entry.ExamId);
        ApplyView();
        OnPropertyChanged(nameof(ShowWelcome));
        return item;
    }

    /// <summary>Tìm file… cho đề mất file.</summary>
    public async Task<RelocateOutcome> RelocateAsync(LibraryItem item, string path)
    {
        var outcome = await Task.Run(() => _store.Relocate(item.ExamId, path)).ConfigureAwait(true);
        if (outcome is RelocateOutcome.Relocated r)
        {
            item.Entry = r.Entry;
            item.Status = r.Status;
            BumpRevision(item.ExamId);
            ApplyView();
            OnPropertyChanged(nameof(ShowWelcome));
        }
        return outcome;
    }

    /// <summary>Xoá khỏi thư viện (không hỏi lại, có Hoàn tác).</summary>
    public void Remove(LibraryItem item)
    {
        var removed = _store.Remove(item.ExamId);
        _lastRemoved = removed is not null ? (removed, item.Status) : null;
        _all.Remove(item);
        ApplyView();
        OnPropertyChanged(nameof(CanUndoRemove));
        OnPropertyChanged(nameof(ShowWelcome));
    }

    /// <summary>Hoàn tác lần xoá gần nhất; trả mục được thêm lại (null nếu không còn gì để hoàn tác).</summary>
    public LibraryItem? UndoRemove()
    {
        if (_lastRemoved is not { } saved) return null;
        _lastRemoved = null;
        OnPropertyChanged(nameof(CanUndoRemove));
        if (!_store.Restore(saved.Removed)) return null;
        var item = new LibraryItem(saved.Removed.Entry, saved.Status, _store.LatestAttempts().GetValueOrDefault(saved.Removed.Entry.ExamId));
        _all.Add(item);
        BumpRevision(item.ExamId);
        ApplyView();
        OnPropertyChanged(nameof(ShowWelcome));
        return item;
    }

    public LibraryItem? Find(Guid examId) => _all.FirstOrDefault(i => i.ExamId == examId);

    /// <summary>Sau khi nộp một lần thi: cập nhật lần thi gần nhất và Lịch sử thi.</summary>
    public void AttemptSaved(AttemptRecord attempt)
    {
        if (Find(attempt.ExamId) is { } item) item.LastAttempt = attempt;
        ReloadHistory();
        ApplyView();
    }

    /// <summary>Cập nhật trạng thái một mục từ bên ngoài (đọc lại lúc Bắt đầu thất bại; exam-taking.md, Bắt đầu).</summary>
    public void UpdateStatus(Guid examId, EntryStatus status)
    {
        if (Find(examId) is { } item)
        {
            item.Status = status;
            BumpRevision(examId);
        }
        ApplyView();
    }

    private void ReloadHistory()
    {
        History.Clear();
        foreach (var a in _store.Attempts()) History.Add(a);
    }

    private static readonly CompareInfo VietnameseOrder = CultureInfo.GetCultureInfo("vi-VN").CompareInfo;

    /// <summary>Danh sách sau khi tìm và sắp xếp (thuần, cho test).</summary>
    public IReadOnlyList<LibraryItem> Arrange(IEnumerable<LibraryItem> items) =>
        (Sort switch
        {
            LibrarySort.Name => items.Order(Comparer<LibraryItem>.Create((a, b) =>
            {
                var c = VietnameseOrder.Compare(a.Title, b.Title, CompareOptions.IgnoreCase);
                return c != 0 ? c : a.ExamId.CompareTo(b.ExamId);
            })),
            LibrarySort.LastScore => items.OrderByDescending(i => i.LastAttempt?.Score1000 ?? -1).ThenBy(i => i.Title, StringComparer.Ordinal),
            _ => items.OrderByDescending(i => i.RecentAt).ThenBy(i => i.Title, StringComparer.Ordinal),
        })
        .Where(i => SearchText.Matches(Query, i.Title, i.Code))
        .ToList();

    private void ApplyView()
    {
        var arranged = Arrange(_all);
        Visible.Clear();
        foreach (var item in arranged) Visible.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoMatches));
    }

    public bool IsEmpty => _all.Count == 0;

    public bool HasNoMatches => _all.Count > 0 && Visible.Count == 0;
}
