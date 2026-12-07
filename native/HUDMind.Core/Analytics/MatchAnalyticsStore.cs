using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HUDMind.Core.Analytics;

/// <summary>
/// Structured numeric KPI snapshot recorded for a single match across any game module.
/// Stored locally in <c>logs/analytics_history.json</c> (up to 200 matches per game) to compute
/// real multi-session statistical trends (Last 5 vs Previous 15 matches).
/// </summary>
public sealed class MatchAnalyticsRecord
{
    [JsonPropertyName("match_id")]
    public string MatchId { get; set; } = string.Empty;

    [JsonPropertyName("game_id")]
    public string GameId { get; set; } = string.Empty;

    [JsonPropertyName("recorded_at_utc")]
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("map_or_mode")]
    public string MapOrMode { get; set; } = string.Empty;

    [JsonPropertyName("scoreline")]
    public string Scoreline { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("metrics")]
    public Dictionary<string, double> Metrics { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];
}

public sealed record MetricTrendDelta(
    string MetricKey,
    double RecentAverage,
    double BaselineAverage,
    double Delta,
    int RecentSampleCount,
    int BaselineSampleCount
);

public sealed record GameTrendReport(
    string GameId,
    int TotalMatches,
    IReadOnlyList<MetricTrendDelta> Trends,
    string TopMapOrMode
);

/// <summary>
/// Persistent, atomic, symlink-safe multi-match structured analytics store (zero NuGet).
/// Tracks up to 200 structured matches per game and computes rolling statistical deltas
/// (Last 5 vs Previous 15 matches) for prompts, post-match reviews, and the History dashboard.
/// </summary>
public sealed class MatchAnalyticsStore
{
    public const int MaxMatchesPerGame = 200;
    private const long MaxStoreBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _filePath;
    private Dictionary<string, List<MatchAnalyticsRecord>> _byGame = new(StringComparer.OrdinalIgnoreCase);

    public MatchAnalyticsStore(string filePath)
    {
        _filePath = filePath;
        LoadLocked();
    }

