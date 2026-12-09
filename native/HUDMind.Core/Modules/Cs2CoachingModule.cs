using HUDMind.Core.Analytics;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Modules;

/// <summary>
/// Modular Pro Coaching cartridge for Counter-Strike 2:
/// Loop 1 (Valve GSI MR12 economy + 40s C4 timer HUD widgets),
/// Loop 2 (Death-Cam pre-death clip micro-review <c>t-6.0s -> t-0.8s</c>),
/// Loop 3 (Passive Source 2 <c>.dem</c> header parser + optional <c>demoinfocs</c> sidecar enrichment).
/// </summary>
public sealed class Cs2CoachingModule : IGameCoachingModule
{
    public string GameId => "cs2";
    public string DisplayName => "Counter-Strike 2";

    public Cs2SessionAnalyzer Analyzer { get; } = new();

    public void Reset() => Analyzer.Reset();

    public void ObserveTelemetry(string rawTelemetry, TacticalEvaluation evaluation, DateTimeOffset utcNow) =>
        Analyzer.Observe(rawTelemetry, utcNow);

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn) =>
        Analyzer.BuildRuntimeWidgets(config, isEn);

    public string BuildSessionMetricsDigest(bool isEn) =>
        Analyzer.BuildMetricsDigest(isEn);

    public PreEventReviewRequest? TryCreatePreEventReviewRequest(TacticalEvaluation evaluation, bool isEn)
    {
        if (!string.Equals(evaluation.PhaseTag, "DEAD_REVIEW", StringComparison.OrdinalIgnoreCase) ||
            !evaluation.TriggerImmediate)
        {
            return null;
        }

        return new PreEventReviewRequest(
            ReviewTag: "PRE_DEATH_REVIEW",
            PhaseTag: "DEAD_REVIEW",
            OverlayBadge: "DEATH",
            LookbackStartSeconds: 6.0,
            LookbackEndSeconds: 0.8,
            MaxFrames: 5,
            MaxFreshnessMs: 9500.0,
            ExtraMetricsContext: Analyzer.BuildMetricsDigest(isEn));
    }

    public MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow) =>
        Analyzer.BuildMatchAnalytics(matchId, utcNow);

    public string? ResolveDefaultReplayDirectory()
    {
        string prog86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(prog86))
        {
            string replays = Path.Combine(prog86, "Steam", "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "replays");
            if (Directory.Exists(replays)) return replays;

            string csgo = Path.Combine(prog86, "Steam", "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo");
            if (Directory.Exists(csgo)) return csgo;
        }
        return null;
    }

    public bool HasRecentReplayFile(string directory, TimeSpan maxAge) =>
        Cs2DemoParser.HasRecentDemoFile(directory, maxAge);

    public async Task<ReplayAnalysisResult?> TryAnalyzeLatestReplayAsync(
        string directory,
        TimeSpan maxAge,
        bool isEn,
        IExternalReplaySidecar? externalSidecar = null,
        CancellationToken ct = default)
    {
        if (!Cs2DemoParser.TryFindLatestRecentDemo(directory, maxAge, out var demo, out var path) || demo is null)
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
            ["demo_ticks"] = demo.PlaybackTicks,
            ["demo_duration_sec"] = demo.PlaybackTimeSeconds
        };
        if (sidecarMetrics is not null)
        {
            foreach (var (k, v) in sidecarMetrics)
                metrics[k] = v;
        }

        return new ReplayAnalysisResult(
            GameId: GameId,
            SourceFilePath: path,
            MapName: demo.MapName,
            ModeLabel: "MR12",
            Scoreline: string.Empty,
            DurationSeconds: demo.PlaybackTimeSeconds,
            PromptSummary: demo.FormatForPostMatchPrompt(isEn, sidecarMetrics),
            NumericMetrics: metrics,
            EnrichedByExternalSidecar: sidecarMetrics is { Count: > 0 });
    }
}
