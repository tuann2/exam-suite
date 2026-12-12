using System.Diagnostics;
using System.Reflection;
using Axe.Windows.Automation;
using Axe.Windows.Automation.Data;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace ExamSuite.UITests;

/// <summary>
/// Mở một bản app Debug ở chế độ cô lập (<c>--ExamSuiteUITest &lt;thư mục tạm&gt;</c>: kho, đề mẫu, cài đặt, nháp đều trong
/// thư mục đó) và lái bằng UI Automation. Thư mục tạm lấy từ <c>EXAMSUITE_UITEST_ROOT</c> (VM: <c>C:\src\uitest</c>),
/// không có thì thư mục tạm của hệ thống. Chữ giao diện theo ngôn ngữ của Windows nên mỗi nhãn tìm theo cả vi và en.
/// </summary>
public sealed class AppDriver : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public Application App { get; }
    public UIA3Automation Automation { get; } = new();
    public string Directory { get; }

    private AppDriver(Application app, string directory)
    {
        App = app;
        Directory = directory;
    }

    public static string NewDirectory()
    {
        var root = Environment.GetEnvironmentVariable("EXAMSUITE_UITEST_ROOT") is { Length: > 0 } r ? r : Path.GetTempPath();
        var dir = Path.Combine(root, "examsuite-uitest-" + Guid.NewGuid().ToString("N")[..8]);
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    public static AppDriver Launch(bool admin, string? directory = null, string? chosenFile = null)
    {
        var dir = directory ?? NewDirectory();
        var start = new ProcessStartInfo(ExePath(admin)) { UseShellExecute = false };
        start.ArgumentList.Add("--ExamSuiteUITest");
        start.ArgumentList.Add(dir);
        if (chosenFile is not null)
        {
            start.ArgumentList.Add("--ExamSuiteUITestChosenFile");
            start.ArgumentList.Add(chosenFile);
        }
        return new AppDriver(Application.Launch(start), dir);
    }

    private static string ExePath(bool admin)
    {
        var project = admin ? "ExamSuite.Admin" : "ExamSuite.Student";
        var exe = admin ? "ExamSuiteAdmin.exe" : "ExamSuite.exe";
        var windows = typeof(AppDriver).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(a => a.Key == "ExamSuiteWindowsRoot").Value!;
        var bin = Path.Combine(windows, "src", project, "bin");
        var found = System.IO.Directory.Exists(bin)
            ? System.IO.Directory.EnumerateFiles(bin, exe, SearchOption.AllDirectories)
                .Where(p => p.Contains(Path.DirectorySeparatorChar + "Debug" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        return found ?? throw new InvalidOperationException($"Chưa build {project} (Debug): không thấy {exe} dưới {bin}");
    }

    /// <summary>Cửa sổ có tiêu đề thoả điều kiện, chờ tới khi hiện.</summary>
    public Window WaitWindow(Func<string, bool> title)
    {
        var until = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < until)
        {
            var window = App.GetAllTopLevelWindows(Automation).FirstOrDefault(w => title(w.Title ?? ""));
            if (window is not null) return window;
            Thread.Sleep(200);
        }
        throw new TimeoutException("Không thấy cửa sổ; đang có: " + string.Join(" | ", App.GetAllTopLevelWindows(Automation).Select(w => w.Title)));
    }

    /// <summary>Có cửa sổ nào của app có tiêu đề bắt đầu bằng <paramref name="prefix"/> (cửa sổ đang đóng thì bỏ qua).</summary>
    public bool HasWindow(string prefix)
    {
        foreach (var window in App.GetAllTopLevelWindows(Automation))
        {
            try
            {
                if ((window.Title ?? "").StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
            }
        }
        return false;
    }

    public Window Library => WaitWindow(t => t is "Exam Suite" or "Exam Suite Admin");

    /// <summary>Phần tử đầu tiên có loại và tên (khớp đúng hoặc bắt đầu bằng một trong các tên), chờ tới khi có.</summary>
    public static AutomationElement Find(AutomationElement root, ControlType type, params string[] names) =>
        TryFind(root, type, Timeout, names) ?? throw new TimeoutException($"Không thấy {type} \"{string.Join("\" / \"", names)}\"");

    public static AutomationElement? TryFind(AutomationElement root, ControlType type, TimeSpan timeout, params string[] names)
    {
        var until = DateTime.UtcNow + timeout;
        do
        {
            var match = root.FindAllDescendants(cf => cf.ByControlType(type))
                .FirstOrDefault(e => Matches(e, names));
            if (match is not null) return match;
            Thread.Sleep(200);
        }
        while (DateTime.UtcNow < until);
        return null;
    }

    private static bool Matches(AutomationElement e, string[] names)
    {
        string name;
        try
        {
            name = e.Name ?? "";
        }
        catch (Exception)
        {
            return false;
        }
        return names.Length == 0 || names.Any(n => name == n || name.StartsWith(n, StringComparison.Ordinal));
    }

    /// <summary>Tìm trong mọi cửa sổ của app (menu thả xuống nằm ở cửa sổ popup riêng).</summary>
    public AutomationElement FindInApp(ControlType type, params string[] names)
    {
        var until = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < until)
        {
            foreach (var window in App.GetAllTopLevelWindows(Automation))
                if (TryFind(window, type, TimeSpan.Zero, names) is { } found) return found;
            Thread.Sleep(200);
        }
        throw new TimeoutException($"Không thấy {type} \"{string.Join("\" / \"", names)}\" trong các cửa sổ của app");
    }

    public static void Click(AutomationElement root, params string[] names) => Invoke(Find(root, ControlType.Button, names));

    public static void Invoke(AutomationElement element)
    {
        if (element.Patterns.Invoke.IsSupported) element.Patterns.Invoke.Pattern.Invoke();
        else element.Click();
    }

    public void WaitUntil(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < until)
        {
            if (condition()) return;
            Thread.Sleep(200);
        }
        throw new TimeoutException("Hết giờ chờ: " + what);
    }

    /// <summary>
    /// Kiểm trợ năng tự động (Axe.Windows) mọi cửa sổ của app ở màn hiện tại; lỗi làm test thất bại. Ngoại lệ hẹp ghi ở
    /// <see cref="KnownIssues"/> kèm lý do.
    /// </summary>
    public void AssertAccessible(string screen)
    {
        var config = Config.Builder.ForProcessId(App.ProcessId).WithOutputFileFormat(OutputFileFormat.None).Build();
        var output = ScannerFactory.CreateScanner(config).Scan(new ScanOptions(scanId: screen));
        var problems = output.WindowScanOutputs
            .SelectMany(w => w.Errors)
            .Select(e => (Rule: e.Rule.ID.ToString(), Name: e.Element.Properties.TryGetValue("Name", out var n) ? n : "", Type: e.Element.Properties.TryGetValue("ControlType", out var t) ? t : ""))
            .Where(p => !KnownIssues.Any(k => k.Rule == p.Rule && (k.Type is null || p.Type.Contains(k.Type, StringComparison.Ordinal))))
            .Select(p => $"{p.Rule} [{p.Type}] \"{p.Name}\"")
            .Distinct()
            .ToList();
        Assert.True(problems.Count == 0, $"Axe.Windows ({screen}): " + string.Join("; ", problems));
    }

    /// <summary>Ngoại lệ của kiểm trợ năng: (luật, loại phần tử hoặc null cho mọi loại). Mỗi mục có lý do.</summary>
    private static readonly (string Rule, string? Type)[] KnownIssues =
    [
        // Dòng của danh sách Xem lại bài (ListViewItem, UIA Group) bị mép dưới vùng cuộn cắt một phần: khung UIA là phần
        // thấy được nên Axe coi là cỡ bất thường. Báo nhầm của danh sách cuộn (lần chạy W5, dòng "Câu 8" cắt ở mép dưới).
        ("BoundingRectangleSizeReasonable", "Group"),
    ];

    public void Dispose()
    {
        try
        {
            if (!App.HasExited) App.Kill();
        }
        catch (InvalidOperationException)
        {
        }
        App.Dispose();
        Automation.Dispose();
        for (var i = 0; i < 10; i++)
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
                break;
            }
            catch (IOException)
            {
                Thread.Sleep(300);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }
}
