using System.Drawing;
using Microsoft.Win32;

namespace CronoCopy;

public sealed class ThemePalette
{
    public bool IsDark { get; init; }

    // Surfaces
    public Color WindowBack { get; init; }
    public Color ListBack { get; init; }
    public Color HeaderBack { get; init; }
    public Color PreviewBack { get; init; }
    public Color FooterBack { get; init; }
    public Color WindowBorder { get; init; }
    public Color Divider { get; init; }

    // List row states (borderless flat pills)
    public Color RowHoverBack { get; init; }
    public Color RowSelectedBack { get; init; }
    public Color RowIndicator { get; init; }

    // Interactive ghost controls & search highlights
    public Color ControlHoverBack { get; init; }
    public Color ControlActiveBack { get; init; }
    public Color SearchFocusLine { get; init; }
    public Color MatchHighlightBack { get; init; }
    public Color TagBack { get; init; }

    // Primary monochrome CTA (Copy)
    public Color PrimaryButtonBack { get; init; }
    public Color PrimaryButtonHoverBack { get; init; }
    public Color PrimaryButtonText { get; init; }

    // 3-tier luminance hierarchy + active strong
    public Color TextStrong { get; init; }
    public Color TextPrimary { get; init; }
    public Color TextSecondary { get; init; }
    public Color TextMuted { get; init; }

    // Custom minimalist scrollbar
    public Color ScrollThumb { get; init; }
    public Color ScrollThumbHover { get; init; }

    // Calibrated per-category icon hover colors (shown ONLY on row hover against ControlActiveBack; zero orange)
    public Color HoverUrl { get; init; }
    public Color HoverEmail { get; init; }
    public Color HoverPath { get; init; }
    public Color HoverCommand { get; init; }
    public Color HoverSql { get; init; }
    public Color HoverJson { get; init; }
    public Color HoverMarkup { get; init; }
    public Color HoverCode { get; init; }
    public Color HoverKeyId { get; init; }
    public Color HoverNetwork { get; init; }
    public Color HoverMultiLine { get; init; }
    public Color HoverText { get; init; }

    public int WindowBorderColorRef => WindowBorder.R | (WindowBorder.G << 8) | (WindowBorder.B << 16);

