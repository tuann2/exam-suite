using System.Runtime.InteropServices;
using ExamSuite.ViewModels;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

namespace ExamSuite.UI.Infrastructure;

/// <summary>
/// Nghe thông điệp hệ thống trên cửa sổ Thư viện (windows.md, W5): máy sắp ngủ (<c>PBT_APMSUSPEND</c>, kể cả máy Modern
/// Standby nhờ <c>RegisterSuspendResumeNotification</c>) và đăng xuất/khởi động lại/tắt máy (<c>WM_QUERYENDSESSION</c>).
/// Gắn bằng subclass của comctl32 trên luồng giao diện của cửa sổ.
/// </summary>
public sealed partial class WindowMessageHook : IDisposable
{
    private const uint WmPowerBroadcast = 0x0218;
    private const uint WmQueryEndSession = 0x0011;
    private const nint PbtApmSuspend = 0x0004;
    private const uint DeviceNotifyWindowHandle = 0;

    private delegate nint SubclassProc(nint hWnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hWnd, nint proc, nuint id, nuint refData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hWnd, nint proc, nuint id);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint RegisterSuspendResumeNotification(nint recipient, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterSuspendResumeNotification(nint handle);

    private readonly nint _hwnd;
    private readonly SubclassProc _proc; // giữ delegate sống suốt đời subclass
    private readonly nint _procPointer;
    private readonly nint _powerNotify;
    private readonly Action _onSuspend;
    private readonly Func<bool> _onQueryEndSession;
    private bool _disposed;

    /// <param name="onQueryEndSession">Trả <c>false</c> để chặn đăng xuất/tắt máy (đã đặt lý do chặn).</param>
    public WindowMessageHook(Window window, Action onSuspend, Func<bool> onQueryEndSession)
    {
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _onSuspend = onSuspend;
        _onQueryEndSession = onQueryEndSession;
        _proc = Proc;
        _procPointer = Marshal.GetFunctionPointerForDelegate(_proc);
        SetWindowSubclass(_hwnd, _procPointer, 1, 0);
        _powerNotify = RegisterSuspendResumeNotification(_hwnd, DeviceNotifyWindowHandle);
    }

    public nint WindowHandle => _hwnd;

    private nint Proc(nint hWnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
    {
        try
        {
            if (msg == WmPowerBroadcast && wParam == PbtApmSuspend) _onSuspend();
            else if (msg == WmQueryEndSession && !_onQueryEndSession()) return 0;
        }
        catch (Exception e)
        {
            StartupLog.Write("WindowMessageHook: " + e); // l10n-ignore
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_powerNotify != 0) UnregisterSuspendResumeNotification(_powerNotify);
        RemoveWindowSubclass(_hwnd, _procPointer, 1);
    }
}

/// <summary>Đưa cửa sổ lên trước (tiến trình mở sau đã cho phép bằng <c>AllowSetForegroundWindow</c>).</summary>
public static partial class Foreground
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);

    public static void Bring(nint hwnd) => SetForegroundWindow(hwnd);
}

/// <summary>Lý do chặn tắt máy hiện trên màn hình "Ứng dụng đang ngăn tắt máy" của Windows (<c>ShutdownBlockReasonCreate</c>).</summary>
public static partial class ShutdownBlock
{
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonCreate(nint hWnd, string reason);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonDestroy(nint hWnd);

    public static void Create(nint hwnd, string reason) => ShutdownBlockReasonCreate(hwnd, reason);

    public static void Destroy(nint hwnd) => ShutdownBlockReasonDestroy(hwnd);
}

/// <summary>
/// Contrast themes (QW15, windows.md): khi bật, vùng nội dung câu bỏ Nền đọc và dùng màu hệ thống của chủ đề tương phản
/// (<see cref="ReadingPalette.Contrast"/>). Phần còn lại của giao diện là control WinUI, tự theo chủ đề.
/// </summary>
public static partial class ContrastTheme
{
    private const uint SpiGetHighContrast = 0x0042;
    private const uint HcfHighContrastOn = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast
    {
        public uint Size;
        public uint Flags;
        public nint DefaultScheme;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, ref HighContrast value, uint winIni);

    // AccessibilitySettings của WinRT không dùng được trong app desktop không đóng gói (lỗi khởi tạo kiểu): đọc trạng
    // thái bằng SystemParametersInfo, nghe đổi màu hệ thống bằng UISettings.ColorValuesChanged.
    private static readonly Lazy<UISettings?> Colors = new(() =>
    {
        try
        {
            var settings = new UISettings();
            settings.ColorValuesChanged += (_, _) => Changed?.Invoke();
            return settings;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or TypeInitializationException)
        {
            StartupLog.Write("UISettings: " + e.Message); // l10n-ignore
            return null;
        }
    });

    /// <summary>Báo khi màu hệ thống đổi, gồm bật/tắt Contrast themes (có thể từ luồng khác).</summary>
    public static event Action? Changed;

    public static bool IsOn
    {
        get
        {
            var value = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
            return SystemParametersInfo(SpiGetHighContrast, value.Size, ref value, 0) && (value.Flags & HcfHighContrastOn) != 0;
        }
    }

    /// <summary>Bộ màu của vùng nội dung câu khi bật Contrast themes; <c>null</c> khi tắt.</summary>
    public static ReadingPalette? Palette()
    {
        if (!IsOn || Colors.Value is not { } colors) return null;
        Rgb Color(UIElementType type)
        {
            var c = colors.UIElementColor(type);
            return new Rgb(c.R, c.G, c.B);
        }
        return ReadingPalette.Contrast(Color(UIElementType.Window), Color(UIElementType.WindowText), Color(UIElementType.Hotlight));
    }

    /// <summary>Vẽ lại nội dung của cửa sổ khi bật/tắt Contrast themes hay đổi sáng/tối; tự gỡ khi cửa sổ đóng.</summary>
    public static void Watch(Window window, Action rerender)
    {
        void Enqueue() => window.DispatcherQueue.TryEnqueue(() => rerender());
        void OnChanged() => Enqueue();
        void OnTheme(FrameworkElement sender, object args) => Enqueue();
        _ = Colors.Value; // bắt đầu nghe đổi màu hệ thống
        Changed += OnChanged;
        if (window.Content is FrameworkElement root) root.ActualThemeChanged += OnTheme;
        window.Closed += (_, _) =>
        {
            Changed -= OnChanged;
            if (window.Content is FrameworkElement r) r.ActualThemeChanged -= OnTheme;
        };
    }
}
