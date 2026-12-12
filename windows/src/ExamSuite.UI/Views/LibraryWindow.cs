using ExamSuite.Core.Session;
using ExamSuite.Data;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ExamSuite.UI.Views;

/// <summary>
/// Cửa sổ Thư viện (docs/product/library.md, windows.md): MenuBar (Tệp, Xem, Trợ giúp), tìm, sắp xếp, danh sách đề với
/// trạng thái biểu tượng + chữ, Luyện tập / Thi (chỉ khi Sẵn sàng), Tìm file…, Xoá có Hoàn tác (Ctrl+Z), Lịch sử thi.
/// Bản Học viên: đóng cửa sổ này thì app thoát.
/// </summary>
public sealed class LibraryWindow : Window
{
    private readonly AppShell _shell;
    private readonly LibraryViewModel _vm;
    private readonly ListView _exams = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly ListView _history = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly InfoBar _welcome = new() { Severity = InfoBarSeverity.Informational, IsClosable = true };
    private readonly InfoBar _notice = new() { IsClosable = true };
    private readonly TextBlock _empty = Ui.Secondary("", 14);
    private readonly Grid _examsPane = new();
    private readonly Grid _historyPane = new();
    private readonly AutoSuggestBox _search = new();
    private DispatcherTimer? _undoTimer;

