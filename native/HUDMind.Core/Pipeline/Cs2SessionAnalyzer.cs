using System.Globalization;
using System.Text.RegularExpressions;
using HUDMind.Core.Analytics;
using HUDMind.Core.Models;

namespace HUDMind.Core.Pipeline;

/// <summary>
/// Passive, zero-NuGet Valve GSI session analyzer for Counter-Strike 2.
/// Tracks MR12 economy discipline, live 40-second C4 bomb countdown (with 10s no-kit / 5s kit danger alerts),
/// armor/kit forgotten detections, deaths/tilt progression, and builds dynamic HUD widgets.
/// </summary>
public sealed partial class Cs2SessionAnalyzer
{
    public const string TelemetryWidgetSource = "telemetry";
    public const double C4TimerSeconds = 40.0;

    private readonly object _lock = new();

    private bool _hasTelemetry;
    private string _mapName = string.Empty;
    private string _mapPhase = string.Empty;
    private string _roundPhase = string.Empty;
    private string _side = string.Empty;
    private int _roundNumber;
    private int _hp = 100;
    private int _armor;
    private int _money = -1;
    private bool _hasKit;
    private bool _c4Planted;
    private DateTimeOffset? _c4PlantedAtUtc;
    private DateTimeOffset _lastObservedUtc = DateTimeOffset.UtcNow;
    private int _totalDeaths;
    private int _totalC4Plants;
    private int _ecoGearErrors;
    private int _lastCheckedArmorRound = -1;
    private bool _wasDeadThisRound;
    private int _roundsObserved;
    private int _lastObservedRound = -1;

