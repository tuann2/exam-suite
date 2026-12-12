using ExamSuite.Core.Attempt;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Review;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using ExamSuite.Data;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace ExamSuite.UI.Views;

/// <summary>
/// Cửa sổ làm bài (exam-taking.md, windows.md): một cửa sổ riêng cho phiên; câu hỏi, lựa chọn theo vị trí hiển thị (A–Z),
/// bảng câu hỏi, đồng hồ, Tạm dừng che câu, Kiểm tra đáp án (Luyện tập), Rà soát &amp; nộp, Kết quả, Xem lại bài trong cùng
/// cửa sổ. Nền đọc và cỡ chữ nội dung chỉ đổi vùng nội dung câu. Đóng khi chưa nộp thì hỏi "Bỏ bài?". Cũng dùng để mở
/// Kết quả của một lần thi cũ từ Lịch sử thi (không có phiên).
/// </summary>
public sealed class AttemptWindow : Window
{
    private readonly AppShell _shell;
    private readonly AttemptViewModel? _vm;
    private readonly string? _examPath;
    private readonly Grid _body = new();
    private readonly TextBlock _clock = Ui.Text("", 18, bold: true, wrap: false);
    private readonly FontIcon _clockIcon = Ui.Glyph("", 18);
    private readonly Button _pauseButton;
    private readonly ToggleButton _panelToggle = new();
    private readonly InfoBar _banner = new() { IsClosable = true };
    private readonly StackPanel _toolbar = new() { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(16, 6, 16, 6) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private ReadingBackground _reading;
    private int _zoom;
    private bool _closeConfirmed;
    private bool _askingClose;
    private string _screen = "attempt";
    private SubmittedAttempt? _submitted;
    private ResultsViewModel? _results;
    private ReviewViewModel? _review;
    private readonly Dictionary<string, Microsoft.UI.Xaml.Media.Imaging.BitmapImage?> _images = [];

    /// <summary>Phiên mới.</summary>
    public AttemptWindow(AppShell shell, AttemptViewModel vm, string examPath) : this(shell, examPath)
    {
        _vm = vm;
        Title = Loc.F("Attempt.WindowTitle", vm.Exam.Title, Messages.Mode(vm.Mode));
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        ShowAttempt();
    }

    /// <summary>Kết quả của một lần thi đã lưu (từ Lịch sử thi).</summary>
    public AttemptWindow(AppShell shell, ResultsViewModel results, string? examPath) : this(shell, examPath)
    {
        _results = results;
        Title = Loc.F("Attempt.WindowTitle", results.Record.ExamTitle, Messages.Mode(results.Mode));
        _toolbar.Visibility = Visibility.Collapsed;
        ShowResults();
    }

    private AttemptWindow(AppShell shell, string? examPath)
    {
        _shell = shell;
        _examPath = examPath;
        _reading = Enum.TryParse<ReadingBackground>(shell.Store.Setting(SettingKeys.ReadingBackground), out var r) ? r : ReadingBackground.System;
        _zoom = ContentZoom.Normalize(int.TryParse(shell.Store.Setting(SettingKeys.ContentZoom), out var z) ? z : 100);
        WindowSizing.Apply(this, 1280, 860, 960, 640);
        _pauseButton = Ui.Button(Loc.S("Attempt.Pause"), () => { _vm?.TogglePause(); Render(); }, glyph: "");
        Content = BuildFrame();
        AppWindow.Closing += OnClosing;
        ContrastTheme.Watch(this, Render);
        Closed += (_, _) =>
        {
            _timer.Stop();
            _shell.AttemptWindowClosed(this);
        };
    }

    public bool HasUnsubmittedWork => _vm is { HasUnsubmittedWork: true } && !_closeConfirmed;

    /// <summary>Máy sắp ngủ: tự tạm dừng (exam-taking.md).</summary>
    public void PauseForSleep()
    {
        if (_vm is { IsInProgress: true } or { Phase: SessionPhase.Reviewing { Locked: false } })
        {
            _vm.Pause(PauseReason.SystemSleep);
            Render();
        }
    }

    // ---------- Khung ----------

    private UIElement BuildFrame()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(BuildMenu());

        _clockIcon.VerticalAlignment = VerticalAlignment.Center;
        _clock.VerticalAlignment = VerticalAlignment.Center;
        _toolbar.Children.Add(_clockIcon);
        _toolbar.Children.Add(_clock);
        _toolbar.Children.Add(_pauseButton);
        _panelToggle.Content = Ui.Glyph("", 14);
        _panelToggle.IsChecked = true;
        AutomationProperties.SetName(_panelToggle, Loc.S("Menu.QuestionPanel"));
        _panelToggle.Click += (_, _) => Render();
        _toolbar.Children.Add(_panelToggle);
        Grid.SetRow(_toolbar, 1);
        root.Children.Add(_toolbar);

        _banner.Margin = new Thickness(16, 0, 16, 0);
        Grid.SetRow(_banner, 2);
        root.Children.Add(_banner);
        Grid.SetRow(_body, 3);
        root.Children.Add(_body);

        root.KeyDown += OnKeyDown;
        Ui.Accelerator(root, VirtualKey.D, VirtualKeyModifiers.Control, () => Command(() => _vm!.ToggleFlag()));
        Ui.Accelerator(root, (VirtualKey)190, VirtualKeyModifiers.Control, () => { if (_screen is "attempt" or "review") { _vm?.TogglePause(); Render(); } });
        Ui.Accelerator(root, VirtualKey.Enter, VirtualKeyModifiers.Control, () => { if (_screen == "attempt" && _vm is { IsInProgress: true }) { _vm.OpenReview(); _screen = "review"; Render(); } });
        Ui.Accelerator(root, (VirtualKey)187, VirtualKeyModifiers.Control, () => Zoom(+1));
        Ui.Accelerator(root, VirtualKey.Add, VirtualKeyModifiers.Control, () => Zoom(+1));
        Ui.Accelerator(root, (VirtualKey)189, VirtualKeyModifiers.Control, () => Zoom(-1));
        Ui.Accelerator(root, VirtualKey.Subtract, VirtualKeyModifiers.Control, () => Zoom(-1));
        Ui.Accelerator(root, VirtualKey.Number0, VirtualKeyModifiers.Control, () => Zoom(0));
        Ui.Accelerator(root, VirtualKey.NumberPad0, VirtualKeyModifiers.Control, () => Zoom(0));
        return root;
    }

