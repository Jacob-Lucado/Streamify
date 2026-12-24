using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Streamify.Util.General;

/// <summary>
/// Streamify's own look, matched to Steam Value Checker: deep navy panels, soft blue-grey text and lines (or the site's
/// light theme). It's used when the window backdrop is "None" (the default). Mica and Acrylic keep the plain Fluent
/// look, because these opaque colors would cover the see-through effect.
/// The brushes go straight into Application.Resources, which WPF checks before the WPF-UI theme dictionaries,
/// so every control that looks one of these keys up picks it up without being restyled.
/// </summary>
internal static class SiteTheme
{
    // Steam Value Checker's palette (public/style.css :root and :root[data-theme="light"])
    private static readonly Dictionary<string, Color> Dark = new()
    {
        ["ApplicationBackgroundColor"] = Rgb(0x0F, 0x17, 0x24),
        ["SolidBackgroundFillColorBase"] = Rgb(0x0F, 0x17, 0x24),
        ["SolidBackgroundFillColorSecondary"] = Rgb(0x16, 0x21, 0x34),
        ["SolidBackgroundFillColorTertiary"] = Rgb(0x1B, 0x2A, 0x40),
        ["SolidBackgroundFillColorQuarternary"] = Rgb(0x22, 0x33, 0x4D),
        ["LayerFillColorDefault"] = Rgb(0x13, 0x1D, 0x2D),
        ["LayerFillColorAlt"] = Rgb(0x16, 0x21, 0x34),
        ["CardBackgroundFillColorDefault"] = Rgb(0x16, 0x21, 0x34),
        ["CardBackgroundFillColorSecondary"] = Rgb(0x1B, 0x2A, 0x40),
        ["CardStrokeColorDefault"] = Argb(0x24, 0x94, 0xB0, 0xD6),
        ["ControlFillColorDefault"] = Rgb(0x1B, 0x2A, 0x40),
        ["ControlFillColorSecondary"] = Rgb(0x22, 0x33, 0x4D),
        ["ControlFillColorTertiary"] = Rgb(0x14, 0x1F, 0x31),
        ["ControlFillColorInputActive"] = Rgb(0x0D, 0x15, 0x22),
        ["ControlStrokeColorDefault"] = Argb(0x2E, 0x94, 0xB0, 0xD6),
        ["ControlStrokeColorSecondary"] = Argb(0x40, 0x94, 0xB0, 0xD6),
        ["DividerStrokeColorDefault"] = Argb(0x24, 0x94, 0xB0, 0xD6),
        ["SubtleFillColorSecondary"] = Argb(0x14, 0x4D, 0xA3, 0xFF),
        ["SubtleFillColorTertiary"] = Argb(0x0D, 0x4D, 0xA3, 0xFF),
        ["TextFillColorPrimary"] = Rgb(0xE6, 0xED, 0xF6),
        ["TextFillColorSecondary"] = Rgb(0xCD, 0xD9, 0xE8),
        ["TextFillColorTertiary"] = Rgb(0x83, 0x96, 0xAD),
        ["TextFillColorDisabled"] = Rgb(0x5B, 0x6B, 0x80),
    };

    private static readonly Dictionary<string, Color> Light = new()
    {
        ["ApplicationBackgroundColor"] = Rgb(0xE4, 0xEA, 0xF3),
        ["SolidBackgroundFillColorBase"] = Rgb(0xE4, 0xEA, 0xF3),
        ["SolidBackgroundFillColorSecondary"] = Rgb(0xF4, 0xF7, 0xFB),
        ["SolidBackgroundFillColorTertiary"] = Rgb(0xE6, 0xED, 0xF6),
        ["SolidBackgroundFillColorQuarternary"] = Rgb(0xDA, 0xE3, 0xEF),
        ["LayerFillColorDefault"] = Rgb(0xEC, 0xF1, 0xF7),
        ["LayerFillColorAlt"] = Rgb(0xF4, 0xF7, 0xFB),
        ["CardBackgroundFillColorDefault"] = Rgb(0xF4, 0xF7, 0xFB),
        ["CardBackgroundFillColorSecondary"] = Rgb(0xE6, 0xED, 0xF6),
        ["CardStrokeColorDefault"] = Argb(0x33, 0x14, 0x28, 0x50),
        ["ControlFillColorDefault"] = Rgb(0xFF, 0xFF, 0xFF),
        ["ControlFillColorSecondary"] = Rgb(0xF0, 0xF4, 0xF9),
        ["ControlFillColorTertiary"] = Rgb(0xE6, 0xED, 0xF6),
        ["ControlFillColorInputActive"] = Rgb(0xFF, 0xFF, 0xFF),
        ["ControlStrokeColorDefault"] = Argb(0x33, 0x14, 0x28, 0x50),
        ["ControlStrokeColorSecondary"] = Argb(0x4D, 0x14, 0x28, 0x50),
        ["DividerStrokeColorDefault"] = Argb(0x33, 0x14, 0x28, 0x50),
        ["SubtleFillColorSecondary"] = Argb(0x14, 0x16, 0x5F, 0xC0),
        ["SubtleFillColorTertiary"] = Argb(0x0D, 0x16, 0x5F, 0xC0),
        ["TextFillColorPrimary"] = Rgb(0x14, 0x21, 0x36),
        ["TextFillColorSecondary"] = Rgb(0x1F, 0x2D, 0x44),
        ["TextFillColorTertiary"] = Rgb(0x4A, 0x5C, 0x75),
        ["TextFillColorDisabled"] = Rgb(0x8A, 0x99, 0xAD),
    };

