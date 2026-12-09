using HUDMind.Core.AI;
using HUDMind.Core.Analytics;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using HUDMind.Core.Modules;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.Engine;

public readonly record struct ProfileSwitchOutcome(
    bool GameInForeground,
    bool Switched,
    GameProfile? PreviousProfile,
    GameProfile? CurrentProfile,
    string ForegroundExecutable
);

/// <summary>
/// Unified match-session state coordinator shared across all <see cref="ICoachEngine"/>
/// implementations (Classic Multi-IA &amp; Live WebSocket). Centralizes epoch fencing,
/// cross-game state isolation, RAM motion ring buffer, tactical tilt tracking,
/// black-screen diagnostics, and clean post-match snapshot flushing.
/// </summary>
public sealed class MatchSessionCoordinator
{
    private readonly List<GameProfile> _profiles;
    private readonly IForegroundWindowDetector _windowDetector;
    private readonly IScreenCaptureService _capture;
    private readonly IOverlayOutputService _overlay;
    private readonly Action<string>? _onLog;
    private readonly Action<MatchSessionSnapshot>? _onMatchCompleted;
    private readonly Action<string, string>? _onLeakDetected;
    private readonly Action<IReadOnlyList<OverlayHudWidget>>? _onRuntimeWidgetsUpdated;
    private readonly Action<MatchAnalyticsRecord>? _onMatchAnalyticsRecorded;
    private readonly Func<GameProfile, AssembledCoachContext>? _resolveContextForProfile;
    private readonly GameModuleRegistry _moduleRegistry;
    private readonly string? _forcedGameId;
    private readonly bool _testMode;

    private volatile GameProfile? _activeProfile;
    private volatile IGameCoachingModule? _activeModule;
    private PreEventReviewRequest? _pendingPreEventReview;
    private readonly object _preEventLock = new();
    private long _profileEpoch;
    private string _lastRuntimeWidgetSignature = string.Empty;

    public InterventionMemory Memory { get; } = new(maxItems: 12, ttlSeconds: 75.0);
    public RecentFrameRingBuffer FrameRingBuffer { get; private set; } = new(maxFrames: 24, minSpacingMs: 95.0, macroMaxFrames: 25, macroMinSpacingMs: 900.0);
    public TacticalSignalTracker TacticalTracker { get; } = new();
    public BlackScreenDiagnostic BlackScreenDiagnostic { get; } = new();
    public IGameCoachingModule? ActiveModule => _activeModule;
    public RocketLeagueSessionAnalyzer RocketLeagueAnalyzer =>
        (_activeModule as RocketLeagueCoachingModule)?.Analyzer ?? _fallbackRlAnalyzer;
    private readonly RocketLeagueSessionAnalyzer _fallbackRlAnalyzer = new();

    public GameProfile? ActiveProfile => _activeProfile;
    public long CurrentEpoch => Volatile.Read(ref _profileEpoch);

    public MatchSessionCoordinator(
        List<GameProfile> profiles,
        IForegroundWindowDetector windowDetector,
        IScreenCaptureService capture,
        IOverlayOutputService overlay,
        bool testMode,
        string? forcedGameId = null,
        Action<string>? onLog = null,
        Action<MatchSessionSnapshot>? onMatchCompleted = null,
        Func<GameProfile, AssembledCoachContext>? resolveContextForProfile = null,
        Action<string, string>? onLeakDetected = null,
        Action<IReadOnlyList<OverlayHudWidget>>? onRuntimeWidgetsUpdated = null,
        GameModuleRegistry? moduleRegistry = null,
        Action<MatchAnalyticsRecord>? onMatchAnalyticsRecorded = null)
    {
        _profiles = profiles;
        _windowDetector = windowDetector;
        _capture = capture;
        _overlay = overlay;
        _testMode = testMode;
        _forcedGameId = forcedGameId;
        _onLog = onLog;
        _onMatchCompleted = onMatchCompleted;
        _resolveContextForProfile = resolveContextForProfile;
        _onLeakDetected = onLeakDetected;
        _onRuntimeWidgetsUpdated = onRuntimeWidgetsUpdated;
        _moduleRegistry = moduleRegistry ?? GameModuleRegistry.CreateDefault();
        _onMatchAnalyticsRecorded = onMatchAnalyticsRecorded;
    }

    public GameProfile? ResolveForcedOrDefaultProfile() =>
        _profiles.FirstOrDefault(p => string.Equals(p.Manifest.GameId, _forcedGameId, StringComparison.OrdinalIgnoreCase))
        ?? _profiles.FirstOrDefault();

