using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using HUDMind.Core.Models;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace HUDMind.App.Services;

/// <summary>
/// Central WCAG 2.1 AA/AAA visual accessibility &amp; screen-reader coordinator for WPF.
/// Switches dynamic color palettes (Modern Dark AA, High Contrast Dark AAA, High Contrast Light AAA),
/// applies 100%–150% layout zoom cleanly with zero restart, respects Windows System High Contrast,
/// and dispatches UI Automation <c>LiveRegionChanged</c> announcements for Narrator/NVDA/JAWS.
/// </summary>
public static class AppAccessibilityService
{
    public sealed record ThemePalette(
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
                AccentRed: "#FF6B6B",
                NavActiveStart: "#1F1F00",
                NavActiveEnd: "#0A0A0A",
                NavActiveFg: "#FFE600",
                PrimaryBtnBg: "#FFE600",
                PrimaryBtnFg: "#000000"),

            "high_contrast_light" => new ThemePalette(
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
                AccentGreen: "#047857",
                AccentAmber: "#B45309",
                AccentRed: "#B91C1C",
                NavActiveStart: "#DBEAFE",
                NavActiveEnd: "#EFF6FF",
                NavActiveFg: "#003399",
                PrimaryBtnBg: "#0044CC",
                PrimaryBtnFg: "#FFFFFF"),

            // Refined Modern Tactical Dark — WCAG 2.1 AA compliant (>= 8:1 muted text, >= 16:1 primary text)
            _ => new ThemePalette(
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
                AccentBlueDeep: "#0284C7",
                AccentGreen: "#10B981",
                AccentAmber: "#F59E0B",
                AccentRed: "#F87171",
                NavActiveStart: "#0E3245",
                NavActiveEnd: "#0C1A29",
                NavActiveFg: "#F0F9FF",
                PrimaryBtnBg: "#0284C7",
                PrimaryBtnFg: "#FFFFFF")
        };
    }

    public static void ApplyTheme(string? themeMode)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        bool sysHc = false;
        try { sysHc = SystemParameters.HighContrast; } catch { }

        var p = GetPalette(themeMode, sysHc);
        var res = app.Resources;

        res["BgRoot"] = FrozenBrush(p.BgRoot);
        res["BgSidebar"] = FrozenBrush(p.BgSidebar);
        res["BgCard"] = FrozenBrush(p.BgCard);
        res["BgWell"] = FrozenBrush(p.BgWell);
        res["BgInput"] = FrozenBrush(p.BgInput);
        res["BgHover"] = FrozenBrush(p.BgHover);
        res["BorderDark"] = FrozenBrush(p.BorderDark);
        res["BorderAccent"] = FrozenBrush(p.BorderAccent);
        res["FocusRingBrush"] = FrozenBrush(p.FocusRing);
        res["FgText"] = FrozenBrush(p.FgText);
        res["FgMuted"] = FrozenBrush(p.FgMuted);
        res["AccentBlue"] = FrozenBrush(p.AccentBlue);
        res["AccentBlueDeep"] = FrozenBrush(p.AccentBlueDeep);
        res["AccentGreen"] = FrozenBrush(p.AccentGreen);
        res["AccentAmber"] = FrozenBrush(p.AccentAmber);
        res["AccentRed"] = FrozenBrush(p.AccentRed);
        res["NavActiveFg"] = FrozenBrush(p.NavActiveFg);
        res["PrimaryBtnBg"] = FrozenBrush(p.PrimaryBtnBg);
        res["PrimaryBtnFg"] = FrozenBrush(p.PrimaryBtnFg);

        var navGrad = new LinearGradientBrush(
            (MediaColor)MediaColorConverter.ConvertFromString(p.NavActiveStart),
            (MediaColor)MediaColorConverter.ConvertFromString(p.NavActiveEnd),
            new System.Windows.Point(0, 0.5),
            new System.Windows.Point(1, 0.5));
        navGrad.Freeze();
        res["NavActiveBg"] = navGrad;

        var cardGrad = new LinearGradientBrush(
            (MediaColor)MediaColorConverter.ConvertFromString(p.BgCard),
            (MediaColor)MediaColorConverter.ConvertFromString(p.BgSidebar),
            new System.Windows.Point(0, 0),
            new System.Windows.Point(1, 1));
        cardGrad.Freeze();
        res["FeaturedCardBg"] = cardGrad;
    }

    public static void ApplyScale(FrameworkElement? target, double scale)
    {
        if (target is null) return;
        double clamped = Math.Clamp(scale <= 0 ? 1.0 : scale, 1.0, 1.5);
        if (Math.Abs(clamped - 1.0) < 0.01)
        {
            target.LayoutTransform = Transform.Identity;
        }
        else
        {
            var tf = new ScaleTransform(clamped, clamped);
            tf.Freeze();
            target.LayoutTransform = tf;
        }
    }

    /// <summary>
    /// Raises a WPF UI Automation <c>LiveRegionChanged</c> notification so Windows Narrator,
    /// NVDA, and JAWS announce status updates immediately to blind and low-vision users.
    /// </summary>
    public static void AnnounceToScreenReader(System.Windows.Controls.TextBlock? liveRegion, string message)
    {
        if (liveRegion is null || string.IsNullOrWhiteSpace(message))
            return;
        try
        {
            liveRegion.Text = message.Trim();
            AutomationProperties.SetName(liveRegion, message.Trim());
            var peer = UIElementAutomationPeer.FromElement(liveRegion) ?? UIElementAutomationPeer.CreatePeerForElement(liveRegion);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        catch { }
    }

    private static SolidColorBrush FrozenBrush(string hex)
    {
        var b = new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
