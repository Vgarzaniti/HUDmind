using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HUDMind.Core.Analytics;
using HUDMind.Core.Models;

namespace HUDMind.Core.Pipeline;

public sealed record Aoe2BuildStep(
    int TargetSeconds,
    int TargetPop,
    string LabelEs,
    string LabelEn
);

public sealed record Aoe2BuildOrder(
    string Id,
    string DisplayNameEs,
    string DisplayNameEn,
    IReadOnlyList<Aoe2BuildStep> Steps
);

/// <summary>
/// Built-in competitive Age of Empires II: DE Build-Order library and passive live macro session analyzer.
/// Tracks active build-order checklist progression, resource floating, housed proximity, idle villagers,
/// and Age-Up milestones to drive zero-injection HUD widgets and post-match analytics.
/// </summary>
public sealed partial class Aoe2SessionAnalyzer
{
    public const string TelemetryWidgetSource = "telemetry";

    public static IReadOnlyList<Aoe2BuildOrder> BuiltInBuildOrders { get; } =
    [
        new Aoe2BuildOrder(
            "scouts",
            "20-Pop Scouts Rush",
            "20-Pop Scouts Rush",
            [
                new(0, 4, "2 casas + 6 aldeanos a ovejas", "2 houses + 6 vills to sheep"),
                new(90, 9, "3 a madera (campamento pegado)", "3 to wood (tight lumber camp)"),
                new(165, 11, "Atraer 1er jabalí bajo TC", "Lure 1st boar under TC"),
                new(225, 15, "4 a bayas (molino) + 2do jabalí", "4 to berries (mill) + 2nd boar"),
                new(330, 19, "Completar madera (8-9) + Telar", "Balance wood (8-9) + Loom"),
                new(435, 20, "Click Feudal -> Establo + Hacha + Collera", "Click Feudal -> Stable + Bit Axe + Collar")
            ]),
        new Aoe2BuildOrder(
            "archers",
            "21-Pop Arqueros",
            "21-Pop Archers",
            [
                new(0, 4, "2 casas + 6 aldeanos a ovejas", "2 houses + 6 vills to sheep"),
                new(95, 10, "4 a madera (campamento pegado)", "4 to wood (tight lumber camp)"),
                new(175, 12, "Atraer 1er jabalí + 4 a bayas", "Lure 1st boar + 4 to berries"),
                new(290, 18, "2do jabalí + 2 aldeanos a oro", "2nd boar + 2 vills to gold"),
                new(370, 21, "Telar + Click Feudal (cuartel al subir)", "Loom + Click Feudal (Barracks on way up)"),
                new(465, 21, "2 Galerías + Hacha + Emplumado (Fletching)", "2 Ranges + Double-Bit Axe + Fletching")
            ]),
        new Aoe2BuildOrder(
            "fast_castle",
            "26+2 Fast Castle Boom",
            "26+2 Fast Castle Boom",
            [
                new(0, 4, "2 casas + 6 ovejas + 4 madera", "2 houses + 6 sheep + 4 wood"),
                new(180, 14, "Jabalíes + 4 bayas + granjas tempranas", "Boars + 4 berries + early farms"),
                new(360, 23, "3 a oro + completar madera (9-10)", "3 to gold + balance wood (9-10)"),
                new(520, 26, "Click Feudal -> Mercado + Herrería", "Click Feudal -> Market + Blacksmith"),
                new(660, 28, "2 aldeanos en Feudal -> Click Castillos", "2 vills in Feudal -> Click Castle Age"),
                new(810, 28, "Sierra de Arco + 2 Centros Urbanos extra", "Bow Saw + drop 2 extra Town Centers")
            ]),
        new Aoe2BuildOrder(
            "maa",
            "20-Pop Hombres de Armas → Arqueros",
            "20-Pop Men-at-Arms -> Archers",
            [
                new(0, 4, "2 casas + 6 ovejas + 4 madera", "2 houses + 6 sheep + 4 wood"),
                new(170, 12, "Jabalíes + 4 bayas + 2 a oro temprano", "Boars + 4 berries + 2 early gold"),
                new(320, 19, "Cuartel + entrenar 3 Milicias", "Barracks + queue 3 Militia"),
                new(430, 20, "Click Feudal -> enviar Milicias al rival", "Click Feudal -> march Militia forward"),
                new(500, 20, "Mejora M@A + Hacha + Galería de Tiro", "M@A upgrade + Double-Bit Axe + Range")
            ])
    ];