    public static bool IsSystemDarkTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int useLight)
            {
                return useLight == 0;
            }
        }
        catch
        {
            // Fallback to dark theme
        }

        return true;
    }

    public static ThemePalette Resolve(AppThemeMode mode)
    {
        bool useDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => IsSystemDarkTheme()
        };

        return useDark ? Dark : Light;
    }

    // Matte Charcoal & Neutral Grayscale — zero chromatic accents, soft eye-friendly contrast
    public static ThemePalette Dark { get; } = new()
    {
        IsDark = true,

        WindowBack = Color.FromArgb(18, 18, 18),        // #121212
        ListBack = Color.FromArgb(18, 18, 18),          // #121212
        HeaderBack = Color.FromArgb(23, 23, 23),        // #171717
        PreviewBack = Color.FromArgb(23, 23, 23),       // #171717
        FooterBack = Color.FromArgb(21, 21, 21),        // #151515
        WindowBorder = Color.FromArgb(43, 43, 43),      // #2B2B2B
        Divider = Color.FromArgb(35, 35, 35),           // #232323

        RowHoverBack = Color.FromArgb(28, 28, 28),      // #1C1C1C
        RowSelectedBack = Color.FromArgb(37, 37, 37),   // #252525
        RowIndicator = Color.FromArgb(212, 212, 212),   // #D4D4D4

        ControlHoverBack = Color.FromArgb(39, 39, 39),  // #272727
        ControlActiveBack = Color.FromArgb(48, 48, 48), // #303030
        SearchFocusLine = Color.FromArgb(70, 70, 70),   // #464646
        MatchHighlightBack = Color.FromArgb(56, 56, 56),// #383838
        TagBack = Color.FromArgb(34, 34, 34),           // #222222

        PrimaryButtonBack = Color.FromArgb(222, 222, 222),      // #DEDEDE
        PrimaryButtonHoverBack = Color.FromArgb(238, 238, 238), // #EEEEEE
        PrimaryButtonText = Color.FromArgb(18, 18, 18),         // #121212

        TextStrong = Color.FromArgb(244, 244, 244),     // #F4F4F4
        TextPrimary = Color.FromArgb(220, 220, 220),    // #DCDCDC
        TextSecondary = Color.FromArgb(142, 142, 142),  // #8E8E8E
        TextMuted = Color.FromArgb(94, 94, 94),         // #5E5E5E

        ScrollThumb = Color.FromArgb(50, 50, 50),       // #323232
        ScrollThumbHover = Color.FromArgb(84, 84, 84),  // #545454

        // Calibrated for >= 5.5:1 contrast on #303030 hover tile (zero orange)
        HoverUrl = Color.FromArgb(124, 196, 250),       // #7CC4FA Sky Blue
        HoverEmail = Color.FromArgb(34, 211, 238),      // #22D3EE Cyan
        HoverPath = Color.FromArgb(243, 216, 107),      // #F3D86B Soft Yellow
        HoverCommand = Color.FromArgb(74, 222, 128),    // #4ADE80 Emerald
        HoverSql = Color.FromArgb(165, 180, 252),       // #A5B4FC Indigo
        HoverJson = Color.FromArgb(216, 180, 254),      // #D8B4FE Violet
        HoverMarkup = Color.FromArgb(251, 113, 133),    // #FB7185 Rose
        HoverCode = Color.FromArgb(94, 234, 212),       // #5EEAD4 Teal
        HoverKeyId = Color.FromArgb(249, 140, 200),     // #F98CC8 Magenta Pink
        HoverNetwork = Color.FromArgb(232, 121, 249),   // #E879F9 Orchid Fuchsia
        HoverMultiLine = Color.FromArgb(190, 242, 100), // #BEF264 Soft Lime
        HoverText = Color.FromArgb(232, 216, 185)       // #E8D8B9 Warm Parchment Ivory
    };

    // Soft Neutral Off-White & Pure Grayscale — zero chromatic accents
    public static ThemePalette Light { get; } = new()
    {
        IsDark = false,

        WindowBack = Color.FromArgb(246, 246, 246),     // #F6F6F6
        ListBack = Color.FromArgb(246, 246, 246),       // #F6F6F6
        HeaderBack = Color.FromArgb(255, 255, 255),     // #FFFFFF
        PreviewBack = Color.FromArgb(255, 255, 255),    // #FFFFFF
        FooterBack = Color.FromArgb(250, 250, 250),     // #FAFAFA
        WindowBorder = Color.FromArgb(214, 214, 214),   // #D6D6D6
        Divider = Color.FromArgb(232, 232, 232),        // #E8E8E8

        RowHoverBack = Color.FromArgb(239, 239, 239),   // #EFEFEF
        RowSelectedBack = Color.FromArgb(229, 229, 229),// #E5E5E5
        RowIndicator = Color.FromArgb(36, 36, 36),      // #242424

        ControlHoverBack = Color.FromArgb(234, 234, 234),  // #EAEAEA
        ControlActiveBack = Color.FromArgb(223, 223, 223), // #DFDFDF
        SearchFocusLine = Color.FromArgb(176, 176, 176),   // #B0B0B0
        MatchHighlightBack = Color.FromArgb(216, 216, 216),// #D8D8D8
        TagBack = Color.FromArgb(238, 238, 238),           // #EEEEEE

        PrimaryButtonBack = Color.FromArgb(30, 30, 30),       // #1E1E1E
        PrimaryButtonHoverBack = Color.FromArgb(51, 51, 51),  // #333333
        PrimaryButtonText = Color.FromArgb(250, 250, 250),    // #FAFAFA

        TextStrong = Color.FromArgb(13, 13, 13),        // #0D0D0D
        TextPrimary = Color.FromArgb(30, 30, 30),       // #1E1E1E
        TextSecondary = Color.FromArgb(102, 102, 102),  // #666666
        TextMuted = Color.FromArgb(148, 148, 148),      // #949494

        ScrollThumb = Color.FromArgb(204, 204, 204),    // #CCCCCC
        ScrollThumbHover = Color.FromArgb(158, 158, 158),// #9E9E9E

        // Calibrated for >= 4.5:1 contrast on #DFDFDF hover tile (zero orange)
        HoverUrl = Color.FromArgb(29, 78, 216),         // #1D4ED8 Deep Blue
        HoverEmail = Color.FromArgb(11, 94, 117),       // #0B5E75 Deep Cyan
        HoverPath = Color.FromArgb(124, 96, 8),         // #7C6008 Deep Ochre
        HoverCommand = Color.FromArgb(4, 108, 78),      // #046C4E Deep Emerald
        HoverSql = Color.FromArgb(55, 48, 163),         // #3730A3 Deep Indigo
        HoverJson = Color.FromArgb(109, 40, 217),       // #6D28D9 Deep Violet
        HoverMarkup = Color.FromArgb(190, 18, 60),      // #BE123C Deep Rose
        HoverCode = Color.FromArgb(13, 100, 93),        // #0D645D Deep Teal
        HoverKeyId = Color.FromArgb(157, 23, 77),       // #9D174D Deep Magenta
        HoverNetwork = Color.FromArgb(134, 25, 143),    // #86198F Deep Orchid
        HoverMultiLine = Color.FromArgb(63, 98, 18),    // #3F6212 Deep Moss
        HoverText = Color.FromArgb(107, 84, 57)         // #6B5439 Deep Sepia
    };
}
