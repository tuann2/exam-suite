using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Session;
using ExamSuite.Data;
using ExamSuite.UI.Infrastructure;
using ExamSuite.UI.Views;
using ExamSuite.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExamSuite.UI;

/// <summary>
/// Khung app dùng chung hai bản (library.md, exam-taking.md, windows.md): kho Thư viện, đề mẫu lần đầu, cửa sổ Thư viện,
/// Trước khi thi, mỗi lúc một phiên làm bài, mở Kết quả của lần thi cũ, Làm lại. Đóng cửa sổ Thư viện thì app thoát; còn
/// bài chưa nộp thì hỏi "Bỏ bài?" trước.
/// </summary>
public sealed class AppShell(AppVariant variant, string dataDirectory, IReadOnlyList<string> files, IAppExtensions? extensions = null)
{
    private LibraryViewModel? _vm;
    private LibraryWindow? _library;
    private AttemptWindow? _attempt;
    private bool _exiting;
    private readonly ISessionClock _clock = new WindowsSessionClock();

    public AppVariant Variant { get; } = variant;

    public LibraryStore Store { get; private set; } = null!;

    /// <summary>Phần bản Admin gắn thêm (null ở bản Học viên).</summary>
    public IAppExtensions? Extensions { get; } = extensions;

    /// <summary>Thư mục dữ liệu của bản app (kho, đề mẫu, nháp khôi phục của bản Admin).</summary>
    public string DataDirectory { get; } = dataDirectory;

    /// <summary>Gốc giao diện của cửa sổ Thư viện, cho hộp thoại của bản Admin.</summary>
    public XamlRoot? LibraryRoot => _library?.Content.XamlRoot;

    /// <summary>Cửa sổ Thư viện (cửa sổ chủ của hộp chọn file).</summary>
    public Window? MainWindow => _library;

    public void ShowNotice(string message, InfoBarSeverity severity) => _library?.ShowNotice(message, severity);

    public void Launch()
    {
        Store = LibraryStore.Open(DataDirectory, Variant);
        StartupLog.Write("Kho: " + DataDirectory); // l10n-ignore
        try
        {
            SampleExams.InstallIfNeeded(Store, Path.Combine(AppContext.BaseDirectory, "Samples"), DataDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StartupLog.Write("Đề mẫu: " + e.Message); // l10n-ignore
        }
        _vm = new LibraryViewModel(Store);
        _vm.Load();
        _library = new LibraryWindow(this, _vm);
        _library.AppWindow.Closing += OnLibraryClosing;
        _library.Closed += (_, _) => ExitApp();
        _library.Activate();
        _hook = new WindowMessageHook(_library, OnSystemSuspend, OnQueryEndSession);
        if (Store.RecoveredFrom is { } broken) _library.ShowNotice(Loc.F("Library.StoreRecovered", Path.GetFileName(broken)), InfoBarSeverity.Warning);
        if (_library.Content is FrameworkElement root)
        {
            // Hộp thoại cần XamlRoot của cửa sổ đã dựng xong: thêm file mở kèm, hỏi khôi phục nháp (bản Admin), rồi mới nhận
            // file của các lần mở sau (một tiến trình), lần lượt.
            async void OnLoaded(object sender, RoutedEventArgs e)
            {
                root.Loaded -= OnLoaded;
                Timing.RecordSinceProcessStart("app.ready");
                if (files.Count > 0) await AddFilesAsync(files);
                if (Extensions is not null) await Extensions.AttachAsync(this);
                var library = _library;
                SingleInstance.SetHandler(received => library.DispatcherQueue.TryEnqueue(() => _ = ReceiveFilesAsync(received)));
            }
            root.Loaded += OnLoaded;
        }
    }

    private WindowMessageHook? _hook;

    /// <summary>Lần mở sau (mở file từ File Explorer, chạy lại .exe): đưa Thư viện lên trước rồi thêm file.</summary>
    private async Task ReceiveFilesAsync(IReadOnlyList<string> received)
    {
        if (_library is null || _exiting) return;
        if (_library.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        _library.Activate();
        if (_hook is not null) Foreground.Bring(_hook.WindowHandle);
        if (received.Count > 0) await AddFilesAsync(received);
    }

    /// <summary>Máy sắp ngủ: phiên đang làm tự tạm dừng (exam-taking.md, <c>systemSleep</c>).</summary>
    private void OnSystemSuspend() => _attempt?.PauseForSleep();

    /// <summary>
    /// Đăng xuất, khởi động lại, tắt máy (windows.md, QW13): còn bài chưa nộp hay đề chưa lưu thì chặn kèm lý do và hỏi như
    /// khi thoát; người dùng chọn thoát thì app đóng và Windows tắt tiếp, huỷ thì gỡ lý do chặn.
    /// </summary>
    private bool OnQueryEndSession()
    {
        if (_exiting || !NeedsExitConfirmation || _hook is not { } hook || _library is not { } library) return true;
        ShutdownBlock.Create(hook.WindowHandle, Loc.S("App.ShutdownReason"));
        library.DispatcherQueue.TryEnqueue(async () =>
        {
            await RequestExitAsync();
            if (!_exiting) ShutdownBlock.Destroy(hook.WindowHandle);
        });
        return false;
    }

    private async void OnLibraryClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting || !NeedsExitConfirmation) return;
        args.Cancel = true;
        await RequestExitAsync();
    }

