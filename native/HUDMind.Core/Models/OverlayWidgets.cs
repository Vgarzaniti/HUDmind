using System.Text.Json.Serialization;

namespace HUDMind.Core.Models;

/// <summary>
/// Modular widget types supported by HUDMind's passive, click-through in-game overlay.
/// Designed so new HUD panels (notes, badges, checklists, status strips, future timers/telemetry)
/// plug into the same 0% GPU rendering pipeline without touching game processes.
/// </summary>
public enum OverlayWidgetKind
{
    PinnedText = 0,
    MetricBadge = 1,
    Checklist = 2,
    StatusStrip = 3
}

/// <summary>
/// Declarative specification for a persistent or runtime HUD widget rendered on the passive overlay
/// and mirrored to the Companion Web HUD (SSE / OBS Browser Source).
/// </summary>
public sealed class OverlayHudWidget
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    [JsonPropertyName("kind")]
    public OverlayWidgetKind Kind { get; set; } = OverlayWidgetKind.PinnedText;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("value_text")]
    public string ValueText { get; set; } = string.Empty;

    [JsonPropertyName("accent_hex")]
    public string AccentHex { get; set; } = "#22D3EE";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = "user";

    public OverlayHudWidget Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Title = Title,
        Body = Body,
        ValueText = ValueText,
        AccentHex = AccentHex,
        Enabled = Enabled,
        Order = Order,
        Source = Source
    };
}