    public GameProfile? InitializeOnStart(UserConfig config, bool predetectInNonTestMode)
    {
        config.RuntimeTiltRisk = false;
        Memory.Clear(clearMatchLog: true);
        FrameRingBuffer = config.EnableGpuAcceleration
            ? new RecentFrameRingBuffer(maxFrames: 48, minSpacingMs: 55.0, macroMaxFrames: 45, macroMinSpacingMs: 700.0)
            : new RecentFrameRingBuffer(maxFrames: 24, minSpacingMs: 95.0, macroMaxFrames: 25, macroMinSpacingMs: 900.0);
        TacticalTracker.Reset();
        BlackScreenDiagnostic.Reset();
        _fallbackRlAnalyzer.Reset();
        ClearPendingPreEventReview();
        EmitRuntimeWidgetsIfChanged([], force: true);

        if (_testMode)
            _activeProfile = ResolveForcedOrDefaultProfile();
        else if (predetectInNonTestMode)
            _activeProfile = GameProfile.MatchForegroundProfile(_profiles, _windowDetector.GetForegroundExecutable(), _forcedGameId);
        else
            _activeProfile = null;

        ActivateModuleForProfile(_activeProfile);

        if (_activeProfile is not null)
        {
            TacticalTracker.Reset(_activeProfile.Manifest.GameId);
            if (_resolveContextForProfile is not null)
                CoachContextAssembler.ApplyToConfig(config, _resolveContextForProfile(_activeProfile));
        }

        return _activeProfile;
    }

    public ProfileSwitchOutcome SyncForegroundProfile(UserConfig config, string overlayBannerText)
    {
        var fg = _windowDetector.GetForegroundExecutable() ?? string.Empty;
        var matched = GameProfile.MatchForegroundProfile(_profiles, fg, _forcedGameId);
        if (matched is null)
            return new ProfileSwitchOutcome(false, false, _activeProfile, _activeProfile, fg);

        var prev = _activeProfile;
        if (ReferenceEquals(matched, prev))
            return new ProfileSwitchOutcome(true, false, prev, prev, fg);

        if (prev is not null)
        {
            FlushMatchSnapshot(resetMatchLog: true, config);
            _overlay.ClearHistory();
        }

        Interlocked.Increment(ref _profileEpoch);
        config.RuntimeTiltRisk = false;
        Memory.Clear(clearMatchLog: true);
        FrameRingBuffer.Clear();
        TacticalTracker.Reset(matched.Manifest.GameId);
        BlackScreenDiagnostic.Reset();
        _fallbackRlAnalyzer.Reset();
        ClearPendingPreEventReview();
        ActivateModuleForProfile(matched);
        EmitRuntimeWidgetsIfChanged([], force: true);

        if (_resolveContextForProfile is not null)
            CoachContextAssembler.ApplyToConfig(config, _resolveContextForProfile(matched));

        _activeProfile = matched;
        _onLog?.Invoke($"Juego detectado automáticamente: {matched.Manifest.DisplayName} ({fg})");
        if (config.IsAnyOverlayEnabled)
            _overlay.ShowMessage(new OverlayCalloutMessage(overlayBannerText, UrgencyLevel.Low, matched.Manifest.DisplayName, 3.0, OverlayEntryKind.Status, "HUD"));

        return new ProfileSwitchOutcome(true, true, prev, matched, fg);
    }

    public void ObserveCaptureHealth(UserConfig config) =>
        BlackScreenDiagnostic.Observe(_capture, _activeProfile, _testMode, _onLog, _overlay, config.IsAnyOverlayEnabled);

    public TacticalEvaluation EvaluateTacticalSignal(string rawTelemetry, GameProfile? profile, UserConfig config, bool isEn)
    {
        var tactical = TacticalSignalEvaluator.Evaluate(rawTelemetry, profile, TacticalTracker, isEn);
        config.RuntimeTiltRisk = tactical.IsTiltRisk;
        if (!string.IsNullOrWhiteSpace(tactical.DeterministicFact))
            Memory.UpdateMatchAnchor(tactical.DeterministicFact);

        var mod = EnsureModuleMatchesProfile(profile);
        if (mod is not null)
        {
            mod.ObserveTelemetry(rawTelemetry, tactical, DateTimeOffset.UtcNow);
            EmitRuntimeWidgetsIfChanged(mod.BuildRuntimeWidgets(config, isEn));
            var reviewReq = mod.TryCreatePreEventReviewRequest(tactical, isEn);
            if (reviewReq is not null)
            {
                lock (_preEventLock)
                    _pendingPreEventReview = reviewReq;
            }
        }

        if (!string.IsNullOrWhiteSpace(tactical.LeakCategoryKey) && _onLeakDetected is not null)
        {
            var gId = profile?.Manifest.GameId ?? "universal";
            try { _onLeakDetected(gId, tactical.LeakCategoryKey); } catch { }
        }

        if (config.IsAnyOverlayEnabled)
        {
            var title = profile?.Manifest.DisplayName ?? "HUDMind";
            if (!string.IsNullOrWhiteSpace(tactical.BriefingNote))
            {
                _overlay.ShowMessage(new OverlayCalloutMessage(
                    tactical.BriefingNote,
                    UrgencyLevel.Low,
                    title,
                    5.5,
                    OverlayEntryKind.Status,
                    "BRIEF"));
            }

            if (!string.IsNullOrWhiteSpace(tactical.InstantLocalAlert))
            {
                _overlay.ShowMessage(new OverlayCalloutMessage(
                    tactical.InstantLocalAlert,
                    tactical.InstantAlertUrgency,
                    title,
                    4.2,
                    OverlayEntryKind.CoachFinal,
                    "TACTIC"));
            }
        }

        if (tactical.MatchEnded)
            FlushMatchSnapshot(resetMatchLog: true, config);
        return tactical;
    }

