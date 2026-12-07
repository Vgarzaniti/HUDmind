using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using HUDMind.Core.Security;

namespace HUDMind.Core.Community;

/// <summary>
/// $0-infrastructure GitHub-backed Community Pack &amp; Model Hub client.
/// Fetches the verified community catalog from GitHub, queries live 👍/👎 reactions and reviews
/// from GitHub Issues/Discussions, downloads and SHA-256 verifies <c>.hudpack</c> archives strictly
/// from allowlisted GitHub HTTPS origins, and generates 1-click submission URLs for contributors.
/// </summary>
public sealed class GitHubCommunityHubClient : IDisposable
{
    public const string DefaultOwner = "Vgarzaniti";
    public const string DefaultRepo = "HUDmind";
    public const string DefaultCatalogUrl = "https://raw.githubusercontent.com/Vgarzaniti/HUDmind/main/community-hub/index.json";

    private static readonly HashSet<string> AllowedGitHubHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "api.github.com",
        "raw.githubusercontent.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _owner;
    private readonly string _repo;
    private readonly string _catalogUrl;

    public GitHubCommunityHubClient(
        HttpClient? httpClient = null,
        string owner = DefaultOwner,
        string repo = DefaultRepo,
        string? catalogUrl = null)
    {
        _owner = string.IsNullOrWhiteSpace(owner) ? DefaultOwner : owner.Trim();
        _repo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo.Trim();
        _catalogUrl = string.IsNullOrWhiteSpace(catalogUrl) ? DefaultCatalogUrl : catalogUrl.Trim();
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("HUDMind-CommunityHub/1.9");
            _ownsHttp = true;
        }
    }

    public static bool IsAllowedGitHubDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !AllowedGitHubHosts.Contains(uri.Host))
            return false;
        // Validate host/path portion against SSRF validator while allowing signed GitHub Release & issue-form query parameters
        var (ok, _) = BaseUrlSecurityValidator.Validate(uri.GetLeftPart(UriPartial.Path), allowLoopbackHttp: false);
        return ok;
    }

    public async Task<(bool Ok, CommunityHubCatalog Catalog, string Error)> FetchCatalogAsync(CancellationToken ct = default)
    {
        if (!IsAllowedGitHubDownloadUrl(_catalogUrl))
            return (false, new CommunityHubCatalog(), "Catalog URL is not on an allowlisted GitHub HTTPS host.");

        try
        {
            using var resp = await SendWithSafeGitHubRedirectsAsync(_catalogUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (false, new CommunityHubCatalog(), $"GitHub catalog HTTP {(int)resp.StatusCode}");

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var catalog = JsonSerializer.Deserialize<CommunityHubCatalog>(json, JsonOpts) ?? new CommunityHubCatalog();
            // Filter out any unsafe or malformed entries
            catalog.Packs = (catalog.Packs ?? [])
                .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.PackId) && !string.IsNullOrWhiteSpace(p.Name))
                .ToList();
            return (true, catalog, string.Empty);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return (false, new CommunityHubCatalog(), ex.Message);
        }
    }

    /// <summary>
    /// Queries public GitHub Issue reaction counts (👍 +1 / 👎 -1 / comments) for a community pack
    /// with zero authentication required.
    /// </summary>
    public async Task<bool> EnrichVotesFromGitHubAsync(CommunityHubEntry entry, CancellationToken ct = default)
    {
        if (entry is null || entry.IssueNumber <= 0)
            return false;

        string apiUrl = $"https://api.github.com/repos/{_owner}/{_repo}/issues/{entry.IssueNumber}";
        if (!IsAllowedGitHubDownloadUrl(apiUrl))
            return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return false;

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("comments", out var cEl) && cEl.TryGetInt32(out int comments))
                entry.CommentsCount = comments;
            if (root.TryGetProperty("reactions", out var rEl) && rEl.ValueKind == JsonValueKind.Object)
            {
                if (rEl.TryGetProperty("+1", out var upEl) && upEl.TryGetInt32(out int up))
                    entry.LikesCount = up;
                if (rEl.TryGetProperty("-1", out var dnEl) && dnEl.TryGetInt32(out int dn))
                    entry.DislikesCount = dn;
            }
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Submits a 👍 (+1) or 👎 (-1) reaction directly via GitHub REST API when the user provides a GitHub token.
    /// </summary>
    public async Task<(bool Ok, string Message)> SubmitVoteAsync(
        int issueNumber,
        bool isLike,
        string githubToken,
        CancellationToken ct = default)
    {
        if (issueNumber <= 0 || string.IsNullOrWhiteSpace(githubToken))
            return (false, "Issue number and GitHub token are required to vote directly.");

        string url = $"https://api.github.com/repos/{_owner}/{_repo}/issues/{issueNumber}/reactions";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(isLike ? "{\"content\":\"+1\"}" : "{\"content\":\"-1\"}", Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", githubToken.Trim());
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return (true, isLike ? "👍 Vote recorded on GitHub." : "👎 Vote recorded on GitHub.");
            return (false, $"GitHub reactions API returned HTTP {(int)resp.StatusCode}.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Downloads a verified <c>.hudpack</c> from GitHub (or installs a built-in inline catalog pack),
    /// validates SHA-256 + declarative zero-executable rules, and installs it into the local workspace.
    /// </summary>
    public async Task<(bool Ok, string Message, InstalledCommunityPackInfo? Installed)> DownloadAndInstallAsync(
        CommunityHubEntry entry,
        ConfigRepository repo,
        CancellationToken ct = default)
    {
        if (entry is null)
            return (false, "Invalid community pack entry.", null);

        // Support lightweight text/widget starter packs published inline inside community-hub/index.json
        if (string.IsNullOrWhiteSpace(entry.DownloadUrl) && !string.IsNullOrWhiteSpace(entry.InlineKnowledgeMarkdown))
        {
            var tmpPack = Path.Combine(Path.GetTempPath(), $"hudpack-{Guid.NewGuid():N}.hudpack");
            try
            {
                var manifest = new CommunityPackManifest
                {
                    PackId = entry.PackId,
                    Name = entry.Name,
                    Version = entry.Version,
                    GameId = entry.GameId,
                    Author = entry.Author,
                    PackKind = entry.PackKind,
                    Description = entry.Description,
                    TargetRankTier = entry.TargetRankTier,
                    TargetResolution = entry.TargetResolution,
                    Language = entry.Language,
                    HardwareRequirements = entry.HardwareRequirements,
                    Tags = [.. entry.Tags],
                    ModelSpecs = entry.ModelSpecs
                };
                var contents = new CommunityPackContents(
                    KnowledgeBaseMarkdown: entry.InlineKnowledgeMarkdown,
                    HudWidgets: entry.InlineWidgets);
                var (exported, expErr, sha) = CommunityPackCodec.ExportPack(manifest, contents, tmpPack);
                if (!exported)
                    return (false, expErr, null);
                var valInline = CommunityPackCodec.InspectAndValidateFile(tmpPack, sha);
                return CommunityPackCodec.InstallValidatedPack(valInline, repo);
            }
            finally
            {
                try { if (File.Exists(tmpPack)) File.Delete(tmpPack); } catch { }
            }
        }

        if (!IsAllowedGitHubDownloadUrl(entry.DownloadUrl))
            return (false, "Blocked download: URL must be on an allowlisted GitHub HTTPS host.", null);

        if (string.IsNullOrWhiteSpace(entry.Sha256) || entry.Sha256.Trim().Length != 64)
            return (false, "Blocked download: remote community pack must declare a valid 64-char SHA-256 checksum.", null);

        var tempFile = Path.Combine(Path.GetTempPath(), $"hudpack-dl-{Guid.NewGuid():N}.hudpack");
        try
        {
            using var resp = await SendWithSafeGitHubRedirectsAsync(entry.DownloadUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (false, $"Download failed with HTTP {(int)resp.StatusCode}.", null);

            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[16384];
                long total = 0;
                while (true)
                {
                    int n = await remoteStream.ReadAsync(buf, ct).ConfigureAwait(false);
                    if (n <= 0) break;
                    total += n;
                    if (total > CommunityPackCodec.MaxArchiveBytes)
                        return (false, "Download aborted: pack exceeds 50 MB limit.", null);
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }

            var validated = CommunityPackCodec.InspectAndValidateFile(tempFile, entry.Sha256);
            if (!validated.IsValid)
                return (false, validated.ErrorMessage, null);

            return CommunityPackCodec.InstallValidatedPack(validated, repo);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return (false, $"Download/install failed: {ex.Message}", null);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }
    }

    public string BuildVoteAndDiscussionUrl(CommunityHubEntry entry) =>
        entry.IssueNumber > 0
            ? $"https://github.com/{_owner}/{_repo}/issues/{entry.IssueNumber}"
            : $"https://github.com/{_owner}/{_repo}/issues?q=label%3Acommunity-pack+{Uri.EscapeDataString(entry.PackId)}";

    public string BuildSubmitPackUrl(CommunityPackManifest manifest, string archiveSha256)
    {
        var title = $"[Community Pack] {manifest.GameId} — {manifest.Name} v{manifest.Version}";
        var body =
            $"### Community Pack Submission (`.hudpack`)\n\n" +
            $"- **Pack ID:** `{manifest.PackId}`\n" +
            $"- **Game ID:** `{manifest.GameId}`\n" +
            $"- **Kind:** `{manifest.PackKind}`\n" +
            $"- **Version:** `{manifest.Version}`\n" +
            $"- **Author:** `{manifest.Author}`\n" +
            $"- **Target Rank:** `{manifest.TargetRankTier}`\n" +
            $"- **Resolution:** `{manifest.TargetResolution}`\n" +
            $"- **Hardware Specs:** `{manifest.HardwareRequirements}`\n" +
            $"- **SHA-256:** `{archiveSha256}`\n\n" +
            $"### Description\n{manifest.Description}\n\n" +
            $"*(Attach your `.hudpack` file or link to your GitHub Release so the community can test, review, and vote 👍/👎.)*";

        return $"https://github.com/{_owner}/{_repo}/issues/new?labels=community-pack&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
    }

    private async Task<HttpResponseMessage> SendWithSafeGitHubRedirectsAsync(string url, CancellationToken ct)
    {
        string current = url;
        for (int hops = 0; hops < 4; hops++)
        {
            if (!IsAllowedGitHubDownloadUrl(current))
                throw new InvalidOperationException($"Redirect blocked: host not in GitHub allowlist ({current}).");

            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is not null)
            {
                var nextUri = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location
                    : new Uri(new Uri(current), resp.Headers.Location);
                resp.Dispose();
                current = nextUri.AbsoluteUri;
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Too many redirects while fetching GitHub Community Hub resource.");
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