    private MenuBar BuildMenu()
    {
        var menu = new MenuBar();
        var attempt = new MenuBarItem { Title = Loc.S("Menu.Attempt") };
        attempt.Items.Add(Ui.MenuItem(Loc.S("Attempt.Flag"), () => Command(() => _vm!.ToggleFlag())));
        attempt.Items.Add(Ui.MenuItem(Loc.S("Attempt.Pause") + " / " + Loc.S("Attempt.Resume"), () => { _vm?.TogglePause(); Render(); }));
        attempt.Items.Add(Ui.MenuItem(Loc.S("Attempt.Review"), () => { if (_vm is { IsInProgress: true }) { _vm.OpenReview(); _screen = "review"; Render(); } }));
        attempt.Items.Add(new MenuFlyoutSeparator());
        attempt.Items.Add(Ui.MenuItem(Loc.S("Common.Close"), Close));
        var view = new MenuBarItem { Title = Loc.S("Menu.View") };
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ZoomIn"), () => Zoom(+1)));
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ZoomOut"), () => Zoom(-1)));
        view.Items.Add(Ui.MenuItem(Loc.S("Menu.ActualSize"), () => Zoom(0)));
        var reading = new MenuFlyoutSubItem { Text = Loc.S("Menu.ReadingBackground") };
        foreach (var (bg, key) in new[]
        {
            (ReadingBackground.System, "Reading.System"), (ReadingBackground.White, "Reading.White"), (ReadingBackground.Sepia, "Reading.Sepia"),
            (ReadingBackground.SoftGray, "Reading.SoftGray"), (ReadingBackground.Dark, "Reading.Dark"),
        })
        {
            var item = new RadioMenuFlyoutItem { Text = Loc.S(key), GroupName = "reading", IsChecked = bg == _reading };
            item.Click += (_, _) =>
            {
                _reading = bg;
                _shell.Store.SetSetting(SettingKeys.ReadingBackground, bg.ToString());
                Render();
            };
            reading.Items.Add(item);
        }
        view.Items.Add(reading);
        menu.Items.Add(attempt);
        menu.Items.Add(view);
        return menu;
    }

    private void Zoom(int direction)
    {
        _zoom = direction > 0 ? ContentZoom.ZoomIn(_zoom) : direction < 0 ? ContentZoom.ZoomOut(_zoom) : 100;
        _shell.Store.SetSetting(SettingKeys.ContentZoom, _zoom.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Render();
    }

    private double Font(double basePoints) => basePoints * _zoom / 100.0;

    private ReadingPalette Palette => ContrastTheme.Palette() ?? ReadingPalette.For(_reading, (Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark);

    private void Command(Action action)
    {
        if (_vm is null || _screen != "attempt") return;
        action();
        Render();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_vm is null || _screen != "attempt" || !_vm.IsInProgress) return;
        if (FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or AutoSuggestBox or MenuFlyoutItem) return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl) return;
        if (e.Key is >= VirtualKey.A and <= VirtualKey.Z)
        {
            _vm.SelectPosition(e.Key - VirtualKey.A);
            Render();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Left)
        {
            _vm.Previous();
            Render();
            e.Handled = true;
        }
        else if (e.Key is VirtualKey.Right or VirtualKey.Enter)
        {
            _vm.Next();
            Render();
            e.Handled = true;
        }
    }

    private void OnTick()
    {
        if (_vm is null || _vm.IsSubmitted) return;
        foreach (var notice in _vm.Tick())
        {
            switch (notice)
            {
                case AttemptNotice.MinutesLeft m:
                    Banner(Loc.F("Attempt.MinutesLeft", m.Minutes), InfoBarSeverity.Warning, autoHide: true);
                    break;
                case AttemptNotice.TimeUp:
                    Banner(Loc.S("Attempt.TimeUp"), InfoBarSeverity.Error, autoHide: false);
                    _screen = "review";
                    Render();
                    break;
            }
        }
        UpdateClock();
    }

