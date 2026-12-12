namespace ExamSuite.ViewModels;

/// <summary>Màu sRGB 8 bit; tỉ lệ tương phản theo WCAG 2.x.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Hex(uint hex) => new((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public uint Value => (uint)(R << 16 | G << 8 | B);

    private static double Channel(byte c)
    {
        var v = c / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    public double Luminance => 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);

    public static double Contrast(Rgb a, Rgb b)
    {
        var (l1, l2) = (Math.Max(a.Luminance, b.Luminance), Math.Min(a.Luminance, b.Luminance));
        return (l1 + 0.05) / (l2 + 0.05);
    }

    /// <summary>Trộn màu với độ trong <paramref name="alpha"/> lên nền (nền nhạt pha màu của lựa chọn đang chọn…).</summary>
    public static Rgb Flatten(Rgb tone, double alpha, Rgb over)
    {
        byte Mix(byte f, byte b) => (byte)Math.Round(f * alpha + b * (1 - alpha));
        return new Rgb(Mix(tone.R, over.R), Mix(tone.G, over.G), Mix(tone.B, over.B));
    }
}

/// <summary>Cặp màu theo giao diện sáng/tối.</summary>
public readonly record struct ColorPair(Rgb Light, Rgb Dark)
{
    public static ColorPair Hex(uint light, uint dark) => new(Rgb.Hex(light), Rgb.Hex(dark));

    public Rgb For(bool dark) => dark ? Dark : Light;
}

/// <summary>
/// Màu nhấn và màu trạng thái của app (library.md phương án 8; cùng giá trị với <c>LibraryPalette</c> bản macOS), đặt
/// trên nền cửa sổ và thẻ của Windows 11. Mọi màu app tự định nghĩa nằm ở file này và có test tương phản.
/// </summary>
public static class AppPalette
{
    /// <summary>Nền nút có chữ trắng (cả hai giao diện).</summary>
    public static readonly ColorPair AccentFill = ColorPair.Hex(0x017777, 0x017777);

    /// <summary>Chữ, biểu tượng, viền teal đặt trên nền.</summary>
    public static readonly ColorPair AccentForeground = ColorPair.Hex(0x006666, 0x4FC9C9);

    /// <summary>Màu nhấn của Soạn đề (bản Admin).</summary>
    public static readonly ColorPair AuthoringFill = ColorPair.Hex(0x801638, 0x801638);

    public static readonly ColorPair Positive = ColorPair.Hex(0x196B2D, 0x30D158);
    public static readonly ColorPair Warning = ColorPair.Hex(0x934A00, 0xFF9F0A);
    public static readonly ColorPair Critical = ColorPair.Hex(0xB22719, 0xFF918A);

    public const double TintedBackgroundOpacity = 0.12;

    public static readonly Rgb White = Rgb.Hex(0xFFFFFF);

    /// <summary>Nền đo tương phản: cửa sổ (Mica xấp xỉ), thẻ và vùng nội dung của Windows 11.</summary>
    public static readonly IReadOnlyList<Rgb> LightBackgrounds = [Rgb.Hex(0xFFFFFF), Rgb.Hex(0xF9F9F9), Rgb.Hex(0xF3F3F3), Rgb.Hex(0xEBEBEB)];

    public static readonly IReadOnlyList<Rgb> DarkBackgrounds = [Rgb.Hex(0x202020), Rgb.Hex(0x272727), Rgb.Hex(0x2B2B2B), Rgb.Hex(0x323232)];
}

/// <summary>Nền đọc của vùng nội dung câu (accessibility-localization.md, Nền đọc; Nt0 chốt 2026-10-18).</summary>
public enum ReadingBackground
{
    System,
    White,
    Sepia,
    SoftGray,
    Dark,
}

