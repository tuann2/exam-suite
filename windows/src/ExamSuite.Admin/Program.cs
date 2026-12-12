using ExamSuite.Data;
using ExamSuite.UI.Infrastructure;

namespace ExamSuite.Admin;

/// <summary>Điểm vào tự viết (DISABLE_XAML_GENERATED_MAIN) để giữ một tiến trình cho mỗi bản app (windows.md, W5).</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
#if DEBUG
        const bool debugBuild = true;
#else
        const bool debugBuild = false;
#endif
        return AppLaunch.Main(AppVariant.Admin, debugBuild, args, () => new App());
    }
}
