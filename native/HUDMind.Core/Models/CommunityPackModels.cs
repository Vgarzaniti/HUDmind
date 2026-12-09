using System.Text.Json.Serialization;

namespace HUDMind.Core.Models;

/// <summary>
/// Declarative specification for an optional trained local vision model (strictly ONNX — zero executable code).
/// </summary>
public sealed class CommunityModelSpecs
{
    [JsonPropertyName("format")]
    public string Format { get; set; } = "onnx";

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = "model.onnx";

    [JsonPropertyName("input_shape")]
    public string InputShape { get; set; } = string.Empty;

    [JsonPropertyName("classes")]
    public List<string> Classes { get; set; } = [];

    [JsonPropertyName("trained_samples")]
    public int TrainedSamples { get; set; }

    [JsonPropertyName("hardware_requirement")]
    public string HardwareRequirement { get; set; } = "CPU / DirectML";

    [JsonPropertyName("license")]
    public string License { get; set; } = "MIT";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>
/// Declarative manifest stored inside every <c>.hudpack</c> community coaching package.
/// Lives in <c>HUDMind.Core.Models</c> so release Obfuscar skips JSON property renaming cleanly.
/// </summary>
public sealed class CommunityPackManifest
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("pack_id")]
    public string PackId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("game_id")]
    public string GameId { get; set; } = "universal";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "Community";

    [JsonPropertyName("pack_kind")]
    public string PackKind { get; set; } = "playbook"; // playbook | build_orders | hud_preset | vision_onnx | hybrid

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("target_rank_tier")]
    public string TargetRankTier { get; set; } = "All Ranks";

    [JsonPropertyName("target_resolution")]
    public string TargetResolution { get; set; } = "Any";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "bilingual";

    [JsonPropertyName("hardware_requirements")]
    public string HardwareRequirements { get; set; } = "0% GPU · CPU only";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    [JsonPropertyName("model_specs")]
    public CommunityModelSpecs? ModelSpecs { get; set; }

    [JsonPropertyName("file_hashes")]
    public Dictionary<string, string> FileHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("created_at_utc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Catalog entry published in <c>community-hub/index.json</c> (GitHub-hosted, $0 infrastructure).
/// Supports live 👍/👎 voting and community review threads via GitHub Issues/Discussions.
/// </summary>
public sealed class CommunityHubEntry
{
    [JsonPropertyName("pack_id")]
    public string PackId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("game_id")]
    public string GameId { get; set; } = "universal";

    [JsonPropertyName("pack_kind")]
    public string PackKind { get; set; } = "playbook";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "Community";

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("target_rank_tier")]
    public string TargetRankTier { get; set; } = "All Ranks";

    [JsonPropertyName("target_resolution")]
    public string TargetResolution { get; set; } = "Any";

    [JsonPropertyName("hardware_requirements")]
    public string HardwareRequirements { get; set; } = "0% GPU · CPU only";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "bilingual";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    [JsonPropertyName("download_url")]
    public string DownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("issue_number")]
    public int IssueNumber { get; set; }

    [JsonPropertyName("verified")]
    public bool Verified { get; set; }

    [JsonPropertyName("model_specs")]
    public CommunityModelSpecs? ModelSpecs { get; set; }

    [JsonPropertyName("likes_count")]
    public int LikesCount { get; set; }

    [JsonPropertyName("dislikes_count")]
    public int DislikesCount { get; set; }

    [JsonPropertyName("comments_count")]
    public int CommentsCount { get; set; }

    [JsonPropertyName("inline_knowledge_markdown")]
    public string? InlineKnowledgeMarkdown { get; set; }

    [JsonPropertyName("inline_widgets")]
    public List<OverlayHudWidget>? InlineWidgets { get; set; }
}

public sealed class CommunityHubCatalog
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("packs")]
    public List<CommunityHubEntry> Packs { get; set; } = [];
}

public sealed record InstalledCommunityPackInfo(
    CommunityPackManifest Manifest,
    string DirectoryPath,
    bool HasOnnxModel,
    long InstalledBytes
);