    public LibraryWindow(AppShell shell, LibraryViewModel vm)
    {
        _shell = shell;
        _vm = vm;
        Title = shell.Variant == AppVariant.Admin ? Loc.S("App.AdminName") : Loc.S("App.Name");
        WindowSizing.Apply(this, 1200, 800, 960, 640);
        Content = Build();
        Activated += async (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) await RefreshAsync();
        };
        _vm.Visible.CollectionChanged += (_, _) => RenderExams();
        _vm.History.CollectionChanged += (_, _) => RenderHistory();
        RenderExams();
        RenderHistory();
    }

    private UIElement Build()
    {
        var root = new Grid { RowSpacing = 0 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var menu = BuildMenu();
        root.Children.Add(menu);

        var toolbar = new Grid { Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var add = Ui.Button(Loc.S("Menu.AddExam"), () => _ = AddExamsAsync(), accent: true, glyph: "");
        if (_shell.Extensions is { } ext)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(add);
            foreach (var b in ext.ToolbarButtons()) buttons.Children.Add(b);
            toolbar.Children.Add(buttons);
        }
        else toolbar.Children.Add(add);
        _search.PlaceholderText = Loc.S("Library.Search");
        _search.QueryIcon = new SymbolIcon(Symbol.Find);
        _search.MaxWidth = 420;
        _search.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(_search, Loc.S("Library.Search"));
        _search.TextChanged += (_, _) => _vm.Query = _search.Text;
        Grid.SetColumn(_search, 1);
        toolbar.Children.Add(_search);
        var sortLabel = Ui.Text(Loc.S("Library.Sort"), wrap: false);
        sortLabel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(sortLabel, 2);
        toolbar.Children.Add(sortLabel);
        var sort = new ComboBox { MinWidth = 170 };
        AutomationProperties.SetName(sort, Loc.S("Library.Sort"));
        sort.Items.Add(Loc.S("Library.SortRecent"));
        sort.Items.Add(Loc.S("Library.SortName"));
        sort.Items.Add(Loc.S("Library.SortLastScore"));
        sort.SelectedIndex = (int)_vm.Sort;
        sort.SelectionChanged += (_, _) => _vm.Sort = (LibrarySort)Math.Max(0, sort.SelectedIndex);
        Grid.SetColumn(sort, 3);
        toolbar.Children.Add(sort);
        Grid.SetRow(toolbar, 1);
        root.Children.Add(toolbar);

        var bars = new StackPanel { Padding = new Thickness(16, 0, 16, 0), Spacing = 8 };
        _welcome.Message = Loc.S("Library.Welcome");
        _welcome.Closed += (_, _) => _vm.DismissWelcome();
        _welcome.IsOpen = _vm.ShowWelcome;
        bars.Children.Add(_welcome);
        bars.Children.Add(_notice);
        Grid.SetRow(bars, 2);
        root.Children.Add(bars);

        var tabs = new SelectorBar { Margin = new Thickness(12, 4, 12, 0) };
        var allTab = new SelectorBarItem { Text = Loc.S("Library.AllExams"), IsSelected = true };
        var historyTab = new SelectorBarItem { Text = Loc.S("Library.History") };
        tabs.Items.Add(allTab);
        tabs.Items.Add(historyTab);
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(tabs);
        _examsPane.Children.Add(_exams);
        _empty.Margin = new Thickness(24);
        _examsPane.Children.Add(_empty);
        _historyPane.Children.Add(_history);
        _historyPane.Visibility = Visibility.Collapsed;
        Grid.SetRow(_examsPane, 1);
        Grid.SetRow(_historyPane, 1);
        body.Children.Add(_examsPane);
        body.Children.Add(_historyPane);
        tabs.SelectionChanged += (_, _) =>
        {
            var history = tabs.SelectedItem == historyTab;
            _historyPane.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
            _examsPane.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        };
        Grid.SetRow(body, 3);
        root.Children.Add(body);

        _exams.Padding = new Thickness(8, 8, 8, 16);
        _exams.DoubleTapped += (_, _) => StartSelected(null);
        _exams.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { StartSelected(null); e.Handled = true; }
            else if (e.Key == VirtualKey.Delete) { RemoveSelected(); e.Handled = true; }
        };
        _history.Padding = new Thickness(8, 8, 8, 16);
        _history.DoubleTapped += (_, _) => OpenSelectedAttempt();
        _history.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { OpenSelectedAttempt(); e.Handled = true; }
        };

        Ui.Accelerator(root, VirtualKey.O, VirtualKeyModifiers.Control, () => _ = AddExamsAsync());
        Ui.Accelerator(root, VirtualKey.F, VirtualKeyModifiers.Control, () => _search.Focus(FocusState.Keyboard));
        Ui.Accelerator(root, VirtualKey.Z, VirtualKeyModifiers.Control, Undo);
        _shell.Extensions?.AddAccelerators(root, () => (_exams.SelectedItem as FrameworkElement)?.Tag as LibraryItem);
        return root;
    }

    private MenuBar BuildMenu()
    {
        var menu = new MenuBar();
        var file = new MenuBarItem { Title = Loc.S("Menu.File") };
        file.Items.Add(Ui.MenuItem(Loc.S("Menu.AddExam"), () => _ = AddExamsAsync(), VirtualKey.O, VirtualKeyModifiers.Control));
        if (_shell.Extensions is { } ext)
            foreach (var extra in ext.FileMenuItems()) file.Items.Add(extra);
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Ui.MenuItem(Loc.S("Menu.Exit"), () => _shell.RequestExit()));
        var view = new MenuBarItem { Title = Loc.S("Menu.View") };
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.Refresh"), () => _ = RefreshAsync(), VirtualKey.F5));
        var help = new MenuBarItem { Title = Loc.S("Menu.Help") };
        help.Items.Add(Ui.MenuItem(Loc.S("Menu.About"), () => _ = ShowAboutAsync()));
        menu.Items.Add(file);
        menu.Items.Add(view);
        menu.Items.Add(help);
        return menu;
    }

    public async Task RefreshAsync()
    {
        await _vm.RefreshAllAsync();
        RenderExams();
    }

    private void RenderExams()
    {
        var selected = (_exams.SelectedItem as FrameworkElement)?.Tag as LibraryItem;
        _exams.Items.Clear();
        foreach (var item in _vm.Visible) _exams.Items.Add(Row(item));
        _empty.Text = _vm.IsEmpty ? Loc.S("Library.Empty") : _vm.HasNoMatches ? Loc.S("Library.NoMatches") : "";
        _empty.Visibility = _empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _welcome.IsOpen = _vm.ShowWelcome;
        if (selected is not null) Select(selected);
    }

    public void Select(LibraryItem item)
    {
        foreach (var row in _exams.Items.OfType<FrameworkElement>())
        {
            if (row.Tag is LibraryItem i && i.ExamId == item.ExamId)
            {
                _exams.SelectedItem = row;
                _exams.ScrollIntoView(row);
                return;
            }
        }
    }

    private FrameworkElement Row(LibraryItem item)
    {
        var s = item.Entry.Summary;
        var grid = new Grid { Padding = new Thickness(12, 10, 12, 10), ColumnSpacing = 16, Tag = item };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { Spacing = 4 };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleLine.Children.Add(Ui.Text(s.Title, 16, bold: true, wrap: false));
        if (item.Entry.IsSample) titleLine.Children.Add(Ui.Text(Loc.S("Library.Sample"), 12, brush: Ui.Resource("AppAccentForegroundBrush"), wrap: false));
        info.Children.Add(titleLine);
        var facts = new List<string>();
        if (s.Code is { Length: > 0 } code) facts.Add(code);
        facts.Add(Loc.F("Library.Questions", Loc.Culture.Number(s.QuestionCount)));
        facts.Add(Loc.F("Library.Sections", Loc.Culture.Number(s.SectionCount)));
        facts.Add(Loc.F("Library.Minutes", Loc.Culture.Number(s.TimeLimitMinutes)));
        facts.Add(Loc.F("Library.PassMark", Loc.Culture.Percent(s.PassPercent)));
        if (item.Entry.IsOef) facts.Add(Loc.S("Library.Format.Oef"));
        info.Children.Add(Ui.Secondary(string.Join(" · ", facts), 13));
        var status = item.Status;
        var statusBrush = status.Kind switch
        {
            EntryStatusKind.Ready => Ui.Resource("AppPositiveBrush"),
            EntryStatusKind.Checking => Ui.Resource("TextFillColorSecondaryBrush"),
            _ => Ui.Resource("AppCriticalBrush"),
        };
        info.Children.Add(Ui.IconText(Messages.StatusGlyph(status.Kind), Messages.Status(status.Kind), statusBrush));
        if (status.Problem is not null) info.Children.Add(Ui.Secondary(Messages.Problem(status.Problem), 12));
        if (item.LastAttempt is { } last)
        {
            var result = last.Passed ? Loc.S("Results.Passed") : Loc.S("Results.Failed");
            info.Children.Add(Ui.Secondary(Loc.F("Library.LastAttempt", Loc.Culture.Percent(last.Percent) + " · " + result, Loc.Culture.Date(last.SubmittedAt)), 12));
        }
        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var practice = Ui.Button(Loc.S("Library.Practice"), () => _shell.StartPreExam(item, SessionMode.Practice));
        practice.IsEnabled = item.CanPractice;
        var exam = Ui.Button(Loc.S("Library.Exam"), () => _shell.StartPreExam(item, SessionMode.Exam), accent: true);
        exam.IsEnabled = item.CanStart;
        var more = new Button { Content = Ui.Glyph("", 14) };
        AutomationProperties.SetName(more, Loc.S("Library.Title") + " · " + s.Title);
        var flyout = new MenuFlyout();
        flyout.Items.Add(Ui.MenuItem(Loc.S("Library.ViewHistory"), () => ShowHistoryFor(item)));
        flyout.Items.Add(Ui.MenuItem(Loc.S("Library.Locate"), () => _ = LocateAsync(item)));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(Ui.MenuItem(Loc.S("Library.Remove"), () => Remove(item)));
        more.Flyout = flyout;
        grid.ContextFlyout = flyout;
        actions.Children.Add(practice);
        actions.Children.Add(exam);
        _shell.Extensions?.AddRowActions(item, actions, flyout);
        actions.Children.Add(more);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        AutomationProperties.SetName(grid, string.Join(", ", new[] { s.Title, s.Code ?? "", Loc.F("Library.Questions", Loc.Culture.Number(s.QuestionCount)), Messages.Status(status.Kind) }.Where(x => x.Length > 0)));
        return grid;
    }

    private void RenderHistory(Guid? examFilter = null)
    {
        _history.Items.Clear();
        var attempts = _vm.History.Where(a => examFilter is null || a.ExamId == examFilter).ToList();
        if (attempts.Count == 0)
        {
            _history.Items.Add(Ui.Secondary(Loc.S("History.Empty"), 14));
            return;
        }
        foreach (var a in attempts)
        {
            var row = new StackPanel { Padding = new Thickness(12, 8, 12, 8), Spacing = 2, Tag = a };
            row.Children.Add(Ui.Text(a.ExamTitle, 15, bold: true, wrap: false));
            var result = a.Passed ? Loc.S("Results.Passed") : Loc.S("Results.Failed");
            var line = string.Join(" · ", Loc.Culture.DateTime(a.SubmittedAt), a.CandidateName, Messages.Mode(a.Mode),
                Loc.Culture.Percent(a.Percent), InterfaceCulture.Scale1000(a.Score1000) + "/1000", result, InterfaceCulture.Elapsed(a.ElapsedSeconds));
            row.Children.Add(Ui.IconText(a.Passed ? "" : "", line, a.Passed ? Ui.Resource("AppPositiveBrush") : Ui.Resource("AppCriticalBrush"), 13));
            _history.Items.Add(row);
        }
    }

    private void ShowHistoryFor(LibraryItem item)
    {
        RenderHistory(item.ExamId);
        _historyPane.Visibility = Visibility.Visible;
        _examsPane.Visibility = Visibility.Collapsed;
    }

    private void StartSelected(SessionMode? mode)
    {
        if ((_exams.SelectedItem as FrameworkElement)?.Tag is LibraryItem item && item.CanStart) _shell.StartPreExam(item, mode);
    }

    private void OpenSelectedAttempt()
    {
        if ((_history.SelectedItem as FrameworkElement)?.Tag is AttemptRecord a) _shell.OpenAttempt(a);
    }

    private void RemoveSelected()
    {
        if ((_exams.SelectedItem as FrameworkElement)?.Tag is LibraryItem item) Remove(item);
    }

    private void Remove(LibraryItem item)
    {
        _vm.Remove(item);
        var undo = new Button { Content = Loc.S("Library.Undo") };
        undo.Click += (_, _) => Undo();
        ShowNotice(Loc.S("Library.Removed"), InfoBarSeverity.Informational, undo);
        _undoTimer?.Stop();
        _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            if (_notice.ActionButton == undo) _notice.IsOpen = false;
        };
        _undoTimer.Start();
    }

    private void Undo()
    {
        if (_vm.UndoRemove() is { } item)
        {
            _notice.IsOpen = false;
            _ = RefreshAsync().ContinueWith(_ => DispatcherQueue.TryEnqueue(() => Select(item)), TaskScheduler.Default);
        }
    }

    public void ShowNotice(string message, InfoBarSeverity severity, ButtonBase? action = null)
    {
        _notice.Message = message;
        _notice.Severity = severity;
        _notice.ActionButton = action;
        _notice.IsOpen = true;
    }

    public async Task AddExamsAsync()
    {
        var files = await Pickers.PickExamFilesAsync(this, multiple: true);
        if (files.Count > 0) await _shell.AddFilesAsync(files);
    }

    private async Task LocateAsync(LibraryItem item)
    {
        var files = await Pickers.PickExamFilesAsync(this, multiple: false);
        if (files.Count == 0) return;
        switch (await _vm.RelocateAsync(item, files[0]))
        {
            case RelocateOutcome.DifferentExam:
                ShowNotice(Loc.S("Library.LocateWrongExam"), InfoBarSeverity.Warning);
                break;
            case RelocateOutcome.Unreadable u:
                ShowNotice(Messages.Problem(u.Problem), InfoBarSeverity.Error);
                break;
            default:
                RenderExams();
                Select(item);
                break;
        }
    }

    private async Task ShowAboutAsync()
    {
        var version = typeof(LibraryWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        await Ui.ShowAsync(Content.XamlRoot, Loc.S("Menu.About"), Loc.F("About.Body", version), Loc.S("Common.Close"));
    }
}