    private void Banner(string message, InfoBarSeverity severity, bool autoHide)
    {
        _banner.Message = message;
        _banner.Severity = severity;
        _banner.IsOpen = true;
        AutomationProperties.SetName(_banner, message);
        var peer = FrameworkElementAutomationPeer.FromElement(_banner) ?? FrameworkElementAutomationPeer.CreatePeerForElement(_banner);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, message, "attempt-banner");
        if (!autoHide) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_banner.Message == message) _banner.IsOpen = false;
        };
        t.Start();
    }

    private void UpdateClock()
    {
        if (_vm is null) return;
        _clock.Text = _vm.ClockText;
        var (glyph, brush) = _vm.ClockLevel switch
        {
            ClockLevel.Critical => ("", Ui.Resource("AppCriticalBrush")),
            ClockLevel.Low => ("", Ui.Resource("AppWarningBrush")),
            _ => ("", Ui.Resource("TextFillColorPrimaryBrush")),
        };
        _clockIcon.Glyph = glyph;
        _clockIcon.Foreground = brush;
        _clock.Foreground = brush;
        AutomationProperties.SetName(_clock, (_vm.Mode == SessionMode.Exam ? Loc.S("Attempt.Remaining") : Loc.S("Attempt.Elapsed")) + " " + _vm.ClockText);
    }

    private void Render()
    {
        using var timing = Timing.Measure("attempt.render." + _screen);
        UpdateClock();
        if (_vm is not null)
        {
            _pauseButton.Content = _vm.IsPaused ? Loc.S("Attempt.Resume") : Loc.S("Attempt.Pause");
            _pauseButton.IsEnabled = _vm.IsInProgress || _vm.IsPaused || _vm.Phase is SessionPhase.Reviewing { Locked: false };
            if (_vm.IsSubmitted) _toolbar.Visibility = Visibility.Collapsed;
        }
        switch (_screen)
        {
            case "attempt": ShowAttempt(); break;
            case "review": ShowReviewSubmit(); break;
            case "results": ShowResults(); break;
            case "answers": ShowAnswerReview(); break;
        }
    }

    private void SetBody(UIElement element)
    {
        _body.Children.Clear();
        _body.Children.Add(element);
    }

    // ---------- Làm bài ----------

    private void ShowAttempt()
    {
        _screen = "attempt";
        var vm = _vm!;
        if (vm.IsPaused)
        {
            SetBody(PauseOverlay());
            return;
        }
        if (vm.Phase is SessionPhase.Reviewing or SessionPhase.TimeUp)
        {
            ShowReviewSubmit();
            return;
        }
        // Khung giữ nguyên giữa các lần đổi câu: chỉ thay vùng câu hỏi và thanh dưới; bảng câu hỏi (2.000 ô ở đề chuẩn) không
        // bị gỡ ra gắn lại (đo W5: dựng lại cả khung ~110–200 ms mỗi lần đổi câu).
        var layout = _attemptLayout ??= new AttemptLayout();
        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.Children.Add(QuestionSurface(vm));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(16, 10, 16, 12), HorizontalAlignment = HorizontalAlignment.Center };
        var prev = Ui.Button(Loc.S("Attempt.Previous"), () => Command(vm.Previous), glyph: "");
        prev.IsEnabled = vm.CurrentIndex > 0;
        var next = Ui.Button(Loc.S("Attempt.Next"), () => Command(vm.Next), glyph: "");
        next.IsEnabled = vm.CurrentIndex < vm.QuestionCount - 1;
        bar.Children.Add(prev);
        bar.Children.Add(next);
        bar.Children.Add(Ui.Button(vm.IsCurrentFlagged ? Loc.S("Attempt.Unflag") : Loc.S("Attempt.Flag"), () => Command(vm.ToggleFlag), glyph: ""));
        if (vm.Mode == SessionMode.Practice)
        {
            var check = Ui.Button(Loc.S("Attempt.Check"), () => Command(vm.CheckAnswer), glyph: "");
            check.IsEnabled = vm.CanCheckAnswer;
            bar.Children.Add(check);
        }
        bar.Children.Add(Ui.Button(Loc.S("Attempt.Review"), () => { vm.OpenReview(); _screen = "review"; Render(); }, accent: true));
        Grid.SetRow(bar, 1);
        main.Children.Add(bar);
        layout.Main.Child = main;
        var showPanel = _panelToggle.IsChecked == true;
        layout.Grid.ColumnDefinitions[1].Width = showPanel ? new GridLength(280) : new GridLength(0);
        if (showPanel)
        {
            var panel = AttemptPanel(vm);
            if (layout.Panel.Child != panel) layout.Panel.Child = panel;
        }
        if (_body.Children.Count != 1 || _body.Children[0] != layout.Grid) SetBody(layout.Grid);
    }

    /// <summary>Khung màn làm bài: cột câu hỏi và cột bảng câu hỏi.</summary>
    private sealed class AttemptLayout
    {
        public Grid Grid { get; } = new();
        public Border Main { get; } = new();
        public Border Panel { get; } = new();

        public AttemptLayout()
        {
            Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            Grid.Children.Add(Main);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(Panel, 1);
            Grid.Children.Add(Panel);
        }
    }

    private AttemptLayout? _attemptLayout;

    private UIElement QuestionSurface(AttemptViewModel vm)
    {
        var p = Palette;
        var fg = Ui.Brush(p.Text);
        var content = new StackPanel { Spacing = 14, Padding = new Thickness(32, 24, 32, 24), MaxWidth = 1100 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        header.Children.Add(Ui.Text(vm.CurrentSectionTitle, Font(13), brush: Ui.Brush(p.SecondaryText), wrap: false));
        header.Children.Add(Ui.Text(Loc.F("Attempt.QuestionOf", Loc.Culture.Number(vm.CurrentNumber), Loc.Culture.Number(vm.QuestionCount)), Font(13), bold: true, brush: fg, wrap: false));
        if (vm.IsCurrentFlagged) header.Children.Add(Ui.IconText("", Loc.S("Attempt.Flagged"), Ui.Brush(p.Warning), Font(13)));
        content.Children.Add(header);
        content.Children.Add(Ui.Markdown(vm.CurrentQuestion.Text, Font(17), fg));
        if (vm.CurrentQuestion.Image is { } image) content.Children.Add(ImageView(image));
        if (vm.IsMultiple) content.Children.Add(Ui.Text(Loc.F("Attempt.ChooseN", Loc.Culture.Number(vm.RequiredCount)), Font(13), brush: Ui.Brush(p.SecondaryText)));
        var check = vm.CurrentCheck;
        _focusTarget = null;
        foreach (var option in vm.Options) content.Children.Add(OptionView(option, vm, p));
        if (_focusTarget is { } target)
        {
            target.Loaded += (_, _) =>
            {
                if (_screen == "attempt" && !(FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox)) target.Focus(FocusState.Programmatic);
            };
            if (!target.IsEnabled)
            {
                _focusTarget = null;
            }
        }
        if (check is not null)
        {
            var correct = check.Outcome == QuestionOutcome.Correct;
            content.Children.Add(Ui.IconText(correct ? "" : "", correct ? Loc.S("Attempt.ResultCorrect") : Loc.S("Attempt.ResultIncorrect"), Ui.Brush(correct ? p.Positive : p.Critical), Font(15)));
            if (check.Explanation is { Length: > 0 } explanation) content.Children.Add(ExplanationBox(explanation, p));
        }
        var surface = new Border { Background = Ui.Brush(p.Background), Child = new ScrollViewer { Content = content, HorizontalScrollMode = ScrollMode.Disabled } };
        return surface;
    }

    private Border ExplanationBox(string explanation, ReadingPalette p)
    {
        var box = new StackPanel { Spacing = 6 };
        box.Children.Add(Ui.Text(Loc.S("Attempt.Explanation"), Font(13), bold: true, brush: Ui.Brush(p.Text)));
        box.Children.Add(Ui.Markdown(explanation, Font(15), Ui.Brush(p.Text)));
        return new Border { Background = Ui.Brush(p.ExplanationBackground), CornerRadius = new CornerRadius(6), Padding = new Thickness(14), Child = box };
    }

    private Button? _focusTarget;

    private Button OptionView(OptionRow option, AttemptViewModel vm, ReadingPalette p)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var selectGlyph = vm.IsMultiple ? (option.IsSelected ? "" : "") : (option.IsSelected ? "" : "");
        grid.Children.Add(Ui.Glyph(selectGlyph, Font(16), Ui.Brush(option.IsSelected ? p.Accent : p.SecondaryText)));
        var label = Ui.Text(option.Label + ".", Font(16), bold: true, brush: Ui.Brush(p.Text), wrap: false);
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        var text = Ui.Markdown(option.Text, Font(16), Ui.Brush(p.Text));
        text.IsTextSelectionEnabled = false;
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);
        string markName = "";
        if (option.Mark != OptionMark.None)
        {
            var correct = option.Mark == OptionMark.Correct;
            markName = correct ? Loc.S("Attempt.Correct") : Loc.S("Attempt.Incorrect");
            var mark = Ui.IconText(correct ? "" : "", markName, Ui.Brush(correct ? p.Positive : p.Critical), Font(13));
            Grid.SetColumn(mark, 3);
            grid.Children.Add(mark);
        }
        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10, 14, 10),
            Background = Ui.Brush(option.IsSelected ? p.SelectedOptionBackground : p.Background),
            BorderBrush = Ui.Brush(option.IsSelected ? p.Accent : p.Border),
            BorderThickness = new Thickness(option.IsSelected ? 2 : 1),
            IsEnabled = vm.IsInProgress && !vm.IsCurrentChecked,
        };
        AutomationProperties.SetName(button, string.Join(", ", new[] { option.Label, ExamSuite.Core.Text.Markdown.PlainText(option.Text), option.IsSelected ? Loc.S("AnswerReview.YourAnswer") : "", markName }.Where(s => s.Length > 0)));
        button.Click += (_, _) => { vm.SelectPosition(option.Position); Render(); };
        // Vẽ lại sau mỗi lệnh: giữ tiêu điểm bàn phím trong vùng câu (lựa chọn đã chọn, không thì lựa chọn đầu).
        if (_focusTarget is null || option.IsSelected) _focusTarget = button;
        return button;
    }

    private UIElement ImageView(string mediaPath)
    {
        var image = new Image { MaxHeight = 360 * _zoom / 100.0, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(image, Loc.S("Attempt.Image"));
        var button = new Button { Content = image, Padding = new Thickness(2) };
        AutomationProperties.SetName(button, Loc.S("Attempt.ZoomImage"));
        _ = LoadInto(image, mediaPath, 1400);
        button.Click += async (_, _) =>
        {
            var large = new Image { Stretch = Stretch.Uniform, MaxHeight = 900 };
            AutomationProperties.SetName(large, Loc.S("Attempt.Image"));
            await LoadInto(large, mediaPath, 2400);
            await Ui.ShowAsync(Content.XamlRoot, Loc.S("Attempt.Image"), new ScrollViewer { Content = large, ZoomMode = ZoomMode.Enabled }, Loc.S("Common.Close"));
        };
        return button;
    }

    private async Task LoadInto(Image target, string mediaPath, int width)
    {
        if (_examPath is null) return;
        var key = mediaPath + "@" + width;
        if (!_images.TryGetValue(key, out var bitmap))
        {
            try
            {
                var bytes = await Task.Run(() => ExamSourceReader.ReadMedia(_examPath, mediaPath));
                bitmap = await Ui.LoadImageAsync(bytes, width);
            }
            catch (ExamFileError)
            {
                bitmap = null;
            }
            _images[key] = bitmap;
        }
        target.Source = bitmap;
    }

    /// <summary>
    /// Bảng câu hỏi của màn làm bài, dựng một lần rồi chỉ sửa ô đổi trạng thái: đề 2.000 câu dựng lại cả bảng mỗi lần đổi
    /// câu mất ~200 ms (large-exams.md: đổi câu ≤ 16 ms; đo W5, docs/notes/windows-measurements.md).
    /// </summary>
    private sealed class PanelCache(ScrollViewer view, TextBlock header, ProgressBar progress, Button[] buttons, QuestionCell[] cells)
    {
        public ScrollViewer View { get; } = view;
        public TextBlock Header { get; } = header;
        public ProgressBar Progress { get; } = progress;
        public Button[] Buttons { get; } = buttons;
        public QuestionCell[] Cells { get; } = cells;
    }

    private PanelCache? _attemptPanel;

    private FrameworkElement AttemptPanel(AttemptViewModel vm)
    {
        var cells = vm.Cells;
        if (_attemptPanel is { } cache && cache.Cells.Length == cells.Count)
        {
            for (var i = 0; i < cells.Count; i++)
            {
                if (cells[i] == cache.Cells[i]) continue;
                StyleCell(cache.Buttons[i], cells[i]);
                cache.Cells[i] = cells[i];
            }
            cache.Header.Text = Loc.F("Attempt.Answered", Loc.Culture.Number(vm.AnsweredCount), Loc.Culture.Number(vm.QuestionCount));
            cache.Progress.Value = vm.AnsweredCount;
            AutomationProperties.SetName(cache.Progress, cache.Header.Text);
            return cache.View;
        }
        var buttons = new Button[cells.Count];
        var view = QuestionPanel(cells, index => { vm.GoTo(index); Render(); }, vm.AnsweredCount, vm.QuestionCount, buttons, out var header, out var progress);
        _attemptPanel = new PanelCache(view, header, progress, buttons, [.. cells]);
        return view;
    }

    private ScrollViewer QuestionPanel(IReadOnlyList<QuestionCell> cells, Action<int>? go, int answered, int total) =>
        QuestionPanel(cells, go, answered, total, null, out _, out _);

    private ScrollViewer QuestionPanel(IReadOnlyList<QuestionCell> cells, Action<int>? go, int answered, int total, Button[]? buttons, out TextBlock header, out ProgressBar progress)
    {
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(12, 16, 16, 16) };
        header = Ui.Text(Loc.F("Attempt.Answered", Loc.Culture.Number(answered), Loc.Culture.Number(total)), 13, bold: true);
        progress = new ProgressBar { Maximum = Math.Max(1, total), Value = answered };
        // Thanh tiến độ cần tên cho trình đọc màn hình (Axe.Windows NameNotNull): cùng chữ với dòng "Đã làm".
        AutomationProperties.SetName(progress, header.Text);
        stack.Children.Add(header);
        stack.Children.Add(progress);
        // Số câu từ 1.000 có dấu ngăn nghìn: ô rộng hơn để không bị cắt.
        var wide = total >= 1000;
        foreach (var group in cells.GroupBy(c => c.SectionId))
        {
            stack.Children.Add(Ui.Secondary(group.First().SectionTitle, 12));
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = wide ? 60 : 46, ItemHeight = 42 };
            foreach (var cell in group)
            {
                var b = new Button { Width = wide ? 56 : 42, Height = 36, Padding = new Thickness(0) };
                StyleCell(b, cell);
                if (go is null) b.IsEnabled = false;
                else b.Click += (_, _) => go(cell.Index);
                if (buttons is not null) buttons[cell.Index] = b;
                wrap.Children.Add(b);
            }
            stack.Children.Add(wrap);
        }
        return new ScrollViewer { Content = stack, Background = Ui.Resource("LayerFillColorDefaultBrush") };
    }

    private static void StyleCell(Button b, QuestionCell cell)
    {
        var glyph = cell.IsFlagged ? "" : cell.IsAnswered ? "" : "";
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(Ui.Text(Loc.Culture.Number(cell.Number), 12, bold: cell.IsCurrent, wrap: false));
        if (glyph.Length > 0) content.Children.Add(Ui.Glyph(glyph, 9));
        b.Content = content;
        b.BorderThickness = new Thickness(cell.IsCurrent ? 2 : 1);
        b.BorderBrush = cell.IsCurrent ? Ui.Resource("AppAccentForegroundBrush") : Ui.Resource("ControlStrokeColorDefaultBrush");
        if (cell.IsAnswered) b.Background = Ui.Resource("SubtleFillColorSecondaryBrush");
        else b.ClearValue(Control.BackgroundProperty);
        var name = cell.IsFlagged ? Loc.F("Attempt.CellFlagged", cell.Number) : cell.IsAnswered ? Loc.F("Attempt.CellAnswered", cell.Number) : Loc.F("Attempt.CellUnanswered", cell.Number);
        if (cell.IsCurrent) name += ", " + Loc.S("Attempt.Current");
        AutomationProperties.SetName(b, name);
    }

    private UIElement PauseOverlay()
    {
        var vm = _vm!;
        var panel = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(Ui.Glyph("", 48));
        var text = vm.PauseReason == PauseReason.SystemSleep ? Loc.S("Attempt.PausedSleep") : Loc.S("Attempt.Paused");
        panel.Children.Add(Ui.Text(text, 22, bold: true));
        var resume = Ui.Button(Loc.S("Attempt.Resume"), () => { vm.Resume(); Render(); }, accent: true, glyph: "");
        resume.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(resume);
        resume.Loaded += (_, _) => resume.Focus(FocusState.Programmatic);
        return new Grid { Background = Ui.Resource("SolidBackgroundFillColorBaseBrush"), Children = { panel } };
    }

    // ---------- Rà soát & nộp ----------

    private void ShowReviewSubmit()
    {
        _screen = "review";
        var vm = _vm!;
        if (vm.IsPaused)
        {
            SetBody(PauseOverlay());
            return;
        }
        var locked = vm.IsReviewLocked;
        var stack = new StackPanel { Spacing = 16, Padding = new Thickness(32, 24, 32, 24), MaxWidth = 960 };
        stack.Children.Add(Ui.Text(Loc.S("Review.Title"), 24, bold: true));
        var stats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 32 };
        foreach (var (label, value) in new[] { (Loc.S("Review.Answered"), vm.AnsweredCount), (Loc.S("Review.Unanswered"), vm.UnansweredCount), (Loc.S("Review.Flagged"), vm.FlaggedCount) })
        {
            var s = new StackPanel();
            s.Children.Add(Ui.Text(Loc.Culture.Number(value), 28, bold: true));
            s.Children.Add(Ui.Secondary(label, 13));
            AutomationProperties.SetName(s, label + " " + Loc.Culture.Number(value));
            stats.Children.Add(s);
        }
        stack.Children.Add(stats);
        foreach (var (title, indices) in new[] { (Loc.S("Review.UnansweredList"), vm.UnansweredIndices), (Loc.S("Review.FlaggedList"), vm.FlaggedIndices) })
        {
            stack.Children.Add(Ui.Text(title, 15, bold: true));
            if (indices.Count == 0)
            {
                stack.Children.Add(Ui.Secondary(Loc.S("Review.None"), 13));
                continue;
            }
            var wide = vm.QuestionCount >= 1000; // số có dấu ngăn nghìn cần ô rộng hơn
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = wide ? 72 : 52, ItemHeight = 40 };
            foreach (var i in indices)
            {
                var b = new Button { Content = Loc.Culture.Number(i + 1), Width = wide ? 66 : 46, IsEnabled = !locked };
                AutomationProperties.SetName(b, Loc.F("Attempt.QuestionOf", Loc.Culture.Number(i + 1), Loc.Culture.Number(vm.QuestionCount)));
                b.Click += (_, _) => { vm.ReturnToAttempt(i); _screen = "attempt"; Render(); };
                wrap.Children.Add(b);
            }
            stack.Children.Add(wrap);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
        if (!locked)
        {
            var back = Ui.Button(Loc.S("Review.Back"), () => { vm.ReturnToAttempt(); _screen = "attempt"; Render(); });
            Ui.Accelerator(back, VirtualKey.Escape, VirtualKeyModifiers.None, () => { vm.ReturnToAttempt(); _screen = "attempt"; Render(); });
            buttons.Children.Add(back);
        }
        var submit = Ui.Button(Loc.S("Review.Submit"), () => _ = SubmitAsync(), accent: true);
        buttons.Children.Add(submit);
        stack.Children.Add(buttons);
        submit.Loaded += (_, _) => submit.Focus(FocusState.Programmatic);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        grid.Children.Add(new ScrollViewer { Content = stack });
        var panel = QuestionPanel(vm.Cells, null, vm.AnsweredCount, vm.QuestionCount);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        SetBody(grid);
    }

    private async Task SubmitAsync()
    {
        var vm = _vm!;
        if (vm.SubmitNeedsConfirmation)
        {
            // Quay lại là mặc định (Return và Esc đều là Quay lại; exam-taking.md phương án 14).
            var answer = await Ui.ShowAsync(Content.XamlRoot, Loc.F("Review.ConfirmTitle", Loc.Culture.Number(vm.UnansweredCount)), "",
                Loc.S("Review.Submit"), close: Loc.S("Review.ConfirmBack"), defaultButton: ContentDialogButton.Close);
            if (answer != ContentDialogResult.Primary) return;
        }
        using var timing = Timing.Measure("attempt.submit");
        var submitted = vm.Submit();
        if (submitted is null)
        {
            Render();
            return;
        }
        _timer.Stop();
        _submitted = submitted;
        var previous = ResultsViewModel.PreviousSameMode(_shell.Store.Attempts(vm.Exam.Id), submitted.Record);
        _results = new ResultsViewModel(submitted.Record, submitted.Payload, previous);
        _shell.AttemptSaved(submitted.Record);
        _banner.IsOpen = false;
        if (submitted.SaveError is not null) Banner(Loc.S("Error.SaveFailed"), InfoBarSeverity.Error, autoHide: false);
        _screen = "results";
        Render();
    }

    // ---------- Kết quả ----------

    private void ShowResults()
    {
        _screen = "results";
        var r = _results!;
        var stack = new StackPanel { Spacing = 14, Padding = new Thickness(32, 24, 32, 24), MaxWidth = 960 };
        var passBrush = r.Passed ? Ui.Resource("AppPositiveBrush") : Ui.Resource("AppCriticalBrush");
        var headline = Ui.IconText(r.Passed ? "" : "", r.Passed ? Loc.S("Results.Passed") : Loc.S("Results.Failed"), passBrush, 30);
        stack.Children.Add(headline);
        stack.Children.Add(Ui.Text(Loc.F("Results.Score", Loc.Culture.Percent(r.Percent), InterfaceCulture.Scale1000(r.Score1000)), 20, bold: true));
        var bar = new Grid { Height = 14, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Width = 520 };
        var scoreBar = new ProgressBar { Maximum = 1000, Value = r.Score1000, Height = 10, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(scoreBar, Loc.F("Results.Score", Loc.Culture.Percent(r.Percent), InterfaceCulture.Scale1000(r.Score1000)));
        bar.Children.Add(scoreBar);
        if (r.Payload is not null)
        {
            bar.Children.Add(new Border { Width = 2, Height = 14, Background = Ui.Resource("TextFillColorPrimaryBrush"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(520 * r.PassPercent / 100.0, 0, 0, 0) });
            AutomationProperties.SetName(bar, Loc.F("Results.PassLine", Loc.Culture.Percent(r.PassPercent)));
        }
        stack.Children.Add(bar);
        if (r.Payload is not null) stack.Children.Add(Ui.Secondary(Loc.F("Results.PassLine", Loc.Culture.Percent(r.PassPercent)), 13));

        var facts = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Fact(string label, string value)
        {
            facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = facts.RowDefinitions.Count - 1;
            var l = Ui.Secondary(label, 13);
            var v = Ui.Text(value, 13);
            Grid.SetRow(l, row);
            Grid.SetRow(v, row);
            Grid.SetColumn(v, 1);
            facts.Children.Add(l);
            facts.Children.Add(v);
        }
        Fact(Loc.S("Results.Candidate"), r.Record.CandidateName);
        Fact(Loc.S("Results.Mode"), Messages.Mode(r.Mode));
        Fact(Loc.S("Results.SubmittedAt"), Loc.Culture.DateTime(r.Record.SubmittedAt));
        Fact(Loc.S("Results.Time"), r.TimeLimitMinutes is { } limit ? Loc.F("Results.TimeOf", InterfaceCulture.Elapsed(r.Record.ElapsedSeconds), Loc.Culture.Number(limit)) : InterfaceCulture.Elapsed(r.Record.ElapsedSeconds));
        Fact(Loc.S("Results.CorrectOf"), Loc.F("Results.CorrectValue", Loc.Culture.Number(r.Correct), Loc.Culture.Number(r.Total)));
        if (r.PercentChange is { } change)
        {
            var text = change > 0 ? Loc.F("Results.CompareUp", Loc.Culture.Percent(change)) : change < 0 ? Loc.F("Results.CompareDown", Loc.Culture.Percent(-change)) : Loc.S("Results.CompareSame");
            Fact(Loc.S("Results.Compare"), text);
        }
        stack.Children.Add(facts);

        if (r.Payload is null)
        {
            stack.Children.Add(Ui.Secondary(Loc.S("Results.DetailUnavailable"), 13));
        }
        else
        {
            stack.Children.Add(Ui.Text(Loc.S("Results.BySection"), 16, bold: true));
            foreach (var s in r.Sections)
            {
                var row = new Grid { ColumnSpacing = 16 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                title.Children.Add(Ui.Text(s.Title, 14, wrap: true));
                if (s.IsWeakest) title.Children.Add(Ui.IconText("", Loc.S("Results.Weakest"), Ui.Resource("AppWarningBrush"), 12));
                row.Children.Add(title);
                if (s.IsEmpty)
                {
                    var none = Ui.Secondary(Loc.S("Results.NoQuestions"), 13);
                    Grid.SetColumn(none, 2);
                    row.Children.Add(none);
                }
                else
                {
                    var progress = new ProgressBar { Maximum = s.Total, Value = s.Correct, VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(progress, s.Title + ": " + Loc.F("Results.SectionValue", Loc.Culture.Number(s.Correct), Loc.Culture.Number(s.Total), Loc.Culture.Percent(s.Percent)));
                    Grid.SetColumn(progress, 1);
                    row.Children.Add(progress);
                    var value = Ui.Text(Loc.F("Results.SectionValue", Loc.Culture.Number(s.Correct), Loc.Culture.Number(s.Total), Loc.Culture.Percent(s.Percent)), 13, wrap: false);
                    Grid.SetColumn(value, 2);
                    row.Children.Add(value);
                }
                AutomationProperties.SetName(row, s.Title + ", " + (s.IsEmpty ? Loc.S("Results.NoQuestions") : Loc.F("Results.SectionValue", s.Correct, s.Total, Loc.Culture.Percent(s.Percent))));
                stack.Children.Add(row);
            }
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
        var exam = _vm?.Exam ?? _shell.TryReadExamForReview(r.Record.ExamId, out _);
        var reviewAvailable = r.Payload is not null && exam is not null;
        var review = Ui.Button(Loc.S("Results.ReviewAnswers"), () => OpenAnswers(ReviewFilter.All), accent: true);
        review.IsEnabled = reviewAvailable;
        buttons.Children.Add(review);
        var incorrect = Ui.Button(Loc.S("Results.ReviewIncorrect"), () => OpenAnswers(ReviewFilter.Incorrect));
        incorrect.IsEnabled = reviewAvailable;
        buttons.Children.Add(incorrect);
        if (r.RetakeRequest is { } retake && _shell.CanRetake(r.Record.ExamId))
        {
            buttons.Children.Add(Ui.Button(Loc.S("Results.Retake"), () => _ = RetakeAsync(retake)));
        }
        if (reviewAvailable && r.RetakeRequest is { } practiceBase && _shell.CanRetake(r.Record.ExamId))
        {
            var ids = new ReviewItems(r.Payload!, exam!).PracticeIncorrectIds();
            if (ids.Count > 0)
            {
                buttons.Children.Add(Ui.Button(Loc.S("Results.PracticeIncorrect"), () => _ = PracticeIncorrectAsync(practiceBase, ids)));
            }
        }
        buttons.Children.Add(Ui.Button(Loc.S("Results.BackToLibrary"), () => { _shell.ShowLibrary(); Close(); }));
        stack.Children.Add(buttons);
        if (!reviewAvailable) stack.Children.Add(Ui.Secondary(Loc.S("Results.ReviewUnavailable"), 12));
        review.Loaded += (_, _) => review.Focus(FocusState.Programmatic);
        SetBody(new ScrollViewer { Content = stack });
    }

    private async Task PracticeIncorrectAsync(SessionRequest basis, IReadOnlyList<Guid> ids)
    {
        if (await _shell.StartRetakeAsync(_results!.Record.ExamId, basis with { Mode = SessionMode.Practice }, ids)) Close();
    }

    private async Task RetakeAsync(SessionRequest retake)
    {
        if (await _shell.StartRetakeAsync(_results!.Record.ExamId, retake)) Close();
    }

    // ---------- Xem lại bài ----------

    private void OpenAnswers(ReviewFilter filter)
    {
        var exam = _vm?.Exam ?? _shell.TryReadExamForReview(_results!.Record.ExamId, out _);
        if (exam is null || _results?.Payload is null) return;
        _review = new ReviewViewModel(_results.Payload, exam, _vm?.Session.Fingerprints, filter);
        _screen = "answers";
        Render();
    }

    private void ShowAnswerReview()
    {
        var review = _review!;
        var p = Palette;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Grid { Background = Ui.Resource("LayerFillColorDefaultBrush") };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var filter = new ComboBox { Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(filter, Loc.S("AnswerReview.Title"));
        var filters = new[] { (ReviewFilter.All, "AnswerReview.All"), (ReviewFilter.Incorrect, "AnswerReview.Incorrect"), (ReviewFilter.Unanswered, "AnswerReview.Unanswered"), (ReviewFilter.Flagged, "AnswerReview.Flagged"), (ReviewFilter.Correct, "AnswerReview.Correct") };
        foreach (var (f, key) in filters) filter.Items.Add(Loc.F("AnswerReview.FilterCount", Loc.S(key), Loc.Culture.Number(review.Count(f))));
        filter.SelectedIndex = Array.FindIndex(filters, f => f.Item1 == review.Filter);
        filter.SelectionChanged += (_, _) => { review.Filter = filters[Math.Max(0, filter.SelectedIndex)].Item1; Render(); };
        left.Children.Add(filter);
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single };
        foreach (var row in review.Rows)
        {
            var outcomeBrush = row.Outcome switch
            {
                QuestionOutcome.Correct => Ui.Resource("AppPositiveBrush"),
                QuestionOutcome.Incorrect => Ui.Resource("AppCriticalBrush"),
                _ => Ui.Resource("TextFillColorSecondaryBrush"),
            };
            var item = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6), Tag = row.Index };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(Ui.IconText(Messages.OutcomeGlyph(row.Outcome), Loc.F("AnswerReview.Row", Loc.Culture.Number(row.Number), Messages.Outcome(row.Outcome)), outcomeBrush));
            if (row.IsFlagged) head.Children.Add(Ui.Glyph("", 12));
            item.Children.Add(head);
            if (row.Preview is { } preview) item.Children.Add(Ui.Secondary(ExamSuite.Core.Text.Markdown.PlainText(preview), 12));
            AutomationProperties.SetName(item, Loc.F("AnswerReview.Row", Loc.Culture.Number(row.Number), Messages.Outcome(row.Outcome)) + (row.IsFlagged ? ", " + Loc.S("Attempt.Flagged") : ""));
            list.Items.Add(item);
            if (row.Index == review.SelectedIndex) list.SelectedItem = item;
        }
        if (review.Rows.Count == 0) list.Items.Add(Ui.Secondary(Loc.S("AnswerReview.Empty"), 13));
        list.SelectionChanged += (_, _) =>
        {
            if ((list.SelectedItem as FrameworkElement)?.Tag is int index && index != review.SelectedIndex)
            {
                review.SelectedIndex = index;
                Render();
            }
        };
        Grid.SetRow(list, 1);
        left.Children.Add(list);
        var back = Ui.Button(Loc.S("AnswerReview.BackToResults"), () => { _screen = "results"; Render(); });
        back.Margin = new Thickness(12);
        Grid.SetRow(back, 2);
        left.Children.Add(back);
        grid.Children.Add(left);

        var content = new StackPanel { Spacing = 14, Padding = new Thickness(32, 24, 32, 24), MaxWidth = 1100 };
        if (review.Detail is { } d)
        {
            var fg = Ui.Brush(p.Text);
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            header.Children.Add(Ui.Text(d.SectionTitle, Font(13), brush: Ui.Brush(p.SecondaryText), wrap: false));
            header.Children.Add(Ui.Text(Loc.F("Attempt.QuestionOf", Loc.Culture.Number(d.Number), Loc.Culture.Number(d.Total)), Font(13), bold: true, brush: fg, wrap: false));
            var outcomeTone = d.Outcome switch { QuestionOutcome.Correct => p.Positive, QuestionOutcome.Incorrect => p.Critical, _ => p.SecondaryText };
            header.Children.Add(Ui.IconText(Messages.OutcomeGlyph(d.Outcome), Messages.Outcome(d.Outcome), Ui.Brush(outcomeTone), Font(13)));
            content.Children.Add(header);
            if (d.Change == QuestionChange.Deleted)
            {
                content.Children.Add(Ui.Text(Loc.S("AnswerReview.Deleted"), Font(16), brush: fg));
            }
            else
            {
                if (d.MarksHidden)
                {
                    content.Children.Add(Ui.IconText("", Loc.S("AnswerReview.Edited"), Ui.Brush(p.Warning), Font(13)));
                    content.Children.Add(Ui.Text(Loc.S("AnswerReview.EditedNote"), Font(13), brush: Ui.Brush(p.SecondaryText)));
                }
                content.Children.Add(Ui.Markdown(d.Text ?? "", Font(17), fg));
                if (d.ImagePath is { } image) content.Children.Add(ImageView(image));
                foreach (var o in d.Options)
                {
                    var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(Ui.Text(((char)('A' + o.Position)) + ".", Font(16), bold: true, brush: fg, wrap: false));
                    var text = Ui.Markdown(o.Text, Font(16), fg);
                    Grid.SetColumn(text, 1);
                    row.Children.Add(text);
                    var marks = new StackPanel { Spacing = 4 };
                    var names = new List<string>();
                    if (o.IsSelected) { marks.Children.Add(Ui.IconText("", Loc.S("AnswerReview.YourAnswer"), Ui.Brush(p.Accent), Font(12))); names.Add(Loc.S("AnswerReview.YourAnswer")); }
                    if (o.IsCorrectAnswer == true) { marks.Children.Add(Ui.IconText("", Loc.S("AnswerReview.CorrectAnswer"), Ui.Brush(p.Positive), Font(12))); names.Add(Loc.S("AnswerReview.CorrectAnswer")); }
                    Grid.SetColumn(marks, 2);
                    row.Children.Add(marks);
                    var border = new Border { Child = row, BorderBrush = Ui.Brush(o.IsCorrectAnswer == true ? p.Positive : o.IsSelected ? p.Accent : p.Border), BorderThickness = new Thickness(o.IsCorrectAnswer == true || o.IsSelected ? 2 : 1), CornerRadius = new CornerRadius(6) };
                    AutomationProperties.SetName(border, string.Join(", ", new[] { ((char)('A' + o.Position)).ToString(), ExamSuite.Core.Text.Markdown.PlainText(o.Text) }.Concat(names)));
                    content.Children.Add(border);
                }
                if (d.Explanation is { Length: > 0 } explanation) content.Children.Add(ExplanationBox(explanation, p));
            }
            var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var prev = Ui.Button(Loc.S("Attempt.Previous"), () => { review.GoPrevious(); Render(); }, glyph: "");
            prev.IsEnabled = review.CanGoPrevious;
            var next = Ui.Button(Loc.S("Attempt.Next"), () => { review.GoNext(); Render(); }, glyph: "");
            next.IsEnabled = review.CanGoNext;
            nav.Children.Add(prev);
            nav.Children.Add(next);
            content.Children.Add(nav);
        }
        else
        {
            content.Children.Add(Ui.Text(Loc.S("AnswerReview.Empty"), Font(15), brush: Ui.Brush(p.Text)));
        }
        var surface = new Border { Background = Ui.Brush(p.Background), Child = new ScrollViewer { Content = content } };
        Grid.SetColumn(surface, 1);
        grid.Children.Add(surface);
        var root = new Grid { Children = { grid } };
        root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Left && review.CanGoPrevious) { review.GoPrevious(); Render(); e.Handled = true; }
            else if (e.Key == VirtualKey.Right && review.CanGoNext) { review.GoNext(); Render(); e.Handled = true; }
        };
        SetBody(root);
    }

    // ---------- Đóng ----------

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!HasUnsubmittedWork) return;
        args.Cancel = true;
        if (_askingClose) return;
        _askingClose = true;
        try
        {
            if (await ConfirmAbandonAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _askingClose = false;
        }
    }

    /// <summary>"Bài chưa nộp sẽ mất. Bỏ bài?" (Tiếp tục làm là mặc định). Ở Thi, đồng hồ vẫn chạy trong lúc hỏi.</summary>
    public async Task<bool> ConfirmAbandonAsync()
    {
        if (!HasUnsubmittedWork) return true;
        Activate();
        var answer = await Ui.ShowAsync(Content.XamlRoot, Loc.S("Attempt.AbandonTitle"), Loc.S("Attempt.AbandonBody"),
            Loc.S("Attempt.Abandon"), close: Loc.S("Attempt.KeepWorking"), defaultButton: ContentDialogButton.Close);
        if (answer == ContentDialogResult.Primary) _closeConfirmed = true;
        return answer == ContentDialogResult.Primary;
    }
}
