using ExamSuite.Data;
using ExamSuite.UI;
using ExamSuite.UI.Infrastructure;
using Microsoft.UI.Xaml;

namespace ExamSuite.Student;

/// <summary>Điểm vào bản Học viên: kho ở %LocalAppData%\ExamSuite (Debug: ExamSuite-Debug), cửa sổ Thư viện.</summary>
public partial class App : Application
{
    private AppShell? _shell;

    public App()
    {
        StartupLog.Write("App ctor");
        UnhandledException += (_, e) => StartupLog.Write("Unhandled: " + e.Exception);
        InitializeComponent();
        StartupLog.Write("InitializeComponent xong");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if DEBUG
        const bool debugBuild = true;
#else
        const bool debugBuild = false;
#endif
        try
        {
            _shell = new AppShell(AppVariant.Student, AppDataPaths.Default(AppVariant.Student, debugBuild), Environment.GetCommandLineArgs().Skip(1).ToList());
            _shell.Launch();
            StartupLog.Write("Launch xong");
        }
        catch (Exception e)
        {
            StartupLog.Write("Launch lỗi: " + e); // l10n-ignore
            throw;
        }
    }
}