    [GeneratedRegex(@"\bMap=([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MapRegex();

    [GeneratedRegex(@"\bMapPhase=([A-Za-z]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MapPhaseRegex();

    [GeneratedRegex(@"\bRoundPhase=([A-Za-z]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RoundPhaseRegex();

    [GeneratedRegex(@"\bRound=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RoundRegex();

    [GeneratedRegex(@"\bSide=([A-Za-z]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SideRegex();

    [GeneratedRegex(@"\bHP=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HpRegex();

    [GeneratedRegex(@"\bArmor=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ArmorRegex();

    [GeneratedRegex(@"\bMoney=\$?(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MoneyRegex();

    public bool HasTelemetry { get { lock (_lock) return _hasTelemetry; } }
    public string MapName { get { lock (_lock) return _mapName; } }
    public string Side { get { lock (_lock) return _side; } }
    public int RoundNumber { get { lock (_lock) return _roundNumber; } }
    public int Money { get { lock (_lock) return _money; } }
    public int Hp { get { lock (_lock) return _hp; } }
    public int Armor { get { lock (_lock) return _armor; } }
    public bool HasKit { get { lock (_lock) return _hasKit; } }
    public bool IsC4Planted { get { lock (_lock) return _c4Planted; } }
    public int TotalDeaths { get { lock (_lock) return _totalDeaths; } }
    public int TotalC4Plants { get { lock (_lock) return _totalC4Plants; } }
    public int EcoGearErrors { get { lock (_lock) return _ecoGearErrors; } }

    public double C4RemainingSeconds
    {
        get
        {
            lock (_lock)
            {
                if (!_c4Planted || _c4PlantedAtUtc is null)
                    return 0.0;
                return Math.Max(0.0, C4TimerSeconds - (_lastObservedUtc - _c4PlantedAtUtc.Value).TotalSeconds);
            }
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _hasTelemetry = false;
            _mapName = string.Empty;
            _mapPhase = string.Empty;
            _roundPhase = string.Empty;
            _side = string.Empty;
            _roundNumber = 0;
            _hp = 100;
            _armor = 0;
            _money = -1;
            _hasKit = false;
            _c4Planted = false;
            _c4PlantedAtUtc = null;
            _totalDeaths = 0;
            _totalC4Plants = 0;
            _ecoGearErrors = 0;
            _lastCheckedArmorRound = -1;
            _wasDeadThisRound = false;
            _roundsObserved = 0;
            _lastObservedRound = -1;
        }
    }

    public void Observe(string? rawTelemetry, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(rawTelemetry) ||
            !rawTelemetry.Contains("CS2_GSI:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_lock)
        {
            _lastObservedUtc = utcNow;
            var mapPhase = MatchStr(MapPhaseRegex(), rawTelemetry).ToLowerInvariant();
            _mapPhase = mapPhase;

            if (mapPhase is "gameover" or "warmup")
            {
                _c4Planted = false;
                _c4PlantedAtUtc = null;
                return;
            }

            _hasTelemetry = true;

            var map = MatchStr(MapRegex(), rawTelemetry);
            if (!string.IsNullOrEmpty(map)) _mapName = map;

            var side = MatchStr(SideRegex(), rawTelemetry).ToUpperInvariant();
            if (side is "CT" or "T") _side = side;

            var rPhase = MatchStr(RoundPhaseRegex(), rawTelemetry).ToLowerInvariant();
            if (!string.IsNullOrEmpty(rPhase)) _roundPhase = rPhase;

            int round = MatchInt(RoundRegex(), rawTelemetry, _roundNumber);
            if (round > 0 && round != _lastObservedRound)
            {
                _lastObservedRound = round;
                _roundNumber = round;
                _roundsObserved++;
                _wasDeadThisRound = false;
            }
            else if (rPhase == "freezetime")
            {
                _wasDeadThisRound = false;
            }

            _hp = MatchInt(HpRegex(), rawTelemetry, _hp);
            _armor = MatchInt(ArmorRegex(), rawTelemetry, _armor);
            _money = MatchInt(MoneyRegex(), rawTelemetry, _money);
            _hasKit = rawTelemetry.Contains("Kit=1", StringComparison.OrdinalIgnoreCase);

            bool plantedNow = rawTelemetry.Contains("C4=planted", StringComparison.OrdinalIgnoreCase);
            if (plantedNow && !_c4Planted)
            {
                _c4Planted = true;
                _c4PlantedAtUtc = utcNow;
                _totalC4Plants++;
            }
            else if (!plantedNow)
            {
                _c4Planted = false;
                _c4PlantedAtUtc = null;
            }

            if (_hp <= 0 && _roundPhase != "freezetime" && !_wasDeadThisRound)
            {
                _wasDeadThisRound = true;
                _totalDeaths++;
            }

            // Detect unarmored live start despite having bank >= $1000 (classic MR12 eco/buy mistake)
            int checkRound = _roundNumber > 0 ? _roundNumber : _roundsObserved;
            if (_roundPhase == "live" && _hp >= 95 && _armor == 0 && _money >= 1000 && _lastCheckedArmorRound != checkRound)
            {
                _lastCheckedArmorRound = checkRound;
                _ecoGearErrors++;
            }
        }
    }

    public string ClassifyBuyCall(bool isEn)
    {
        lock (_lock)
            return ClassifyBuyCallLocked(isEn).Label;
    }

    private (string Label, string Accent) ClassifyBuyCallLocked(bool isEn)
    {
        if (_roundNumber is 1 or 13)
            return (isEn ? "PISTOL ROUND" : "RONDA PISTOLAS", "#22D3EE");
        if (_roundNumber is 12 or 24)
            return (isEn ? "SPEND ALL ($0)" : "GASTAR TODO ($0)", "#A78BFA");

        int fullThreshold = string.Equals(_side, "CT", StringComparison.OrdinalIgnoreCase) ? 4100 : 3700;
        if (_money >= fullThreshold)
            return ("FULL BUY", "#10B981");
        if (_money >= 2000)
            return (isEn ? "HALF / FORCE" : "HALF / FORCE", "#F59E0B");
        return ("ECO / SAVE", "#FB7185");
    }

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn)
    {
        lock (_lock)
        {
            if (!_hasTelemetry || _mapPhase is "gameover" or "warmup")
                return [];

            var widgets = new List<OverlayHudWidget>(2);
            var (buyLabel, buyAccent) = ClassifyBuyCallLocked(isEn);

            if (_c4Planted && _c4PlantedAtUtc is not null)
            {
                double rem = Math.Max(0.0, C4TimerSeconds - (_lastObservedUtc - _c4PlantedAtUtc.Value).TotalSeconds);
                double needed = _hasKit ? 5.0 : 10.0;
                string c4Accent = rem <= needed + 1.0 ? "#EF4444" : rem <= 15.0 ? "#FB7185" : "#F59E0B";

                widgets.Add(new OverlayHudWidget
                {
                    Id = "cs2_c4_hud",
                    Kind = OverlayWidgetKind.MetricBadge,
                    Title = "C4 TIMER",
                    ValueText = $"{Math.Ceiling(rem):0}s",
                    Body = string.Equals(_side, "CT", StringComparison.OrdinalIgnoreCase)
                        ? (isEn ? $"Defuse needs {needed:0}s ({(_hasKit ? "KIT" : "NO KIT")})" : $"Defuse: {needed:0}s ({(_hasKit ? "CON KIT" : "SIN KIT")})")
                        : (isEn ? "Play clock · Avoid dry-peeks" : "Jugar al tiempo · Sin dry-peeks"),
                    AccentHex = c4Accent,
                    Enabled = true,
                    Order = 10,
                    Source = TelemetryWidgetSource
                });
            }
            else if (_money >= 0)
            {
                string sideTag = string.IsNullOrEmpty(_side) ? "CS2" : $"CS2 · {_side}";
                string kitTag = string.Equals(_side, "CT", StringComparison.OrdinalIgnoreCase)
                    ? (_hasKit ? " · KIT" : (isEn ? " · NO KIT" : " · SIN KIT"))
                    : string.Empty;
                widgets.Add(new OverlayHudWidget
                {
                    Id = "cs2_econ_hud",
                    Kind = OverlayWidgetKind.MetricBadge,
                    Title = sideTag,
                    ValueText = $"${_money}",
                    Body = $"{buyLabel} · HP {_hp} · Arm {_armor}{kitTag}",
                    AccentHex = buyAccent,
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

            if (_roundPhase == "freezetime")
            {
                statusTitle = _roundNumber > 0 ? $"BUY · R{_roundNumber}" : "BUY PHASE";
                if (string.Equals(_side, "CT", StringComparison.OrdinalIgnoreCase) && !_hasKit && _money >= 1500)
                {
                    statusBody = isEn
                        ? $"{buyLabel} · Buy Defuse Kit ($400) + Smoke/Flash"
                        : $"{buyLabel} · Comprar Kit ($400) + Smoke/Flash";
                    statusAccent = "#F59E0B";
                }
                else if (_armor == 0 && _money >= 1000)
                {
                    statusBody = isEn
                        ? $"{buyLabel} · Don't forget Armor + Utility"
                        : $"{buyLabel} · No olvidar Chaleco + Utilidad";
                    statusAccent = "#F59E0B";
                }
                else
                {
                    statusBody = isEn
                        ? $"{buyLabel} · Sync team economy & utility"
                        : $"{buyLabel} · Sincronizar economía y utilidad";
                    statusAccent = buyAccent;
                }
            }
            else if (_hp <= 0)
            {
                statusTitle = isEn ? "DEATH REVIEW" : "REVISIÓN MUERTE";
                statusBody = isEn
                    ? "Check pre-death peek/utility · Prep next buy"
                    : "Revisar peek/utilidad previa · Planear compra";
                statusAccent = "#A78BFA";
            }
            else
            {
                string mapShort = string.IsNullOrEmpty(_mapName) ? "LIVE" : _mapName.Replace("de_", string.Empty, StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
                statusTitle = _roundNumber > 0 ? $"R{_roundNumber} · {mapShort}" : mapShort;
                if (_hp <= 20)
                {
                    statusBody = isEn ? "Critical HP — hold one-and-done / play trade" : "HP crítico — ángulo one-and-done / jugar trade";
                    statusAccent = "#FB7185";
                }
                else if (roleTag.Contains("AWP", StringComparison.OrdinalIgnoreCase))
                {
                    statusBody = isEn ? "AWP discipline: one shot -> fall back / reposition" : "AWP: un disparo y reposicionar, no repetir pixel";
                    statusAccent = "#22D3EE";
                }
                else if (roleTag.Contains("ENTRY", StringComparison.OrdinalIgnoreCase))
                {
                    statusBody = isEn ? "Call flash before swing · Clear angles at head level" : "Pedir flash antes de abrir · Mira a altura de cabeza";
                    statusAccent = "#22D3EE";
                }
                else
                {
                    statusBody = isEn ? "Use utility before dry-peek · Play crossfire/trades" : "Usar utilidad antes de dry-peek · Jugar crossfire/trade";
                    statusAccent = "#22D3EE";
                }
            }

            widgets.Add(new OverlayHudWidget
            {
                Id = "cs2_round_hud",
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

            string map = string.IsNullOrEmpty(_mapName) ? "CS2" : _mapName;
            return isEn
                ? $"CS2 GSI: Map={map}, Rounds={_roundsObserved}, Deaths={_totalDeaths}, Eco/ArmorErrors={_ecoGearErrors}, C4Plants={_totalC4Plants}, LastBank=${Math.Max(0, _money)}"
                : $"CS2 GSI: Mapa={map}, Rondas={_roundsObserved}, Muertes={_totalDeaths}, ErroresEco/Chaleco={_ecoGearErrors}, C4Plantados={_totalC4Plants}, BancoFinal=${Math.Max(0, _money)}";
        }
    }

    public MatchAnalyticsRecord? BuildMatchAnalytics(string matchId, DateTimeOffset utcNow)
    {
        lock (_lock)
        {
            if (!_hasTelemetry)
                return null;

            return new MatchAnalyticsRecord
            {
                MatchId = matchId,
                GameId = "cs2",
                RecordedAtUtc = utcNow,
                MapOrMode = string.IsNullOrEmpty(_mapName) ? "cs2" : _mapName,
                Scoreline = _roundsObserved > 0 ? $"R{_roundsObserved}" : string.Empty,
                Metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cs2_deaths"] = _totalDeaths,
                    ["cs2_eco_errors"] = _ecoGearErrors,
                    ["cs2_c4_plants"] = _totalC4Plants,
                    ["cs2_rounds"] = _roundsObserved
                },
                Tags = string.IsNullOrEmpty(_mapName) ? [] : [_mapName.ToLowerInvariant()]
            };
        }
    }

    private static string MatchStr(Regex rx, string text)
    {
        var m = rx.Match(text);
        return m.Success && m.Groups.Count > 1 ? m.Groups[1].Value : string.Empty;
    }

    private static int MatchInt(Regex rx, string text, int fallback)
    {
        var m = rx.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : fallback;
    }
}
