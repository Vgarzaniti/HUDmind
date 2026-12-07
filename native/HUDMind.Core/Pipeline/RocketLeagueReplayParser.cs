using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using HUDMind.Core.AI;

namespace HUDMind.Core.Pipeline;

public sealed record RocketLeagueReplayPlayerStat(
    string Name,
    int Team,
    int Score,
    int Goals,
    int Assists,
    int Saves,
    int Shots,
    bool IsBot);

public sealed record RocketLeagueReplayGoal(
    int Frame,
    double TimeSeconds,
    string PlayerName,
    int PlayerTeam);

public sealed record RocketLeagueReplaySummary(
    string MapName,
    string MatchType,
    int TeamSize,
    int Team0Score,
    int Team1Score,
    string DateText,
    int NumFrames,
    float RecordFps,
    IReadOnlyList<RocketLeagueReplayPlayerStat> PlayerStats,
    IReadOnlyList<RocketLeagueReplayGoal> Goals)
{
    public double DurationSeconds => RecordFps > 0.1f && NumFrames > 0 ? NumFrames / RecordFps : 0.0;

    public string FormatForPostMatchPrompt(bool isEn)
    {
        var sb = new StringBuilder(380);
        string mode = TeamSize is >= 1 and <= 4 ? $"{TeamSize}v{TeamSize}" : "Match";
        string map = string.IsNullOrWhiteSpace(MapName) ? "Arena" : CoachingPersonaBuilder.SanitizeField(MapName, 32);
        string dur = DurationSeconds > 1.0
            ? $"{(int)(DurationSeconds / 60)}:{(int)(DurationSeconds % 60):00}"
            : "?";

        sb.Append(isEn
            ? $"Official RL Replay ({mode}, {map}, {dur}, Blue {Team0Score}-{Team1Score} Orange)"
            : $"Replay oficial RL ({mode}, {map}, {dur}, Azul {Team0Score}-{Team1Score} Naranja)");

        if (Goals.Count > 0)
        {
            sb.Append(isEn ? " | Goals: " : " | Goles: ");
            int shown = 0;
            foreach (var g in Goals)
            {
                if (shown >= 8) break;
                if (shown > 0) sb.Append(", ");
                string tStr = g.TimeSeconds > 0
                    ? $"{(int)(g.TimeSeconds / 60)}:{(int)(g.TimeSeconds % 60):00}"
                    : $"f{g.Frame}";
                string pName = CoachingPersonaBuilder.SanitizeField(g.PlayerName, 18);
                sb.Append($"{tStr} {pName}(T{g.PlayerTeam})");
                shown++;
            }
        }

        if (PlayerStats.Count > 0)
        {
            sb.Append(" | Stats: ");
            int shown = 0;
            foreach (var p in PlayerStats.OrderByDescending(x => x.Score))
            {
                if (shown >= 6) break;
                if (shown > 0) sb.Append("; ");
                string pName = CoachingPersonaBuilder.SanitizeField(p.Name, 18);
                sb.Append($"{pName}(T{p.Team}): G={p.Goals} A={p.Assists} Sv={p.Saves} Sh={p.Shots} Sc={p.Score}");
                shown++;
            }
        }

        var result = sb.ToString();
        return result.Length <= 460 ? result : result[..460];
    }
}

/// <summary>
/// Passive, 100% read-only, zero-NuGet binary parser for Rocket League's uncompressed UE3
/// <c>.replay</c> header metadata (scoreline, map, team size, goal timestamps, and official player boxscore).
/// Reads only the header block (capped at 256 KB) and never touches game memory or injects code.
/// </summary>
public static class RocketLeagueReplayParser
{
    public const int MaxHeaderBytes = 262_144;
    private const int MaxStringLength = 2048;
    private const int MaxArrayItems = 256;
    private const int MaxPropertiesPerDict = 256;