    private bool NeedsExitConfirmation => _attempt is { HasUnsubmittedWork: true } || Extensions?.HasUnsavedWork == true;

    /// <summary>
    /// Thoát app sau khi hỏi: bài chưa nộp ("Bỏ bài?"), đề soạn chưa lưu (bản Admin). Dùng cho menu Thoát và nút đóng
    /// Thư viện: <c>Window.Close()</c> gọi từ code không phát <c>AppWindow.Closing</c>, nên menu phải tự hỏi.
    /// </summary>
    public async Task RequestExitAsync()
    {
        if (_confirmingExit) return;
        _confirmingExit = true;
        try
        {
            if (_attempt is { HasUnsubmittedWork: true } attempt && !await attempt.ConfirmAbandonAsync()) return;
            if (Extensions is { HasUnsavedWork: true } ext && !await ext.ConfirmExitAsync()) return;
        }
        finally
        {
            _confirmingExit = false;
        }
        _exiting = true;
        _library?.Close();
    }

    private bool _confirmingExit;

    public void RequestExit() => _ = RequestExitAsync();

    private void ExitApp()
    {
        _exiting = true;
        _hook?.Dispose();
        _attempt?.Close();
        Extensions?.CloseAll();
        Application.Current.Exit();
    }

    public void ShowLibrary() => _library?.Activate();

    /// <summary>File đề vừa được lưu (bản Admin): làm mới trạng thái các thẻ để Thư viện theo kịp.</summary>
    public async Task FileSavedAsync()
    {
        if (_library is not null) await _library.RefreshAsync();
    }

    /// <summary>
    /// Thử đề này (authoring.md, Nt0 chốt 2026-10-16): file chưa có trong Thư viện thì thêm; cùng id mà khác file thì hỏi
    /// Dùng file mới / Huỷ (Dùng file mới mở Trước khi thi luôn); rồi mở Trước khi thi với chế độ dùng lần trước.
    /// </summary>
    public async Task TryExamAsync(string path)
    {
        if (_vm is null || _library is null) return;
        if (BlockedBySession()) return;
        _library.Activate();
        var report = await _vm.AddFilesAsync([path]);
        LibraryItem? item = report.Selection;
        foreach (var conflict in report.Conflicts)
        {
            var answer = await Ui.ShowAsync(_library.Content.XamlRoot, Loc.S("Library.ConflictTitle"),
                Loc.F("Library.ConflictBody", conflict.Existing.Summary.Title, conflict.Existing.Path, conflict.NewPath),
                Loc.S("Library.UseNewFile"), close: Loc.S("Common.Cancel"));
            if (answer != ContentDialogResult.Primary) return;
            item = _vm.UseNewFile(conflict);
        }
        if (report.Rejected.FirstOrDefault() is { } rejected)
        {
            _library.ShowNotice(Path.GetFileName(rejected.Path) + ": " + Messages.Problem(rejected.Problem), InfoBarSeverity.Error);
            return;
        }
        if (item is null) return;
        _library.Select(item);
        if (!item.CanStart)
        {
            _library.ShowNotice(Messages.Status(item.Status.Kind) + (item.Status.Problem is { } p ? ": " + Messages.Problem(p) : ""), InfoBarSeverity.Warning);
            return;
        }
        StartPreExam(item, null);
    }

    /// <summary>Thêm file (Thêm đề…, mở từ File Explorer): báo gọn file thêm được và không thêm được; trùng id khác file thì hỏi.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        if (_vm is null || _library is null) return;
        AddReport report;
        using (Timing.Measure("library.add")) report = await _vm.AddFilesAsync(paths);
        foreach (var conflict in report.Conflicts)
        {
            var answer = await Ui.ShowAsync(_library.Content.XamlRoot, Loc.S("Library.ConflictTitle"),
                Loc.F("Library.ConflictBody", conflict.Existing.Summary.Title, conflict.Existing.Path, conflict.NewPath),
                Loc.S("Library.UseNewFile"), close: Loc.S("Common.Cancel"));
            if (answer == ContentDialogResult.Primary && _vm.UseNewFile(conflict) is { } used) _library.Select(used);
        }
        var lines = new List<string>();
        if (report.Added.Count > 0) lines.Add(Loc.F("Library.AddedReport", Loc.Culture.Number(report.Added.Count)));
        foreach (var a in report.AlreadyInLibrary) lines.Add(Loc.F("Library.AlreadyInLibrary", a.Title));
        if (report.Rejected.Count > 0)
        {
            lines.Add(Loc.S("Library.NotAdded"));
            foreach (var r in report.Rejected) lines.Add("• " + Path.GetFileName(r.Path) + ": " + Messages.Problem(r.Problem));
        }
        if (lines.Count > 0) _library.ShowNotice(string.Join(Environment.NewLine, lines), report.Rejected.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        if (report.Selection is { } selection) _library.Select(selection);
    }

