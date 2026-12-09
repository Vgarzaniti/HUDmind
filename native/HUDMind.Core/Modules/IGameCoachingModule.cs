using HUDMind.Core.Analytics;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Modules;

/// <summary>
/// Declarative request emitted by a game coaching module when a high-value dead-time window opens
/// (e.g. Rocket League Goal Replay, CS2 Death Cam, AoE2 Age-Up/Macro Alert) so the orchestrator
/// extracts strictly pre-event frames from <see cref="RecentFrameRingBuffer"/> and runs a single
/// root-cause micro-review without speaking over active gameplay.
/// </summary>
public sealed record PreEventReviewRequest(
    string ReviewTag,
    string PhaseTag,
    string OverlayBadge,
    double LookbackStartSeconds,
    double LookbackEndSeconds,
    int MaxFrames,
    double MaxFreshnessMs,
    string ExtraMetricsContext = ""
);

/// <summary>
/// Unified result produced by built-in binary replay parsers (.replay, .dem, .aoe2record)
/// and optionally enriched by external pro replay sidecar CLIs (rrrocket/Boxcars, demoinfocs, mgz).
/// </summary>
public sealed record ReplayAnalysisResult(
    string GameId,
    string SourceFilePath,
    string MapName,
    string ModeLabel,
    string Scoreline,
    double DurationSeconds,
    string PromptSummary,
    IReadOnlyDictionary<string, double> NumericMetrics,
    bool EnrichedByExternalSidecar = false
);

/// <summary>
/// Optional read-only adapter invoking community replay analysis CLIs (e.g. rrrocket, demoinfocs, mgz)
/// strictly from a trusted local tools folder with CWE-78-safe ArgumentList isolation.
/// </summary>
public interface IExternalReplaySidecar
{
    Task<IReadOnlyDictionary<string, double>?> TryAnalyzeReplayAsync(
        string gameId,
        string replayFilePath,
        CancellationToken ct = default);
}

/// <summary>
/// Optional passive pixel-level HUD analyzer operating directly on captured frame buffers
/// (&lt;1 ms, zero extra screenshot) to extract deterministic metrics (e.g. RL boost gauge) when
/// official WebSocket/GSI telemetry is absent.
/// </summary>
public interface ILocalHudVisionAnalyzer
{
    string AnalyzeBgraFrame(
        string gameId,
        ReadOnlySpan<byte> bgraPixels,
        int width,
        int height,
        int stride);
}

/// <summary>
/// Hexagonal port for a game-specific deep coaching cartridge.
/// Adding a new supported game requires implementing this interface and registering it in
/// <see cref="GameModuleRegistry"/> without modifying orchestrator or UI boilerplate.
/// </summary>
public interface IGameCoachingModule
{
    string GameId { get; }
    string DisplayName { get; }

    void Reset();

    void ObserveTelemetry(
        string rawTelemetry,
        TacticalEvaluation evaluation,
        DateTimeOffset utcNow);

    IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn);

    string BuildSessionMetricsDigest(bool isEn);

    PreEventReviewRequest? TryCreatePreEventReviewRequest(
        TacticalEvaluation evaluation,
        bool isEn);

    MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow);

    string? ResolveDefaultReplayDirectory();

    bool HasRecentReplayFile(string directory, TimeSpan maxAge);

    Task<ReplayAnalysisResult?> TryAnalyzeLatestReplayAsync(
        string directory,
        TimeSpan maxAge,
        bool isEn,
        IExternalReplaySidecar? externalSidecar = null,
        CancellationToken ct = default);
}

/// <summary>
/// Registry of active <see cref="IGameCoachingModule"/> cartridges.
/// Provides O(1) lookup by gameId and safe cloning/factory creation for per-session isolation.
/// </summary>
public sealed class GameModuleRegistry
{
    private readonly Dictionary<string, Func<IGameCoachingModule>> _factories = new(StringComparer.OrdinalIgnoreCase);

    public GameModuleRegistry Register(string gameId, Func<IGameCoachingModule> factory)
    {
        if (!string.IsNullOrWhiteSpace(gameId) && factory is not null)
            _factories[gameId.Trim()] = factory;
        return this;
    }

    public bool HasModule(string? gameId) =>
        !string.IsNullOrWhiteSpace(gameId) && _factories.ContainsKey(gameId.Trim());

    public IGameCoachingModule? CreateForGame(string? gameId, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return new UniversalCoachingModule();
        var cleanId = gameId.Trim();
        return _factories.TryGetValue(cleanId, out var factory)
            ? factory()
            : new UniversalCoachingModule(cleanId, displayName ?? cleanId);
    }

    public IReadOnlyCollection<string> RegisteredGameIds => _factories.Keys;

    public static GameModuleRegistry CreateDefault() =>
        new GameModuleRegistry()
            .Register("rocket_league", static () => new RocketLeagueCoachingModule())
            .Register("cs2", static () => new Cs2CoachingModule())
            .Register("aoe2_de", static () => new Aoe2CoachingModule());
}