    public static bool HasRecentReplayFile(string demosDirectory, TimeSpan maxAge)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(demosDirectory) || !Directory.Exists(demosDirectory))
                return false;
            var dirInfo = new DirectoryInfo(demosDirectory);
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            var cutoffUtc = DateTime.UtcNow - (maxAge > TimeSpan.Zero ? maxAge : TimeSpan.FromMinutes(30));
            foreach (var fi in dirInfo.EnumerateFiles("*.replay", SearchOption.TopDirectoryOnly))
            {
                if ((fi.Attributes & FileAttributes.ReparsePoint) == 0 && fi.LastWriteTimeUtc >= cutoffUtc)
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static bool TryFindLatestRecentReplay(
        string demosDirectory,
        TimeSpan maxAge,
        out RocketLeagueReplaySummary? summary,
        out string filePath)
    {
        summary = null;
        filePath = string.Empty;

        try
        {
            if (string.IsNullOrWhiteSpace(demosDirectory) || !Directory.Exists(demosDirectory))
                return false;

            var dirInfo = new DirectoryInfo(demosDirectory);
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            var cutoffUtc = DateTime.UtcNow - (maxAge > TimeSpan.Zero ? maxAge : TimeSpan.FromMinutes(30));
            FileInfo? newest = null;
            foreach (var fi in dirInfo.EnumerateFiles("*.replay", SearchOption.TopDirectoryOnly))
            {
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                if (fi.LastWriteTimeUtc < cutoffUtc)
                    continue;
                if (newest is null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                    newest = fi;
            }

            if (newest is null)
                return false;

            if (TryParseFile(newest.FullName, out var parsed) && parsed is not null)
            {
                summary = parsed;
                filePath = newest.FullName;
                return true;
            }
        }
        catch
        {
            // Passive read-only lookup: fail silently if directory is inaccessible.
        }

        return false;
    }

    public static bool TryParseFile(string replayPath, out RocketLeagueReplaySummary? summary)
    {
        summary = null;
        try
        {
            if (string.IsNullOrWhiteSpace(replayPath) || !File.Exists(replayPath))
                return false;

            var fi = new FileInfo(replayPath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length < 24)
                return false;

            using var fs = new FileStream(replayPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> prefix = stackalloc byte[8];
            if (fs.Read(prefix) < 8)
                return false;

            int headerSize = BinaryPrimitives.ReadInt32LittleEndian(prefix[..4]);
            if (headerSize <= 16 || headerSize > MaxHeaderBytes)
                return false;

            int totalToRead = Math.Min((int)Math.Min(fs.Length, MaxHeaderBytes + 8), headerSize + 8);
            var buffer = new byte[totalToRead];
            prefix.CopyTo(buffer);
            int remaining = totalToRead - 8;
            int offset = 8;
            while (remaining > 0)
            {
                int read = fs.Read(buffer, offset, remaining);
                if (read <= 0) break;
                offset += read;
                remaining -= read;
            }

            return TryParseHeader(buffer.AsSpan(0, offset), out summary);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseHeader(ReadOnlySpan<byte> bytes, out RocketLeagueReplaySummary? summary)
    {
        summary = null;
        if (bytes.Length < 24)
            return false;

        int pos = 0;
        if (!TryReadInt32(bytes, ref pos, out int headerSize))
            return false;
        if (headerSize <= 16 || headerSize > MaxHeaderBytes)
            return false;
        if (!TryReadInt32(bytes, ref pos, out _)) // header CRC
            return false;

        int headerEnd = Math.Min(bytes.Length, 8 + headerSize);
        var headerSpan = bytes[..headerEnd];

        if (!TryReadInt32(headerSpan, ref pos, out int engineVer) ||
            !TryReadInt32(headerSpan, ref pos, out int licenseeVer))
        {
            return false;
        }

        if (engineVer >= 868 && licenseeVer >= 18)
        {
            if (!TryReadInt32(headerSpan, ref pos, out _)) // netVersion
                return false;
        }

        if (!TryReadFString(headerSpan, ref pos, out var className) ||
            string.IsNullOrWhiteSpace(className))
        {
            return false;
        }

        var props = ReadPropertyDictionary(headerSpan, ref pos, depth: 0);
        if (props.Count == 0)
            return false;

        string mapName = GetString(props, "MapName");
        string matchType = GetString(props, "MatchType");
        int teamSize = GetInt(props, "TeamSize", 0);
        int team0Score = GetInt(props, "Team0Score", 0);
        int team1Score = GetInt(props, "Team1Score", 0);
        string dateText = GetString(props, "Date");
        int numFrames = GetInt(props, "NumFrames", 0);
        float recordFps = GetFloat(props, "RecordFPS", 30.0f);

        var playerStats = new List<RocketLeagueReplayPlayerStat>();
        if (props.TryGetValue("PlayerStats", out var psObj) &&
            psObj is List<Dictionary<string, object>> psList)
        {
            foreach (var p in psList)
            {
                string name = GetString(p, "Name");
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                playerStats.Add(new RocketLeagueReplayPlayerStat(
                    Name: name,
                    Team: GetInt(p, "Team", 0),
                    Score: GetInt(p, "Score", 0),
                    Goals: GetInt(p, "Goals", 0),
                    Assists: GetInt(p, "Assists", 0),
                    Saves: GetInt(p, "Saves", 0),
                    Shots: GetInt(p, "Shots", 0),
                    IsBot: GetBool(p, "bBot")));
            }
        }

        var goals = new List<RocketLeagueReplayGoal>();
        if (props.TryGetValue("Goals", out var gObj) &&
            gObj is List<Dictionary<string, object>> gList)
        {
            foreach (var g in gList)
            {
                int frame = GetInt(g, "frame", 0);
                double secs = recordFps > 0.1f && frame > 0 ? frame / recordFps : 0.0;
                goals.Add(new RocketLeagueReplayGoal(
                    Frame: frame,
                    TimeSeconds: secs,
                    PlayerName: GetString(g, "PlayerName"),
                    PlayerTeam: GetInt(g, "PlayerTeam", 0)));
            }
        }

        summary = new RocketLeagueReplaySummary(
            MapName: mapName,
            MatchType: matchType,
            TeamSize: teamSize,
            Team0Score: team0Score,
            Team1Score: team1Score,
            DateText: dateText,
            NumFrames: numFrames,
            RecordFps: recordFps,
            PlayerStats: playerStats,
            Goals: goals);
        return true;
    }

    private static Dictionary<string, object> ReadPropertyDictionary(ReadOnlySpan<byte> span, ref int pos, int depth)
    {
        var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (depth > 4)
            return dict;

        int guard = 0;
        while (pos < span.Length && guard++ < MaxPropertiesPerDict)
        {
            if (!TryReadFString(span, ref pos, out var propName))
                break;
            if (string.Equals(propName, "None", StringComparison.Ordinal))
                break;

            if (!TryReadFString(span, ref pos, out var propType))
                break;

            if (!TryReadInt32(span, ref pos, out int propSize) ||
                !TryReadInt32(span, ref pos, out _)) // arrayIndex / upper 32 bits
            {
                break;
            }

            if (string.Equals(propType, "IntProperty", StringComparison.Ordinal))
            {
                if (!TryReadInt32(span, ref pos, out int v)) break;
                dict[propName] = v;
            }
            else if (string.Equals(propType, "FloatProperty", StringComparison.Ordinal))
            {
                if (!TryReadFloat(span, ref pos, out float f)) break;
                dict[propName] = f;
            }
            else if (string.Equals(propType, "BoolProperty", StringComparison.Ordinal))
            {
                if (pos >= span.Length) break;
                dict[propName] = span[pos++] != 0;
            }
            else if (string.Equals(propType, "QWordProperty", StringComparison.Ordinal))
            {
                if (pos + 8 > span.Length) break;
                ulong qv = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(pos, 8));
                pos += 8;
                dict[propName] = qv;
            }
            else if (string.Equals(propType, "StrProperty", StringComparison.Ordinal) ||
                     string.Equals(propType, "NameProperty", StringComparison.Ordinal))
            {
                if (!TryReadFString(span, ref pos, out var sv)) break;
                dict[propName] = sv;
            }
            else if (string.Equals(propType, "ByteProperty", StringComparison.Ordinal))
            {
                if (!TryReadFString(span, ref pos, out var enumOrVal)) break;
                // Legacy Rocket League replays write e.g. "OnlinePlatform_Steam" as a single FString;
                // newer replays write enum name ("OnlinePlatform") followed by enum value ("OnlinePlatform_Epic").
                if (!enumOrVal.StartsWith("OnlinePlatform_", StringComparison.Ordinal))
                {
                    if (!TryReadFString(span, ref pos, out var enumVal)) break;
                    dict[propName] = enumVal;
                }
                else
                {
                    dict[propName] = enumOrVal;
                }
            }
            else if (string.Equals(propType, "ArrayProperty", StringComparison.Ordinal))
            {
                if (!TryReadInt32(span, ref pos, out int count) || count < 0 || count > MaxArrayItems)
                    break;
                var items = new List<Dictionary<string, object>>(count);
                for (int i = 0; i < count; i++)
                {
                    items.Add(ReadPropertyDictionary(span, ref pos, depth + 1));
                }
                dict[propName] = items;
            }
            else
            {
                // Safely skip any unknown UE3 property type using its declared byte size.
                if (propSize < 0 || pos + propSize > span.Length)
                    break;
                pos += propSize;
            }
        }

        return dict;
    }

    private static bool TryReadInt32(ReadOnlySpan<byte> span, ref int pos, out int value)
    {
        if (pos + 4 > span.Length)
        {
            value = 0;
            return false;
        }
        value = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(pos, 4));
        pos += 4;
        return true;
    }

    private static bool TryReadFloat(ReadOnlySpan<byte> span, ref int pos, out float value)
    {
        if (pos + 4 > span.Length)
        {
            value = 0f;
            return false;
        }
        value = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(pos, 4));
        pos += 4;
        return true;
    }

    private static bool TryReadFString(ReadOnlySpan<byte> span, ref int pos, out string value)
    {
        value = string.Empty;
        if (!TryReadInt32(span, ref pos, out int len))
            return false;

        if (len == 0)
            return true;

        if (len > 0)
        {
            if (len > MaxStringLength || pos + len > span.Length)
                return false;
            var slice = span.Slice(pos, len);
            pos += len;
            int contentLen = len > 0 && slice[len - 1] == 0 ? len - 1 : len;
            value = Encoding.UTF8.GetString(slice[..contentLen]);
            return true;
        }
        else
        {
            int chars = -len;
            int byteCount = chars * 2;
            if (chars > MaxStringLength || pos + byteCount > span.Length)
                return false;
            var slice = span.Slice(pos, byteCount);
            pos += byteCount;
            var decoded = Encoding.Unicode.GetString(slice);
            value = decoded.TrimEnd('\0');
            return true;
        }
    }

    private static string GetString(Dictionary<string, object> dict, string key) =>
        dict.TryGetValue(key, out var v) ? (v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty) : string.Empty;

    private static int GetInt(Dictionary<string, object> dict, string key, int fallback)
    {
        if (!dict.TryGetValue(key, out var v)) return fallback;
        return v switch
        {
            int iv => iv,
            float fv => (int)Math.Round(fv),
            ulong uv => (int)Math.Min(uv, int.MaxValue),
            _ => fallback
        };
    }

    private static float GetFloat(Dictionary<string, object> dict, string key, float fallback)
    {
        if (!dict.TryGetValue(key, out var v)) return fallback;
        return v switch
        {
            float fv => fv,
            int iv => iv,
            _ => fallback
        };
    }

    private static bool GetBool(Dictionary<string, object> dict, string key) =>
        dict.TryGetValue(key, out var v) && v is bool b && b;
}
