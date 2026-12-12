using ExamSuite.Authoring.Draft;
using ExamSuite.Authoring.Editing;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;
using ExamSuite.Data;
using ExamSuite.Import;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;

namespace ExamSuite.Admin;

/// <summary>
/// Cửa sổ soạn đề (authoring.md, windows.md): MenuBar, cây đề (trái), trình soạn (giữa, thanh lỗi ở đáy), xem trước (phải,
/// ẩn/hiện được). Mọi thay đổi qua <see cref="AuthoringDocument.Perform"/> nên Hoàn tác/Làm lại được; gõ chữ gộp theo đoạn gõ.
/// Đóng khi có thay đổi chưa lưu thì hỏi Lưu / Không lưu / Huỷ (windows.md). Nháp khôi phục ghi nền vài giây sau mỗi thay đổi.
/// </summary>
public sealed class AuthoringWindow : Window
{
    private sealed record RowView(TreeRow Row, Grid Element, TextBlock Label, FontIcon Badge, TextBlock BadgeText, string Kind, string Extras)
    {
        public string BaseName => string.Join(", ", new[] { Kind, Label.Text, Extras }.Where(s => s.Length > 0));
    }

    private readonly AdminFeatures _features;
    private readonly RecoverySlot _slot;
    private readonly ImportReport? _importReport;
    private readonly ListView _importReportList = new() { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 200 };
    private readonly ListView _tree = new() { SelectionMode = ListViewSelectionMode.Single, CanDragItems = true, AllowDrop = true };
    private readonly TextBox _search = new();
    private readonly ScrollViewer _editorScroll = new() { HorizontalScrollMode = ScrollMode.Disabled };
    private readonly ScrollViewer _previewScroll = new() { HorizontalScrollMode = ScrollMode.Disabled };
    private readonly Grid _previewPane = new();
    private readonly ColumnDefinition _previewColumn = new() { Width = new GridLength(380) };
    private readonly InfoBar _notice = new() { IsClosable = true };
    private readonly TextBlock _issueSummary = Ui.Text("", 13, wrap: false);
    private readonly TextBlock _studentRejects = Ui.Text("", 13, wrap: false);
    private readonly ListView _issueList = new() { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 220 };
    private readonly RadioButtons _previewMode = new() { MaxColumns = 2 };
    private readonly List<RowView> _rows = [];
    private readonly Dictionary<(IssueField Field, int? Option), (Control? Control, TextBlock Text)> _fields = [];
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _validateTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _recoveryTimer;
    private TreeRow _selected = TreeRow.Exam;
    private IssueIndex _issues = IssueIndex.Empty;
    private int _validationGeneration;
    private bool _rendering;
    private bool _suppressTree;
    private bool _fromField;
    private bool _closeConfirmed;
    private bool _discardOnClose;
    private bool _prompting;
    private bool _previewVisible = true;
    private TreeRow? _dragging;
    private TextBlock? _rowIssues;
    private Button? _newIdButton;
    private TextBlock? _newIdHint;
    private (IssueField Field, int? Option)? _pendingFocus;
    private int _zoom;
    private ReadingBackground _reading;

    public AuthoringWindow(AdminFeatures features, AuthoringDocument document, RecoverySlot slot, ImportReport? importReport = null)
    {
        _features = features;
        _slot = slot;
        _importReport = importReport;
        Document = document;
        _zoom = ContentZoom.Normalize(int.TryParse(features.Shell.Store.Setting(SettingKeys.ContentZoom), out var z) ? z : 100);
        _reading = Enum.TryParse<ReadingBackground>(features.Shell.Store.Setting(SettingKeys.ReadingBackground), out var r) ? r : ReadingBackground.System;
        WindowSizing.Apply(this, 1360, 860, 960, 640);
        Content = Build();
        ContrastTheme.Watch(this, RenderPreview);
        _validateTimer = DispatcherQueue.CreateTimer();
        _validateTimer.Interval = TimeSpan.FromMilliseconds(250);
        _validateTimer.IsRepeating = false;
        _validateTimer.Tick += (_, _) => _ = ValidateAsync();
        _recoveryTimer = DispatcherQueue.CreateTimer();
        _recoveryTimer.Interval = TimeSpan.FromSeconds(2);
        _recoveryTimer.IsRepeating = false;
        _recoveryTimer.Tick += (_, _) => WriteRecovery(background: true);
        Document.Changed += (_, _) => OnDocumentChanged();
        AppWindow.Closing += OnClosing;
        Closed += (_, _) => OnClosed();
        UpdateTitle();
        RebuildTree();
        RenderEditor();
        RenderPreview();
        _validateTimer.Start();
        if (Document.IsDirty) _recoveryTimer.Start();
    }

    public AuthoringDocument Document { get; }

    private ExamDraft Draft => Document.Draft;

    private Exam Exam => Document.Exam;

    // ---- Khung ----

    private UIElement Build()
    {
        var root = new Grid();
        // Màu nhấn burgundy của chế độ Soạn đề (library.md phương án 8; tương phản chữ trắng ở AppPalette test).
        var burgundy = Ui.Brush(AppPalette.AuthoringFill.Light);
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush" }) root.Resources[key] = burgundy;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(BuildMenu());

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(_previewColumn);
        Grid.SetRow(columns, 1);
        root.Children.Add(columns);

        // Trái: tìm, cây đề, Thêm phần / Thêm câu.
        var left = new Grid { Padding = new Thickness(12, 8, 8, 8), RowSpacing = 8, BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = Ui.Resource("DividerStrokeColorDefaultBrush") };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _search.PlaceholderText = AdminLoc.S("Tree.Search");
        AutomationProperties.SetName(_search, AdminLoc.S("Tree.Search"));
        _search.TextChanged += (_, _) => RebuildTree();
        left.Children.Add(_search);
        AutomationProperties.SetName(_tree, Loc.S("App.AdminName"));
        _tree.SelectionChanged += (_, _) => OnTreeSelection();
        _tree.PreviewKeyDown += OnTreeKeyDown;
        _tree.DragItemsStarting += OnDragStarting;
        _tree.DragOver += (_, e) => e.AcceptedOperation = _dragging is null ? DataPackageOperation.None : DataPackageOperation.Move;
        _tree.Drop += OnTreeDrop;
        _tree.DragItemsCompleted += (_, _) => _dragging = null;
        Grid.SetRow(_tree, 1);
        left.Children.Add(_tree);
        var addButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        addButtons.Children.Add(Ui.Button(AdminLoc.S("Cmd.AddSection"), AddSection, glyph: ""));
        addButtons.Children.Add(Ui.Button(AdminLoc.S("Cmd.AddQuestion"), AddQuestion, accent: true, glyph: ""));
        Grid.SetRow(addButtons, 2);
        left.Children.Add(addButtons);
        columns.Children.Add(left);

        // Giữa: thông báo, trình soạn, báo cáo import (nếu có), thanh lỗi.
        var middle = new Grid();
        Grid.SetColumn(middle, 1);
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _notice.Margin = new Thickness(16, 8, 16, 0);
        middle.Children.Add(_notice);
        Grid.SetRow(_editorScroll, 1);
        middle.Children.Add(_editorScroll);
        if (_importReport is { Entries.Count: > 0 })
        {
            var importBar = BuildImportReportBar(_importReport);
            Grid.SetRow(importBar, 2);
            middle.Children.Add(importBar);
        }
        var issueBar = BuildIssueBar();
        Grid.SetRow(issueBar, 3);
        middle.Children.Add(issueBar);
        columns.Children.Add(middle);

        // Phải: xem trước.
        _previewPane.Padding = new Thickness(12, 8, 12, 8);
        _previewPane.RowSpacing = 8;
        _previewPane.BorderThickness = new Thickness(1, 0, 0, 0);
        _previewPane.BorderBrush = Ui.Resource("DividerStrokeColorDefaultBrush");
        _previewPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _previewPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _previewPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _previewPane.Children.Add(Ui.Text(AdminLoc.S("Preview.Heading"), 16, bold: true));
        _previewMode.Items.Add(Loc.S("Mode.Practice"));
        _previewMode.Items.Add(Loc.S("Mode.Exam"));
        _previewMode.SelectedIndex = 0;
        AutomationProperties.SetName(_previewMode, AdminLoc.S("Preview.Heading"));
        _previewMode.SelectionChanged += (_, _) => RenderPreview();
        Grid.SetRow(_previewMode, 1);
        _previewPane.Children.Add(_previewMode);
        Grid.SetRow(_previewScroll, 2);
        _previewPane.Children.Add(_previewScroll);
        Grid.SetColumn(_previewPane, 2);
        columns.Children.Add(_previewPane);

        AddAccelerators(root);
        return root;
    }

