using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HUDMind.Core.AI;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using HUDMind.Core.Overlay;

namespace HUDMind.Core.Community;

public sealed record CommunityPackContents(
    string? KnowledgeBaseMarkdown = null,
    string? CustomRulesMarkdown = null,
    string? BuildOrdersJson = null,
    IReadOnlyList<OverlayHudWidget>? HudWidgets = null,
    byte[]? OnnxModelBytes = null,
    string OnnxFileName = "model.onnx"
);

public sealed record CommunityPackValidationResult(
    bool IsValid,
    string ErrorMessage,
    CommunityPackManifest? Manifest,
    string ArchiveSha256,
    CommunityPackContents? Contents
);

/// <summary>
/// Security-hardened, zero-NuGet codec for declarative <c>.hudpack</c> community coaching cartridges
/// (ISO/IEC 27034 compliant: strict declarative allowlist, zero executable payloads, Zip-Slip CWE-22
/// protection, Zip-Bomb CWE-409 caps, per-file SHA-256 verification, and prompt-injection sanitization).
/// </summary>
public static partial class CommunityPackCodec
{
    public const int MaxEntries = 24;
    public const long MaxArchiveBytes = 50L * 1024 * 1024;
    public const long MaxTotalUncompressedBytes = 64L * 1024 * 1024;
    public const int MaxTextEntryBytes = 256 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".md", ".txt", ".onnx"
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{2,48}$", RegexOptions.Compiled)]
    private static partial Regex SafeSlugRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled)]
    private static partial Regex SemVerRegex();

    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.Compiled)]
    private static partial Regex Sha256HexRegex();

    public static (bool Ok, string Error, string ArchiveSha256) ExportPack(
        CommunityPackManifest manifest,
        CommunityPackContents contents,
        string outputPath)
    {
        var (okMeta, metaErr) = ValidateManifestFields(manifest);
        if (!okMeta)
            return (false, metaErr, string.Empty);

        try
        {
            if (File.Exists(outputPath) && (File.GetAttributes(outputPath) & FileAttributes.ReparsePoint) != 0)
                return (false, "Output path cannot be a symbolic link.", string.Empty);

            var payloadFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(contents.KnowledgeBaseMarkdown))
            {
                var safeKb = CoachContentGuard.SanitizeInstructionMarkdown(contents.KnowledgeBaseMarkdown);
                payloadFiles["knowledge_base.md"] = Encoding.UTF8.GetBytes(safeKb);
            }

            if (!string.IsNullOrWhiteSpace(contents.CustomRulesMarkdown))
            {
                var safeRules = CoachContentGuard.SanitizeInstructionMarkdown(contents.CustomRulesMarkdown);
                payloadFiles["custom_rules.md"] = Encoding.UTF8.GetBytes(safeRules);
            }

            if (!string.IsNullOrWhiteSpace(contents.BuildOrdersJson))
            {
                using var _ = JsonDocument.Parse(contents.BuildOrdersJson);
                payloadFiles["build_orders.json"] = Encoding.UTF8.GetBytes(contents.BuildOrdersJson.Trim());
            }

            if (contents.HudWidgets is { Count: > 0 })
            {
                var cleanWidgets = contents.HudWidgets
                    .Select((w, i) => OverlayWidgetRegistry.SanitizeWidget(w, $"community:{manifest.PackId}", i))
                    .Where(w => w is not null)
                    .Cast<OverlayHudWidget>()
                    .ToList();
                if (cleanWidgets.Count > 0)
                    payloadFiles["hud_widgets.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(cleanWidgets, JsonOpts));
            }

            if (contents.OnnxModelBytes is { Length: > 0 })
            {
                if (contents.OnnxModelBytes.Length > MaxArchiveBytes)
                    return (false, "ONNX model exceeds 50 MB package limit.", string.Empty);
                var onnxName = Path.GetFileName(string.IsNullOrWhiteSpace(contents.OnnxFileName) ? "model.onnx" : contents.OnnxFileName);
                if (!onnxName.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
                    return (false, "Trained model file must strictly use the .onnx extension.", string.Empty);
                payloadFiles[onnxName] = contents.OnnxModelBytes;
                manifest.ModelSpecs ??= new CommunityModelSpecs();
                manifest.ModelSpecs.Format = "onnx";
                manifest.ModelSpecs.FileName = onnxName;
                manifest.ModelSpecs.Sha256 = ComputeSha256Hex(contents.OnnxModelBytes);
            }

            if (payloadFiles.Count == 0)
                return (false, "Pack must include at least one declarative asset (knowledge_base.md, widgets, build_orders.json, or .onnx).", string.Empty);

            manifest.FileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, data) in payloadFiles)
                manifest.FileHashes[name] = ComputeSha256Hex(data);

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tmpPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteZipEntry(zip, "manifest.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest, JsonOpts)));
                foreach (var (name, data) in payloadFiles)
                    WriteZipEntry(zip, name, data);
            }

            string archiveSha = ComputeFileSha256Hex(tmpPath);
            File.Move(tmpPath, outputPath, overwrite: true);
            return (true, string.Empty, archiveSha);
        }
        catch (Exception ex)
        {
            return (false, $"Failed exporting .hudpack: {ex.Message}", string.Empty);
        }
    }

    public static CommunityPackValidationResult InspectAndValidateFile(string packPath, string? expectedArchiveSha256 = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(packPath) || !File.Exists(packPath))
                return new(false, "Pack file not found.", null, string.Empty, null);

            var fi = new FileInfo(packPath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return new(false, "Symbolic links are not permitted for .hudpack files.", null, string.Empty, null);
            if (fi.Length <= 0 || fi.Length > MaxArchiveBytes)
                return new(false, $"Pack file size out of safe bounds (1B .. {MaxArchiveBytes / (1024 * 1024)} MB).", null, string.Empty, null);

            string actualArchiveSha = ComputeFileSha256Hex(packPath);
            if (!string.IsNullOrWhiteSpace(expectedArchiveSha256))
            {
                if (!Sha256HexRegex().IsMatch(expectedArchiveSha256.Trim()))
                    return new(false, "Expected SHA-256 format is invalid.", null, actualArchiveSha, null);
                if (!string.Equals(actualArchiveSha, expectedArchiveSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    return new(false, $"Archive SHA-256 mismatch (expected {expectedArchiveSha256[..12]}..., got {actualArchiveSha[..12]}...).", null, actualArchiveSha, null);
            }

            using var fs = new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return InspectAndValidateStream(fs, actualArchiveSha);
        }
        catch (Exception ex)
        {
            return new(false, $"Invalid or corrupted .hudpack archive: {ex.Message}", null, string.Empty, null);
        }
    }

    public static CommunityPackValidationResult InspectAndValidateStream(Stream zipStream, string archiveSha256 = "")
    {
        try
        {
            using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries)
                return new(false, $"Pack entry count out of bounds (1..{MaxEntries}).", null, archiveSha256, null);

            long totalUncompressed = 0;
            var entriesBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in zip.Entries)
            {
                string normName = (entry.FullName ?? string.Empty).Replace('\\', '/').Trim();
                // Strict Zip-Slip (CWE-22) & flat root structure enforcement
                if (string.IsNullOrWhiteSpace(normName) ||
                    normName.Contains("..", StringComparison.Ordinal) ||
                    normName.StartsWith('/') ||
                    normName.Contains('/', StringComparison.Ordinal) ||
                    normName.Contains(':', StringComparison.Ordinal))
                {
                    return new(false, $"Unsafe archive entry path rejected (CWE-22): '{entry.FullName}'.", null, archiveSha256, null);
                }

                string ext = Path.GetExtension(normName);
                if (!AllowedExtensions.Contains(ext))
                    return new(false, $"Forbidden file type rejected (zero executable code policy): '{normName}'.", null, archiveSha256, null);

                bool isOnnx = ext.Equals(".onnx", StringComparison.OrdinalIgnoreCase);
                long maxEntry = isOnnx ? MaxArchiveBytes : MaxTextEntryBytes;

                using var es = entry.Open();
                using var ms = new MemoryStream();
                var buf = new byte[8192];
                long entryRead = 0;
                while (true)
                {
                    int n = es.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    entryRead += n;
                    totalUncompressed += n;
                    if (entryRead > maxEntry || totalUncompressed > MaxTotalUncompressedBytes)
                        return new(false, $"Archive exceeds safe decompression limit (CWE-409): '{normName}'.", null, archiveSha256, null);
                    ms.Write(buf, 0, n);
                }

                entriesBytes[normName] = ms.ToArray();
            }

            if (!entriesBytes.TryGetValue("manifest.json", out var manifestBytes))
                return new(false, "Missing required manifest.json.", null, archiveSha256, null);

            var manifest = JsonSerializer.Deserialize<CommunityPackManifest>(manifestBytes, JsonOpts);
            if (manifest is null)
                return new(false, "Unable to parse manifest.json.", null, archiveSha256, null);

            var (okMeta, metaErr) = ValidateManifestFields(manifest);
            if (!okMeta)
                return new(false, metaErr, null, archiveSha256, null);

            if (manifest.FileHashes is null || manifest.FileHashes.Count == 0)
                return new(false, "manifest.json must declare SHA-256 hashes for every payload file.", null, archiveSha256, null);

            // Verify every non-manifest file matches its declared SHA-256 hash
            foreach (var (name, bytes) in entriesBytes)
            {
                if (name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!manifest.FileHashes.TryGetValue(name, out var declaredHash) || !Sha256HexRegex().IsMatch(declaredHash))
                    return new(false, $"Payload file '{name}' is missing a valid SHA-256 entry in manifest.json.", null, archiveSha256, null);

                string computed = ComputeSha256Hex(bytes);
                if (!string.Equals(computed, declaredHash, StringComparison.OrdinalIgnoreCase))
                    return new(false, $"Integrity check failed: SHA-256 mismatch for '{name}'.", null, archiveSha256, null);
            }

            // Ensure no declared file is missing from the archive
            foreach (var declaredFile in manifest.FileHashes.Keys)
            {
                if (!entriesBytes.ContainsKey(declaredFile))
                    return new(false, $"Declared file '{declaredFile}' is missing from archive.", null, archiveSha256, null);
            }

            string? kb = entriesBytes.TryGetValue("knowledge_base.md", out var kbB)
                ? CoachContentGuard.SanitizeInstructionMarkdown(Encoding.UTF8.GetString(kbB))
                : null;
            string? rules = entriesBytes.TryGetValue("custom_rules.md", out var rB)
                ? CoachContentGuard.SanitizeInstructionMarkdown(Encoding.UTF8.GetString(rB))
                : null;
            string? boJson = entriesBytes.TryGetValue("build_orders.json", out var boB)
                ? Encoding.UTF8.GetString(boB)
                : null;

            List<OverlayHudWidget>? widgets = null;
            if (entriesBytes.TryGetValue("hud_widgets.json", out var wB))
            {
                var rawW = JsonSerializer.Deserialize<List<OverlayHudWidget>>(wB, JsonOpts);
                if (rawW is not null)
                {
                    widgets = rawW
                        .Select((w, idx) => OverlayWidgetRegistry.SanitizeWidget(w, $"community:{manifest.PackId}", idx))
                        .Where(w => w is not null)
                        .Cast<OverlayHudWidget>()
                        .ToList();
                }
            }

            byte[]? onnxBytes = null;
            string onnxName = "model.onnx";
            var onnxEntry = entriesBytes.FirstOrDefault(kv => kv.Key.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase));
            if (onnxEntry.Value is { Length: > 0 })
            {
                onnxName = onnxEntry.Key;
                onnxBytes = onnxEntry.Value;
            }

            return new(
                true,
                string.Empty,
                manifest,
                archiveSha256,
                new CommunityPackContents(kb, rules, boJson, widgets, onnxBytes, onnxName));
        }
        catch (Exception ex)
        {
            return new(false, $"Validation failed: {ex.Message}", null, archiveSha256, null);
        }
    }

    public static (bool Ok, string Message, InstalledCommunityPackInfo? Installed) InstallValidatedPack(
        CommunityPackValidationResult validated,
        ConfigRepository repo)
    {
        if (!validated.IsValid || validated.Manifest is null || validated.Contents is null)
            return (false, validated.ErrorMessage, null);

        var m = validated.Manifest;
        var c = validated.Contents;
        try
        {
            var gameDir = Path.Combine(repo.ProfilesDir, m.GameId);
            var packsRoot = Path.Combine(gameDir, "community_packs");
            var targetDir = Path.Combine(packsRoot, m.PackId);

            if (Directory.Exists(packsRoot) && (new DirectoryInfo(packsRoot).Attributes & FileAttributes.ReparsePoint) != 0)
                return (false, "Refusing to install into symlinked community_packs directory.", null);

            Directory.CreateDirectory(targetDir);
            if ((new DirectoryInfo(targetDir).Attributes & FileAttributes.ReparsePoint) != 0)
                return (false, "Refusing to install into symlinked pack directory.", null);

            long totalBytes = 0;
            void WriteAtomic(string fileName, byte[] data)
            {
                var dest = Path.Combine(targetDir, fileName);
                var tmp = $"{dest}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(tmp, data);
                File.Move(tmp, dest, overwrite: true);
                totalBytes += data.Length;
            }

            WriteAtomic("manifest.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(m, JsonOpts)));
            if (!string.IsNullOrWhiteSpace(c.KnowledgeBaseMarkdown))
                WriteAtomic("knowledge_base.md", Encoding.UTF8.GetBytes(c.KnowledgeBaseMarkdown));
            if (!string.IsNullOrWhiteSpace(c.CustomRulesMarkdown))
                WriteAtomic("custom_rules.md", Encoding.UTF8.GetBytes(c.CustomRulesMarkdown));
            if (!string.IsNullOrWhiteSpace(c.BuildOrdersJson))
                WriteAtomic("build_orders.json", Encoding.UTF8.GetBytes(c.BuildOrdersJson));
            if (c.HudWidgets is { Count: > 0 })
                WriteAtomic("hud_widgets.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c.HudWidgets, JsonOpts)));
            if (c.OnnxModelBytes is { Length: > 0 })
                WriteAtomic(Path.GetFileName(c.OnnxFileName), c.OnnxModelBytes);

            var info = new InstalledCommunityPackInfo(m, targetDir, c.OnnxModelBytes is { Length: > 0 }, totalBytes);
            return (true, $"Installed community pack '{m.Name}' v{m.Version} for {m.GameId}.", info);
        }
        catch (Exception ex)
        {
            return (false, $"Install failed: {ex.Message}", null);
        }
    }

    public static List<InstalledCommunityPackInfo> ListInstalledPacks(ConfigRepository repo)
    {
        var result = new List<InstalledCommunityPackInfo>();
        try
        {
            if (!Directory.Exists(repo.ProfilesDir))
                return result;

            foreach (var gameDir in Directory.EnumerateDirectories(repo.ProfilesDir))
            {
                var packsRoot = Path.Combine(gameDir, "community_packs");
                if (!Directory.Exists(packsRoot)) continue;
                var prInfo = new DirectoryInfo(packsRoot);
                if ((prInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                foreach (var packDir in Directory.EnumerateDirectories(packsRoot))
                {
                    var pdInfo = new DirectoryInfo(packDir);
                    if ((pdInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var manifestPath = Path.Combine(packDir, "manifest.json");
                    if (!File.Exists(manifestPath)) continue;
                    try
                    {
                        var manifest = JsonSerializer.Deserialize<CommunityPackManifest>(File.ReadAllText(manifestPath, Encoding.UTF8), JsonOpts);
                        if (manifest is null || !ValidateManifestFields(manifest).Ok) continue;
                        bool hasOnnx = Directory.EnumerateFiles(packDir, "*.onnx").Any();
                        long bytes = Directory.EnumerateFiles(packDir).Sum(f => new FileInfo(f).Length);
                        result.Add(new InstalledCommunityPackInfo(manifest, packDir, hasOnnx, bytes));
                    }
                    catch { }
                }
            }
        }
        catch { }

        return result.OrderBy(p => p.Manifest.GameId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase)
                     .ToList();
    }

    public static bool UninstallPack(string gameId, string packId, ConfigRepository repo)
    {
        var cleanGame = gameId ?? string.Empty;
        var cleanPack = packId ?? string.Empty;
        if (!SafeSlugRegex().IsMatch(cleanGame) || !SafeSlugRegex().IsMatch(cleanPack))
            return false;
        try
        {
            var target = Path.Combine(repo.ProfilesDir, cleanGame, "community_packs", cleanPack);
            if (!Directory.Exists(target))
                return false;
            var di = new DirectoryInfo(target);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            Directory.Delete(target, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static (bool Ok, string Error) ValidateManifestFields(CommunityPackManifest? m)
    {
        if (m is null)
            return (false, "Manifest is null.");
        if (!SafeSlugRegex().IsMatch(m.PackId ?? string.Empty))
            return (false, "Invalid pack_id (must be 3-49 lowercase alphanumeric/dash/underscore chars).");
        if (!SafeSlugRegex().IsMatch(m.GameId ?? string.Empty))
            return (false, "Invalid game_id slug.");
        if (!SemVerRegex().IsMatch(m.Version ?? string.Empty))
            return (false, "Version must follow SemVer (e.g. 1.0.0).");
        if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 64)
            return (false, "Pack name must be 1..64 characters.");
        if (string.IsNullOrWhiteSpace(m.Author) || m.Author.Length > 40)
            return (false, "Pack author must be 1..40 characters.");
        if ((m.Description ?? string.Empty).Length > 400)
            return (false, "Pack description must be <= 400 characters.");
        return (true, string.Empty);
    }

    public static string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string ComputeFileSha256Hex(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static void WriteZipEntry(ZipArchive zip, string entryName, byte[] data)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var s = entry.Open();
        s.Write(data, 0, data.Length);
    }
}
