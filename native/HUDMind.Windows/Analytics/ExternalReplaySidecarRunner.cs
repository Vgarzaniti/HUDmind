using System.Diagnostics;
using System.Text.Json;
using HUDMind.Core.Modules;

namespace HUDMind.Windows.Analytics;

/// <summary>
/// CWE-78-safe, read-only adapter that discovers and executes optional external pro replay analyzer CLIs
/// (<c>rrrocket.exe</c> / Boxcars for Rocket League 3D stream, <c>demoinfocs.exe</c> for CS2 tick demos,
/// <c>mgz-summary.exe</c> for AoE2:DE records) strictly inside a trusted local tools folder.
/// Uses <see cref="ProcessStartInfo.ArgumentList"/> (zero shell invocation), rejects symlinks/UNC paths,
/// enforces a strict timeout and output cap, and falls back silently to built-in C# parsers when absent.
/// </summary>
public sealed class ExternalReplaySidecarRunner : IExternalReplaySidecar
{
    public const int DefaultTimeoutMs = 12_000;
    private const int MaxStdoutChars = 2 * 1024 * 1024;

    private readonly string _toolsDirectory;
    private readonly int _timeoutMs;

    public ExternalReplaySidecarRunner(string? toolsDirectory = null, int timeoutMs = DefaultTimeoutMs)
    {
        _toolsDirectory = string.IsNullOrWhiteSpace(toolsDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HUDMind", "tools")
            : toolsDirectory.Trim();
        _timeoutMs = Math.Clamp(timeoutMs, 1500, 30_000);
    }

    public string ToolsDirectory => _toolsDirectory;

    public string? ResolveToolExecutable(string gameId)
    {
        if (!IsSafeLocalDirectory(_toolsDirectory))
            return null;

        string[] candidates = gameId.Trim().ToLowerInvariant() switch
        {
            "rocket_league" => ["rrrocket.exe", "boxcars.exe"],
            "cs2" => ["demoinfocs.exe", "cs2-demo-stats.exe"],
            "aoe2_de" => ["mgz-summary.exe", "aoe2-record-cli.exe"],
            _ => []
        };

        foreach (var exeName in candidates)
        {
            var full = Path.Combine(_toolsDirectory, exeName);
            if (!File.Exists(full)) continue;
            var fi = new FileInfo(full);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if (!full.StartsWith(_toolsDirectory, StringComparison.OrdinalIgnoreCase)) continue;
            return full;
        }

        return null;
    }

    public async Task<IReadOnlyDictionary<string, double>?> TryAnalyzeReplayAsync(
        string gameId,
        string replayFilePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(replayFilePath))
            return null;

        var toolExe = ResolveToolExecutable(gameId);
        if (toolExe is null)
            return null;

        if (!IsSafeLocalReplayFile(replayFilePath))
            return null;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = toolExe,
                WorkingDirectory = _toolsDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            string g = gameId.Trim().ToLowerInvariant();
            if (g == "rocket_league")
            {
                psi.ArgumentList.Add("--network-parse");
                psi.ArgumentList.Add(replayFilePath);
            }
            else if (g == "cs2")
            {
                psi.ArgumentList.Add("--demo");
                psi.ArgumentList.Add(replayFilePath);
                psi.ArgumentList.Add("--json");
            }
            else
            {
                psi.ArgumentList.Add(replayFilePath);
            }

            using var proc = Process.Start(psi);
            if (proc is null)
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_timeoutMs);

            var readOutTask = ReadBoundedAsync(proc.StandardOutput, MaxStdoutChars, timeoutCts.Token);
            var drainErrTask = ReadBoundedAsync(proc.StandardError, 8192, timeoutCts.Token);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                return null;
            }

            var stdout = await readOutTask.ConfigureAwait(false);
            _ = await drainErrTask.ConfigureAwait(false);

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
                return null;

            return TryExtractFlatNumericMetrics(stdout);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyDictionary<string, double>? TryExtractFlatNumericMetrics(string jsonText)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            CollectNumbers(doc.RootElement, string.Empty, result, depth: 0);
            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CollectNumbers(JsonElement el, string prefix, Dictionary<string, double> sink, int depth)
    {
        if (depth > 2 || sink.Count >= 24)
            return;

        if (el.ValueKind != JsonValueKind.Object)
            return;

        foreach (var prop in el.EnumerateObject())
        {
            if (sink.Count >= 24) break;
            string key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}_{prop.Name}";
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out double dv) && double.IsFinite(dv))
            {
                sink[key] = Math.Round(dv, 2);
            }
            else if (prop.Value.ValueKind == JsonValueKind.Object &&
                     (prop.Name.Equals("stats", StringComparison.OrdinalIgnoreCase) ||
                      prop.Name.Equals("summary", StringComparison.OrdinalIgnoreCase) ||
                      prop.Name.Equals("metrics", StringComparison.OrdinalIgnoreCase) ||
                      prop.Name.Equals("properties", StringComparison.OrdinalIgnoreCase)))
            {
                CollectNumbers(prop.Value, string.Empty, sink, depth + 1);
            }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int maxChars, CancellationToken ct)
    {
        var buf = new char[4096];
        var sb = new System.Text.StringBuilder(Math.Min(maxChars, 16384));
        while (sb.Length < maxChars)
        {
            int n = await reader.ReadAsync(buf.AsMemory(0, Math.Min(buf.Length, maxChars - sb.Length)), ct).ConfigureAwait(false);
            if (n <= 0) break;
            sb.Append(buf, 0, n);
        }
        return sb.ToString();
    }

    public static bool IsSafeLocalDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return false;
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            return false;
        try
        {
            var di = new DirectoryInfo(path);
            return (di.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }

    public static bool IsSafeLocalReplayFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return false;
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            return false;
        var ext = Path.GetExtension(path);
        if (!ext.Equals(".replay", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".dem", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".aoe2record", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        try
        {
            var fi = new FileInfo(path);
            return (fi.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }
}