    private MenuBar BuildMenu()
    {
        var menu = new MenuBar();
        var file = new MenuBarItem { Title = Loc.S("Menu.File") };
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Admin.NewExam"), _features.NewExam, VirtualKey.N, VirtualKeyModifiers.Control));
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Admin.OpenForEditing"), () => _ = PickAndOpenAsync(), VirtualKey.O, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift));
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Admin.ImportExam"), () => _ = _features.PickAndImportAsync(this)));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Save"), () => _ = SaveAsync(), VirtualKey.S, VirtualKeyModifiers.Control));
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.SaveAs"), () => _ = SaveAsync(saveAs: true), VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Close"), () => _ = RequestCloseAsync(), VirtualKey.W, VirtualKeyModifiers.Control));

        var edit = new MenuBarItem { Title = AdminLoc.S("Menu.Edit") };
        edit.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Undo"), Undo, VirtualKey.Z, VirtualKeyModifiers.Control));
        edit.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Redo"), Redo, VirtualKey.Y, VirtualKeyModifiers.Control));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Find"), () => _search.Focus(FocusState.Keyboard), VirtualKey.F, VirtualKeyModifiers.Control));

        var exam = new MenuBarItem { Title = AdminLoc.S("Menu.Exam") };
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.AddSection"), AddSection));
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.AddQuestion"), AddQuestion, VirtualKey.N, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu));
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.AddOption"), AddOptionToSelected, VirtualKey.Enter, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu));
        exam.Items.Add(new MenuFlyoutSeparator());
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.MoveUp"), () => MoveSelected(-1), VirtualKey.Up, VirtualKeyModifiers.Menu));
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.MoveDown"), () => MoveSelected(1), VirtualKey.Down, VirtualKeyModifiers.Menu));
        exam.Items.Add(new MenuFlyoutSeparator());
        exam.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.TryExam"), () => _ = TryExamAsync(), VirtualKey.R, VirtualKeyModifiers.Control));

        var view = new MenuBarItem { Title = Loc.S("Menu.View") };
        view.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.TogglePreview"), TogglePreview, VirtualKey.I, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu));
        view.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.IssueList"), () => SetIssueListOpen(_issueList.Visibility != Visibility.Visible)));
        if (_importReport is { Entries.Count: > 0 })
            view.Items.Add(Ui.MenuItem(AdminLoc.S("Import.ReportToggle"), () => SetImportReportOpen(_importReportList.Visibility != Visibility.Visible)));
        view.Items.Add(new MenuFlyoutSeparator());
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ZoomIn"), () => Zoom(1), (VirtualKey)187, VirtualKeyModifiers.Control));
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ZoomOut"), () => Zoom(-1), (VirtualKey)189, VirtualKeyModifiers.Control));
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ActualSize"), () => Zoom(0), VirtualKey.Number0, VirtualKeyModifiers.Control));
        var reading = new MenuFlyoutSubItem { Text = Loc.S("Menu.ReadingBackground") };
        foreach (var (bg, key) in new[] { (ReadingBackground.System, "Reading.System"), (ReadingBackground.White, "Reading.White"), (ReadingBackground.Sepia, "Reading.Sepia"), (ReadingBackground.SoftGray, "Reading.SoftGray"), (ReadingBackground.Dark, "Reading.Dark") })
        {
            var item = new RadioMenuFlyoutItem { Text = Loc.S(key), GroupName = "reading", IsChecked = bg == _reading };
            item.Click += (_, _) =>
            {
                _reading = bg;
                _features.Shell.Store.SetSetting(SettingKeys.ReadingBackground, bg.ToString());
                RenderPreview();
            };
            reading.Items.Add(item);
        }
        view.Items.Add(reading);

        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(exam);
        menu.Items.Add(view);
        return menu;
    }

    private void AddAccelerators(UIElement root)
    {
        // Phím chính và bàn phím số cho phóng to/thu nhỏ (windows.md).
        Ui.Accelerator(root, VirtualKey.Add, VirtualKeyModifiers.Control, () => Zoom(1));
        Ui.Accelerator(root, VirtualKey.Subtract, VirtualKeyModifiers.Control, () => Zoom(-1));
        Ui.Accelerator(root, VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, Redo);
    }

    private Grid BuildImportReportBar(ImportReport report)
    {
        var bar = new Grid { Padding = new Thickness(16, 6, 16, 8), RowSpacing = 4, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Resource("DividerStrokeColorDefaultBrush") };
        bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var summaryText = AdminLoc.F("Import.ReportSummary", Loc.Culture.Number(report.DroppedCount), Loc.Culture.Number(report.WarningCount));
        var toggle = new Button { Content = Ui.Text(summaryText, 13, wrap: false) };
        AutomationProperties.SetName(toggle, AdminLoc.S("Import.ReportToggle"));
        toggle.Click += (_, _) => SetImportReportOpen(_importReportList.Visibility != Visibility.Visible);
        bar.Children.Add(toggle);

        _importReportList.Items.Clear();
        foreach (var entry in report.Entries)
        {
            var dropped = entry.Severity == ImportSeverity.Dropped;
            var brush = Ui.Resource(dropped ? "AppCriticalBrush" : "AppWarningBrush");
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 2, 0, 2), Tag = entry };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Ui.Glyph(dropped ? "" : "", 12, brush));
            var label = AdminMessages.ImportLocation(entry.Location) + ": " + AdminMessages.ImportEntry(entry);
            var text = Ui.Text(label, 13);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            AutomationProperties.SetName(row, (dropped ? AdminLoc.S("Import.ReportDropped") : AdminLoc.S("Import.ReportWarning")) + ", " + label);
            _importReportList.Items.Add(row);
        }
        _importReportList.Visibility = Visibility.Visible;
        _importReportList.ItemClick += (_, e) =>
        {
            if ((e.ClickedItem as FrameworkElement)?.Tag is ImportReportEntry { QuestionId: { } qid }) GoToQuestion(qid);
        };
        Grid.SetRow(_importReportList, 1);
        bar.Children.Add(_importReportList);
        return bar;
    }

    private void SetImportReportOpen(bool open) => _importReportList.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

    private Grid BuildIssueBar()
    {
        var bar = new Grid { Padding = new Thickness(16, 6, 16, 8), RowSpacing = 4, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Resource("DividerStrokeColorDefaultBrush") };
        Grid.SetRow(bar, 2);
        bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var toggle = new Button { Content = _issueSummary };
        AutomationProperties.SetName(toggle, AdminLoc.S("Cmd.IssueList"));
        toggle.Click += (_, _) => SetIssueListOpen(_issueList.Visibility != Visibility.Visible);
        header.Children.Add(toggle);
        _studentRejects.VerticalAlignment = VerticalAlignment.Center;
        _studentRejects.Foreground = Ui.Resource("AppCriticalBrush");
        header.Children.Add(_studentRejects);
        bar.Children.Add(header);
        _issueList.Visibility = Visibility.Collapsed;
        _issueList.ItemClick += (_, e) =>
        {
            if ((e.ClickedItem as FrameworkElement)?.Tag is ValidationIssue issue) GoTo(IssueTarget.Of(issue));
        };
        Grid.SetRow(_issueList, 1);
        bar.Children.Add(_issueList);
        return bar;
    }

    private void SetIssueListOpen(bool open) => _issueList.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

    // ---- Tiêu đề, thay đổi, kiểm đề, nháp ----

    private string DisplayName => Document.FilePath is { } path ? Path.GetFileNameWithoutExtension(path) : AdminLoc.S("Window.Untitled");

    private void UpdateTitle() => Title = (Document.IsDirty ? "● " : "") + DisplayName + " — " + Loc.S("App.AdminName");

    private void OnDocumentChanged()
    {
        UpdateTitle();
        _discardOnClose = false;
        _validateTimer.Stop();
        _validateTimer.Start();
        _recoveryTimer.Stop();
        if (Document.IsDirty) _recoveryTimer.Start();
        else _slot.Clear(); // Hoàn tác về đúng bản đã lưu: nháp cũ không còn gì để khôi phục.
        if (_fromField)
        {
            UpdateSelectedRowLabel();
            RenderPreview();
        }
    }

    private async Task ValidateAsync()
    {
        var generation = ++_validationGeneration;
        var exam = Exam;
        var media = Draft.Media.Keys.ToHashSet(StringComparer.Ordinal);
        var issues = await Task.Run(() =>
        {
            using var timing = Timing.Measure("authoring.validate");
            return ExamValidator.Validate(exam, media);
        });
        if (generation != _validationGeneration) return;
        _issues = new IssueIndex(issues);
        ApplyIssueBadges();
        ApplyFieldIssues();
        RenderIssueBar();
    }

    private void RenderIssueBar()
    {
        _issueSummary.Text = _issues.Issues.Count == 0
            ? AdminLoc.S("Issues.None")
            : AdminLoc.F("Issues.Summary", Loc.Culture.Number(_issues.ErrorCount), Loc.Culture.Number(_issues.WarningCount));
        _studentRejects.Text = _issues.ErrorCount > 0 ? AdminLoc.S("Issues.StudentRejects") : "";
        _issueList.Items.Clear();
        foreach (var issue in _issues.Issues)
        {
            var error = issue.Severity == IssueSeverity.Error;
            var row = Ui.IconText(error ? "" : "", AdminMessages.IssueWithLocation(issue), Ui.Resource(error ? "AppCriticalBrush" : "AppWarningBrush"));
            if (row.Children.LastOrDefault() is TextBlock text) text.TextWrapping = TextWrapping.WrapWholeWords;
            row.Tag = issue;
            AutomationProperties.SetName(row, (error ? AdminLoc.S("Issues.Error") : AdminLoc.S("Issues.Warning")) + ": " + AdminMessages.IssueWithLocation(issue));
            _issueList.Items.Add(row);
        }
    }

    /// <summary>Ghi nháp khôi phục của đề lúc gọi (chạy nền), bỏ qua khi đề không có thay đổi chưa lưu.</summary>
    private void WriteRecovery(bool background)
    {
        if (!Document.IsDirty) return;
        var (exam, media) = Draft.ForSaving();
        var original = Document.FilePath;
        var generation = _slot.NextGeneration();
        void Write()
        {
            try
            {
                _slot.Write(exam, media, original, generation);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StartupLog.Write("Recovery: " + e.Message); // l10n-ignore
            }
        }
        if (background) _ = Task.Run(Write);
        else Write();
    }

    // ---- Thao tác sửa ----

    /// <summary>
    /// Chạy một thao tác sửa. Ô đang gõ (<paramref name="coalesceKey"/>) không dựng lại trình soạn để giữ con trỏ; thao tác
    /// cấu trúc dựng lại cây và trình soạn (sau sự kiện hiện tại) rồi chọn <paramref name="select"/>.
    /// </summary>
    private bool Edit(Func<ExamDraft, ExamEdit> operation, string? coalesceKey = null, TreeRow? select = null, (IssueField, int?)? focus = null)
    {
        var structural = coalesceKey is null;
        _fromField = !structural;
        ExamEdit inverse;
        try
        {
            inverse = Document.Perform(operation, coalesceKey);
        }
        catch (ExamEditException e)
        {
            ShowNotice(AdminMessages.EditError(e), InfoBarSeverity.Error);
            return false;
        }
        finally
        {
            _fromField = false;
        }
        // Không đổi gì (sự kiện của điều khiển vừa dựng phát chậm một nhịp): không dựng lại, tránh vòng lặp.
        if (!structural || inverse.IsEmpty) return true;
        if (select is not null) _selected = select;
        _pendingFocus = focus;
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                ClampSelection();
                RebuildTree();
                RenderEditor();
                RenderPreview();
            }
            catch (Exception e)
            {
                StartupLog.Write("Render: " + e); // l10n-ignore
                throw;
            }
        });
        return true;
    }

    private void Undo() => ApplyHistory(Document.Undo());

    private void Redo() => ApplyHistory(Document.Redo());

    private void ApplyHistory(ExamEdit? applied)
    {
        if (applied is null) return;
        if (RowFor(applied) is { } row) _selected = row;
        ClampSelection();
        RebuildTree();
        RenderEditor();
        RenderPreview();
    }

    /// <summary>Dòng nên chọn sau khi Hoàn tác/Làm lại một thay đổi (để người dùng thấy cái vừa đổi).</summary>
    private TreeRow? RowFor(ExamEdit edit) => edit switch
    {
        ExamEdit.SetProperties => TreeRow.Exam,
        ExamEdit.InsertSection(_, var i) => new TreeRow.SectionRow(i),
        ExamEdit.SetSectionTitle(_, var i) => new TreeRow.SectionRow(i),
        ExamEdit.RemoveSection(var i) => Exam.Sections.Count == 0 ? TreeRow.Exam : new TreeRow.SectionRow(Math.Min(i, Exam.Sections.Count - 1)),
        ExamEdit.InsertQuestion(_, var at) => new TreeRow.QuestionRow(at),
        ExamEdit.ReplaceQuestion(_, var at) => new TreeRow.QuestionRow(at),
        ExamEdit.RemoveQuestion(var at) => new TreeRow.SectionRow(at.Section),
        ExamEdit.MoveQuestion(_, var to) => new TreeRow.QuestionRow(to),
        ExamEdit.PermuteQuestions(var s, _) => new TreeRow.SectionRow(s),
        ExamEdit.Group(var edits) => edits.Select(RowFor).FirstOrDefault(r => r is not null),
        _ => null,
    };

    private void ClampSelection()
    {
        _selected = _selected switch
        {
            TreeRow.SectionRow s when s.Index >= Exam.Sections.Count => Exam.Sections.Count == 0 ? TreeRow.Exam : new TreeRow.SectionRow(Exam.Sections.Count - 1),
            TreeRow.QuestionRow q when Draft.QuestionAt(q.Path) is null => q.Path.Section < Exam.Sections.Count ? new TreeRow.SectionRow(q.Path.Section) : TreeRow.Exam,
            _ => _selected,
        };
    }

    private int? SelectedSectionIndex => _selected switch
    {
        TreeRow.SectionRow s => s.Index,
        TreeRow.QuestionRow q => q.Path.Section,
        _ => null,
    };

    /// <summary>Thêm phần ngay sau phần đang chọn (hoặc phần chứa câu đang chọn); không chọn gì thì cuối đề (phương án 8, 10).</summary>
    private void AddSection()
    {
        var index = SelectedSectionIndex is { } s ? s + 1 : Exam.Sections.Count;
        Edit(d => d.AddSection(index: index, names: AdminFeatures.ContentNames).Inverse, select: new TreeRow.SectionRow(index), focus: (IssueField.Title, null));
    }

    /// <summary>Thêm câu ngay sau câu đang chọn; chọn dòng phần thì cuối phần đó; không chọn gì thì cuối phần cuối (phương án 8).</summary>
    private void AddQuestion()
    {
        if (Exam.Sections.Count == 0)
        {
            Edit(d => d.Batch(x =>
            {
                x.AddSection(names: AdminFeatures.ContentNames);
                x.AddQuestion(0);
            }), select: new TreeRow.QuestionRow(new QuestionPath(0, 0)), focus: (IssueField.Text, null));
            return;
        }
        var path = _selected switch
        {
            TreeRow.QuestionRow q => q.Path with { Question = q.Path.Question + 1 },
            TreeRow.SectionRow s => new QuestionPath(s.Index, Exam.Sections[s.Index].Questions.Count),
            _ => new QuestionPath(Exam.Sections.Count - 1, Exam.Sections[^1].Questions.Count),
        };
        Edit(d => d.AddQuestion(path.Section, index: path.Question), select: new TreeRow.QuestionRow(path), focus: (IssueField.Text, null));
    }

    private void AddOptionToSelected()
    {
        if (_selected is not TreeRow.QuestionRow q || Draft.QuestionAt(q.Path) is not { } question) return;
        Edit(d => d.AddOption(q.Path), focus: (IssueField.Text, question.Options.Count));
    }

    private async Task DeleteSectionAsync(int index)
    {
        if (_prompting || index >= Exam.Sections.Count) return;
        var section = Exam.Sections[index];
        if (section.Questions.Count > 0)
        {
            _prompting = true;
            ContentDialogResult answer;
            try
            {
                answer = await Ui.ShowAsync(Content.XamlRoot, AdminLoc.S("Section.DeleteTitle"),
                    AdminLoc.F("Section.DeleteBody", section.Title, Loc.Culture.Number(section.Questions.Count)),
                    AdminLoc.S("Cmd.Delete"), close: Loc.S("Common.Cancel"), defaultButton: ContentDialogButton.Close);
            }
            finally
            {
                _prompting = false;
            }
            // Đề có thể đã đổi trong lúc hỏi: chỉ xoá nếu dòng đó vẫn là phần vừa hỏi.
            if (answer != ContentDialogResult.Primary || index >= Exam.Sections.Count || Exam.Sections[index].Id != section.Id) return;
        }
        Edit(d => d.RemoveSection(index), select: Exam.Sections.Count > 1 ? new TreeRow.SectionRow(Math.Max(0, index - 1)) : TreeRow.Exam);
    }

    private void DeleteQuestion(QuestionPath path) => Edit(d => d.RemoveQuestion(path), select: new TreeRow.SectionRow(path.Section));

    /// <summary>Đưa phần/câu đang chọn lên hoặc xuống một bậc (Alt+↑/↓; thay thế kéo thả bằng bàn phím).</summary>
    private void MoveSelected(int direction)
    {
        switch (_selected)
        {
            case TreeRow.SectionRow s:
            {
                var target = s.Index + direction;
                if (target < 0 || target >= Exam.Sections.Count) return;
                Edit(d => d.MoveSections([s.Index], direction > 0 ? s.Index + 2 : s.Index - 1), select: new TreeRow.SectionRow(target));
                break;
            }
            case TreeRow.QuestionRow q:
            {
                var count = Exam.Sections[q.Path.Section].Questions.Count;
                var target = q.Path.Question + direction;
                if (target >= 0 && target < count)
                    Edit(d => d.MoveQuestions(q.Path.Section, [q.Path.Question], direction > 0 ? q.Path.Question + 2 : q.Path.Question - 1), select: new TreeRow.QuestionRow(q.Path with { Question = target }));
                else if (direction < 0 && q.Path.Section > 0)
                {
                    var to = q.Path.Section - 1;
                    var at = Exam.Sections[to].Questions.Count;
                    Edit(d => d.MoveQuestion(q.Path, to, at), select: new TreeRow.QuestionRow(new QuestionPath(to, at)));
                }
                else if (direction > 0 && q.Path.Section < Exam.Sections.Count - 1)
                {
                    var to = q.Path.Section + 1;
                    Edit(d => d.MoveQuestion(q.Path, to, 0), select: new TreeRow.QuestionRow(new QuestionPath(to, 0)));
                }
                break;
            }
        }
    }

    // ---- Cây đề ----

    private bool Searching => _search.Text.Trim().Length > 0;

    private void RebuildTree()
    {
        _suppressTree = true;
        _tree.Items.Clear();
        _rows.Clear();
        var query = SearchText.Fold(_search.Text.Trim());
        AddRow(TreeRow.Exam, 0, string.IsNullOrWhiteSpace(Exam.Title) ? AdminLoc.S("Tree.Exam") : Exam.Title, AdminLoc.S("Tree.Exam"), bold: true);
        var number = 0;
        var matches = 0;
        for (var si = 0; si < Exam.Sections.Count; si++)
        {
            var section = Exam.Sections[si];
            AddRow(new TreeRow.SectionRow(si), 1, section.Title, Messages.Location(new IssueLocation.Section(si, section.Id)), bold: true);
            for (var qi = 0; qi < section.Questions.Count; qi++)
            {
                number++;
                var q = section.Questions[qi];
                if (query.Length > 0 && !SearchText.Fold(q.Text).Contains(query, StringComparison.Ordinal)) continue;
                matches++;
                AddRow(new TreeRow.QuestionRow(new QuestionPath(si, qi)), 2, QuestionLabel(q, number), AdminLoc.F("Tree.Question", Loc.Culture.Number(number)), image: q.Image is not null, multiple: q.Type == QuestionType.Multiple);
            }
        }
        if (query.Length > 0 && matches == 0) _tree.Items.Add(Ui.Secondary(AdminLoc.S("Tree.NoMatches"), 13));
        _tree.CanDragItems = query.Length == 0;
        if (_rows.FirstOrDefault(r => r.Row == _selected) is { } selected) _tree.SelectedItem = selected.Element;
        _suppressTree = false;
        ApplyIssueBadges();
        if (_tree.SelectedItem is not null) _tree.ScrollIntoView(_tree.SelectedItem);
    }

    private static string FirstLine(string text)
    {
        var plain = ExamSuite.Core.Text.Markdown.PlainText(text).Trim();
        var line = plain.Split('\n', 2)[0].Trim();
        return line.Length > 80 ? line[..80] + "…" : line;
    }

    private static string QuestionLabel(Question q, int number)
    {
        var line = FirstLine(q.Text);
        return Loc.Culture.Number(number) + ". " + (line.Length == 0 ? AdminLoc.S("Tree.NoText") : line);
    }

    private void AddRow(TreeRow row, int depth, string label, string kind, bool bold = false, bool image = false, bool multiple = false)
    {
        var grid = new Grid { Padding = new Thickness(depth * 14, 4, 4, 4), ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = Ui.Text(label, 14, bold: bold, wrap: false);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        grid.Children.Add(text);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var extras = new List<string>();
        if (image)
        {
            icons.Children.Add(Ui.Glyph("", 12, Ui.Resource("TextFillColorSecondaryBrush")));
            extras.Add(AdminLoc.S("Tree.HasImage"));
        }
        if (multiple)
        {
            icons.Children.Add(Ui.Glyph("", 12, Ui.Resource("TextFillColorSecondaryBrush")));
            extras.Add(AdminLoc.S("Tree.Multiple"));
        }
        Grid.SetColumn(icons, 1);
        grid.Children.Add(icons);
        var badge = Ui.Glyph("", 12);
        var badgeText = Ui.Text("", 11, wrap: false);
        var badgePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        badgePanel.Children.Add(badge);
        badgePanel.Children.Add(badgeText);
        Grid.SetColumn(badgePanel, 2);
        grid.Children.Add(badgePanel);
        var view = new RowView(row, grid, text, badge, badgeText, kind, string.Join(", ", extras));
        grid.Tag = view;
        grid.ContextFlyout = RowMenu(row);
        AutomationProperties.SetName(grid, view.BaseName);
        _rows.Add(view);
        _tree.Items.Add(grid);
    }

    private MenuFlyout? RowMenu(TreeRow row)
    {
        var menu = new MenuFlyout();
        switch (row)
        {
            case TreeRow.QuestionRow q:
            {
                menu.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Duplicate"), () => Edit(d => d.DuplicateQuestion(q.Path).Inverse, select: new TreeRow.QuestionRow(q.Path with { Question = q.Path.Question + 1 }))));
                var move = new MenuFlyoutSubItem { Text = AdminLoc.S("Cmd.MoveTo") };
                for (var si = 0; si < Exam.Sections.Count; si++)
                {
                    var target = si;
                    var item = Ui.MenuItem(Exam.Sections[si].Title, () =>
                    {
                        var at = Exam.Sections[target].Questions.Count - (target == q.Path.Section ? 1 : 0);
                        Edit(d => d.MoveQuestion(q.Path, target), select: new TreeRow.QuestionRow(new QuestionPath(target, at)));
                    });
                    item.IsEnabled = si != q.Path.Section;
                    move.Items.Add(item);
                }
                menu.Items.Add(move);
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.Delete"), () => DeleteQuestion(q.Path)));
                return menu;
            }
            case TreeRow.SectionRow s:
                menu.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.AddQuestion"), () => Edit(d => d.AddQuestion(s.Index), select: new TreeRow.QuestionRow(new QuestionPath(s.Index, Exam.Sections[s.Index].Questions.Count)), focus: (IssueField.Text, null))));
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(Ui.MenuItem(AdminLoc.S("Cmd.DeleteSection"), () => _ = DeleteSectionAsync(s.Index)));
                return menu;
            default:
                return null;
        }
    }

    private void UpdateSelectedRowLabel()
    {
        if (_rows.FirstOrDefault(r => r.Row == _selected) is not { } view) return;
        switch (_selected)
        {
            case TreeRow.ExamRow:
                view.Label.Text = string.IsNullOrWhiteSpace(Exam.Title) ? AdminLoc.S("Tree.Exam") : Exam.Title;
                break;
            case TreeRow.SectionRow s:
                view.Label.Text = Exam.Sections[s.Index].Title;
                break;
            case TreeRow.QuestionRow q when Draft.QuestionAt(q.Path) is { } question:
                var number = Exam.Sections.Take(q.Path.Section).Sum(x => x.Questions.Count) + q.Path.Question + 1;
                view.Label.Text = QuestionLabel(question, number);
                break;
        }
        AutomationProperties.SetName(view.Element, view.BadgeText.Text.Length == 0 ? view.BaseName : view.BaseName + ", " + view.BadgeText.Text);
    }

    private void ApplyIssueBadges()
    {
        foreach (var view in _rows)
        {
            var severity = IssueIndex.WorstSeverity(_issues.For(view.Row));
            view.Badge.Glyph = severity switch { IssueSeverity.Error => "", IssueSeverity.Warning => "", _ => "" };
            var brush = Ui.Resource(severity == IssueSeverity.Error ? "AppCriticalBrush" : "AppWarningBrush");
            view.Badge.Foreground = brush;
            view.BadgeText.Foreground = brush;
            view.BadgeText.Text = severity switch { IssueSeverity.Error => AdminLoc.S("Tree.Error"), IssueSeverity.Warning => AdminLoc.S("Tree.Warning"), _ => "" };
            AutomationProperties.SetName(view.Element, view.BadgeText.Text.Length == 0 ? view.BaseName : view.BaseName + ", " + view.BadgeText.Text);
        }
    }

    private void OnTreeSelection()
    {
        if (_suppressTree || (_tree.SelectedItem as FrameworkElement)?.Tag is not RowView view || view.Row == _selected) return;
        _selected = view.Row;
        Document.History.BreakCoalescing();
        RenderEditor();
        RenderPreview();
    }

    private void OnTreeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete) return;
        switch (_selected)
        {
            case TreeRow.QuestionRow q:
                DeleteQuestion(q.Path);
                e.Handled = true;
                break;
            case TreeRow.SectionRow s:
                _ = DeleteSectionAsync(s.Index);
                e.Handled = true;
                break;
        }
    }

    // ---- Kéo thả trên cây đề (phương án 10) ----

    private void OnDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (Searching || e.Items.FirstOrDefault() is not FrameworkElement { Tag: RowView view } || view.Row is TreeRow.ExamRow)
        {
            e.Cancel = true;
            return;
        }
        _dragging = view.Row;
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private (TreeRow Row, bool Lower)? RowAt(Point point)
    {
        for (var i = 0; i < _tree.Items.Count; i++)
        {
            if (_tree.ContainerFromIndex(i) is not ListViewItem container || (_tree.Items[i] as FrameworkElement)?.Tag is not RowView view) continue;
            var origin = container.TransformToVisual(_tree).TransformPoint(new Point(0, 0));
            if (point.Y >= origin.Y && point.Y < origin.Y + container.ActualHeight) return (view.Row, point.Y > origin.Y + container.ActualHeight / 2);
        }
        return _rows.Count > 0 ? (_rows[^1].Row, true) : null;
    }

    private void OnTreeDrop(object sender, DragEventArgs e)
    {
        var dragged = _dragging;
        _dragging = null;
        if (dragged is null || Searching || RowAt(e.GetPosition(_tree)) is not { } hit) return;
        var (target, lower) = hit;
        switch (dragged)
        {
            case TreeRow.QuestionRow q:
                DropQuestion(q.Path, target, lower);
                break;
            case TreeRow.SectionRow s:
                DropSection(s.Index, target, lower);
                break;
        }
    }

    /// <summary>Thả câu: ngay dưới dòng phần → câu đầu của phần; lên dòng câu → trước/sau câu đó (nửa trên/dưới).</summary>
    private void DropQuestion(QuestionPath origin, TreeRow target, bool lower)
    {
        switch (target)
        {
            case TreeRow.SectionRow s:
                Edit(d => d.MoveQuestion(origin, s.Index, 0), select: new TreeRow.QuestionRow(new QuestionPath(s.Index, 0)));
                break;
            case TreeRow.QuestionRow t when t.Path.Section == origin.Section:
            {
                var destination = t.Path.Question + (lower ? 1 : 0);
                var final = destination > origin.Question ? destination - 1 : destination;
                Edit(d => d.MoveQuestions(origin.Section, [origin.Question], destination), select: new TreeRow.QuestionRow(origin with { Question = final }));
                break;
            }
            case TreeRow.QuestionRow t:
            {
                var index = t.Path.Question + (lower ? 1 : 0);
                Edit(d => d.MoveQuestion(origin, t.Path.Section, index), select: new TreeRow.QuestionRow(new QuestionPath(t.Path.Section, index)));
                break;
            }
        }
    }

    /// <summary>Thả phần: lên dòng phần → trước phần đó; vào giữa các câu của phần khác → sau phần đó (phương án 10).</summary>
    private void DropSection(int origin, TreeRow target, bool lower)
    {
        int destination;
        switch (target)
        {
            case TreeRow.SectionRow s:
                // Nửa trên dòng phần: trước phần đó; nửa dưới: sau phần đó (kéo được xuống cuối khi phần cuối chưa có câu).
                destination = s.Index + (lower ? 1 : 0);
                break;
            case TreeRow.QuestionRow q:
                destination = q.Path.Section + 1;
                break;
            default:
                return;
        }
        var final = destination > origin ? destination - 1 : destination;
        Edit(d => d.MoveSections([origin], destination), select: new TreeRow.SectionRow(final));
    }

    // ---- Trình soạn ----

    private void RenderEditor()
    {
        _rendering = true;
        _fields.Clear();
        _rowIssues = null;
        _newIdButton = null;
        _newIdHint = null;
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(24, 16, 24, 24), MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Stretch };
        _rowIssues = Ui.Text("", 13, brush: Ui.Resource("AppCriticalBrush"));
        _rowIssues.Visibility = Visibility.Collapsed;
        switch (_selected)
        {
            case TreeRow.SectionRow s when s.Index < Exam.Sections.Count:
                BuildSectionEditor(panel, s.Index);
                break;
            case TreeRow.QuestionRow q when Draft.QuestionAt(q.Path) is { } question:
                BuildQuestionEditor(panel, q.Path, question);
                break;
            default:
                BuildExamEditor(panel);
                break;
        }
        _editorScroll.Content = panel;
        _rendering = false;
        ApplyFieldIssues();
        if (_pendingFocus is { } focus && (_fields.TryGetValue(focus, out var target) || _fields.TryGetValue((focus.Field, null), out target)) && target.Control is { } control)
        {
            control.Loaded += FocusOnce;
            void FocusOnce(object sender, RoutedEventArgs e)
            {
                control.Loaded -= FocusOnce;
                control.Focus(FocusState.Keyboard);
            }
        }
        _pendingFocus = null;
    }

    private TextBlock FieldIssue(IssueField field, int? option, Control? control)
    {
        var text = Ui.Text("", 12, brush: Ui.Resource("AppCriticalBrush"));
        text.Visibility = Visibility.Collapsed;
        _fields[(field, option)] = (control, text);
        return text;
    }

    private void ApplyFieldIssues()
    {
        var issues = _issues.For(_selected);
        foreach (var (_, (_, text)) in _fields)
        {
            text.Text = "";
            text.Visibility = Visibility.Collapsed;
        }
        var unplaced = new List<string>();
        foreach (var issue in issues)
        {
            var target = IssueTarget.Of(issue);
            if (_fields.TryGetValue((target.Field, target.OptionIndex), out var slot) || _fields.TryGetValue((target.Field, null), out slot))
            {
                slot.Text.Text = slot.Text.Text.Length == 0 ? AdminMessages.Issue(issue) : slot.Text.Text + "\n" + AdminMessages.Issue(issue);
                slot.Text.Foreground = Ui.Resource(issue.Severity == IssueSeverity.Error ? "AppCriticalBrush" : "AppWarningBrush");
                slot.Text.Visibility = Visibility.Visible;
            }
            else unplaced.Add(AdminMessages.Issue(issue));
        }
        if (_rowIssues is not null)
        {
            _rowIssues.Text = string.Join("\n", unplaced);
            _rowIssues.Visibility = unplaced.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var duplicate = issues.Any(i => i.Code == IssueCode.DuplicateID);
        if (_newIdButton is not null) _newIdButton.Visibility = duplicate ? Visibility.Visible : Visibility.Collapsed;
        if (_newIdHint is not null) _newIdHint.Visibility = duplicate ? Visibility.Visible : Visibility.Collapsed;
    }

    private TextBox AddTextField(StackPanel panel, string header, string value, IssueField field, int? option, Action<string> onChange, bool multiline = false, string? hint = null)
    {
        var box = new TextBox { Header = header, Text = value, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (multiline) box.MinHeight = 96;
        AutomationProperties.SetName(box, header);
        box.TextChanged += (_, _) =>
        {
            if (!_rendering) onChange(box.Text);
        };
        InterceptUndo(box);
        panel.Children.Add(box);
        if (hint is not null) panel.Children.Add(Ui.Secondary(hint, 12));
        panel.Children.Add(FieldIssue(field, option, box));
        return box;
    }

    /// <summary>Ctrl+Z / Ctrl+Y trong ô chữ là Hoàn tác / Làm lại của đề (không phải hoàn tác riêng của ô).</summary>
    private void InterceptUndo(UIElement element)
    {
        element.PreviewKeyDown += (_, e) =>
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrl) return;
            if (e.Key == VirtualKey.Z && !shift) { Undo(); e.Handled = true; }
            else if (e.Key == VirtualKey.Y || (e.Key == VirtualKey.Z && shift)) { Redo(); e.Handled = true; }
        };
    }

    private NumberBox AddNumberField(StackPanel panel, string header, long value, IssueField field, Action<long> onChange)
    {
        var box = new NumberBox { Header = header, Value = value, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, header);
        box.ValueChanged += (_, _) =>
        {
            if (!_rendering && !double.IsNaN(box.Value)) onChange((long)Math.Round(box.Value));
        };
        panel.Children.Add(box);
        panel.Children.Add(FieldIssue(field, null, box));
        return box;
    }

    private void BuildExamEditor(StackPanel panel)
    {
        panel.Children.Add(Ui.Text(AdminLoc.S("Props.Heading"), 20, bold: true));
        panel.Children.Add(_rowIssues!);
        AddTextField(panel, AdminLoc.S("Props.Title"), Exam.Title, IssueField.Title, null, v => Edit(d => d.SetTitle(v), "exam:title"));
        AddTextField(panel, AdminLoc.S("Props.Code"), Exam.Code ?? "", IssueField.Code, null, v => Edit(d => d.SetCode(v), "exam:code"));
        var scale = Ui.Secondary("", 12);
        void UpdateScale() => scale.Text = AdminLoc.F("Props.Scale", InterfaceCulture.Scale1000((int)Math.Clamp(Exam.PassPercent * 10, int.MinValue, int.MaxValue)));
        AddNumberField(panel, AdminLoc.S("Props.PassPercent"), Exam.PassPercent, IssueField.PassPercent, v =>
        {
            Edit(d => d.SetPassPercent(v), "exam:pass");
            UpdateScale();
        });
        UpdateScale();
        panel.Children.Insert(panel.Children.Count - 1, scale);
        AddNumberField(panel, AdminLoc.S("Props.TimeLimit"), Exam.TimeLimitMinutes, IssueField.TimeLimitMinutes, v => Edit(d => d.SetTimeLimitMinutes(v), "exam:time"));
        var hide = new CheckBox { Content = AdminLoc.S("Props.HideAnswers"), IsChecked = Exam.HideAnswers };
        hide.Checked += (_, _) => { if (!_rendering) Edit(d => d.SetHideAnswers(true)); };
        hide.Unchecked += (_, _) => { if (!_rendering) Edit(d => d.SetHideAnswers(false)); };
        panel.Children.Add(hide);
        panel.Children.Add(Ui.Secondary(AdminLoc.S("Props.HideAnswersHint"), 12));
        AddTextField(panel, AdminLoc.S("Props.Instructions"), Exam.Instructions ?? "", IssueField.Instructions, null, v => Edit(d => d.SetInstructions(v), "exam:instructions"), multiline: true, hint: AdminLoc.S("Props.Markdown"));
        FieldIssue(IssueField.Sections, null, null);
        panel.Children.Add(_fields[(IssueField.Sections, null)].Text);
    }

    private void BuildSectionEditor(StackPanel panel, int index)
    {
        var section = Exam.Sections[index];
        panel.Children.Add(Ui.Text(AdminLoc.S("Section.Heading") + " " + Loc.Culture.Number(index + 1), 20, bold: true));
        panel.Children.Add(_rowIssues!);
        AddTextField(panel, AdminLoc.S("Section.Title"), section.Title, IssueField.Title, null, v => Edit(d => d.RenameSection(index, v), "s:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":title"));
        panel.Children.Add(Ui.Secondary(AdminLoc.F("Section.Questions", Loc.Culture.Number(section.Questions.Count)), 13));
        panel.Children.Add(FieldIssue(IssueField.Questions, null, null));
        _newIdHint = Ui.Secondary(AdminLoc.S("Section.NewIdHint"), 12);
        panel.Children.Add(_newIdHint);
        FieldIssue(IssueField.Id, null, null);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button(AdminLoc.S("Cmd.AddQuestion"), () => Edit(d => d.AddQuestion(index), select: new TreeRow.QuestionRow(new QuestionPath(index, section.Questions.Count)), focus: (IssueField.Text, null)), accent: true, glyph: ""));
        _newIdButton = Ui.Button(AdminLoc.S("Question.NewId"), () => Edit(d => d.AssignNewSectionId(index)));
        actions.Children.Add(_newIdButton);
        actions.Children.Add(Ui.Button(AdminLoc.S("Cmd.DeleteSection"), () => _ = DeleteSectionAsync(index), glyph: ""));
        panel.Children.Add(actions);
    }

    private void BuildQuestionEditor(StackPanel panel, QuestionPath path, Question question)
    {
        var number = Exam.Sections.Take(path.Section).Sum(x => x.Questions.Count) + path.Question + 1;
        panel.Children.Add(Ui.Text(AdminLoc.F("Question.Heading", Loc.Culture.Number(number)), 20, bold: true));
        panel.Children.Add(Ui.Secondary(Messages.Location(new IssueLocation.QuestionAt(path.Section, path.Question, question.Id)) + " · " + Exam.Sections[path.Section].Title, 13));
        panel.Children.Add(_rowIssues!);
        var key = "q:" + path.Section.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + path.Question.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AddTextField(panel, AdminLoc.S("Question.Text"), question.Text, IssueField.Text, null, v => Edit(d => d.SetQuestionText(path, v), key + ":text"), multiline: true, hint: AdminLoc.S("Props.Markdown"));

        var type = new RadioButtons { Header = AdminLoc.S("Question.Type"), MaxColumns = 2 };
        type.Items.Add(AdminLoc.S("Question.Single"));
        type.Items.Add(AdminLoc.S("Question.Multiple"));
        type.SelectedIndex = question.Type == QuestionType.Single ? 0 : 1;
        type.SelectionChanged += (_, _) =>
        {
            var chosen = type.SelectedIndex == 0 ? QuestionType.Single : QuestionType.Multiple;
            if (!_rendering && type.SelectedIndex >= 0 && chosen != question.Type) Edit(d => d.SetQuestionType(path, chosen), focus: (IssueField.Correct, null));
        };
        panel.Children.Add(type);
        panel.Children.Add(FieldIssue(IssueField.Correct, null, type));

        panel.Children.Add(Ui.Text(AdminLoc.S("Question.Options"), 15, bold: true));
        var correct = question.CorrectSet;
        for (var i = 0; i < question.Options.Count; i++)
        {
            var index = i;
            var option = question.Options[i];
            var letter = option.Id.Letter.ToString();
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Control mark;
            var isCorrect = correct.Contains(option.Id);
            if (question.Type == QuestionType.Single)
            {
                var radio = new RadioButton { GroupName = "correct-" + key, IsChecked = isCorrect, Content = letter, MinWidth = 56 };
                radio.Checked += (_, _) => { if (!_rendering) Edit(d => d.SetCorrect(path, index, true), focus: (IssueField.Text, index)); };
                mark = radio;
            }
            else
            {
                var box = new CheckBox { IsChecked = isCorrect, Content = letter, MinWidth = 56 };
                box.Checked += (_, _) => { if (!_rendering) Edit(d => d.SetCorrect(path, index, true), focus: (IssueField.Text, index)); };
                box.Unchecked += (_, _) => { if (!_rendering) Edit(d => d.SetCorrect(path, index, false), focus: (IssueField.Text, index)); };
                mark = box;
            }
            AutomationProperties.SetName(mark, AdminLoc.F("Question.CorrectOption", letter));
            mark.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(mark);
            var text = new TextBox { Text = option.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
            AutomationProperties.SetName(text, AdminLoc.F("Question.Option", letter));
            text.TextChanged += (_, _) => { if (!_rendering) Edit(d => d.SetOptionText(path, index, text.Text), key + ":opt:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)); };
            InterceptUndo(text);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            tools.Children.Add(IconButton("", AdminLoc.F("Question.MoveOptionUp", letter), index > 0, () => Edit(d => d.MoveOptions(path, [index], index - 1), focus: (IssueField.Text, index - 1))));
            tools.Children.Add(IconButton("", AdminLoc.F("Question.MoveOptionDown", letter), index < question.Options.Count - 1, () => Edit(d => d.MoveOptions(path, [index], index + 2), focus: (IssueField.Text, index + 1))));
            tools.Children.Add(IconButton("", AdminLoc.F("Question.RemoveOption", letter), true, () => Edit(d => d.RemoveOption(path, index))));
            Grid.SetColumn(tools, 2);
            row.Children.Add(tools);
            panel.Children.Add(row);
            panel.Children.Add(FieldIssue(IssueField.Text, index, text));
            FieldIssue(IssueField.OptionId, index, text);
            panel.Children.Add(_fields[(IssueField.OptionId, index)].Text);
        }
        var addOption = Ui.Button(AdminLoc.S("Cmd.AddOption"), () => Edit(d => d.AddOption(path), focus: (IssueField.Text, question.Options.Count)), glyph: "");
        addOption.IsEnabled = question.Options.Count < ExamValidator.OptionCountMax;
        addOption.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(addOption);
        panel.Children.Add(FieldIssue(IssueField.Options, null, addOption));

        BuildImageEditor(panel, path, question);

        AddTextField(panel, AdminLoc.S("Question.Explanation"), question.Explanation ?? "", IssueField.Explanation, null, v => Edit(d => d.SetExplanation(path, v), key + ":explanation"), multiline: true);

        _newIdHint = Ui.Secondary(AdminLoc.S("Question.NewIdHint"), 12);
        panel.Children.Add(_newIdHint);
        FieldIssue(IssueField.Id, null, null);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _newIdButton = Ui.Button(AdminLoc.S("Question.NewId"), () => Edit(d => d.AssignNewQuestionId(path)));
        actions.Children.Add(_newIdButton);
        actions.Children.Add(Ui.Button(AdminLoc.S("Cmd.Duplicate"), () => Edit(d => d.DuplicateQuestion(path).Inverse, select: new TreeRow.QuestionRow(path with { Question = path.Question + 1 })), glyph: ""));
        actions.Children.Add(Ui.Button(AdminLoc.S("Cmd.Delete"), () => DeleteQuestion(path), glyph: ""));
        panel.Children.Add(actions);
    }

    private static Button IconButton(string glyph, string name, bool enabled, Action onClick)
    {
        var button = new Button { Content = Ui.Glyph(glyph, 14), IsEnabled = enabled, Padding = new Thickness(8, 6, 8, 6) };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void BuildImageEditor(StackPanel panel, QuestionPath path, Question question)
    {
        panel.Children.Add(Ui.Text(AdminLoc.S("Question.Image"), 15, bold: true));
        var box = new StackPanel { Spacing = 8, Padding = new Thickness(12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = Ui.Resource("CardStrokeColorDefaultBrush"), AllowDrop = true };
        if (question.Image is { } image && Draft.Media.TryGetValue(image, out var bytes))
        {
            var holder = new Border { MaxHeight = 200, HorizontalAlignment = HorizontalAlignment.Left };
            box.Children.Add(holder);
            _ = LoadInto(holder, bytes, 320);
            box.Children.Add(Ui.Secondary(image, 12));
        }
        else if (question.Image is { } missing)
        {
            var key = MediaNaming.IsValidPath(missing) ? "Question.ImageMissing" : "Question.ImageBadName";
            box.Children.Add(Ui.Text(AdminLoc.F(key, missing), 13, brush: Ui.Resource("AppCriticalBrush")));
        }
        else box.Children.Add(Ui.Secondary(AdminLoc.S("Question.NoImage"), 12));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var id = question.Id;
        buttons.Children.Add(Ui.Button(AdminLoc.S("Question.SetImage"), () => _ = PickImageAsync(path, id), glyph: ""));
        var remove = Ui.Button(AdminLoc.S("Question.RemoveImage"), () => Edit(d => d.RemoveImage(path)), glyph: "");
        remove.IsEnabled = question.Image is not null;
        buttons.Children.Add(remove);
        box.Children.Add(buttons);
        box.DragOver += (_, e) =>
        {
            e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.None;
        };
        box.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                if (e.DataView.Contains(StandardDataFormats.Bitmap) || e.DataView.Contains(StandardDataFormats.WebLink))
                    ShowNotice(AdminLoc.S("Question.ImageFromWeb"), InfoBarSeverity.Warning);
                return;
            }
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                if (items.OfType<StorageFile>().FirstOrDefault() is { } file && !string.IsNullOrEmpty(file.Path)) await AddImageAsync(file.Path, path, id);
                else ShowNotice(AdminLoc.S("Question.ImageFromWeb"), InfoBarSeverity.Warning);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
            {
                ShowNotice(AdminLoc.S("Question.ImageFromWeb"), InfoBarSeverity.Warning);
            }
        };
        panel.Children.Add(box);
        panel.Children.Add(FieldIssue(IssueField.Image, null, null));
    }

    private static async Task LoadInto(Border holder, byte[] bytes, int width)
    {
        if (await Ui.LoadImageAsync(bytes, width) is { } source) holder.Child = new Image { Source = source, MaxWidth = width, Stretch = Stretch.Uniform };
    }

    private async Task PickImageAsync(QuestionPath path, Guid id)
    {
        if (await AdminPickers.PickImageAsync(this) is { } file) await AddImageAsync(file, path, id);
    }

    /// <summary>Đọc file ảnh chạy nền rồi gắn vào đúng câu đã chọn, kể cả khi câu dời chỗ trong lúc đọc; câu đã xoá thì báo.</summary>
    private async Task AddImageAsync(string file, QuestionPath path, Guid id)
    {
        byte[] bytes;
        try
        {
            var limit = ExamPackageLimits.Default.MediaEntryBytes;
            var length = new FileInfo(file).Length;
            if (length > limit)
            {
                ShowNotice(AdminMessages.EditError(new ExamEditException(ExamEditErrorCode.ImageTooLarge, value: length, limit: limit)), InfoBarSeverity.Error);
                return;
            }
            bytes = await File.ReadAllBytesAsync(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowNotice(AdminLoc.F("EditError.ImageUnreadable", e.Message), InfoBarSeverity.Error);
            return;
        }
        var target = Draft.QuestionAt(path)?.Id == id ? path : Draft.PathOf(id);
        if (target is not { } at)
        {
            ShowNotice(AdminLoc.S("Question.ImageQuestionDeleted"), InfoBarSeverity.Warning);
            return;
        }
        Edit(d => d.SetImage(at, bytes, Path.GetExtension(file)).Inverse, select: new TreeRow.QuestionRow(at));
    }

    // ---- Xem trước ----

    private void TogglePreview()
    {
        _previewVisible = !_previewVisible;
        _previewPane.Visibility = _previewVisible ? Visibility.Visible : Visibility.Collapsed;
        _previewColumn.Width = _previewVisible ? new GridLength(380) : new GridLength(0);
    }

    private void Zoom(int direction)
    {
        _zoom = direction > 0 ? ContentZoom.ZoomIn(_zoom) : direction < 0 ? ContentZoom.ZoomOut(_zoom) : 100;
        _features.Shell.Store.SetSetting(SettingKeys.ContentZoom, _zoom.ToString(System.Globalization.CultureInfo.InvariantCulture));
        RenderPreview();
    }

    private ReadingPalette Palette => ContrastTheme.Palette() ?? ReadingPalette.For(_reading, (Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark);

    /// <summary>
    /// Câu đang chọn như cửa sổ làm bài (Markdown, ảnh, lựa chọn theo thứ tự file), chỉ đọc. Luyện tập: như sau Kiểm tra
    /// đáp án (đáp án đúng, giải thích); Thi: chỉ câu hỏi và lựa chọn. Đề hideAnswers vẫn xem được kiểu Luyện tập (phương án 9).
    /// </summary>
    private void RenderPreview()
    {
        if (_selected is not TreeRow.QuestionRow q || Draft.QuestionAt(q.Path) is not { } question)
        {
            _previewScroll.Content = Ui.Secondary(AdminLoc.S("Preview.Empty"), 13);
            return;
        }
        var p = Palette;
        var size = 15 * _zoom / 100.0;
        var practice = _previewMode.SelectedIndex != 1;
        var surface = new StackPanel { Spacing = 12 };
        surface.Children.Add(Ui.Markdown(question.Text, size + 1, Ui.Brush(p.Text)));
        if (question.Image is { } image && Draft.Media.TryGetValue(image, out var bytes))
        {
            var holder = new Border { HorizontalAlignment = HorizontalAlignment.Left };
            surface.Children.Add(holder);
            _ = LoadInto(holder, bytes, 320);
        }
        var correct = question.CorrectSet;
        foreach (var option in question.Options)
        {
            var isCorrect = practice && correct.Contains(option.Id);
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Ui.Text(option.Id.Letter + ".", size, bold: true, wrap: false, brush: Ui.Brush(isCorrect ? p.Positive : p.Text)));
            var text = new StackPanel { Spacing = 4 };
            text.Children.Add(Ui.Markdown(option.Text, size, Ui.Brush(p.Text)));
            if (isCorrect) text.Children.Add(Ui.IconText("", AdminLoc.S("Preview.Correct"), Ui.Brush(p.Positive), size - 2));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            surface.Children.Add(new Border
            {
                Child = row,
                Padding = new Thickness(12, 8, 12, 8),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(isCorrect ? 2 : 1),
                BorderBrush = Ui.Brush(isCorrect ? p.Positive : p.Border),
                Background = Ui.Brush(isCorrect ? p.Tinted(p.Positive) : p.Background),
            });
        }
        if (practice && question.Explanation is { Length: > 0 } explanation)
        {
            var box = new StackPanel { Spacing = 4 };
            box.Children.Add(Ui.Text(AdminLoc.S("Preview.Explanation"), size, bold: true, brush: Ui.Brush(p.Text)));
            box.Children.Add(Ui.Markdown(explanation, size, Ui.Brush(p.Text)));
            surface.Children.Add(new Border { Child = box, Padding = new Thickness(12), CornerRadius = new CornerRadius(6), Background = Ui.Brush(p.ExplanationBackground) });
        }
        _previewScroll.Content = new Border { Child = surface, Padding = new Thickness(16), CornerRadius = new CornerRadius(8), Background = Ui.Brush(p.Background) };
    }

    // ---- Thanh lỗi: nhảy tới chỗ lỗi ----

    private void GoTo(IssueTarget target)
    {
        if (Searching && target.Row is TreeRow.QuestionRow) _search.Text = "";
        _selected = target.Row;
        _pendingFocus = (target.Field, target.OptionIndex);
        RebuildTree();
        RenderEditor();
        RenderPreview();
    }

    private void GoToQuestion(Guid questionId)
    {
        for (var si = 0; si < Exam.Sections.Count; si++)
        {
            var section = Exam.Sections[si];
            for (var qi = 0; qi < section.Questions.Count; qi++)
            {
                if (section.Questions[qi].Id == questionId)
                {
                    if (Searching) _search.Text = "";
                    _selected = new TreeRow.QuestionRow(new QuestionPath(si, qi));
                    RebuildTree();
                    RenderEditor();
                    RenderPreview();
                    return;
                }
            }
        }
    }

    // ---- Lưu, đóng, thử ----

    private void ShowNotice(string message, InfoBarSeverity severity)
    {
        _notice.Message = message;
        _notice.Severity = severity;
        _notice.IsOpen = true;
    }

    private async Task PickAndOpenAsync()
    {
        if (await AdminPickers.PickExamToEditAsync(this) is { } path) await _features.OpenAsync(path);
    }

    /// <summary>Lưu (đề chưa có file, hoặc Lưu thành: hỏi chỗ lưu). <c>false</c> nếu huỷ hoặc lỗi (file cũ giữ nguyên).</summary>
    public async Task<bool> SaveAsync(bool saveAs = false)
    {
        var path = Document.FilePath;
        if (saveAs || path is null)
        {
            path = await AdminPickers.PickSaveLocationAsync(this, Document.SuggestedFileName());
            if (path is null) return false;
            if (_features.IsOpenElsewhere(path, this))
            {
                ShowNotice(AdminLoc.S("Save.OpenElsewhere"), InfoBarSeverity.Error);
                return false;
            }
        }
        try
        {
            using (Timing.Measure("authoring.save")) Document.Save(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExamFileError)
        {
            ShowNotice(AdminLoc.F("Save.Failed", e is ExamFileError f ? Messages.Error(f) : e.Message), InfoBarSeverity.Error);
            return false;
        }
        _recoveryTimer.Stop();
        _slot.Clear();
        _notice.IsOpen = false;
        await _features.FileSavedAsync();
        return true;
    }

    /// <summary>Hỏi Lưu / Không lưu / Huỷ khi có thay đổi chưa lưu; <c>true</c> nếu được đóng.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!Document.IsDirty) return true;
        if (_prompting) return false;
        _prompting = true;
        ContentDialogResult answer;
        try
        {
            answer = await Ui.ShowAsync(Content.XamlRoot, AdminLoc.F("Close.Title", DisplayName), AdminLoc.S("Close.Body"),
                AdminLoc.S("Close.Save"), AdminLoc.S("Close.DontSave"), Loc.S("Common.Cancel"));
            if (answer == ContentDialogResult.Primary) return await SaveAsync();
        }
        finally
        {
            _prompting = false;
        }
        if (answer == ContentDialogResult.Secondary)
        {
            _discardOnClose = true;
            return true;
        }
        return false;
    }

    /// <summary>Đóng từ menu/Ctrl+W: <c>Window.Close()</c> không phát <c>AppWindow.Closing</c>, nên hỏi lưu ở đây.</summary>
    private async Task RequestCloseAsync()
    {
        if (_closeConfirmed || !await ConfirmCloseAsync()) return;
        _closeConfirmed = true;
        Close();
    }

    /// <summary>Thoát app bị huỷ sau khi cửa sổ này đã chọn Không lưu: giữ nháp như cũ.</summary>
    public void CancelDiscard() => _discardOnClose = false;

    public void CloseWithoutAsking()
    {
        _closeConfirmed = true;
        Close();
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeConfirmed || !Document.IsDirty) return;
        args.Cancel = true;
        if (_prompting) return;
        if (await ConfirmCloseAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    private void OnClosed()
    {
        _validateTimer.Stop();
        _recoveryTimer.Stop();
        if (!Document.IsDirty || _discardOnClose)
        {
            _slot.Discard();
            return;
        }
        // Đóng mà chưa lưu, chưa chọn Không lưu (app thoát giữa chừng): giữ nháp mới nhất để lần sau hỏi khôi phục.
        WriteRecovery(background: false);
        _slot.Dispose();
    }

    /// <summary>
    /// Thử đề này (authoring.md, Nt0 chốt 2026-10-16): lưu trước (chưa có file thì hỏi chỗ lưu; huỷ thì không thử), đề phải
    /// đọc nghiêm được, rồi Thư viện thêm đề nếu chưa có và mở Trước khi thi.
    /// </summary>
    private async Task TryExamAsync()
    {
        if ((Document.FilePath is null || Document.IsDirty) && !await SaveAsync()) return;
        var path = Document.FilePath!;
        try
        {
            await Task.Run(() => ExamPackageReader.Read(path, ReadMode.Strict));
        }
        catch (ExamFileError.ValidationFailed v)
        {
            ShowNotice(AdminLoc.F("Try.HasErrors", Loc.Culture.Number(v.Issues.Count(i => i.Severity == IssueSeverity.Error))), InfoBarSeverity.Error);
            SetIssueListOpen(true);
            return;
        }
        catch (ExamFileError e)
        {
            ShowNotice(Messages.Error(e), InfoBarSeverity.Error);
            if (e is ExamFileError.InvalidMediaPath or ExamFileError.MissingMedia) SetIssueListOpen(true);
            return;
        }
        await _features.Shell.TryExamAsync(path);
    }
}
