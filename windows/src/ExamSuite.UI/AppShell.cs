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
public sealed class AppShell(AppVariant variant, string dataDirectory, IReadOnlyList<string> files)
{
    private LibraryViewModel? _vm;
    private LibraryWindow? _library;
    private AttemptWindow? _attempt;
    private bool _exiting;
    private readonly ISessionClock _clock = new WindowsSessionClock();

    public AppVariant Variant { get; } = variant;

    public LibraryStore Store { get; private set; } = null!;

    public void Launch()
    {
        Store = LibraryStore.Open(dataDirectory, Variant);
        StartupLog.Write("Kho: " + dataDirectory); // l10n-ignore
        try
        {
            SampleExams.InstallIfNeeded(Store, Path.Combine(AppContext.BaseDirectory, "Samples"), dataDirectory);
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
        if (Store.RecoveredFrom is { } broken) _library.ShowNotice(Loc.F("Library.StoreRecovered", Path.GetFileName(broken)), InfoBarSeverity.Warning);
        if (files.Count > 0) _ = AddFilesAsync(files);
    }

    private async void OnLibraryClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting || _attempt is not { HasUnsubmittedWork: true } attempt) return;
        args.Cancel = true;
        if (await attempt.ConfirmAbandonAsync())
        {
            _exiting = true;
            _library?.Close();
        }
    }

    public void RequestExit() => _library?.Close();

    private void ExitApp()
    {
        _exiting = true;
        _attempt?.Close();
        Application.Current.Exit();
    }

    public void ShowLibrary() => _library?.Activate();

    /// <summary>Thêm file (Thêm đề…, mở từ File Explorer): báo gọn file thêm được và không thêm được; trùng id khác file thì hỏi.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        if (_vm is null || _library is null) return;
        var report = await _vm.AddFilesAsync(paths);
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
        if (await ReadExamAsync(item) is not { } exam) return;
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