/// <summary>Bộ màu của một nền đọc; cùng giá trị với <c>ReadingPalette</c> bản macOS.</summary>
public sealed record ReadingPalette(
    Rgb Background,
    Rgb Text,
    Rgb SecondaryText,
    Rgb Border,
    Rgb Accent,
    Rgb Positive,
    Rgb Critical,
    Rgb Warning,
    Rgb ExplanationBackground,
    bool IsDark)
{
    private static ReadingPalette Of(uint bg, uint text, uint secondary, uint border, uint accent, uint positive, uint critical, uint warning, uint explanation, bool dark) =>
        new(Rgb.Hex(bg), Rgb.Hex(text), Rgb.Hex(secondary), Rgb.Hex(border), Rgb.Hex(accent), Rgb.Hex(positive), Rgb.Hex(critical), Rgb.Hex(warning), Rgb.Hex(explanation), dark);

    public static readonly ReadingPalette White = Of(0xFFFFFF, 0x1D1D1F, 0x5C5C61, 0xC7C7CC, 0x006666, 0x196B2D, 0xB22719, 0x934A00, 0xF0F0F2, false);
    public static readonly ReadingPalette Sepia = Of(0xF7F0E1, 0x3A2E22, 0x67563F, 0xD3C5A8, 0x005A5A, 0x17602A, 0x9E2418, 0x7F4000, 0xEDE3CC, false);
    public static readonly ReadingPalette SoftGray = Of(0xD8D8D6, 0x1F1F1F, 0x464646, 0xA9A9A6, 0x004D4D, 0x135524, 0x8A1D13, 0x6B3600, 0xCACAC7, false);
    public static readonly ReadingPalette Dark = Of(0x1E1E1E, 0xE6E6E6, 0xA6A6AB, 0x4A4A4D, 0x4FC9C9, 0x30D158, 0xFF918A, 0xFF9F0A, 0x2C2C2E, true);

    /// <summary>Theo hệ thống: nền thẻ của Windows 11, chữ và màu trạng thái của app theo sáng/tối.</summary>
    public static ReadingPalette System(bool dark) => dark
        ? Of(0x272727, 0xFFFFFF, 0xC5C5C5, 0x454545, 0x4FC9C9, 0x30D158, 0xFF918A, 0xFF9F0A, 0x323232, true)
        : Of(0xFFFFFF, 0x1A1A1A, 0x5D5D5D, 0xD1D1D1, 0x006666, 0x196B2D, 0xB22719, 0x934A00, 0xF3F3F3, false);

    public static ReadingPalette For(ReadingBackground background, bool systemDark) => background switch
    {
        ReadingBackground.White => White,
        ReadingBackground.Sepia => Sepia,
        ReadingBackground.SoftGray => SoftGray,
        ReadingBackground.Dark => Dark,
        _ => System(systemDark),
    };

    /// <summary>
    /// Contrast themes của Windows (QW15): nền và chữ là màu Window/WindowText của chủ đề tương phản, màu nhấn là Hotlight;
    /// màu trạng thái (Đúng/Sai/đánh dấu) là màu chữ vì nhãn và biểu tượng đã mang nghĩa; không nền pha màu.
    /// </summary>
    public static ReadingPalette Contrast(Rgb window, Rgb windowText, Rgb hotlight) =>
        new(window, windowText, windowText, windowText, hotlight, windowText, windowText, windowText, window, window.Luminance < 0.18)
        {
            IsContrast = true,
        };

    /// <summary>Bộ màu của Contrast themes: không pha màu nền (nền luôn là màu Window của hệ thống).</summary>
    public bool IsContrast { get; init; }

    public Rgb SelectedOptionBackground => IsContrast ? Background : Rgb.Flatten(Accent, AppPalette.TintedBackgroundOpacity, Background);

    public Rgb Tinted(Rgb tone) => IsContrast ? Background : Rgb.Flatten(tone, AppPalette.TintedBackgroundOpacity, Background);
}

/// <summary>Cỡ chữ nội dung câu: 100/115/130/150% (accessibility-localization.md, phương án 5).</summary>
public static class ContentZoom
{
    public static readonly IReadOnlyList<int> Levels = [100, 115, 130, 150];

    public static int ZoomIn(int current) => Levels.FirstOrDefault(l => l > current, Levels[^1]);

    public static int ZoomOut(int current) => Levels.LastOrDefault(l => l < current, Levels[0]);

    public static int Normalize(int value) => Levels.Contains(value) ? value : 100;

    public static bool CanZoomIn(int current) => current < Levels[^1];

    public static bool CanZoomOut(int current) => current > Levels[0];
}