    public (string GameName, string Digest, int Count) GetMatchSessionDigest(bool isEn = false)
    {
        var (gameName, digest, count) = Memory.BuildMatchReviewDigest(isEn: isEn);
        var enriched = AppendTelemetryMetricsToDigest(digest, isEn);
        return (gameName, enriched, count);
    }

    public MatchSessionSnapshot? CaptureMatchSnapshot(bool isEn = false)
    {
        var snap = Memory.BuildSessionSnapshot(isEn);
        if (snap is null)
            return null;
        var enriched = AppendTelemetryMetricsToDigest(snap.Digest, isEn);
        return ReferenceEquals(enriched, snap.Digest) ? snap : snap with { Digest = enriched };
    }

    public void FlushMatchSnapshot(bool resetMatchLog, UserConfig config)
    {
        bool isEn = CoachingPersonaBuilder.IsEnglish(config, preferTextLang: true);
        var snap = CaptureMatchSnapshot(isEn);
        if (snap is not null && snap.InterventionsCount > 0)
        {
            try { _onMatchCompleted?.Invoke(snap); } catch { }
        }

        var mod = _activeModule;
        if (mod is not null && _onMatchAnalyticsRecorded is not null)
        {
            var matchId = snap?.MatchId ?? Guid.NewGuid().ToString("N")[..12];
            var analytics = mod.BuildMatchAnalytics(matchId, DateTimeOffset.UtcNow);
            if (analytics is not null)
            {
                try { _onMatchAnalyticsRecorded(analytics); } catch { }
            }
        }

        if (resetMatchLog)
        {
            Memory.Clear(clearMatchLog: true);
            mod?.Reset();
            ClearPendingPreEventReview();
            EmitRuntimeWidgetsIfChanged([], force: true);
        }
    }

    public void OnStop(bool clearRingBuffer = true)
    {
        if (clearRingBuffer)
            FrameRingBuffer.Clear();
        _activeModule?.Reset();
        ClearPendingPreEventReview();
        EmitRuntimeWidgetsIfChanged([], force: true);
        _overlay.ClearHistory();
    }

    public PreEventReviewRequest? ConsumePendingPreEventReview()
    {
        lock (_preEventLock)
        {
            var req = _pendingPreEventReview;
            _pendingPreEventReview = null;
            return req;
        }
    }

    public void ClearPendingPreEventReview()
    {
        lock (_preEventLock)
            _pendingPreEventReview = null;
    }

    private void ActivateModuleForProfile(GameProfile? profile)
    {
        _activeModule = profile is not null
            ? _moduleRegistry.CreateForGame(profile.Manifest.GameId, profile.Manifest.DisplayName)
            : null;
    }

    private IGameCoachingModule? EnsureModuleMatchesProfile(GameProfile? profile)
    {
        if (profile is null) return null;
        var current = _activeModule;
        if (current is not null && string.Equals(current.GameId, profile.Manifest.GameId, StringComparison.OrdinalIgnoreCase))
            return current;
        var created = _moduleRegistry.CreateForGame(profile.Manifest.GameId, profile.Manifest.DisplayName);
        _activeModule = created;
        return created;
    }

    private string AppendTelemetryMetricsToDigest(string digest, bool isEn)
    {
        var mod = _activeModule;
        if (mod is null)
            return digest;
        var modSummary = mod.BuildSessionMetricsDigest(isEn);
        if (string.IsNullOrWhiteSpace(modSummary))
            return digest;
        if (string.IsNullOrWhiteSpace(digest))
            return modSummary;
        if (digest.Contains(modSummary, StringComparison.Ordinal))
            return digest;
        return $"{digest}\n{modSummary}";
    }

    private void EmitRuntimeWidgetsIfChanged(IReadOnlyList<OverlayHudWidget> widgets, bool force = false)
    {
        var sig = RocketLeagueSessionAnalyzer.ComputeWidgetSignature(widgets);
        if (!force && string.Equals(sig, _lastRuntimeWidgetSignature, StringComparison.Ordinal))
            return;
        _lastRuntimeWidgetSignature = sig;
        if (_onRuntimeWidgetsUpdated is not null)
        {
            try { _onRuntimeWidgetsUpdated(widgets); } catch { }
        }
    }
}
