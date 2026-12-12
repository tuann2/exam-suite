using ExamSuite.UI.Infrastructure;
using Microsoft.Windows.ApplicationModel.Resources;

namespace ExamSuite.Admin;

/// <summary>
/// Chữ riêng của bản Admin trong <c>Strings/&lt;ngôn ngữ&gt;/Resources.resw</c> của ExamSuite.Admin (bản đồ <c>Resources</c>
/// của app); chữ dùng chung vẫn qua <see cref="Loc"/>. Số và ngày theo <see cref="Loc.Culture"/>.
/// </summary>
public static class AdminLoc
{
    private static readonly ResourceLoader? Loader = CreateLoader();

    private static ResourceLoader? CreateLoader()
    {
        var files = new List<string>();
        try
        {
            files.Add(ResourceLoader.GetDefaultResourceFilePath());
        }
        catch (Exception)
        {
        }
        files.Add(Path.Combine(AppContext.BaseDirectory, "ExamSuiteAdmin.pri"));
        foreach (var file in files.Distinct())
        {
            try
            {
                if (!File.Exists(file)) continue;
                var loader = new ResourceLoader(file, "Resources");
                if (loader.GetString("Admin/Language").Length > 0) return loader;
            }
            catch (Exception)
            {
            }
        }
        StartupLog.Write("Không mở được chữ của bản Admin"); // l10n-ignore
        return null;
    }

    private static string Raw(string key)
    {
        try
        {
            return Loader?.GetString(key) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static string S(string key)
    {
        var value = Raw(key.Replace('.', '/'));
        if (value.Length == 0) value = Raw(key);
        return value.Length == 0 ? key : value;
    }

    public static string F(string key, params object[] args) => string.Format(Loc.Culture.Culture, S(key), args);
}