    /// <summary>The site's accent: the default when the streamer hasn't picked one.</summary>
    public const string DefaultAccentDark = "#4DA3FF";
    public const string DefaultAccentLight = "#165FC0";

    /// <summary>
    /// WPF-UI gives most controls their own named brush, copied from the theme when it loads, so changing the color
    /// above doesn't reach them. Each one listed here is painted from our palette instead.
    /// </summary>
    private static readonly (string Brush, string Color)[] ControlBrushes =
    [
        ("ApplicationBackgroundBrush", "ApplicationBackgroundColor"),
        ("WindowBackground", "ApplicationBackgroundColor"),
        ("WindowForeground", "TextFillColorPrimary"),
        ("NavigationViewContentBackground", "LayerFillColorDefault"),
        ("NavigationViewContentGridBorderBrush", "CardStrokeColorDefault"),
        ("NavigationViewItemForeground", "TextFillColorPrimary"),
        ("NavigationViewItemForegroundLeftFluent", "TextFillColorPrimary"),
        ("NavigationViewItemBackgroundPointerOver", "SubtleFillColorSecondary"),
        ("NavigationViewItemBackgroundPressed", "SubtleFillColorTertiary"),
        ("NavigationViewItemBackgroundSelected", "SolidBackgroundFillColorTertiary"),
        ("NavigationViewItemBackgroundSelectedLeftFluent", "SolidBackgroundFillColorTertiary"),
        ("CardBackground", "CardBackgroundFillColorDefault"),
        ("CardBackgroundPointerOver", "CardBackgroundFillColorSecondary"),
        ("CardBackgroundPressed", "ControlFillColorTertiary"),
        ("CardFooterBackground", "LayerFillColorDefault"),
        ("CardBorderBrush", "CardStrokeColorDefault"),
        ("CardForeground", "TextFillColorPrimary"),
        ("ExpanderHeaderBackground", "CardBackgroundFillColorDefault"),
        ("ExpanderHeaderBorderBrush", "CardStrokeColorDefault"),
        ("ExpanderContentBackground", "LayerFillColorDefault"),
        ("ButtonBackground", "ControlFillColorDefault"),
        ("ButtonBackgroundPointerOver", "ControlFillColorSecondary"),
        ("ButtonBackgroundPressed", "ControlFillColorTertiary"),
        ("ButtonForeground", "TextFillColorPrimary"),
        ("ToggleButtonBackground", "ControlFillColorDefault"),
        ("ToggleButtonBackgroundPointerOver", "ControlFillColorSecondary"),
        ("ToggleButtonBackgroundPressed", "ControlFillColorTertiary"),
        ("TextControlBackground", "ControlFillColorDefault"),
        ("TextControlBackgroundPointerOver", "ControlFillColorSecondary"),
        ("TextControlBackgroundFocused", "ControlFillColorInputActive"),
        ("TextControlForeground", "TextFillColorPrimary"),
        ("TextControlPlaceholderForeground", "TextFillColorTertiary"),
        ("ComboBoxBackground", "ControlFillColorDefault"),
        ("ComboBoxBackgroundPointerOver", "ControlFillColorSecondary"),
        ("ComboBoxBackgroundFocused", "ControlFillColorInputActive"),
        ("ComboBoxForeground", "TextFillColorPrimary"),
        ("ComboBoxDropDownBackground", "SolidBackgroundFillColorSecondary"),
        ("ComboBoxDropDownBorderBrush", "ControlStrokeColorDefault"),
        ("ComboBoxItemBackgroundSelected", "SolidBackgroundFillColorQuarternary"),
        ("ContextMenuBackground", "SolidBackgroundFillColorSecondary"),
        ("ContextMenuBorderBrush", "ControlStrokeColorDefault"),
        ("FlyoutBackground", "SolidBackgroundFillColorSecondary"),
        ("FlyoutBorderBrush", "ControlStrokeColorDefault"),
        ("ToolTipBackground", "SolidBackgroundFillColorTertiary"),
        ("ToolTipBorderBrush", "ControlStrokeColorDefault"),
        ("ContentDialogBackground", "SolidBackgroundFillColorSecondary"),
        ("ContentDialogBorderBrush", "ControlStrokeColorDefault"),
        ("ListViewItemBackgroundPointerOver", "SubtleFillColorSecondary"),
        ("TabViewBackground", "LayerFillColorDefault"),
        ("TabViewItemHeaderBackgroundSelected", "CardBackgroundFillColorDefault"),
    ];

