using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HUDMind.Core.Models;

namespace HUDMind.Core.Pipeline;

/// <summary>
/// Passive, zero-NuGet session telemetry analyzer for Rocket League.
/// Consumes <c>LOCAL_WS_TELEMETRY:</c> and <c>RL_LOG:</c> snapshots to compute real boost economy
/// metrics (average boost, % time at 0 boost, low-boost rate, supersonic boost waste) and emit
/// clean runtime HUD widgets without injecting into the game process.
/// </summary>
public sealed partial class RocketLeagueSessionAnalyzer
{
    public const string TelemetryWidgetSource = "telemetry";

    private readonly object _lock = new();

    private int _totalBoostSamples;
    private long _boostSum;
    private int _zeroBoostSamples;
    private int _lowBoostSamples;
    private int _supersonicWasteCount;
    private int _goalsObserved;
    private int _lastBoostPct = -1;
    private int _lastSpeed = -1;
    private string _lastScore = string.Empty;
    private string _lastClock = string.Empty;
    private string _currentMode = string.Empty;
    private bool _wasInReplay;
    private string _lastLogGoalMarker = string.Empty;
    private bool _hasTelemetry;

    [GeneratedRegex(@"Resource=(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ResourceRegex();

    [GeneratedRegex(@"Speed=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SpeedRegex();

    [GeneratedRegex(@"Clock=([0-9]{1,2}:[0-9]{2})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ClockRegex();

    [GeneratedRegex(@"Score=([0-9]+-[0-9]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ScoreRegex();

    public bool HasTelemetry { get { lock (_lock) return _hasTelemetry; } }
    public int TotalBoostSamples { get { lock (_lock) return _totalBoostSamples; } }
    public double AvgBoostPct { get { lock (_lock) return _totalBoostSamples > 0 ? (double)_boostSum / _totalBoostSamples : 0.0; } }
    public double ZeroBoostPct { get { lock (_lock) return _totalBoostSamples > 0 ? 100.0 * _zeroBoostSamples / _totalBoostSamples : 0.0; } }
    public double LowBoostPct { get { lock (_lock) return _totalBoostSamples > 0 ? 100.0 * _lowBoostSamples / _totalBoostSamples : 0.0; } }
    public int SupersonicWasteCount { get { lock (_lock) return _supersonicWasteCount; } }
    public int GoalsObserved { get { lock (_lock) return _goalsObserved; } }
    public int LastBoostPct { get { lock (_lock) return _lastBoostPct; } }
    public string LastScore { get { lock (_lock) return _lastScore; } }
    public string LastClock { get { lock (_lock) return _lastClock; } }
    public string CurrentMode { get { lock (_lock) return _currentMode; } }

    public void Reset()
    {
        lock (_lock)
        {
            _totalBoostSamples = 0;
            _boostSum = 0;
            _zeroBoostSamples = 0;
            _lowBoostSamples = 0;
            _supersonicWasteCount = 0;
            _goalsObserved = 0;
            _lastBoostPct = -1;
            _lastSpeed = -1;
            _lastScore = string.Empty;
            _lastClock = string.Empty;
            _currentMode = string.Empty;
            _wasInReplay = false;
            _lastLogGoalMarker = string.Empty;
            _hasTelemetry = false;
        }
    }

    public void Observe(string? rawTelemetry)
    {
        if (string.IsNullOrWhiteSpace(rawTelemetry))
            return;

        bool isWs = rawTelemetry.Contains(ExternalTelemetryParser.TelemetryPrefix, StringComparison.OrdinalIgnoreCase);
        bool isRlLog = rawTelemetry.Contains("RL_LOG:", StringComparison.OrdinalIgnoreCase);
        if (!isWs && !isRlLog)
            return;

        lock (_lock)
        {
            if (isWs)
                ObserveWsLocked(rawTelemetry);
            else if (isRlLog)
                ObserveLogLocked(rawTelemetry);
        }
    }

    private void ObserveWsLocked(string text)
    {
        _hasTelemetry = true;

        bool matchEnded = text.Contains("MatchEnded=1", StringComparison.OrdinalIgnoreCase);
        bool inReplay = text.Contains("InReplay=1", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("GoalScored=1", StringComparison.OrdinalIgnoreCase);
        bool isOt = text.Contains("OT=1", StringComparison.OrdinalIgnoreCase);

        if (matchEnded)
        {
            _currentMode = "MATCH_ENDED";
            _wasInReplay = false;
            return;
        }

        if (inReplay)
        {
            if (!_wasInReplay)
                _goalsObserved++;
            _wasInReplay = true;
            _currentMode = "REPLAY_GOAL";
        }
        else
        {
            _wasInReplay = false;
            _currentMode = isOt ? "OVERTIME" : "MATCH";
        }

        var clockMatch = ClockRegex().Match(text);
        if (clockMatch.Success)
            _lastClock = clockMatch.Groups[1].Value;

        var scoreMatch = ScoreRegex().Match(text);
        if (scoreMatch.Success)
        {
            var newScore = scoreMatch.Groups[1].Value;
            if (!string.IsNullOrEmpty(_lastScore) &&
                !string.Equals(_lastScore, newScore, StringComparison.Ordinal) &&
                !inReplay)
            {
                // Score changed without an explicit InReplay frame yet.
                _goalsObserved++;
            }
            _lastScore = newScore;
        }

        int speed = TryExtractInt(SpeedRegex(), text, -1);
        int boost = TryExtractInt(ResourceRegex(), text, -1);

        if (boost >= 0)
        {
            boost = Math.Clamp(boost, 0, 100);

            // Detect boost burned while already at supersonic speed (kph >= 79 in SOS or UU/s >= 2200).
            if (!inReplay &&
                _lastBoostPct >= 0 &&
                boost < _lastBoostPct &&
                IsSupersonicSpeed(speed))
            {
                _supersonicWasteCount++;
            }

            if (!inReplay)
            {
                _totalBoostSamples++;
                _boostSum += boost;
                if (boost == 0) _zeroBoostSamples++;
                if (boost <= 15) _lowBoostSamples++;
            }

            _lastBoostPct = boost;
        }

        if (speed >= 0)
            _lastSpeed = speed;
    }

    private void ObserveLogLocked(string text)
    {
        if (text.Contains("En menú principal", StringComparison.OrdinalIgnoreCase))
        {
            _currentMode = "MENU";
            _wasInReplay = false;
            return;
        }

        if (text.Contains("Partido finalizado", StringComparison.OrdinalIgnoreCase))
        {
            _currentMode = "MATCH_ENDED";
            _wasInReplay = false;
            return;
        }

        _hasTelemetry = true;

        if (text.Contains("Gol anotado", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(_lastLogGoalMarker, text, StringComparison.Ordinal))
            {
                _lastLogGoalMarker = text;
                _goalsObserved++;
            }
            _wasInReplay = true;
            _currentMode = "REPLAY_GOAL";
            return;
        }

        _wasInReplay = false;
        if (text.Contains("Freeplay", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Free Play", StringComparison.OrdinalIgnoreCase))
        {
            _currentMode = "FREEPLAY";
        }
        else if (text.Contains("Entrenamiento", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("Training", StringComparison.OrdinalIgnoreCase))
        {
            _currentMode = "TRAINING";
        }
        else
        {
            _currentMode = "MATCH";
        }
    }

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn)
    {
        lock (_lock)
        {
            if (!_hasTelemetry || _currentMode is "MENU" or "MATCH_ENDED")
                return [];

            var widgets = new List<OverlayHudWidget>(2);

            if (_totalBoostSamples > 0 && _lastBoostPct >= 0)
            {
                double avg = (double)_boostSum / _totalBoostSamples;
                double zeroPct = 100.0 * _zeroBoostSamples / _totalBoostSamples;
                string boostAccent = _lastBoostPct <= 15
                    ? "#FB7185"
                    : _lastBoostPct <= 35
                        ? "#F59E0B"
                        : "#10B981";

                var detail = new StringBuilder(64);
                detail.Append(isEn ? $"Avg {avg:F0}%" : $"Prom {avg:F0}%");
                detail.Append($" · 0%: {zeroPct:F0}%");
                if (!string.IsNullOrEmpty(_lastClock))
                    detail.Append(" · ").Append(_lastClock);

                widgets.Add(new OverlayHudWidget
                {
                    Id = "rl_boost_hud",
                    Kind = OverlayWidgetKind.MetricBadge,
                    Title = "RL BOOST",
                    ValueText = $"{_lastBoostPct}%",
                    Body = detail.ToString(),
                    AccentHex = boostAccent,
                    Enabled = true,
                    Order = 10,
                    Source = TelemetryWidgetSource
                });
            }

            string roleRaw = (config?.PlayerRoleTag ?? string.Empty).Trim();
            string roleTag = string.IsNullOrWhiteSpace(roleRaw) || roleRaw.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : roleRaw.ToUpperInvariant();

            string statusTitle;
            string statusBody;
            string statusAccent;

            if (_currentMode == "OVERTIME")
            {
                statusTitle = "OVERTIME";
                statusBody = isEn
                    ? "Zero overcommits · Backpost + small pads"
                    : "Cero overcommits · Segundo palo + mini-pads";
                statusAccent = "#FB7185";
            }
            else if (_currentMode == "REPLAY_GOAL")
            {
                statusTitle = "GOAL REPLAY";
                statusBody = isEn
                    ? "Review 3s pre-goal · Align next kickoff"
                    : "Revisar 3s pre-gol · Alinear próximo saque";
                statusAccent = "#A78BFA";
            }
            else if (_currentMode is "FREEPLAY" or "TRAINING")
            {
                statusTitle = _currentMode == "FREEPLAY" ? "RL FREEPLAY" : "RL TRAINING";
                statusBody = isEn
                    ? "Clean first touch · Small pad lanes · Recoveries"
                    : "Primer toque limpio · Mini-pads · Recuperación";
                statusAccent = "#22D3EE";
            }
            else
            {
                double zeroPct = _totalBoostSamples > 0 ? 100.0 * _zeroBoostSamples / _totalBoostSamples : 0.0;
                statusTitle = string.IsNullOrEmpty(_lastScore)
                    ? (string.IsNullOrEmpty(roleTag) ? "RL LIVE" : $"RL {roleTag}")
                    : (string.IsNullOrEmpty(roleTag) ? $"RL {_lastScore}" : $"RL {roleTag} · {_lastScore}");

                if (_supersonicWasteCount >= 3)
                {
                    statusBody = isEn
                        ? $"Supersonic boost waste ({_supersonicWasteCount}x) — release boost at max speed"
                        : $"Boost extra en supersónico ({_supersonicWasteCount}x) — soltar al llegar";
                    statusAccent = "#F59E0B";
                }
                else if (_totalBoostSamples >= 5 && zeroPct >= 20.0)
                {
                    statusBody = isEn
                        ? $"High 0-boost ({zeroPct:F0}%) — route through small pads"
                        : $"Mucho 0-boost ({zeroPct:F0}%) — rotar por mini-pads";
                    statusAccent = "#F59E0B";
                }
                else
                {
                    statusBody = roleTag.Contains("1V1", StringComparison.OrdinalIgnoreCase)
                        ? (isEn ? "Close shadow · Fake challenge · Control boost" : "Shadow pegado · Fake challenge · Controlar boost")
                        : (isEn ? "Backpost rotation · No double commit" : "Rotación segundo palo · Sin double commit");
                    statusAccent = "#22D3EE";
                }
            }

            widgets.Add(new OverlayHudWidget
            {
                Id = "rl_focus_hud",
                Kind = OverlayWidgetKind.StatusStrip,
                Title = statusTitle,
                Body = statusBody,
                AccentHex = statusAccent,
                Enabled = true,
                Order = 11,
                Source = TelemetryWidgetSource
            });

            return widgets;
        }
    }

    public string BuildMetricsDigest(bool isEn)
    {
        lock (_lock)
        {
            if (!_hasTelemetry)
                return string.Empty;

            if (_totalBoostSamples > 0)
            {
                double avg = (double)_boostSum / _totalBoostSamples;
                double zeroPct = 100.0 * _zeroBoostSamples / _totalBoostSamples;
                double lowPct = 100.0 * _lowBoostSamples / _totalBoostSamples;
                string scorePart = string.IsNullOrEmpty(_lastScore) ? string.Empty : $", Score={_lastScore}";
                return isEn
                    ? $"RL Telemetry: AvgBoost={avg:F0}%, ZeroBoost={zeroPct:F0}%, LowBoost(<=15%)={lowPct:F0}%, SupersonicWaste={_supersonicWasteCount}, GoalsObserved={_goalsObserved}{scorePart} ({_totalBoostSamples} samples)"
                    : $"Telemetría RL: BoostProm={avg:F0}%, Tiempo0Boost={zeroPct:F0}%, BoostBajo(<=15%)={lowPct:F0}%, DesperdicioSupersonic={_supersonicWasteCount}, Goles={_goalsObserved}{scorePart} ({_totalBoostSamples} muestras)";
            }

            if (_goalsObserved > 0 || !string.IsNullOrEmpty(_lastScore))
            {
                string scorePart = string.IsNullOrEmpty(_lastScore) ? string.Empty : $", Score={_lastScore}";
                return isEn
                    ? $"RL Session: Mode={_currentMode}, GoalsObserved={_goalsObserved}{scorePart}"
                    : $"Sesión RL: Modo={_currentMode}, Goles={_goalsObserved}{scorePart}";
            }

            return string.Empty;
        }
    }

    public static string ComputeWidgetSignature(IReadOnlyList<OverlayHudWidget> widgets)
    {
        if (widgets.Count == 0)
            return string.Empty;

        var sb = new StringBuilder(widgets.Count * 64);
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            sb.Append(w.Id).Append('|')
              .Append((int)w.Kind).Append('|')
              .Append(w.Title).Append('|')
              .Append(w.ValueText).Append('|')
              .Append(w.Body).Append('|')
              .Append(w.AccentHex).Append(';');
        }
        return sb.ToString();
    }

    private static bool IsSupersonicSpeed(int speed) =>
        speed >= 2200 || (speed is >= 79 and <= 115);

    private static int TryExtractInt(Regex rx, string text, int fallback)
    {
        var m = rx.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : fallback;
    }
}
