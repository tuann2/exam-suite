using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ExamSuite.Data;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ExamSuite.UI.Infrastructure;

/// <summary>Tham số khởi động của một bản app: thư mục dữ liệu, file mở kèm, chế độ cô lập của UI test (chỉ Debug).</summary>
public sealed record LaunchOptions(string DataDirectory, IReadOnlyList<string> Files, bool Isolated, string? ChosenFile)
{
    /// <summary>
    /// Khoá một tiến trình (windows.md, W5): theo thư mục dữ liệu, nên bản Học viên, bản Admin, bản Debug và mỗi thư mục cô
    /// lập có khoá riêng.
    /// </summary>
    public string InstanceKey
    {
        get
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(DataDirectory).ToUpperInvariant()));
            return "ExamSuite-" + Convert.ToHexString(hash, 0, 12);
        }
    }

    /// <summary>
    /// Đọc dòng lệnh (không gồm tên file chạy). Bản Debug nhận thêm tham số của chế độ cô lập; tham số cô lập sai thì trả
    /// <c>null</c> và app dừng (như <c>AppLaunchStorage</c> của macOS).
    /// </summary>
    public static LaunchOptions? Parse(AppVariant variant, bool debugBuild, IReadOnlyList<string> args)
    {
        var files = new List<string>();
        string? isolation = null;
        string? chosen = null;
        for (var i = 0; i < args.Count; i++)
        {
#if DEBUG || EXAMSUITE_ISOLATION
            if (args[i] == IsolationFlag || args[i] == ChosenFileFlag)
            {
                if (i + 1 >= args.Count) return null;
                if (args[i] == IsolationFlag) isolation = args[++i];
                else chosen = args[++i];
                continue;
            }
#endif
            files.Add(args[i]);
        }
        if (isolation is null)
        {
            if (chosen is not null) return null;
            return new LaunchOptions(AppDataPaths.Default(variant, debugBuild), files, false, null);
        }
        if (!Path.IsPathFullyQualified(isolation) || !Directory.Exists(isolation)) return null;
        if (chosen is not null && !IsInside(chosen, isolation)) return null;
        return new LaunchOptions(Path.Combine(isolation, variant == AppVariant.Admin ? "ExamSuiteAdmin" : "ExamSuite"), files, true, chosen);
    }

#if DEBUG || EXAMSUITE_ISOLATION
    /// <summary>Thư mục tạm của UI test; kho, đề mẫu, cài đặt, nháp khôi phục đều nằm trong đó.</summary>
    public const string IsolationFlag = "--ExamSuiteUITest";

    /// <summary>File thay hộp chọn file (Thêm đề…, ảnh của câu, Import đề…, Lưu thành), phải nằm trong thư mục cô lập.</summary>
    public const string ChosenFileFlag = "--ExamSuiteUITestChosenFile";
#endif

    private static bool IsInside(string file, string directory)
    {
        if (!Path.IsPathFullyQualified(file)) return false;
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Điểm vào chung của hai bản app (Program.Main tự viết, <c>DISABLE_XAML_GENERATED_MAIN</c>): đọc tham số, chuyển file
/// sang tiến trình đang chạy nếu có (<c>AppInstance</c>), rồi khởi động WinUI.
/// </summary>
public static class AppLaunch
{
    public static LaunchOptions Options { get; private set; } = null!;

    public static int Main(AppVariant variant, bool debugBuild, string[] args, Func<Application> createApp)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (LaunchOptions.Parse(variant, debugBuild, args) is not { } options)
        {
            StartupLog.Write("Tham số khởi động sai"); // l10n-ignore
            return 2;
        }
        Options = options;
        if (options.Isolated) StartupLog.FilePath = Path.Combine(options.DataDirectory, "startup.log");
        if (options.ChosenFile is not null) PickerOverride.ChosenFile = options.ChosenFile;
        if (SingleInstance.RedirectIfRunning(options.InstanceKey)) return 0;
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            createApp();
        });
        return 0;
    }
}

/// <summary>File thay hộp chọn file trong chế độ cô lập của UI test; luôn <c>null</c> ở bản Release.</summary>
public static class PickerOverride
{
    public static string? ChosenFile { get; set; }
}

/// <summary>
/// Một tiến trình cho mỗi bản app (windows.md, W5): lần mở thứ hai (mở file từ File Explorer, chạy lại .exe) chuyển tham
/// số sang tiến trình đang chạy rồi thoát; tiến trình đang chạy thêm file vào Thư viện và đưa cửa sổ lên trước.
/// </summary>
public static partial class SingleInstance
{
    private static readonly Lock Gate = new();
    private static Action<IReadOnlyList<string>>? _handler;
    private static readonly List<IReadOnlyList<string>> Pending = [];

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CommandLineToArgvW(string commandLine, out int count);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    /// <summary>Trả <c>true</c> nếu đã có tiến trình cùng khoá và tham số đã chuyển sang đó (tiến trình này nên thoát).</summary>
    public static bool RedirectIfRunning(string key)
    {
        var main = AppInstance.FindOrRegisterForKey(key);
        if (main.IsCurrent)
        {
            main.Activated += OnActivated;
            return false;
        }
        var args = AppInstance.GetCurrent().GetActivatedEventArgs();
        AllowSetForegroundWindow(main.ProcessId);
        // Không chờ thao tác bất đồng bộ của WinRT trên luồng STA: chuyển trên luồng nền rồi đợi.
        Task.Run(() => main.RedirectActivationToAsync(args).AsTask()).Wait();
        return true;
    }

    /// <summary>Nhận file của các lần mở sau (gọi từ luồng bất kỳ); file đến trước khi đăng ký được giữ lại.</summary>
    public static void SetHandler(Action<IReadOnlyList<string>> handler)
    {
        List<IReadOnlyList<string>> pending;
        lock (Gate)
        {
            _handler = handler;
            pending = [.. Pending];
            Pending.Clear();
        }
        foreach (var files in pending) handler(files);
    }

    private static void OnActivated(object? sender, AppActivationArguments e)
    {
        var files = FilesOf(e);
        Action<IReadOnlyList<string>>? handler;
        lock (Gate)
        {
            handler = _handler;
            if (handler is null) Pending.Add(files);
        }
        handler?.Invoke(files);
    }

    private static List<string> FilesOf(AppActivationArguments e)
    {
        if (e.Kind == ExtendedActivationKind.File && e.Data is Windows.ApplicationModel.Activation.IFileActivatedEventArgs file)
            return file.Files.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch)
            return FilesOfCommandLine(launch.Arguments ?? "");
        return [];
    }

    /// <summary>Tách dòng lệnh như Windows; bỏ tên file chạy ở đầu (app không đóng gói nhận cả dòng lệnh) và tham số cô lập.</summary>
    private static List<string> FilesOfCommandLine(string commandLine)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(commandLine)) return tokens;
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == 0) return tokens;
        try
        {
            for (var i = 0; i < count; i++)
                if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) is { } token) tokens.Add(token);
        }
        finally
        {
            LocalFree(argv);
        }
        if (tokens.Count > 0 && tokens[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) tokens.RemoveAt(0);
        var files = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].StartsWith("--ExamSuite", StringComparison.Ordinal)) { i++; continue; } // tham số cô lập kèm giá trị
            files.Add(tokens[i]);
        }
        return files;
    }
}
