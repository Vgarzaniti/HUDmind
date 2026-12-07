using HUDMind.Core.Analytics;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Modules;

/// <summary>
/// Modular Pro Coaching cartridge for Age of Empires II: Definitive Edition:
/// Loop 1 (Live Build-Order Checklist + Housed / Idle Villager / Resource Float HUD widgets),
/// Loop 2 (Age-Up &amp; Macro-Float micro-review using pre-event macro frames),
/// Loop 3 (Passive zlib/deflate <c>.aoe2record</c> header parser + optional <c>mgz</c> sidecar enrichment).
/// </summary>
public sealed class Aoe2CoachingModule : IGameCoachingModule
{
    public string GameId => "aoe2_de";
    public string DisplayName => "Age of Empires II: DE";

    public Aoe2SessionAnalyzer Analyzer { get; } = new();

    public void Reset() => Analyzer.Reset();

    public void ObserveTelemetry(string rawTelemetry, TacticalEvaluation evaluation, DateTimeOffset utcNow) =>
        Analyzer.Observe(rawTelemetry);

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn) =>
        Analyzer.BuildRuntimeWidgets(config, isEn);

    public string BuildSessionMetricsDigest(bool isEn) =>
        Analyzer.BuildMetricsDigest(isEn);

    public PreEventReviewRequest? TryCreatePreEventReviewRequest(TacticalEvaluation evaluation, bool isEn)
    {
        var milestone = Analyzer.ConsumePendingMilestone();
        if (string.IsNullOrEmpty(milestone))
            return null;

        return new PreEventReviewRequest(
            ReviewTag: $"AOE2_MACRO_REVIEW:{milestone}",
            PhaseTag: "OBJECTIVE_WINDOW",
            OverlayBadge: "MACRO",
            LookbackStartSeconds: 12.0,
            LookbackEndSeconds: 0.5,
            MaxFrames: 4,
            MaxFreshnessMs: 8500.0,
            ExtraMetricsContext: Analyzer.BuildMetricsDigest(isEn));
    }

    public MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow) =>
        Analyzer.BuildMatchAnalytics(matchId, utcNow);

    public string? ResolveDefaultReplayDirectory() =>
        Aoe2ReplayParser.FindDefaultSavegameDirectory();

    public bool HasRecentReplayFile(string directory, TimeSpan maxAge) =>
        Aoe2ReplayParser.HasRecentRecordFile(directory, maxAge);

    public async Task<ReplayAnalysisResult?> TryAnalyzeLatestReplayAsync(
        string directory,
        TimeSpan maxAge,
        bool isEn,
        IExternalReplaySidecar? externalSidecar = null,
        CancellationToken ct = default)
    {
        if (!Aoe2ReplayParser.TryFindLatestRecentRecord(directory, maxAge, out var rec, out var path) || rec is null)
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
            ["aoe2_record_kb"] = Math.Round(rec.TotalFileBytes / 1024.0, 1)
        };
        if (sidecarMetrics is not null)
        {
            foreach (var (k, v) in sidecarMetrics)
                metrics[k] = v;
        }

        return new ReplayAnalysisResult(
            GameId: GameId,
            SourceFilePath: path,
            MapName: rec.MapOrScenarioHint,
            ModeLabel: rec.VersionString,
            Scoreline: string.Empty,
            DurationSeconds: 0.0,
            PromptSummary: rec.FormatForPostMatchPrompt(isEn, sidecarMetrics),
            NumericMetrics: metrics,
            EnrichedByExternalSidecar: sidecarMetrics is { Count: > 0 });
    }
}
