using ExamSuite.Authoring.Draft;
using ExamSuite.Authoring.Editing;
using ExamSuite.Core.Packaging;
using ExamSuite.Data;
using ExamSuite.Import;
using ExamSuite.UI;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace ExamSuite.Admin;

/// <summary>
/// Phần bản Admin gắn vào khung app dùng chung (authoring.md, mục Mở cửa sổ soạn đề): Đề mới (Ctrl+N), Mở để sửa…
/// (Ctrl+Shift+O), Sửa (Ctrl+E) trên đề <c>.exam</c>, quản các cửa sổ soạn đề (mỗi file một cửa sổ), hỏi lưu khi thoát,
/// hỏi khôi phục nháp của lần tắt đột ngột.
/// </summary>
public sealed class AdminFeatures(string dataDirectory) : IAppExtensions
{
    private readonly List<AuthoringWindow> _windows = [];
    private readonly List<ImportWindow> _importWindows = [];

    public AppShell Shell { get; private set; } = null!;

    public RecoveryStore Recovery { get; } = new(Path.Combine(dataDirectory, "Recovery"));

    /// <summary>Tên mặc định ghi vào nội dung đề theo ngôn ngữ giao diện lúc tạo (Nt0 chốt 2026-10-17).</summary>
    public static DefaultContentNames ContentNames => new(AdminLoc.S("Admin.DefaultExamTitle"), n => AdminLoc.F("Admin.DefaultSectionTitle", n));

    public async Task AttachAsync(AppShell shell)
    {
        Shell = shell;
        await OfferRecoveryAsync();
    }

    public IEnumerable<MenuFlyoutItemBase> FileMenuItems() =>
    [
        Ui.MenuItem(AdminLoc.S("Admin.NewExam"), NewExam, VirtualKey.N, VirtualKeyModifiers.Control),
        Ui.MenuItem(AdminLoc.S("Admin.OpenForEditing"), () => _ = PickAndOpenAsync(), VirtualKey.O, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift),
        Ui.MenuItem(AdminLoc.S("Admin.ImportExam"), () => _ = PickAndImportAsync()),
    ];

    public IEnumerable<UIElement> ToolbarButtons() => [Ui.Button(AdminLoc.S("Admin.NewExam"), NewExam, glyph: "")];

    public void AddRowActions(LibraryItem item, Panel actions, MenuFlyout flyout)
    {
        var edit = Ui.Button(AdminLoc.S("Admin.Edit"), () => _ = OpenAsync(item.Entry.Path));
        if (item.Entry.IsOef)
        {
            edit.IsEnabled = false;
            AutomationProperties.SetHelpText(edit, AdminLoc.S("Admin.EditOefHint"));
            var holder = new Border { Child = edit };
            ToolTipService.SetToolTip(holder, AdminLoc.S("Admin.EditOefHint"));
            actions.Children.Add(holder);
        }
        else actions.Children.Add(edit);
        var menuEdit = Ui.MenuItem(AdminLoc.S("Admin.Edit"), () => _ = OpenAsync(item.Entry.Path));
        menuEdit.IsEnabled = !item.Entry.IsOef;
        flyout.Items.Insert(0, menuEdit);
    }

    public void AddAccelerators(UIElement root, Func<LibraryItem?> selected)
    {
        Ui.Accelerator(root, VirtualKey.N, VirtualKeyModifiers.Control, NewExam);
        Ui.Accelerator(root, VirtualKey.O, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = PickAndOpenAsync());
        Ui.Accelerator(root, VirtualKey.E, VirtualKeyModifiers.Control, () =>
        {
            if (selected() is { } item)
            {
                if (item.Entry.IsOef) Shell.ShowNotice(AdminLoc.S("Admin.EditOefHint"), InfoBarSeverity.Informational);
                else _ = OpenAsync(item.Entry.Path);
            }
        });
    }

    public bool HasUnsavedWork => _windows.Any(w => w.Document.IsDirty);

    public async Task<bool> ConfirmExitAsync()
    {
        var asked = new List<AuthoringWindow>();
        foreach (var window in _windows.Where(w => w.Document.IsDirty).ToList())
        {
            window.Activate();
            asked.Add(window);
            if (!await window.ConfirmCloseAsync())
            {
                // Huỷ thoát: cửa sổ đã chọn Không lưu vẫn mở, nháp của chúng phải được giữ.
                foreach (var w in asked) w.CancelDiscard();
                return false;
            }
        }
        return true;
    }

    /// <summary>File đang mở ở một cửa sổ soạn đề khác <paramref name="except"/>.</summary>
    public bool IsOpenElsewhere(string path, AuthoringWindow except) =>
        _windows.Any(w => w != except && w.Document.FilePath is { } p && LibraryStore.SamePath(p, path));

