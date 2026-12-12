using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;

namespace ExamSuite.ViewModels;

/// <summary>Lớp cơ sở <see cref="INotifyPropertyChanged"/> tự viết (ADR 0016: không dùng CommunityToolkit.Mvvm).</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    /// <summary>Báo mọi thuộc tính đổi (sau một thao tác đổi nhiều thứ một lúc).</summary>
    protected void OnAllPropertiesChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// <summary>Lệnh đơn giản cho nút và phím tắt.</summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) execute();
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Locale định dạng số, phần trăm, ngày giờ theo <b>ngôn ngữ giao diện</b>, không theo Region của Windows
/// (accessibility-localization.md; như <c>InterfaceLocale</c> của bản macOS): ngôn ngữ đầu tiên trong danh sách ưu tiên
/// mà app có bản dịch (vi, en), bỏ vùng; không khớp thì vi. Lịch Gregorian. Mọi chỗ định dạng truyền
/// <see cref="Culture"/> tường minh (analyzer CA1304/CA1305 mức lỗi).
/// </summary>
public sealed class InterfaceCulture
{
    public static readonly IReadOnlyList<string> Supported = ["vi", "en"];

    private InterfaceCulture(string language)
    {
        Language = language;
        // vi: "1.234", "14:05 15/10/2026"; en: "1,234", "10/15/2026, 2:05 PM" (như bản macOS).
        Culture = (CultureInfo)CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "vi-VN").Clone();
        Culture.DateTimeFormat.Calendar = new GregorianCalendar();
    }

    public string Language { get; }

    public CultureInfo Culture { get; }

    public static InterfaceCulture Vietnamese { get; } = new("vi");

    public static InterfaceCulture English { get; } = new("en");

    /// <summary>Chọn ngôn ngữ từ danh sách ưu tiên (vd. ngôn ngữ hiển thị của Windows: <c>en-GB</c>, <c>vi-VN</c>).</summary>
    public static InterfaceCulture Resolve(IEnumerable<string> preferredLanguages)
    {
        foreach (var tag in preferredLanguages)
        {
            var language = tag.Split('-', '_')[0].ToLowerInvariant();
            if (language == "en") return English;
            if (language == "vi") return Vietnamese;
        }
        return Vietnamese;
    }

    public string Number(long value) => value.ToString("N0", Culture);

    /// <summary>Phần trăm từ số nguyên 0–100 ("72 %" theo dạng của locale).</summary>
    public string Percent(int percent) => (percent / 100.0).ToString("P0", Culture);

    /// <summary>Thang 1000 luôn chữ số trơn ("1000/1000"), mọi ngôn ngữ (Nt0 chốt 2026-10-17).</summary>
    public static string Scale1000(int value) => value.ToString(CultureInfo.InvariantCulture);

    public string DateTime(DateTimeOffset value) =>
        Language == "en"
            ? value.ToLocalTime().ToString("M/d/yyyy, h:mm tt", Culture)
            : value.ToLocalTime().ToString("HH:mm dd/MM/yyyy", Culture);

    public string Date(DateTimeOffset value) =>
        value.ToLocalTime().ToString(Language == "en" ? "M/d/yyyy" : "dd/MM/yyyy", Culture);

    /// <summary>Đồng hồ: <c>mm:ss</c>, từ 60 phút trở lên <c>h:mm:ss</c> (exam-taking.md).</summary>
    public static string Clock(double seconds)
    {
        var total = (long)Math.Max(0, Math.Ceiling(seconds - 1e-9));
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        return h > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", h, m, s)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", m, s);
    }

    /// <summary>Thời gian đã làm (Luyện tập, Kết quả): làm tròn xuống giây.</summary>
    public static string Elapsed(double seconds)
    {
        var total = (long)Math.Max(0, Math.Floor(seconds));
        return Clock(total);
    }
}

/// <summary>Chuẩn hoá để tìm không phân biệt hoa thường và dấu ("toan" khớp "Toán", "d" khớp "đ"; library.md).</summary>
public static class SearchText
{
    public static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            b.Append(c switch
            {
                'đ' or 'Đ' => 'd',
                _ => char.ToLowerInvariant(c),
            });
        }
        return b.ToString().Normalize(NormalizationForm.FormC);
    }

    public static bool Matches(string query, params string?[] fields)
    {
        var q = Fold(query.Trim());
        return q.Length == 0 || fields.Any(f => f is not null && Fold(f).Contains(q, StringComparison.Ordinal));
    }
}
