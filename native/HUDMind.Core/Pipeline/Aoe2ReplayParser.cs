using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using HUDMind.Core.AI;

namespace HUDMind.Core.Pipeline;

public sealed record Aoe2ReplaySummary(
    string VersionString,
    float SaveVersion,
    int HeaderByteLength,
    long TotalFileBytes,
    string MapOrScenarioHint,
    IReadOnlyList<string> DetectedPlayers)
{
    public string FormatForPostMatchPrompt(bool isEn, IReadOnlyDictionary<string, double>? sidecarMetrics = null)
    {
        var sb = new StringBuilder(380);
        string ver = string.IsNullOrWhiteSpace(VersionString) ? $"DE {SaveVersion:0.0}" : CoachingPersonaBuilder.SanitizeField(VersionString, 20);
        string mapPart = string.IsNullOrWhiteSpace(MapOrScenarioHint) ? string.Empty : $", map={CoachingPersonaBuilder.SanitizeField(MapOrScenarioHint, 32)}";
        string playersPart = DetectedPlayers.Count > 0
            ? $" | Players: {string.Join(", ", DetectedPlayers.Take(4).Select(p => CoachingPersonaBuilder.SanitizeField(p, 20)))}"
            : string.Empty;

        sb.Append(isEn
            ? $"Official AoE2:DE Record ({ver}{mapPart}, size={TotalFileBytes / 1024}KB){playersPart}"
            : $"Grabación oficial AoE2:DE ({ver}{mapPart}, tamaño={TotalFileBytes / 1024}KB){playersPart}");

        if (sidecarMetrics is { Count: > 0 })
        {
            sb.Append(" | ProStats: ");
            int shown = 0;
            foreach (var (k, v) in sidecarMetrics.Take(6))
            {
                if (shown > 0) sb.Append(", ");
                sb.Append($"{CoachingPersonaBuilder.SanitizeField(k, 24)}={v.ToString("0.#", CultureInfo.InvariantCulture)}");
                shown++;
            }
        }

        var res = sb.ToString();
        return res.Length <= 440 ? res : res[..440];
    }
}

/// <summary>
/// Passive, zero-NuGet, 100% read-only binary parser for Age of Empires II: Definitive Edition
/// <c>.aoe2record</c> recorded game headers using .NET 9's built-in Deflate/ZLib streams with strict
/// decompression bounds (anti zip-bomb protection) and symlink guards.
/// </summary>
public static class Aoe2ReplayParser
{
    public const int MaxCompressedHeaderBytes = 1_048_576;
    public const int MaxDecompressedHeaderBytes = 2_097_152;

    public static string? FindDefaultSavegameDirectory()
    {
        try
        {
            string profileRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Games", "Age of Empires 2 DE");
            if (!Directory.Exists(profileRoot))
                return null;

            string? bestDir = null;
            DateTime bestWrite = DateTime.MinValue;
            foreach (var sub in Directory.EnumerateDirectories(profileRoot))
            {
                var saveDir = Path.Combine(sub, "savegame");
                if (!Directory.Exists(saveDir)) continue;
                var di = new DirectoryInfo(saveDir);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (di.LastWriteTimeUtc > bestWrite)
                {
                    bestWrite = di.LastWriteTimeUtc;
                    bestDir = saveDir;
                }
            }
            return bestDir;
        }
        catch
        {
            return null;
        }
    }

    public static bool HasRecentRecordFile(string directory, TimeSpan maxAge)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return false;
            var di = new DirectoryInfo(directory);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            var cutoff = DateTime.UtcNow - (maxAge > TimeSpan.Zero ? maxAge : TimeSpan.FromMinutes(60));
            foreach (var fi in di.EnumerateFiles("*.aoe2record", SearchOption.TopDirectoryOnly))
            {
                if ((fi.Attributes & FileAttributes.ReparsePoint) == 0 && fi.LastWriteTimeUtc >= cutoff)
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static bool TryFindLatestRecentRecord(
        string directory,
        TimeSpan maxAge,
        out Aoe2ReplaySummary? summary,
        out string filePath)
    {
        summary = null;
        filePath = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return false;
            var di = new DirectoryInfo(directory);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            var cutoff = DateTime.UtcNow - (maxAge > TimeSpan.Zero ? maxAge : TimeSpan.FromMinutes(60));
            FileInfo? newest = null;
            foreach (var fi in di.EnumerateFiles("*.aoe2record", SearchOption.TopDirectoryOnly))
            {
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.LastWriteTimeUtc < cutoff)
                    continue;
                if (newest is null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                    newest = fi;
            }

            if (newest is not null && TryParseFile(newest.FullName, out var parsed) && parsed is not null)
            {
                summary = parsed;
                filePath = newest.FullName;
                return true;
            }
        }
        catch { }
        return false;
    }

    public static bool TryParseFile(string recordPath, out Aoe2ReplaySummary? summary)
    {
        summary = null;
        try
        {
            if (string.IsNullOrWhiteSpace(recordPath) || !File.Exists(recordPath))
                return false;
            var fi = new FileInfo(recordPath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length < 16)
                return false;

            using var fs = new FileStream(recordPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> prefix = stackalloc byte[8];
            if (fs.Read(prefix) < 8)
                return false;

            int headerLen = BinaryPrimitives.ReadInt32LittleEndian(prefix[..4]);
            if (headerLen <= 12 || headerLen > MaxCompressedHeaderBytes)
                return false;

            int compressedLen = Math.Min(headerLen - 8, (int)Math.Min(fs.Length - 8, MaxCompressedHeaderBytes));
            if (compressedLen <= 4)
                return false;

            var buf = new byte[compressedLen + 8];
            prefix.CopyTo(buf);
            int readTotal = 0;
            while (readTotal < compressedLen)
            {
                int n = fs.Read(buf, 8 + readTotal, compressedLen - readTotal);
                if (n <= 0) break;
                readTotal += n;
            }

            return TryParseHeader(buf.AsSpan(0, 8 + readTotal), fi.Length, out summary);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseHeader(ReadOnlySpan<byte> bytes, long totalFileBytes, out Aoe2ReplaySummary? summary)
    {
        summary = null;
        if (bytes.Length < 16)
            return false;

        int headerLen = BinaryPrimitives.ReadInt32LittleEndian(bytes[..4]);
        if (headerLen <= 12 || headerLen > MaxCompressedHeaderBytes)
            return false;

        int avail = Math.Min(bytes.Length - 8, headerLen - 8);
        if (avail <= 4)
            return false;

        var compressed = bytes.Slice(8, avail).ToArray();
        if (!TryDecompressBounded(compressed, out var rawHeader) || rawHeader is not { Length: >= 12 })
            return false;

        // AoE2:DE decompressed header starts with 8-byte null-terminated version string ("VER 9.4\0") + float saveVersion
        var span = rawHeader.AsSpan();
        int nulIdx = span[..Math.Min(16, span.Length)].IndexOf((byte)0);
        string verStr = nulIdx > 0
            ? Encoding.ASCII.GetString(span[..nulIdx]).Trim()
            : string.Empty;

        if (!verStr.StartsWith("VER", StringComparison.OrdinalIgnoreCase))
            return false;

        float saveVersion = 0f;
        int verOffset = nulIdx + 1;
        if (verOffset + 4 <= span.Length)
            saveVersion = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(verOffset, 4));
        if (!float.IsFinite(saveVersion) || saveVersion < 0f || saveVersion > 500f)
            saveVersion = 0f;

        // Extract optional readable hints (map/player tags) encoded inside DE header strings
        string mapHint = ExtractTaggedHint(span, "map:") ?? ExtractTaggedHint(span, ".rms") ?? string.Empty;
        var players = ExtractTaggedList(span, "player:");

        summary = new Aoe2ReplaySummary(
            VersionString: verStr,
            SaveVersion: saveVersion,
            HeaderByteLength: rawHeader.Length,
            TotalFileBytes: totalFileBytes > 0 ? totalFileBytes : bytes.Length,
            MapOrScenarioHint: mapHint,
            DetectedPlayers: players);
        return true;
    }

    private static bool TryDecompressBounded(byte[] compressed, out byte[]? decompressed)
    {
        decompressed = null;
        // Try raw Deflate first (standard AoE2:DE format), then ZLib fallback
        if (TryDecompressStream(compressed, useZlib: false, out decompressed))
            return true;
        return TryDecompressStream(compressed, useZlib: true, out decompressed);
    }

    private static bool TryDecompressStream(byte[] compressed, bool useZlib, out byte[]? result)
    {
        result = null;
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using Stream decompressor = useZlib
                ? new ZLibStream(input, CompressionMode.Decompress, leaveOpen: false)
                : new DeflateStream(input, CompressionMode.Decompress, leaveOpen: false);
            using var output = new MemoryStream(8192);
            var chunk = new byte[8192];
            int total = 0;
            while (true)
            {
                int n = decompressor.Read(chunk, 0, chunk.Length);
                if (n <= 0) break;
                total += n;
                if (total > MaxDecompressedHeaderBytes)
                    return false; // anti zip-bomb guard
                output.Write(chunk, 0, n);
            }
            result = output.ToArray();
            return result.Length >= 12;
        }
        catch
        {
            return false;
        }
    }

    private static string? ExtractTaggedHint(ReadOnlySpan<byte> raw, string marker)
    {
        var ascii = Encoding.Latin1.GetString(raw[..Math.Min(raw.Length, 32_768)]);
        int idx = ascii.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;

        if (marker.StartsWith('.'))
        {
            int start = idx;
            while (start > 0 && IsFilenameChar(ascii[start - 1]) && idx - start < 40)
                start--;
            return ascii[start..(idx + marker.Length)].Trim();
        }

        int valStart = idx + marker.Length;
        int end = valStart;
        while (end < ascii.Length && ascii[end] >= 32 && ascii[end] < 127 && ascii[end] != ';' && ascii[end] != '|' && end - valStart < 36)
            end++;
        return end > valStart ? ascii[valStart..end].Trim() : null;
    }

    private static List<string> ExtractTaggedList(ReadOnlySpan<byte> raw, string marker)
    {
        var list = new List<string>(4);
        var ascii = Encoding.Latin1.GetString(raw[..Math.Min(raw.Length, 32_768)]);
        int searchPos = 0;
        while (searchPos < ascii.Length && list.Count < 8)
        {
            int idx = ascii.IndexOf(marker, searchPos, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) break;
            int valStart = idx + marker.Length;
            int end = valStart;
            while (end < ascii.Length && ascii[end] >= 32 && ascii[end] < 127 && ascii[end] != ';' && ascii[end] != '|' && end - valStart < 28)
                end++;
            if (end > valStart)
            {
                var name = ascii[valStart..end].Trim();
                if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    list.Add(name);
            }
            searchPos = end + 1;
        }
        return list;
    }

    private static bool IsFilenameChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '-' or ' ';
}
