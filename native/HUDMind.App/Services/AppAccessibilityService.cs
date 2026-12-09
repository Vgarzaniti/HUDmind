using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using HUDMind.Core.Accessibility;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace HUDMind.App.Services;

/// <summary>
/// Central WCAG 2.1 AA/AAA visual accessibility &amp; screen-reader coordinator for WPF.
/// Switches dynamic color palettes from <see cref="AccessibilityThemeCatalog"/>,
/// applies 100%–150% layout zoom cleanly with zero restart, respects Windows System High Contrast,
/// and dispatches UI Automation <c>LiveRegionChanged</c> announcements for Narrator/NVDA/JAWS.
/// </summary>
public static class AppAccessibilityService
{
    public static AccessibilityThemeCatalog.ThemePalette GetPalette(string? themeMode, bool systemHighContrast = false) =>
        AccessibilityThemeCatalog.GetPalette(themeMode, systemHighContrast);

    public static void ApplyTheme(string? themeMode)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        bool sysHc = false;
        try { sysHc = SystemParameters.HighContrast; } catch { }

        var p = AccessibilityThemeCatalog.GetPalette(themeMode, sysHc);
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
