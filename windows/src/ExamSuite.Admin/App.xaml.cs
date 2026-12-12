using ExamSuite.Data;
using ExamSuite.UI;
using ExamSuite.UI.Infrastructure;
using Microsoft.UI.Xaml;

namespace ExamSuite.Admin;

/// <summary>Điểm vào bản Admin: kho ở %LocalAppData%\ExamSuiteAdmin (Debug: ExamSuiteAdmin-Debug), Thư viện đọc dễ, Soạn đề.</summary>
public partial class App : Application
{
    private AppShell? _shell;

    public App()
    {
        StartupLog.Write("Admin ctor");
        UnhandledException += (_, e) => StartupLog.Write("Unhandled: " + e.Exception);
        InitializeComponent();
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
            var dataDirectory = AppDataPaths.Default(AppVariant.Admin, debugBuild);
            var features = new AdminFeatures(dataDirectory);
            _shell = new AppShell(AppVariant.Admin, dataDirectory, Environment.GetCommandLineArgs().Skip(1).ToList(), features);
            _shell.Launch();
            StartupLog.Write("Admin Launch xong");
        }
        catch (Exception e)
        {
            StartupLog.Write("Admin Launch lỗi: " + e); // l10n-ignore
            throw;
        }
    }
}