    private readonly object _lock = new();

    private bool _hasTelemetry;
    private string _currentAge = "DARK";
    private int _elapsedSeconds;
    private int _popCur;
    private int _popMax;
    private int _wood;
    private int _food;
    private int _gold;
    private int _stone;
    private int _idleVills;
    private int _floatAlerts;
    private int _housedAlerts;
    private int _idleAlerts;
    private bool _wasFloating;
    private bool _wasHoused;
    private bool _wasIdle;
    private string _pendingMilestone = string.Empty;
    private string _lastBuildOrderId = "scouts";
    private string _lastCiv = string.Empty;

    [GeneratedRegex(@"Clock=(\d{1,2}):(\d{2})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ClockRegex();

    [GeneratedRegex(@"Pop=(\d+)\s*/\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PopRegex();

    [GeneratedRegex(@"Wood=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex WoodRegex();

    [GeneratedRegex(@"Food=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FoodRegex();

    [GeneratedRegex(@"Gold=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex GoldRegex();

    [GeneratedRegex(@"Stone=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StoneRegex();

    [GeneratedRegex(@"Idle=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex IdleRegex();

    [GeneratedRegex(@"Age=([A-Za-z_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AgeRegex();

    [GeneratedRegex(@"Civ=([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CivRegex();

    public bool HasTelemetry { get { lock (_lock) return _hasTelemetry; } }
    public string CurrentAge { get { lock (_lock) return _currentAge; } }
    public int ElapsedSeconds { get { lock (_lock) return _elapsedSeconds; } }
    public int CurrentPop { get { lock (_lock) return _popCur; } }
    public int MaxPop { get { lock (_lock) return _popMax; } }
    public int IdleVillagers { get { lock (_lock) return _idleVills; } }
    public int ResourceFloatAlerts { get { lock (_lock) return _floatAlerts; } }
    public int HousedAlerts { get { lock (_lock) return _housedAlerts; } }
    public int IdleVillagerAlerts { get { lock (_lock) return _idleAlerts; } }

    public void Reset()
    {
        lock (_lock)
        {
            _hasTelemetry = false;
            _currentAge = "DARK";
            _elapsedSeconds = 0;
            _popCur = 0;
            _popMax = 0;
            _wood = 0;
            _food = 0;
            _gold = 0;
            _stone = 0;
            _idleVills = 0;
            _floatAlerts = 0;
            _housedAlerts = 0;
            _idleAlerts = 0;
            _wasFloating = false;
            _wasHoused = false;
            _wasIdle = false;
            _pendingMilestone = string.Empty;
            _lastCiv = string.Empty;
        }
    }

    public static Aoe2BuildOrder ResolveBuildOrder(UserConfig? config)
    {
        string pref = (config?.PreferredAoe2BuildOrder ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(pref) || pref == "auto")
        {
            string role = (config?.PlayerRoleTag ?? string.Empty).Trim().ToLowerInvariant();
            if (role.Contains("archer", StringComparison.Ordinal) || role.Contains("arquero", StringComparison.Ordinal))
                pref = "archers";
            else if (role.Contains("castle", StringComparison.Ordinal) || role.Contains("boom", StringComparison.Ordinal) || role.Contains("fc", StringComparison.Ordinal))
                pref = "fast_castle";
            else if (role.Contains("maa", StringComparison.Ordinal) || role.Contains("milicia", StringComparison.Ordinal) || role.Contains("m@a", StringComparison.Ordinal))
                pref = "maa";
            else
                pref = "scouts";
        }

        return BuiltInBuildOrders.FirstOrDefault(b => string.Equals(b.Id, pref, StringComparison.OrdinalIgnoreCase))
            ?? BuiltInBuildOrders[0];
    }

    public void Observe(string? rawTelemetry)
    {
        if (string.IsNullOrWhiteSpace(rawTelemetry))
            return;

        bool isRelevant =
            rawTelemetry.Contains(ExternalTelemetryParser.TelemetryPrefix, StringComparison.OrdinalIgnoreCase) ||
            rawTelemetry.Contains("AOE2", StringComparison.OrdinalIgnoreCase) ||
            ClockRegex().IsMatch(rawTelemetry) ||
            PopRegex().IsMatch(rawTelemetry);

        if (!isRelevant)
            return;

        lock (_lock)
        {
            _hasTelemetry = true;

            var clk = ClockRegex().Match(rawTelemetry);
            if (clk.Success &&
                int.TryParse(clk.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins) &&
                int.TryParse(clk.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs))
            {
                _elapsedSeconds = mins * 60 + secs;
            }

            var pop = PopRegex().Match(rawTelemetry);
            if (pop.Success &&
                int.TryParse(pop.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cur) &&
                int.TryParse(pop.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int max))
            {
                _popCur = cur;
                _popMax = max;
            }

            _wood = ExtractInt(WoodRegex(), rawTelemetry, _wood);
            _food = ExtractInt(FoodRegex(), rawTelemetry, _food);
            _gold = ExtractInt(GoldRegex(), rawTelemetry, _gold);
            _stone = ExtractInt(StoneRegex(), rawTelemetry, _stone);
            _idleVills = ExtractInt(IdleRegex(), rawTelemetry, _idleVills);

            var civM = CivRegex().Match(rawTelemetry);
            if (civM.Success)
                _lastCiv = civM.Groups[1].Value;

            var ageM = AgeRegex().Match(rawTelemetry);
            if (ageM.Success)
            {
                var nextAge = NormalizeAge(ageM.Groups[1].Value);
                if (!string.Equals(nextAge, _currentAge, StringComparison.Ordinal))
                {
                    _currentAge = nextAge;
                    if (nextAge is "FEUDAL" or "CASTLE" or "IMPERIAL")
                        _pendingMilestone = $"AGE_{nextAge}";
                }
            }

            // Detect macro leaks on rising edges
            int housedMargin = _currentAge is "DARK" or "FEUDAL" ? 2 : 5;
            bool housedNow = _popMax > 0 && _popMax < 200 && (_popMax - _popCur) <= housedMargin;
            if (housedNow && !_wasHoused)
                _housedAlerts++;
            _wasHoused = housedNow;

            bool idleNow = _idleVills >= 1;
            if (idleNow && !_wasIdle)
                _idleAlerts++;
            _wasIdle = idleNow;

            bool floatingNow = (_currentAge is "DARK" or "FEUDAL" && _wood >= 600) ||
                               (_currentAge == "CASTLE" && (_wood >= 1100 || _food >= 1200 || _gold >= 1000));
            if (floatingNow && !_wasFloating)
            {
                _floatAlerts++;
                if (string.IsNullOrEmpty(_pendingMilestone))
                    _pendingMilestone = "MACRO_FLOAT";
            }
            _wasFloating = floatingNow;
        }
    }

    public string ConsumePendingMilestone()
    {
        lock (_lock)
        {
            var m = _pendingMilestone;
            _pendingMilestone = string.Empty;
            return m;
        }
    }

    public IReadOnlyList<OverlayHudWidget> BuildRuntimeWidgets(UserConfig? config, bool isEn)
    {
        lock (_lock)
        {
            if (!_hasTelemetry)
                return [];

            var bo = ResolveBuildOrder(config);
            _lastBuildOrderId = bo.Id;
            var widgets = new List<OverlayHudWidget>(2);

            // Widget 1: Live Build Order Checklist (Dark & Feudal Age — first ~15 min)
            if (_currentAge is "DARK" or "FEUDAL" || _elapsedSeconds < 900)
            {
                int activeIdx = 0;
                for (int i = 0; i < bo.Steps.Count; i++)
                {
                    var st = bo.Steps[i];
                    bool reachedByPop = _popCur > 0 && _popCur >= st.TargetPop;
                    bool reachedByTime = _elapsedSeconds > 0 && _elapsedSeconds >= st.TargetSeconds;
                    if (reachedByPop || reachedByTime)
                        activeIdx = i;
                }

                int startIdx = Math.Max(0, activeIdx - 1);
                var lines = new List<string>(3);
                for (int i = startIdx; i < Math.Min(bo.Steps.Count, startIdx + 3); i++)
                {
                    var st = bo.Steps[i];
                    string marker = i < activeIdx ? "☑" : i == activeIdx ? "▶" : "☐";
                    string label = isEn ? st.LabelEn : st.LabelEs;
                    lines.Add($"{marker} [{st.TargetPop}p] {label}");
                }

                widgets.Add(new OverlayHudWidget
                {
                    Id = "aoe2_build_hud",
                    Kind = OverlayWidgetKind.Checklist,
                    Title = isEn ? $"BUILD · {bo.DisplayNameEn}" : $"BUILD · {bo.DisplayNameEs}",
                    Body = string.Join('\n', lines),
                    AccentHex = "#22D3EE",
                    Enabled = true,
                    Order = 10,
                    Source = TelemetryWidgetSource
                });
            }

            // Widget 2: Macro Health / Housed / Idle / Float StatusStrip
            string statusTitle = $"{_currentAge} · {(_elapsedSeconds / 60):00}:{(_elapsedSeconds % 60):00}";
            string statusBody;
            string statusAccent;

            if (_wasHoused)
            {
                statusBody = isEn
                    ? $"HOUSED RISK ({_popCur}/{_popMax}) — build houses NOW!"
                    : $"RIESGO HOUSED ({_popCur}/{_popMax}) — construir casas YA";
                statusAccent = "#FB7185";
            }
            else if (_idleVills >= 1)
            {
                statusBody = isEn
                    ? $"{_idleVills} idle villager(s) — assign to wood/farms immediately"
                    : $"{_idleVills} aldeano(s) inactivo(s) — asignar a recursos ya";
                statusAccent = _idleVills >= 3 ? "#FB7185" : "#F59E0B";
            }
            else if (_wasFloating)
            {
                statusBody = isEn
                    ? $"Floating resources (W:{_wood} F:{_food} G:{_gold}) — drop farms/production"
                    : $"Recursos sobrantes (M:{_wood} A:{_food} O:{_gold}) — granjas o producción";
                statusAccent = "#F59E0B";
            }
            else if (_currentAge == "DARK" && _food >= 500)
            {
                statusBody = isEn ? "500+ Food — click Feudal Age now!" : "500+ Alimento — subir a Feudal ya";
                statusAccent = "#10B981";
            }
            else if (_currentAge == "FEUDAL" && _food >= 800 && _gold >= 200)
            {
                statusBody = isEn ? "800F / 200G ready — click Castle Age!" : "800A / 200O listos — subir a Castillos";
                statusAccent = "#10B981";
            }
            else
            {
                statusBody = isEn
                    ? "Keep TC active · Balance eco · Scout enemy transition"
                    : "TC siempre activo · Balancear eco · Explorar transición rival";
                statusAccent = "#10B981";
            }

            widgets.Add(new OverlayHudWidget
            {
                Id = "aoe2_macro_hud",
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

            string clk = $"{_elapsedSeconds / 60:00}:{_elapsedSeconds % 60:00}";
            return isEn
                ? $"AoE2 Macro: Build={_lastBuildOrderId}, Age={_currentAge}, Clock={clk}, Pop={_popCur}/{_popMax}, HousedAlerts={_housedAlerts}, IdleAlerts={_idleAlerts}, FloatAlerts={_floatAlerts}"
                : $"Macro AoE2: Build={_lastBuildOrderId}, Edad={_currentAge}, Reloj={clk}, Pob={_popCur}/{_popMax}, AlertasHoused={_housedAlerts}, AldeanosInact={_idleAlerts}, FlotacionRec={_floatAlerts}";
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
                GameId = "aoe2_de",
                RecordedAtUtc = utcNow,
                MapOrMode = string.IsNullOrEmpty(_lastCiv) ? _lastBuildOrderId : $"{_lastCiv}/{_lastBuildOrderId}",
                Scoreline = _currentAge,
                DurationSeconds = _elapsedSeconds,
                Metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["aoe2_float_alerts"] = _floatAlerts,
                    ["aoe2_housed_alerts"] = _housedAlerts,
                    ["aoe2_idle_alerts"] = _idleAlerts,
                    ["aoe2_peak_pop"] = _popCur
                },
                Tags = [_lastBuildOrderId, _currentAge.ToLowerInvariant()]
            };
        }
    }

    private static string NormalizeAge(string raw)
    {
        var up = raw.Trim().ToUpperInvariant();
        if (up.Contains("IMP", StringComparison.Ordinal)) return "IMPERIAL";
        if (up.Contains("CAST", StringComparison.Ordinal)) return "CASTLE";
        if (up.Contains("FEUD", StringComparison.Ordinal)) return "FEUDAL";
        return "DARK";
    }

    private static int ExtractInt(Regex rx, string text, int fallback)
    {
        var m = rx.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : fallback;
    }
}