    private bool BlockedBySession()
    {
        if (_attempt is not { HasUnsubmittedWork: true } attempt) return false;
        attempt.Activate();
        _library?.ShowNotice(Loc.S("Library.SessionOpen"), InfoBarSeverity.Informational);
        return true;
    }

    /// <summary>Đọc lại file đề (nghiêm) lúc bắt đầu; không được thì báo lý do và cập nhật trạng thái thẻ (exam-taking.md, Bắt đầu).</summary>
    private async Task<Exam?> ReadExamAsync(LibraryItem item)
    {
        try
        {
            return await Task.Run(() => ExamFileInspector.ReadForSession(item.Entry.Path));
        }
        catch (ExamFileError e)
        {
            var (_, status) = await Task.Run(() => Store.Refresh(item.Entry));
            _vm?.UpdateStatus(item.ExamId, status);
            _library?.ShowNotice(Messages.Error(e), InfoBarSeverity.Error);
            return null;
        }
    }

    public async void StartPreExam(LibraryItem item, SessionMode? mode)
    {
        if (_library is null || !item.CanStart || BlockedBySession()) return;
        Exam? exam;
        using (Timing.Measure("preExam.read")) exam = await ReadExamAsync(item);
        if (exam is null) return;
        var preferred = mode ?? SessionModes.FromRaw(Store.Setting(SettingKeys.LastMode) ?? "") ?? SessionMode.Practice;
        var vm = new PreExamViewModel(exam, preferred, Store.Setting(SettingKeys.CandidateName) ?? "");
        await RunPreExamAsync(item, exam, vm);
    }

    public async Task<bool> StartRetakeAsync(Guid examId, SessionRequest retake, IReadOnlyList<Guid>? practiceIncorrect = null)
    {
        if (_library is null || _vm?.Find(examId) is not { } item) return false;
        if (_attempt is { HasUnsubmittedWork: true }) return false;
        if (await ReadExamAsync(item) is not { } exam) return false;
        _library.Activate();
        var vm = new PreExamViewModel(exam, retake.Mode, Store.Setting(SettingKeys.CandidateName) ?? retake.CandidateName,
            practiceIncorrect is null ? retake : null, practiceIncorrect);
        return await RunPreExamAsync(item, exam, vm);
    }

    private async Task<bool> RunPreExamAsync(LibraryItem item, Exam exam, PreExamViewModel vm)
    {
        var request = await PreExamDialog.ShowAsync(_library!.Content.XamlRoot, vm);
        if (request is null) return false;
        using var timing = Timing.Measure("attempt.start");
        Store.SetSetting(SettingKeys.CandidateName, request.CandidateName);
        Store.SetSetting(SettingKeys.LastMode, request.Mode.Raw());
        AttemptViewModel attempt;
        try
        {
            attempt = AttemptViewModel.Start(exam, request, _clock, Store);
        }
        catch (Exception e) when (e is SessionException or ExamSuite.Core.Composition.CompositionException)
        {
            _library.ShowNotice(Loc.S("Error.Generic"), InfoBarSeverity.Error);
            return false;
        }
        _attempt?.Close();
        _attempt = new AttemptWindow(this, attempt, item.Entry.Path);
        _attempt.Activate();
        return true;
    }

    /// <summary>Mở Kết quả của một lần thi trong Lịch sử thi.</summary>
    public void OpenAttempt(AttemptRecord record)
    {
        if (BlockedBySession()) return;
        using var timing = Timing.Measure("history.open");
        var payload = ResultsViewModel.TryDecode(record);
        var previous = ResultsViewModel.PreviousSameMode(Store.Attempts(record.ExamId), record);
        var results = new ResultsViewModel(record, payload, previous);
        _attempt?.Close();
        _attempt = new AttemptWindow(this, results, _vm?.Find(record.ExamId)?.Entry.Path);
        _attempt.Activate();
    }

    /// <summary>Đề hiện tại để Xem lại lần thi cũ: cùng id, có trong thư viện, đọc nghiêm được.</summary>
    public Exam? TryReadExamForReview(Guid examId, out string? path)
    {
        path = _vm?.Find(examId)?.Entry.Path;
        if (path is null) return null;
        try
        {
            var exam = ExamFileInspector.ReadForSession(path);
            return exam.Id == examId ? exam : null;
        }
        catch (ExamFileError)
        {
            return null;
        }
    }

    public bool CanRetake(Guid examId) => _vm?.Find(examId) is not null;

    public void AttemptSaved(AttemptRecord record) => _vm?.AttemptSaved(record);

    public void AttemptWindowClosed(AttemptWindow window)
    {
        if (_attempt == window) _attempt = null;
    }
}
