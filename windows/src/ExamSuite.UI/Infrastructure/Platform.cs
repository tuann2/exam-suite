using System.Runtime.InteropServices;
using ExamSuite.Core.Session;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;

namespace ExamSuite.UI.Infrastructure;

/// <summary>
/// Đồng hồ phiên thi của bản Windows (exam-session.md, mục Đồng hồ): <c>QueryUnbiasedInterruptTime</c> không đếm thời
/// gian máy ngủ hay ngủ đông (đơn vị 100 ns); <c>Now</c> chỉ để ghi mốc.
/// </summary>
public sealed partial class WindowsSessionClock : ISessionClock
{
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);

    public DateTimeOffset Now() => DateTimeOffset.Now;

    public double UptimeSeconds() => QueryUnbiasedInterruptTime(out var t) ? t / 10_000_000.0 : Environment.TickCount64 / 1000.0;
}

/// <summary>Kích thước cửa sổ theo pixel logic: AppWindow tính bằng pixel vật lý, nên nhân với tỉ lệ DPI của màn hình.</summary>
public static partial class WindowSizing
{
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    public static double Scale(Window window)
    {
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    public static void Apply(Window window, int width, int height, int minWidth, int minHeight)
    {
        var scale = Scale(window);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width * scale), (int)(height * scale)));
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(minWidth * scale);
            p.PreferredMinimumHeight = (int)(minHeight * scale);
        }
    }
}

/// <summary>Hộp chọn file của Windows cho app không đóng gói (cần gắn với cửa sổ).</summary>
public static class Pickers
{
    public static async Task<IReadOnlyList<string>> PickExamFilesAsync(Window owner, bool multiple)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".exam");
        picker.FileTypeFilter.Add(".oef");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(owner));
        if (multiple)
        {
            var files = await picker.PickMultipleFilesAsync();
            return files?.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList() ?? [];
        }
        var file = await picker.PickSingleFileAsync();
        return file is null || string.IsNullOrEmpty(file.Path) ? [] : [file.Path];
    }
}