    private static readonly HashSet<string> Applied = [];

    public static void Apply(bool dark)
    {
        ResourceDictionary res = Application.Current?.Resources;
        if (res == null)
            return;

        Paint(res, dark ? Dark : Light);
    }

    /// <summary>A theme's own colors, on everything the site palette covers.</summary>
    public static void Apply(Paint p)
    {
        ResourceDictionary res = Application.Current?.Resources;
        if (res == null)
            return;

        Color hover = Hue.Mix(p.Raised, p.Text, 0.07);
        Color line = Color.FromArgb(0x38, p.Text.R, p.Text.G, p.Text.B), strong = Color.FromArgb(0x58, p.Text.R, p.Text.G, p.Text.B);
        Paint(res, new()
        {
            ["ApplicationBackgroundColor"] = p.Bg,
            ["SolidBackgroundFillColorBase"] = p.Bg,
            ["SolidBackgroundFillColorSecondary"] = p.Panel,
            ["SolidBackgroundFillColorTertiary"] = p.Raised,
            ["SolidBackgroundFillColorQuarternary"] = hover,
            ["LayerFillColorDefault"] = Hue.Mix(p.Bg, p.Panel, 0.35),
            ["LayerFillColorAlt"] = p.Panel,
            ["CardBackgroundFillColorDefault"] = p.Panel,
            ["CardBackgroundFillColorSecondary"] = p.Raised,
            ["CardStrokeColorDefault"] = line,
            ["ControlFillColorDefault"] = p.Raised,
            ["ControlFillColorSecondary"] = hover,
            ["ControlFillColorTertiary"] = p.Panel,
            ["ControlFillColorInputActive"] = p.Dark ? p.Bg : Hue.Mix(p.Panel, Colors.White, 0.7),
            ["ControlStrokeColorDefault"] = line,
            ["ControlStrokeColorSecondary"] = strong,
            ["DividerStrokeColorDefault"] = line,
            ["SubtleFillColorSecondary"] = Color.FromArgb(0x1E, p.Text.R, p.Text.G, p.Text.B),
            ["SubtleFillColorTertiary"] = Color.FromArgb(0x12, p.Text.R, p.Text.G, p.Text.B),
            ["TextFillColorPrimary"] = p.Text,
            ["TextFillColorSecondary"] = Hue.Mix(p.Text, p.Soft, 0.5),
            ["TextFillColorTertiary"] = p.Soft,
            ["TextFillColorDisabled"] = Hue.Mix(p.Soft, p.Bg, 0.45),
        });
    }

    private static void Paint(ResourceDictionary res, Dictionary<string, Color> palette)
    {
        foreach ((string key, Color color) in palette)
        {
            Set(res, key, color);
            Set(res, key + "Brush", Frozen(color));
        }
        foreach ((string brush, string color) in ControlBrushes)
            Set(res, brush, Frozen(palette[color]));
    }

    private static void Set(ResourceDictionary res, string key, object value)
    {
        res[key] = value;
        Applied.Add(key);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Takes the site colors back out, so Mica/Acrylic and the plain WPF-UI colors show again.</summary>
    public static void Clear()
    {
        ResourceDictionary res = Application.Current?.Resources;
        if (res == null || Applied.Count == 0)
            return;

        foreach (string key in Applied)
        {
            res.Remove(key);
        }
        Applied.Clear();
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    private static Color Argb(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
}