    public void CloseAll()
    {
        foreach (var importWindow in _importWindows.ToList()) importWindow.Close();
        foreach (var window in _windows.ToList()) window.CloseWithoutAsking();
    }

    // ---- Cửa sổ soạn đề ----

    public void NewExam() => Show(AuthoringDocument.New(ContentNames));

    public async Task PickAndOpenAsync()
    {
        if (Shell.MainWindow is not { } owner) return;
        var path = await AdminPickers.PickExamToEditAsync(owner);
        if (path is not null) await OpenAsync(path);
    }

    /// <summary>Mở file để sửa; file đang mở thì đưa cửa sổ đó lên trước. <c>.oef</c> không sửa trực tiếp (QO10).</summary>
    public async Task OpenAsync(string path)
    {
        if (_windows.FirstOrDefault(w => w.Document.FilePath is { } p && LibraryStore.SamePath(p, path)) is { } open)
        {
            open.Activate();
            return;
        }
        if (ExamSourceReader.IsOef(path))
        {
            Shell.ShowNotice(AdminLoc.S("Admin.EditOefHint"), InfoBarSeverity.Informational);
            return;
        }
        try
        {
            AuthoringDocument doc;
            using (Timing.Measure("authoring.read")) doc = await Task.Run(() => AuthoringDocument.Open(path));
            using (Timing.Measure("authoring.open")) Show(doc);
        }
        catch (ExamFileError e)
        {
            Shell.ShowNotice(AdminLoc.F("Open.Failed", Path.GetFileName(path), Messages.Error(e)), InfoBarSeverity.Error);
        }
    }

    public async Task PickAndImportAsync(Window? owner = null)
    {
        var host = owner ?? Shell.MainWindow;
        if (host is null) return;
        var path = await AdminPickers.PickImportFileAsync(host);
        if (path is not null) ImportFile(path);
    }

    public void ImportFile(string path)
    {
        var window = new ImportWindow(this, path);
        _importWindows.Add(window);
        window.Closed += (_, _) => _importWindows.Remove(window);
        window.Activate();
    }

    /// <summary>Đề chưa có file với nội dung có sẵn (W4b: kết quả Import đề…).</summary>
    public void ShowUnsaved(AuthoringDocument doc, ImportReport? importReport = null) => Show(doc, importReport: importReport);

    private void Show(AuthoringDocument doc, RecoverySlot? slot = null, ImportReport? importReport = null)
    {
        var window = new AuthoringWindow(this, doc, slot ?? Recovery.Claim(doc.DocumentId), importReport);
        _windows.Add(window);
        window.Closed += (_, _) => _windows.Remove(window);
        window.Activate();
    }

    /// <summary>File vừa lưu: Thư viện làm mới trạng thái thẻ (nếu file có trong Thư viện).</summary>
    public Task FileSavedAsync() => Shell.FileSavedAsync();

    // ---- Khôi phục nháp ----

    private async Task OfferRecoveryAsync()
    {
        IReadOnlyList<RecoveredDraft> drafts;
        try
        {
            drafts = Recovery.FindOrphans();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var draft in drafts)
        {
            if (Shell.LibraryRoot is not { } root) return;
            var answer = await Ui.ShowAsync(root, AdminLoc.S("Recovery.Title"),
                AdminLoc.F("Recovery.Body", draft.Title, Loc.Culture.DateTime(draft.SavedAt)),
                AdminLoc.S("Recovery.Restore"), AdminLoc.S("Recovery.Discard"), AdminLoc.S("Recovery.Later"));
            if (answer == ContentDialogResult.Primary)
            {
                try
                {
                    // File gốc đang mở ở cửa sổ khác: khôi phục như đề chưa lưu, không gắn file (mỗi file một cửa sổ).
                    var target = draft.OriginalPath is { } original && _windows.Any(w => w.Document.FilePath is { } p && LibraryStore.SamePath(p, original))
                        ? draft with { OriginalPath = null }
                        : draft;
                    var (doc, slot) = await Task.Run(() => Recovery.Restore(target));
                    Show(doc, slot);
                }
                catch (Exception e) when (e is ExamFileError or IOException or UnauthorizedAccessException)
                {
                    Shell.ShowNotice(AdminLoc.F("Recovery.Failed", e is ExamFileError f ? Messages.Error(f) : e.Message), InfoBarSeverity.Error);
                }
            }
            else if (answer == ContentDialogResult.Secondary)
            {
                Recovery.Discard(draft);
            }
        }
    }
}
