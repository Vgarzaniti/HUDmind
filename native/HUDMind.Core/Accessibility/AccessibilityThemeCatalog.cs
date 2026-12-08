using System.Globalization;
using HUDMind.Core.Models;

namespace HUDMind.Core.Accessibility;

/// <summary>
/// Cross-platform single source of truth for HUDMind's WCAG 2.1 AA/AAA color palettes
/// and W3C relative-luminance contrast ratio calculations (ISO/IEC 25010 accessibility).
/// </summary>
public static class AccessibilityThemeCatalog
{
    public sealed record ThemePalette(
        string ThemeId,
        string BgRoot,
        string BgSidebar,
        string BgCard,
        string BgWell,
        string BgInput,
        string BgHover,
        string BorderDark,
        string BorderAccent,
        string FocusRing,
        string FgText,
        string FgMuted,
        string AccentBlue,
        string AccentBlueDeep,
        string AccentGreen,
        string AccentAmber,
        string AccentRed,
        string NavActiveStart,
        string NavActiveEnd,
        string NavActiveFg,
        string PrimaryBtnBg,
        string PrimaryBtnFg
    );

    public static ThemePalette GetPalette(string? themeMode, bool systemHighContrast = false)
    {
        var norm = UserConfig.NormalizeUiThemeMode(themeMode);
        if (norm == "modern_dark" && systemHighContrast)
            norm = "high_contrast_dark";

        return norm switch
        {
            "high_contrast_dark" => new ThemePalette(
                ThemeId: "high_contrast_dark",
                BgRoot: "#000000",
                BgSidebar: "#000000",
                BgCard: "#0A0A0A",
                BgWell: "#000000",
                BgInput: "#000000",
                BgHover: "#1F1F1F",
                BorderDark: "#FFFFFF",
                BorderAccent: "#FFE600",
                FocusRing: "#FFE600",
                FgText: "#FFFFFF",
                FgMuted: "#E5E7EB",
                AccentBlue: "#FFE600",
                AccentBlueDeep: "#D97706",
                AccentGreen: "#4ADE80",
                AccentAmber: "#FACC15",
                AccentRed: "#FF8080",
                NavActiveStart: "#1F1F00",
                NavActiveEnd: "#0A0A0A",
                NavActiveFg: "#FFE600",
                PrimaryBtnBg: "#FFE600",
                PrimaryBtnFg: "#000000"),

            "high_contrast_light" => new ThemePalette(
                ThemeId: "high_contrast_light",
                BgRoot: "#FFFFFF",
                BgSidebar: "#F1F5F9",
                BgCard: "#FFFFFF",
                BgWell: "#F8FAFC",
                BgInput: "#FFFFFF",
                BgHover: "#DBEAFE",
                BorderDark: "#1E293B",
                BorderAccent: "#0044CC",
                FocusRing: "#0044CC",
                FgText: "#090D16",
                FgMuted: "#334155",
                AccentBlue: "#0044CC",
                AccentBlueDeep: "#003399",
                AccentGreen: "#065F46",
                AccentAmber: "#7C2D12",
                AccentRed: "#991B1B",
                NavActiveStart: "#DBEAFE",
                NavActiveEnd: "#EFF6FF",
                NavActiveFg: "#003399",
                PrimaryBtnBg: "#0044CC",
                PrimaryBtnFg: "#FFFFFF"),

            // Refined Modern Tactical Dark — WCAG 2.1 AA compliant (>= 5.9:1 buttons, >= 8:1 muted, >= 16:1 primary)
            _ => new ThemePalette(
                ThemeId: "modern_dark",
                BgRoot: "#080E17",
                BgSidebar: "#0C1420",
                BgCard: "#111C2B",
                BgWell: "#070C14",
                BgInput: "#0B1522",
                BgHover: "#182A40",
                BorderDark: "#243B55",
                BorderAccent: "#38BDF8",
                FocusRing: "#FACC15",
                FgText: "#F8FAFC",
                FgMuted: "#B2C5D8",
                AccentBlue: "#38BDF8",
                AccentBlueDeep: "#0369A1",
                AccentGreen: "#34D399",
                AccentAmber: "#FBBF24",
                AccentRed: "#F87171",
                NavActiveStart: "#0E3245",
                NavActiveEnd: "#0C1A29",
                NavActiveFg: "#F0F9FF",
                PrimaryBtnBg: "#0369A1",
                PrimaryBtnFg: "#FFFFFF")
        };
    }

    /// <summary>
    /// Computes W3C WCAG 2.1 relative luminance in [0.0, 1.0] for an #RRGGBB hex color.
    /// </summary>
    public static double ComputeRelativeLuminance(string hexColor)
    {
        var (r, g, b) = ParseHexRgb(hexColor);
        return 0.2126 * LinearizeChannel(r / 255.0)
             + 0.7152 * LinearizeChannel(g / 255.0)
             + 0.0722 * LinearizeChannel(b / 255.0);
    }

    /// <summary>
    /// Computes W3C WCAG 2.1 contrast ratio in [1.0, 21.0] between two #RRGGBB hex colors.
    /// </summary>
    public static double ComputeContrastRatio(string foregroundHex, string backgroundHex)
    {
        double l1 = ComputeRelativeLuminance(foregroundHex);
        double l2 = ComputeRelativeLuminance(backgroundHex);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double LinearizeChannel(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static (byte R, byte G, byte B) ParseHexRgb(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            throw new ArgumentException("Hex color must not be empty.", nameof(hex));

        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8)
            clean = clean[2..]; // strip alpha if #AARRGGBB
        if (clean.Length != 6)
            throw new FormatException($"Expected #RRGGBB color, got '{hex}'.");

        byte r = byte.Parse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte g = byte.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte b = byte.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (r, g, b);
    }
}
