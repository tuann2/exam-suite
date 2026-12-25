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
        try
        {
            var options = AppLaunch.Options;
            _shell = new AppShell(AppVariant.Student, options.DataDirectory, options.Files);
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
