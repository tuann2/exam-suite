using System.Globalization;
using ExamSuite.ViewModels;
using Microsoft.Windows.ApplicationModel.Resources;

namespace ExamSuite.UI.Infrastructure;

/// <summary>
/// Tra chữ giao diện trong <c>Strings/&lt;ngôn ngữ&gt;/Resources.resw</c> của ExamSuite.UI (MRT Core). Ngôn ngữ do Windows
/// chọn theo danh sách ngôn ngữ hiển thị; số và ngày giờ định dạng theo cùng ngôn ngữ đó (<see cref="InterfaceCulture"/>),
/// không theo Region.
/// </summary>
public static class Loc
{
    private static readonly ResourceLoader? Loader = CreateLoader();

    /// <summary>File tài nguyên gộp của app; thiếu (bản publish cũ) thì đọc thẳng ExamSuite.UI.pri cạnh file chạy.</summary>
    private static ResourceLoader? CreateLoader()
    {
        var candidates = new List<(string File, string Map)>();
        try
        {
            candidates.Add((ResourceLoader.GetDefaultResourceFilePath(), "ExamSuite.UI/Resources"));
        }
        catch (Exception)
        {
        }
        var library = Path.Combine(AppContext.BaseDirectory, "ExamSuite.UI.pri");
        candidates.Add((library, "ExamSuite.UI/Resources"));
        candidates.Add((library, "Resources"));
        foreach (var (file, map) in candidates)
        {
            try
            {
                if (!File.Exists(file)) continue;
                var loader = new ResourceLoader(file, map);
                if (loader.GetString("App/Name").Length > 0) return loader;
            }
            catch (Exception)
            {
            }
        }
        StartupLog.Write("Không mở được tài nguyên chữ"); // l10n-ignore
        return null;
    }

    private static InterfaceCulture? _culture;

    /// <summary>Ngôn ngữ giao diện: ngôn ngữ mà chữ của .resw ra (khoá đặc biệt <c>App.Language</c>).</summary>
    public static InterfaceCulture Culture => _culture ??= InterfaceCulture.Resolve([S("App.Language")]);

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

    /// <summary>Chữ của khoá; thiếu khoá thì trả chính khoá (dễ thấy khi thử).</summary>
    public static string S(string key)
    {
        var value = Raw(key.Replace('.', '/'));
        if (value.Length == 0) value = Raw(key);
        return value.Length == 0 ? key : value;
    }

    /// <summary>Chữ có tham số <c>{0}</c>, <c>{1}</c>…, định dạng theo ngôn ngữ giao diện.</summary>
    public static string F(string key, params object[] args) => string.Format(Culture.Culture, S(key), args);
}