    public void RecordMatch(MatchAnalyticsRecord? record)
    {
        if (record is null || string.IsNullOrWhiteSpace(record.GameId))
            return;

        lock (_lock)
        {
            var gameKey = record.GameId.Trim().ToLowerInvariant();
            if (!_byGame.TryGetValue(gameKey, out var list))
            {
                list = [];
                _byGame[gameKey] = list;
            }

            if (string.IsNullOrWhiteSpace(record.MatchId))
                record.MatchId = Guid.NewGuid().ToString("N")[..12];

            int existingIdx = list.FindIndex(m => string.Equals(m.MatchId, record.MatchId, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                // Merge replay KPIs into existing live-session match record seamlessly
                var existing = list[existingIdx];
                if (!string.IsNullOrWhiteSpace(record.MapOrMode)) existing.MapOrMode = record.MapOrMode;
                if (!string.IsNullOrWhiteSpace(record.Scoreline)) existing.Scoreline = record.Scoreline;
                if (record.DurationSeconds > existing.DurationSeconds) existing.DurationSeconds = record.DurationSeconds;
                foreach (var (k, v) in record.Metrics)
                    existing.Metrics[k] = v;
                foreach (var t in record.Tags)
                {
                    if (!existing.Tags.Contains(t, StringComparer.OrdinalIgnoreCase))
                        existing.Tags.Add(t);
                }
            }
            else
            {
                list.Add(record);
                if (list.Count > MaxMatchesPerGame)
                    list.RemoveRange(0, list.Count - MaxMatchesPerGame);
            }

            SaveAtomicLocked();
        }
    }

    public IReadOnlyList<MatchAnalyticsRecord> GetMatches(string gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return [];

        lock (_lock)
        {
            return _byGame.TryGetValue(gameId.Trim(), out var list) ? [.. list] : [];
        }
    }

    public GameTrendReport BuildTrendReport(string gameId, int recentWindow = 5, int baselineWindow = 15)
    {
        var matches = GetMatches(gameId);
        if (matches.Count == 0)
            return new GameTrendReport(gameId, 0, [], string.Empty);

        int rWin = Math.Clamp(recentWindow, 1, 20);
        int bWin = Math.Clamp(baselineWindow, 1, 50);

        var recent = matches.TakeLast(rWin).ToList();
        var baselinePool = matches.Count > rWin
            ? matches.Take(matches.Count - rWin).TakeLast(bWin).ToList()
            : [];

        var allKeys = recent
            .SelectMany(m => m.Metrics.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var trends = new List<MetricTrendDelta>(allKeys.Count);
        foreach (var key in allKeys)
        {
            var rVals = recent
                .Where(m => m.Metrics.TryGetValue(key, out double v) && double.IsFinite(v))
                .Select(m => m.Metrics[key])
                .ToList();
            if (rVals.Count == 0) continue;

            double rAvg = rVals.Average();
            var bVals = baselinePool
                .Where(m => m.Metrics.TryGetValue(key, out double v) && double.IsFinite(v))
                .Select(m => m.Metrics[key])
                .ToList();
            double bAvg = bVals.Count > 0 ? bVals.Average() : rAvg;
            trends.Add(new MetricTrendDelta(key, rAvg, bAvg, rAvg - bAvg, rVals.Count, bVals.Count));
        }

        var topMap = matches
            .Where(m => !string.IsNullOrWhiteSpace(m.MapOrMode))
            .GroupBy(m => m.MapOrMode.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? string.Empty;

        return new GameTrendReport(gameId, matches.Count, trends, topMap);
    }

    public string FormatTrendPromptSummary(string gameId, bool isEn, int maxChars = 320)
    {
        var report = BuildTrendReport(gameId);
        if (report.TotalMatches == 0 || report.Trends.Count == 0)
            return string.Empty;

        var sb = new StringBuilder(256);
        sb.Append(isEn
            ? $"Multi-match trends ({report.TotalMatches} matches): "
            : $"Tendencia multi-partida ({report.TotalMatches} partidas): ");

        int added = 0;
        foreach (var t in report.Trends.Take(5))
        {
            if (added > 0) sb.Append("; ");
            string label = FormatMetricLabel(t.MetricKey, isEn);
            string deltaStr = t.BaselineSampleCount > 0 && Math.Abs(t.Delta) >= 0.5
                ? $" ({(t.Delta > 0 ? "+" : "")}{t.Delta.ToString("0.#", CultureInfo.InvariantCulture)} vs prev)"
                : string.Empty;
            sb.Append($"{label}={t.RecentAverage.ToString("0.#", CultureInfo.InvariantCulture)}{deltaStr}");
            added++;
        }

        var text = sb.ToString();
        return text.Length <= maxChars ? text : text[..maxChars];
    }

    public string FormatForDashboardUi(string gameId, bool isEn)
    {
        var report = BuildTrendReport(gameId);
        if (report.TotalMatches == 0)
        {
            return isEn
                ? "No structured match analytics recorded yet for this game."
                : "Todavía no hay métricas estructuradas registradas para este juego.";
        }

        var sb = new StringBuilder(384);
        sb.AppendLine(isEn
            ? $"📈 Multi-Match Analytics ({report.TotalMatches} matches tracked · Top map/mode: {(string.IsNullOrEmpty(report.TopMapOrMode) ? "—" : report.TopMapOrMode)})"
            : $"📈 Analítica Multi-Partida ({report.TotalMatches} partidas registradas · Mapa/modo frecuente: {(string.IsNullOrEmpty(report.TopMapOrMode) ? "—" : report.TopMapOrMode)})");

        foreach (var t in report.Trends.Take(6))
        {
            string label = FormatMetricLabel(t.MetricKey, isEn);
            string cmp = t.BaselineSampleCount > 0
                ? $"  [prev: {t.BaselineAverage.ToString("0.#", CultureInfo.InvariantCulture)} | Δ {(t.Delta >= 0 ? "+" : "")}{t.Delta.ToString("0.#", CultureInfo.InvariantCulture)}]"
                : string.Empty;
            sb.AppendLine($"• {label}: {t.RecentAverage.ToString("0.#", CultureInfo.InvariantCulture)}{cmp}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatMetricLabel(string key, bool isEn) =>
        key.ToLowerInvariant() switch
        {
            "avg_boost_pct" => isEn ? "AvgBoost%" : "BoostProm%",
            "zero_boost_pct" => isEn ? "ZeroBoost%" : "Tiempo0Boost%",
            "low_boost_pct" => isEn ? "LowBoost%" : "BoostBajo%",
            "supersonic_waste" => isEn ? "SupersonicWaste" : "DespSupersonic",
            "goals" => isEn ? "Goals" : "Goles",
            "cs2_deaths" => isEn ? "Deaths" : "Muertes",
            "cs2_eco_errors" => isEn ? "Eco/ArmorErrors" : "ErroresEco/Chaleco",
            "cs2_c4_plants" => isEn ? "C4Plants" : "PlantadosC4",
            "aoe2_float_alerts" => isEn ? "ResourceFloats" : "FlotacionRec",
            "aoe2_housed_alerts" => isEn ? "HousedAlerts" : "AlertasHoused",
            "aoe2_idle_alerts" => isEn ? "IdleVillAlerts" : "AldeanosInact",
            _ => key
        };

    private void LoadLocked()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath))
                return;
            var fi = new FileInfo(_filePath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length > MaxStoreBytes)
                return;

            var json = File.ReadAllText(_filePath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, List<MatchAnalyticsRecord>>>(json, JsonOpts);
            if (parsed is not null)
                _byGame = new Dictionary<string, List<MatchAnalyticsRecord>>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            _byGame = new Dictionary<string, List<MatchAnalyticsRecord>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveAtomicLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(_filePath) && (File.GetAttributes(_filePath) & FileAttributes.ReparsePoint) != 0)
                return;

            var tmpPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(_byGame, JsonOpts), Encoding.UTF8);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        catch
        {
            // Non-fatal persistence failure must never interrupt live coaching.
        }
    }
}
