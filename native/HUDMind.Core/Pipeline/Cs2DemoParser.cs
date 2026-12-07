using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using HUDMind.Core.AI;

namespace HUDMind.Core.Pipeline;

public sealed record Cs2DemoSummary(
    string DemoStamp,
    int NetworkProtocol,
    string ServerName,
    string ClientName,
    string MapName,
    string GameDirectory,
    float PlaybackTimeSeconds,
    int PlaybackTicks,
    int PlaybackFrames)
{
    public string FormatForPostMatchPrompt(bool isEn, IReadOnlyDictionary<string, double>? sidecarMetrics = null)
    {
        var sb = new StringBuilder(360);
        string map = string.IsNullOrWhiteSpace(MapName) ? "UnknownMap" : CoachingPersonaBuilder.SanitizeField(MapName, 36);
        string client = string.IsNullOrWhiteSpace(ClientName) ? string.Empty : $" · {CoachingPersonaBuilder.SanitizeField(ClientName, 24)}";
        string dur = PlaybackTimeSeconds > 1.0f
            ? $"{(int)(PlaybackTimeSeconds / 60)}:{(int)(PlaybackTimeSeconds % 60):00}"
            : "?";

        sb.Append(isEn
            ? $"Official CS2 Demo ({map}{client}, dur={dur}, ticks={PlaybackTicks})"
            : $"Demo oficial CS2 ({map}{client}, dur={dur}, ticks={PlaybackTicks})");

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
/// Passive, zero-NuGet, 100% read-only binary parser for Source 2 Counter-Strike 2 <c>.dem</c> files.
/// Validates the official <c>PBDEMS2\0</c> magic and decodes Protobuf <c>CDemoFileHeader</c>
/// (plus optional <c>CDemoFileInfo</c>) without ever reading game memory or injecting code.
/// </summary>
public static class Cs2DemoParser
{
    public const int MaxHeaderScanBytes = 524_288;
    private static ReadOnlySpan<byte> Source2Magic => "PBDEMS2\0"u8;

    public static bool HasRecentDemoFile(string directory, TimeSpan maxAge)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return false;
            var di = new DirectoryInfo(directory);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            var cutoff = DateTime.UtcNow - (maxAge > TimeSpan.Zero ? maxAge : TimeSpan.FromMinutes(60));
            foreach (var fi in di.EnumerateFiles("*.dem", SearchOption.TopDirectoryOnly))
            {
                if ((fi.Attributes & FileAttributes.ReparsePoint) == 0 && fi.LastWriteTimeUtc >= cutoff)
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static bool TryFindLatestRecentDemo(
        string directory,
        TimeSpan maxAge,
        out Cs2DemoSummary? summary,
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
            foreach (var fi in di.EnumerateFiles("*.dem", SearchOption.TopDirectoryOnly))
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

    public static bool TryParseFile(string demoPath, out Cs2DemoSummary? summary)
    {
        summary = null;
        try
        {
            if (string.IsNullOrWhiteSpace(demoPath) || !File.Exists(demoPath))
                return false;
            var fi = new FileInfo(demoPath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length < 24)
                return false;

            using var fs = new FileStream(demoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int toRead = (int)Math.Min(fs.Length, MaxHeaderScanBytes);
            var buf = new byte[toRead];
            int totalRead = 0;
            while (totalRead < toRead)
            {
                int n = fs.Read(buf, totalRead, toRead - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }

            if (!TryParseHeader(buf.AsSpan(0, totalRead), out var header) || header is null)
                return false;

            // Optional CDemoFileInfo trailer lookup when offset is valid inside file
            if (totalRead >= 16)
            {
                int fileInfoOffset = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(8, 4));
                if (fileInfoOffset > 16 && fileInfoOffset < fs.Length - 8 && fs.Length - fileInfoOffset <= 262_144)
                {
                    fs.Seek(fileInfoOffset, SeekOrigin.Begin);
                    int infoLen = (int)Math.Min(fs.Length - fileInfoOffset, 65_536);
                    var infoBuf = new byte[infoLen];
                    int got = fs.Read(infoBuf, 0, infoLen);
                    if (got > 8 && TryParseFileInfoFrame(infoBuf.AsSpan(0, got), out float pTime, out int pTicks, out int pFrames))
                    {
                        header = header with
                        {
                            PlaybackTimeSeconds = pTime > 0 ? pTime : header.PlaybackTimeSeconds,
                            PlaybackTicks = pTicks > 0 ? pTicks : header.PlaybackTicks,
                            PlaybackFrames = pFrames > 0 ? pFrames : header.PlaybackFrames
                        };
                    }
                }
            }

            summary = header;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseHeader(ReadOnlySpan<byte> bytes, out Cs2DemoSummary? summary)
    {
        summary = null;
        if (bytes.Length < 20 || !bytes[..8].SequenceEqual(Source2Magic))
            return false;

        // Source 2 PBDEMS2 header: 8-byte magic + int32 fileInfoOffset + int32 spawngroupsOffset = 16 bytes
        int pos = 16;
        int fileInfoOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(8, 4));

        int framesScanned = 0;
        string demoStamp = "PBDEMS2";
        int netProto = 0;
        string serverName = string.Empty;
        string clientName = string.Empty;
        string mapName = string.Empty;
        string gameDir = string.Empty;
        float playbackTime = 0f;
        int playbackTicks = 0;
        int playbackFrames = 0;
        bool foundHeader = false;

        while (pos < bytes.Length && framesScanned++ < 12)
        {
            if (!TryReadVarint(bytes, ref pos, out ulong rawCmd) ||
                !TryReadVarint(bytes, ref pos, out _) || // tick
                !TryReadVarint(bytes, ref pos, out ulong rawSize))
            {
                break;
            }

            int msgSize = rawSize > int.MaxValue ? -1 : (int)rawSize;
            if (msgSize < 0 || pos + msgSize > bytes.Length)
                break;

            bool isCompressed = (rawCmd & 0x40UL) != 0;
            int cmd = (int)(rawCmd & ~0x40UL);
            var payload = bytes.Slice(pos, msgSize);
            pos += msgSize;

            if (cmd == 1 && !isCompressed) // DEM_FileHeader
            {
                DecodeDemoFileHeaderProtobuf(
                    payload,
                    ref demoStamp,
                    ref netProto,
                    ref serverName,
                    ref clientName,
                    ref mapName,
                    ref gameDir);
                foundHeader = true;
                break;
            }
        }

        if (!foundHeader)
            return false;

        if (fileInfoOffset > 16 && fileInfoOffset < bytes.Length - 4)
        {
            if (TryParseFileInfoFrame(bytes[fileInfoOffset..], out float pt, out int tk, out int fr))
            {
                playbackTime = pt;
                playbackTicks = tk;
                playbackFrames = fr;
            }
        }

        summary = new Cs2DemoSummary(
            DemoStamp: demoStamp,
            NetworkProtocol: netProto,
            ServerName: serverName,
            ClientName: clientName,
            MapName: mapName,
            GameDirectory: gameDir,
            PlaybackTimeSeconds: playbackTime,
            PlaybackTicks: playbackTicks,
            PlaybackFrames: playbackFrames);
        return true;
    }

    private static bool TryParseFileInfoFrame(ReadOnlySpan<byte> slice, out float playbackTime, out int playbackTicks, out int playbackFrames)
    {
        playbackTime = 0f;
        playbackTicks = 0;
        playbackFrames = 0;

        int pos = 0;
        if (!TryReadVarint(slice, ref pos, out ulong rawCmd) ||
            !TryReadVarint(slice, ref pos, out _) ||
            !TryReadVarint(slice, ref pos, out ulong rawSize))
        {
            return false;
        }

        bool isCompressed = (rawCmd & 0x40UL) != 0;
        int cmd = (int)(rawCmd & ~0x40UL);
        int size = rawSize > int.MaxValue ? -1 : (int)rawSize;
        if (isCompressed || cmd != 2 || size <= 0 || pos + size > slice.Length) // DEM_FileInfo = 2
            return false;

        var msg = slice.Slice(pos, size);
        int p = 0;
        while (p < msg.Length)
        {
            if (!TryReadVarint(msg, ref p, out ulong key)) break;
            int field = (int)(key >> 3);
            int wire = (int)(key & 0x7);

            if (field == 1 && wire == 5 && p + 4 <= msg.Length)
            {
                playbackTime = BinaryPrimitives.ReadSingleLittleEndian(msg.Slice(p, 4));
                p += 4;
            }
            else if (field == 2 && wire == 0 && TryReadVarint(msg, ref p, out ulong vTicks))
            {
                playbackTicks = (int)Math.Min(vTicks, int.MaxValue);
            }
            else if (field == 3 && wire == 0 && TryReadVarint(msg, ref p, out ulong vFrames))
            {
                playbackFrames = (int)Math.Min(vFrames, int.MaxValue);
            }
            else if (!SkipProtobufField(msg, ref p, wire))
            {
                break;
            }
        }

        return playbackTime > 0 || playbackTicks > 0 || playbackFrames > 0;
    }

    private static void DecodeDemoFileHeaderProtobuf(
        ReadOnlySpan<byte> msg,
        ref string demoStamp,
        ref int netProto,
        ref string serverName,
        ref string clientName,
        ref string mapName,
        ref string gameDir)
    {
        int p = 0;
        while (p < msg.Length)
        {
            if (!TryReadVarint(msg, ref p, out ulong key)) break;
            int field = (int)(key >> 3);
            int wire = (int)(key & 0x7);

            if (wire == 2) // length-delimited string
            {
                if (!TryReadVarint(msg, ref p, out ulong lenU) || lenU > 4096 || p + (int)lenU > msg.Length)
                    break;
                var str = Encoding.UTF8.GetString(msg.Slice(p, (int)lenU)).TrimEnd('\0');
                p += (int)lenU;
                switch (field)
                {
                    case 1: demoStamp = str; break;
                    case 3: serverName = str; break;
                    case 4: clientName = str; break;
                    case 5: mapName = str; break;
                    case 6: gameDir = str; break;
                }
            }
            else if (wire == 0 && field == 2)
            {
                if (!TryReadVarint(msg, ref p, out ulong v)) break;
                netProto = (int)Math.Min(v, int.MaxValue);
            }
            else if (!SkipProtobufField(msg, ref p, wire))
            {
                break;
            }
        }
    }

    private static bool SkipProtobufField(ReadOnlySpan<byte> msg, ref int pos, int wireType)
    {
        switch (wireType)
        {
            case 0:
                return TryReadVarint(msg, ref pos, out _);
            case 1:
                if (pos + 8 > msg.Length) return false;
                pos += 8;
                return true;
            case 2:
                if (!TryReadVarint(msg, ref pos, out ulong len) || len > (ulong)(msg.Length - pos)) return false;
                pos += (int)len;
                return true;
            case 5:
                if (pos + 4 > msg.Length) return false;
                pos += 4;
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> span, ref int pos, out ulong value)
    {
        value = 0;
        int shift = 0;
        while (pos < span.Length && shift <= 63)
        {
            byte b = span[pos++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return true;
            shift += 7;
        }
        return false;
    }
}
