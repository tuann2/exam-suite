using ExamSuite.Core.Text;
using ExamSuite.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace ExamSuite.UI.Infrastructure;

/// <summary>Dựng phần tử WinUI bằng code (chữ luôn qua <see cref="Loc"/>), cho gọn các màn.</summary>
public static class Ui
{
    public static TextBlock Text(string text, double size = 14, bool bold = false, bool wrap = true, Brush? brush = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = wrap ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap, IsTextSelectionEnabled = false };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (brush is not null) t.Foreground = brush;
        return t;
    }

    public static TextBlock Secondary(string text, double size = 12)
    {
        var t = Text(text, size);
        t.Foreground = Resource("TextFillColorSecondaryBrush");
        return t;
    }

    public static Brush Resource(string key) =>
        Application.Current.Resources.TryGetValue(key, out var v) && v is Brush b ? b : new SolidColorBrush(Colors.Gray);

    public static FontIcon Glyph(string glyph, double size = 16, Brush? brush = null)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets") };
        if (brush is not null) icon.Foreground = brush;
        return icon;
    }

    /// <summary>Biểu tượng + chữ (trạng thái không chỉ dựa vào màu).</summary>
    public static StackPanel IconText(string glyph, string text, Brush? brush = null, double size = 13)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        p.Children.Add(Glyph(glyph, size, brush));
        p.Children.Add(Text(text, size, brush: brush, wrap: false));
        AutomationProperties.SetName(p, text);
        return p;
    }

    public static Button Button(string text, Action onClick, bool accent = false, string? glyph = null)
    {
        object content = text;
        if (glyph is not null)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            p.Children.Add(Glyph(glyph, 14));
            p.Children.Add(new TextBlock { Text = text });
            content = p;
        }
        var b = new Button { Content = content };
        AutomationProperties.SetName(b, text);
        if (accent) b.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Color ToColor(Rgb rgb) => Color.FromArgb(255, rgb.R, rgb.G, rgb.B);

    public static SolidColorBrush Brush(Rgb rgb) => new(ToColor(rgb));

    /// <summary>Markdown cơ bản (đậm, nghiêng, mã) thành một TextBlock giữ xuống dòng; tên trợ năng là chữ trơn.</summary>
    public static TextBlock Markdown(string source, double size, Brush? foreground = null)
    {
        var block = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (foreground is not null) block.Foreground = foreground;
        foreach (var span in ExamSuite.Core.Text.Markdown.Spans(source))
        {
            var run = new Run { Text = span.Text };
            if (span.Bold) run.FontWeight = FontWeights.SemiBold;
            if (span.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
            if (span.Code) run.FontFamily = new FontFamily("Cascadia Mono,Consolas");
            block.Inlines.Add(run);
        }
        AutomationProperties.SetName(block, ExamSuite.Core.Text.Markdown.PlainText(source));
        return block;
    }

    public static async Task<BitmapImage?> LoadImageAsync(byte[] bytes, int decodeWidth)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelWidth = decodeWidth, DecodePixelType = DecodePixelType.Logical };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Accelerator(UIElement target, VirtualKey key, VirtualKeyModifiers modifiers, Action action)
    {
        var a = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        a.Invoked += (_, e) =>
        {
            action();
            e.Handled = true;
        };
        target.KeyboardAccelerators.Add(a);
    }

    public static MenuFlyoutItem MenuItem(string text, Action onClick, VirtualKey? key = null, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => onClick();
        if (key is { } k) item.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = k, Modifiers = modifiers });
        return item;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<XamlRoot, SemaphoreSlim> DialogGates = new();

    /// <summary>
    /// Hiện hộp thoại; WinUI chỉ cho một <c>ContentDialog</c> mỗi cửa sổ cùng lúc (mở chồng thì ném lỗi), nên các hộp thoại
    /// của cùng một cửa sổ xếp hàng lần lượt.
    /// </summary>
    public static async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        var gate = DialogGates.GetValue(dialog.XamlRoot, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    public static async Task<ContentDialogResult> ShowAsync(XamlRoot root, string title, object content, string primary, string? secondary = null, string? close = null, ContentDialogButton defaultButton = ContentDialogButton.Primary)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = content is string s ? Text(s) : content,
            PrimaryButtonText = primary,
            DefaultButton = defaultButton,
        };
        if (secondary is not null) dialog.SecondaryButtonText = secondary;
        if (close is not null) dialog.CloseButtonText = close;
        return await ShowDialogAsync(dialog);
    }
}

internal static class BufferExtensions
{
    public static IBuffer AsBuffer(this byte[] bytes) => System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes);
}
