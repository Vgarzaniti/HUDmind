using HUDMind.Core.Analytics;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Modules;

/// <summary>
/// Generic fallback coaching module automatically assigned to ANY game without a dedicated cartridge
/// (Valorant, League of Legends, Dota 2, ROB RUN, custom profiles, or Universal mode).
/// Ensures every game benefits from dynamic HUD status widgets, pre-death micro-reviews,
/// and structured multi-match analytics out of the box.
/// </summary>
public sealed class UniversalCoachingModule : IGameCoachingModule
{
    public const string TelemetryWidgetSource = "telemetry";

    private readonly object _lock = new();
    private string _lastFact = string.Empty;
    private string _lastPhase = string.Empty;
    private int _deathsObserved;
    private int _objectiveWindows;
    private int _tiltStreaks;
    private bool _hasActivity;

    public string GameId { get; }
    public string DisplayName { get; }

    public UniversalCoachingModule(string gameId = "universal", string displayName = "Universal")
    {
        GameId = string.IsNullOrWhiteSpace(gameId) ? "universal" : gameId.Trim().ToLowerInvariant();
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? GameId : displayName.Trim();
    }

    public void Reset()
    {
        lock (_lock)
        {
            _lastFact = string.Empty;
            _lastPhase = string.Empty;
            _deathsObserved = 0;
            _objectiveWindows = 0;
            _tiltStreaks = 0;
            _hasActivity = false;
        }
    }

    public void ObserveTelemetry(string rawTelemetry, TacticalEvaluation evaluation, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(rawTelemetry) && string.IsNullOrWhiteSpace(evaluation.DeterministicFact))
            return;

        lock (_lock)
        {
            _lastPhase = evaluation.PhaseTag ?? string.Empty;
            if (_lastPhase is "MENU" or "LOBBY" or "MATCH_ENDED")
                return;

            _hasActivity = true;
            if (!string.IsNullOrWhiteSpace(evaluation.DeterministicFact))
                _lastFact = evaluation.DeterministicFact.Trim();

            if (string.Equals(_lastPhase, "DEAD_REVIEW", StringComparison.OrdinalIgnoreCase) && evaluation.TriggerImmediate)
                _deathsObserved++;
            if (string.Equals(_lastPhase, "OBJECTIVE_WINDOW", StringComparison.OrdinalIgnoreCase) && evaluation.TriggerImmediate)
                _objectiveWindows++;
            if (evaluation.IsTiltRisk)
                _tiltStreaks++;
        }
    }

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn)
    {
        lock (_lock)
        {
            if (!_hasActivity || string.IsNullOrWhiteSpace(_lastFact) || _lastPhase is "MENU" or "LOBBY" or "MATCH_ENDED")
                return [];

            string accent = _lastPhase switch
            {
                "DEAD_REVIEW" => "#A78BFA",
                "OBJECTIVE_WINDOW" => "#F59E0B",
                "COMBAT" => "#FB7185",
                _ => "#22D3EE"
            };

            return
            [
                new OverlayHudWidget
                {
                    Id = $"live_status_{GameId}",
                    Kind = OverlayWidgetKind.StatusStrip,
                    Title = string.IsNullOrWhiteSpace(_lastPhase) ? DisplayName.ToUpperInvariant() : _lastPhase,
                    Body = _lastFact,
                    AccentHex = accent,
                    Enabled = true,
                    Order = 10,
                    Source = TelemetryWidgetSource
                }
            ];
        }
    }

    public string BuildSessionMetricsDigest(bool isEn)
    {
        lock (_lock)
        {
            if (!_hasActivity)
                return string.Empty;
            return isEn
                ? $"Session telemetry ({DisplayName}): Deaths={_deathsObserved}, Objectives={_objectiveWindows}, LastState={_lastFact}"
                : $"Telemetría sesión ({DisplayName}): Muertes={_deathsObserved}, Objetivos={_objectiveWindows}, ÚltimoEstado={_lastFact}";
        }
    }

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
            MaxFrames: 4,
            MaxFreshnessMs: 9000.0,
            ExtraMetricsContext: BuildSessionMetricsDigest(isEn));
    }

    public MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow)
    {
        lock (_lock)
        {
            if (!_hasActivity)
                return null;

            return new MatchAnalyticsRecord
            {
                MatchId = matchId,
                GameId = GameId,
                RecordedAtUtc = utcNow,
                MapOrMode = DisplayName,
                Metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["deaths"] = _deathsObserved,
                    ["objectives"] = _objectiveWindows,
                    ["tilt_alerts"] = _tiltStreaks
                },
                Tags = [GameId]
            };
        }
    }

    public string? ResolveDefaultReplayDirectory() => null;

    public bool HasRecentReplayFile(string directory, TimeSpan maxAge) => false;

    public Task<ReplayAnalysisResult?> TryAnalyzeLatestReplayAsync(
        string directory,
        TimeSpan maxAge,
        bool isEn,
        IExternalReplaySidecar? externalSidecar = null,
        CancellationToken ct = default) =>
        Task.FromResult<ReplayAnalysisResult?>(null);
}
