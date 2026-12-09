using System.Globalization;
using System.Text;
using HUDMind.Core.Analytics;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Modules;

/// <summary>
/// Modular Pro Coaching cartridge for Rocket League:
/// Loop 1 (Boost economy &amp; supersonic HUD widgets from passive WebSocket / Local Pixel Vision),
/// Loop 2 (Goal-Replay pre-goal micro-review <c>t-7.5s -> t-1.0s</c>),
/// Loop 3 (Passive UE3 <c>.replay</c> binary header parser + optional <c>rrrocket</c>/Boxcars 3D sidecar enrichment).
/// </summary>
public sealed class RocketLeagueCoachingModule : IGameCoachingModule
{
    public string GameId => "rocket_league";
    public string DisplayName => "Rocket League";

    public RocketLeagueSessionAnalyzer Analyzer { get; } = new();

    public void Reset() => Analyzer.Reset();

    public void ObserveTelemetry(string rawTelemetry, TacticalEvaluation evaluation, DateTimeOffset utcNow) =>
        Analyzer.Observe(rawTelemetry);

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn) =>
        Analyzer.BuildRuntimeWidgets(config, isEn);

    public string BuildSessionMetricsDigest(bool isEn) =>
        Analyzer.BuildMetricsDigest(isEn);

    public PreEventReviewRequest? TryCreatePreEventReviewRequest(TacticalEvaluation evaluation, bool isEn)
    {
        if (!evaluation.TriggerGoalReplayReview)
            return null;

        return new PreEventReviewRequest(
            ReviewTag: "GOAL_REPLAY_REVIEW",
            PhaseTag: "REPLAY_GOAL",
            OverlayBadge: "REPLAY",
            LookbackStartSeconds: 7.5,
            LookbackEndSeconds: 1.0,
            MaxFrames: 5,
            MaxFreshnessMs: 7800.0,
            ExtraMetricsContext: Analyzer.BuildMetricsDigest(isEn));
    }

    public MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow)
    {
        if (!Analyzer.HasTelemetry)
            return null;

        var metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["goals"] = Analyzer.GoalsObserved
        };
        if (Analyzer.TotalBoostSamples > 0)
        {
            metrics["avg_boost_pct"] = Math.Round(Analyzer.AvgBoostPct, 1);
            metrics["zero_boost_pct"] = Math.Round(Analyzer.ZeroBoostPct, 1);
            metrics["low_boost_pct"] = Math.Round(Analyzer.LowBoostPct, 1);
            metrics["supersonic_waste"] = Analyzer.SupersonicWasteCount;
        }

        return new MatchAnalyticsRecord
        {
            MatchId = matchId,
            GameId = GameId,
            RecordedAtUtc = utcNow,
            MapOrMode = string.IsNullOrEmpty(Analyzer.CurrentMode) ? "match" : Analyzer.CurrentMode.ToLowerInvariant(),
            Scoreline = Analyzer.LastScore,
            Metrics = metrics,
            Tags = ["rocket_league"]
        };
    }

    public string? ResolveDefaultReplayDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "My Games", "Rocket League", "TAGame", "Demos");

    public bool HasRecentReplayFile(string directory, TimeSpan maxAge) =>
        RocketLeagueReplayParser.HasRecentReplayFile(directory, maxAge);

    public async Task<ReplayAnalysisResult?> TryAnalyzeLatestReplayAsync(
        string directory,
        TimeSpan maxAge,
        bool isEn,
        IExternalReplaySidecar? externalSidecar = null,
        CancellationToken ct = default)
    {
        if (!RocketLeagueReplayParser.TryFindLatestRecentReplay(directory, maxAge, out var replay, out var path) || replay is null)
            return null;

        IReadOnlyDictionary<string, double>? sidecarMetrics = null;
        if (externalSidecar is not null)
        {
            try
            {
                sidecarMetrics = await externalSidecar.TryAnalyzeReplayAsync(GameId, path, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { sidecarMetrics = null; }
        }

        var metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["goals"] = replay.Goals.Count,
            ["team0_score"] = replay.Team0Score,
            ["team1_score"] = replay.Team1Score,
            ["duration_sec"] = Math.Round(replay.DurationSeconds, 1)
        };
        if (sidecarMetrics is not null)
        {
            foreach (var (k, v) in sidecarMetrics)
                metrics[k] = v;
        }

        var summary = replay.FormatForPostMatchPrompt(isEn);
        if (sidecarMetrics is { Count: > 0 })
        {
            var sb = new StringBuilder(summary);
            sb.Append(" | 3DStream: ");
            int n = 0;
            foreach (var (k, v) in sidecarMetrics.Take(5))
            {
                if (n++ > 0) sb.Append(", ");
                sb.Append($"{k}={v.ToString("0.#", CultureInfo.InvariantCulture)}");
            }
            summary = sb.Length <= 520 ? sb.ToString() : sb.ToString(0, 520);
        }

        string mode = replay.TeamSize is >= 1 and <= 4 ? $"{replay.TeamSize}v{replay.TeamSize}" : "Match";
        return new ReplayAnalysisResult(
            GameId: GameId,
            SourceFilePath: path,
            MapName: replay.MapName,
            ModeLabel: mode,
            Scoreline: $"{replay.Team0Score}-{replay.Team1Score}",
            DurationSeconds: replay.DurationSeconds,
            PromptSummary: summary,
            NumericMetrics: metrics,
            EnrichedByExternalSidecar: sidecarMetrics is { Count: > 0 });
    }
}
