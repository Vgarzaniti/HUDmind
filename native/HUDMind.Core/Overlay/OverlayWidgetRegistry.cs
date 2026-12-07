using System.Text;
using System.Text.RegularExpressions;
using HUDMind.Core.Models;

namespace HUDMind.Core.Overlay;

/// <summary>
/// Thread-safe, cross-platform controller for modular HUD overlay widgets.
/// Keeps persistent user-defined HUD panels cleanly separated from dynamic runtime widgets
/// pushed by future modules (timers, telemetry, AI-pinned directives, build orders).
/// </summary>
public sealed partial class OverlayWidgetRegistry
{
    public const int MaxVisibleWidgets = 8;
    public const int MaxTitleChars = 48;
    public const int MaxBodyChars = 280;
    public const int MaxValueChars = 32;
    public const string DefaultAccentHex = "#22D3EE";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled)]
    private static partial Regex HexColorRegex();

    private readonly object _lock = new();
    private readonly List<OverlayHudWidget> _userWidgets = [];
    private readonly Dictionary<string, OverlayHudWidget> _runtimeWidgets = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<OverlayHudWidget> SetUserWidgets(IEnumerable<OverlayHudWidget>? widgets)
    {
        lock (_lock)
        {
            _userWidgets.Clear();
            if (widgets is not null)
            {
                int idx = 0;
                foreach (var raw in widgets)
                {
                    var sanitized = SanitizeWidget(raw, defaultSource: "user", fallbackOrder: idx++);
                    if (sanitized is not null)
                        _userWidgets.Add(sanitized);
                    if (_userWidgets.Count >= MaxVisibleWidgets * 2)
                        break;
                }
            }
            return BuildSnapshotLocked();
        }
    }

    public IReadOnlyList<OverlayHudWidget> UpsertRuntimeWidget(OverlayHudWidget widget)
    {
        var sanitized = SanitizeWidget(widget, defaultSource: "runtime", fallbackOrder: 1000);
        lock (_lock)
        {
            if (sanitized is not null)
                _runtimeWidgets[sanitized.Id] = sanitized;
            return BuildSnapshotLocked();
        }
    }

    public IReadOnlyList<OverlayHudWidget> RemoveRuntimeWidget(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Snapshot();

        lock (_lock)
        {
            _runtimeWidgets.Remove(id.Trim());
            return BuildSnapshotLocked();
        }
    }

    public IReadOnlyList<OverlayHudWidget> ClearRuntimeWidgets()
    {
        lock (_lock)
        {
            _runtimeWidgets.Clear();
            return BuildSnapshotLocked();
        }
    }

    public IReadOnlyList<OverlayHudWidget> ReplaceRuntimeWidgetsBySource(string source, IEnumerable<OverlayHudWidget>? widgets)
    {
        var normalizedSource = SanitizeSingleLine(source, 24);
        if (string.IsNullOrEmpty(normalizedSource))
            normalizedSource = "runtime";

        var sanitizedList = new List<OverlayHudWidget>();
        if (widgets is not null)
        {
            int idx = 1000;
            foreach (var raw in widgets)
            {
                var sanitized = SanitizeWidget(raw, defaultSource: normalizedSource, fallbackOrder: idx++);
                if (sanitized is not null)
                {
                    sanitized.Source = normalizedSource;
                    sanitizedList.Add(sanitized);
                }
            }
        }

        lock (_lock)
        {
            var keysToRemove = _runtimeWidgets
                .Where(kv => string.Equals(kv.Value.Source, normalizedSource, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in keysToRemove)
                _runtimeWidgets.Remove(key);

            foreach (var w in sanitizedList)
                _runtimeWidgets[w.Id] = w;

            return BuildSnapshotLocked();
        }
    }

    public IReadOnlyList<OverlayHudWidget> Snapshot()
    {
        lock (_lock)
            return BuildSnapshotLocked();
    }

    public static OverlayHudWidget? SanitizeWidget(
        OverlayHudWidget? raw,
        string defaultSource = "user",
        int fallbackOrder = 0)
    {
        if (raw is null)
            return null;

        string id = SanitizeSingleLine(raw.Id, 32);
        if (string.IsNullOrEmpty(id))
            id = Guid.NewGuid().ToString("N")[..10];

        string title = SanitizeSingleLine(raw.Title, MaxTitleChars);
        string body = SanitizeMultiLine(raw.Body, MaxBodyChars, maxLines: raw.Kind == OverlayWidgetKind.Checklist ? 6 : 4);
        string valueText = SanitizeSingleLine(raw.ValueText, MaxValueChars);

        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body) && string.IsNullOrEmpty(valueText))
            return null;

        string accent = NormalizeAccentHex(raw.AccentHex);
        string source = SanitizeSingleLine(raw.Source, 24);
        if (string.IsNullOrEmpty(source))
            source = defaultSource;

        var kind = Enum.IsDefined(raw.Kind) ? raw.Kind : OverlayWidgetKind.PinnedText;
        int order = raw.Order == 0 ? fallbackOrder : Math.Clamp(raw.Order, -1000, 10000);

        return new OverlayHudWidget
        {
            Id = id,
            Kind = kind,
            Title = title,
            Body = body,
            ValueText = valueText,
            AccentHex = accent,
            Enabled = raw.Enabled,
            Order = order,
            Source = source
        };
    }

    public static string NormalizeAccentHex(string? hex)
    {
        var trimmed = (hex ?? string.Empty).Trim();
        return HexColorRegex().IsMatch(trimmed) ? trimmed.ToUpperInvariant() : DefaultAccentHex;
    }

    private IReadOnlyList<OverlayHudWidget> BuildSnapshotLocked()
    {
        var merged = new List<OverlayHudWidget>(_userWidgets.Count + _runtimeWidgets.Count);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var w in _userWidgets)
        {
            if (w.Enabled && seenIds.Add(w.Id))
                merged.Add(w.Clone());
        }

        foreach (var w in _runtimeWidgets.Values)
        {
            if (w.Enabled && seenIds.Add(w.Id))
                merged.Add(w.Clone());
        }

        merged.Sort((a, b) =>
        {
            int cmp = a.Order.CompareTo(b.Order);
            return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
        });

        if (merged.Count > MaxVisibleWidgets)
            merged.RemoveRange(MaxVisibleWidgets, merged.Count - MaxVisibleWidgets);

        return merged;
    }

    private static string SanitizeSingleLine(string? text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var sb = new StringBuilder(Math.Min(text.Length, maxLen));
        bool lastSpace = false;
        foreach (char c in text.Trim())
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!lastSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
                continue;
            }
            if (char.IsControl(c))
                continue;
            if (c == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else
            {
                lastSpace = false;
            }
            sb.Append(c);
            if (sb.Length >= maxLen)
                break;
        }
        return sb.ToString().Trim();
    }

    private static string SanitizeMultiLine(string? text, int maxLen, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var cleanLines = new List<string>(Math.Min(rawLines.Length, maxLines));
        int totalChars = 0;

        foreach (var rawLine in rawLines)
        {
            if (cleanLines.Count >= maxLines || totalChars >= maxLen)
                break;
            int remaining = maxLen - totalChars - (cleanLines.Count > 0 ? 1 : 0);
            if (remaining <= 0)
                break;
            var clean = SanitizeSingleLine(rawLine, remaining);
            if (string.IsNullOrEmpty(clean))
                continue;
            cleanLines.Add(clean);
            totalChars += clean.Length + (cleanLines.Count > 1 ? 1 : 0);
        }

        return string.Join('\n', cleanLines);
    }
}
