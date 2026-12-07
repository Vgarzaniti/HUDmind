using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using HUDMind.Core.Pipeline;

namespace HUDMind.Core.AI;

/// <summary>
/// Context query describing the live tactical situation (phase, role, skill tier, telemetry facts,
/// map/civilization, or player question) for surgical knowledge retrieval.
/// </summary>
public sealed record TacticalRagQuery(
    string QueryText,
    string? Phase = null,
    string? Role = null,
    string? SkillTier = null,
    string? CoachMode = null,
    string? ExtraContext = null
);

/// <summary>
/// Structured tactical knowledge chunk parsed from a game's Markdown corpus.
/// </summary>
public sealed record TacticalKnowledgeChunk(
    string Id,
    string Heading,
    string Body,
    IReadOnlySet<string> Tags,
    IReadOnlyDictionary<string, int> TermFrequencies,
    int TokenCount,
    int BaseBonus
);

/// <summary>
/// Optional semantic embedding provider used to rerank chunks for interactive Q&amp;A or post-match analysis.
/// Live in-match retrieval runs 100% locally via BM25 + tag matching (&lt;0.5ms, zero network latency).
/// </summary>
public interface ITextEmbeddingClient
{
    Task<float[]?> EmbedAsync(string text, CancellationToken ct = default);
}

/// <summary>
/// Zero-NuGet OpenAI-compatible Embeddings client targeting OpenCode Go's embedding models
/// (e.g. qwen3-embedding-8b or text-embedding-3-small at https://opencode.ai/inference/go/openai/v1/embeddings).
/// </summary>
public sealed class OpenCodeEmbeddingClient : ITextEmbeddingClient
{
    public const string DefaultBaseUrl = "https://opencode.ai/inference/go/openai/v1";
    public const string DefaultModel = "qwen3-embedding-8b";

    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly string _model;
    private readonly HttpClient _http;

    public OpenCodeEmbeddingClient(
        string apiKey,
        string? model = null,
        string? baseUrl = null,
        HttpClient? httpClient = null)
    {
        _apiKey = (apiKey ?? string.Empty).Trim();
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim().TrimEnd('/');
        _http = httpClient ?? SharedHttpFactory.GetSharedClient(allowLoopback: false);
    }

    public async Task<float[]?> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey) || string.IsNullOrWhiteSpace(text))
            return null;

        var (okUrl, _) = BaseUrlSecurityValidator.Validate(_baseUrl, allowLoopbackHttp: false);
        if (!okUrl)
            return null;

        var endpoint = _baseUrl.EndsWith("/embeddings", StringComparison.OrdinalIgnoreCase)
            ? _baseUrl
            : $"{_baseUrl}/embeddings";

        var payload = new Dictionary<string, object>
        {
            ["model"] = _model,
            ["input"] = text.Length > 2000 ? text[..2000] : text
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        try
        {
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("data", out var dataEl) &&
                dataEl.ValueKind == JsonValueKind.Array &&
                dataEl.GetArrayLength() > 0 &&
                dataEl[0].TryGetProperty("embedding", out var embEl) &&
                embEl.ValueKind == JsonValueKind.Array)
            {
                var vec = new float[embEl.GetArrayLength()];
                int i = 0;
                foreach (var n in embEl.EnumerateArray())
                    vec[i++] = n.GetSingle();
                return vec.Length > 0 ? vec : null;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* Graceful fallback to local BM25 */ }

        return null;
    }
}

/// <summary>
/// Cross-platform, zero-dependency contextual Tactical RAG engine (Okapi BM25 + structured metadata tags
/// + optional semantic cosine reranking). Compiles and caches per-game tactical chunks in RAM so live
/// retrieval takes &lt;0.5ms and injects only the exact playbook relevant to the current phase, role, and rank.
/// </summary>
public sealed partial class TacticalRagIndex
{
    private const double Bm25K1 = 1.2;
    private const double Bm25B = 0.75;

    [GeneratedRegex(@"\[tags:\s*([^\]]+)\]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex InlineTagsRegex();

    [GeneratedRegex(@"^#{2,3}\s+(.+)$", RegexOptions.Compiled)]
    private static partial Regex HeadingRegex();

    private static readonly ConcurrentDictionary<string, TacticalRagIndex> ProfileIndexCache = new(StringComparer.Ordinal);

    private readonly IReadOnlyList<TacticalKnowledgeChunk> _chunks;
    private readonly Dictionary<string, int> _docFreq;
    private readonly double _avgDocLen;

    public int ChunkCount => _chunks.Count;
    public IReadOnlyList<TacticalKnowledgeChunk> Chunks => _chunks;

    private TacticalRagIndex(IReadOnlyList<TacticalKnowledgeChunk> chunks)
    {
        _chunks = chunks;
        _docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        double totalTokens = 0;

        foreach (var c in chunks)
        {
            totalTokens += c.TokenCount;
            foreach (var term in c.TermFrequencies.Keys)
                _docFreq[term] = _docFreq.GetValueOrDefault(term) + 1;
        }

        _avgDocLen = chunks.Count > 0 ? Math.Max(1.0, totalTokens / chunks.Count) : 1.0;
    }

    public static TacticalRagIndex ForProfile(GameProfile profile)
    {
        string summary = profile.TacticalSummary ?? string.Empty;
        string notes = profile.Manifest.Notes ?? string.Empty;
        string guide = profile.KnowledgeGuide ?? string.Empty;
        string cacheKey = $"{profile.Manifest.GameId}:{summary.Length}:{guide.Length}:{ComputeFastHash(summary)}:{ComputeFastHash(guide)}";
        return ProfileIndexCache.GetOrAdd(cacheKey, _ => BuildFromMarkdown(profile.Manifest.GameId, summary, notes, guide));
    }

    public static TacticalRagIndex BuildFromMarkdown(string gameId, string? tacticalSummary, string? manifestNotes, string? markdownGuide)
    {
        var chunks = new List<TacticalKnowledgeChunk>(16);
        int seq = 0;

        string summaryText = !string.IsNullOrWhiteSpace(tacticalSummary)
            ? CoachingPersonaBuilder.SanitizeField(tacticalSummary, 280)
            : CoachingPersonaBuilder.SanitizeField(manifestNotes, 240);

        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            var tokens = Tokenize(summaryText);
            chunks.Add(new TacticalKnowledgeChunk(
                Id: $"{gameId}-summary",
                Heading: "Resumen táctico",
                Body: summaryText,
                Tags: new HashSet<string>(["summary", "general"], StringComparer.OrdinalIgnoreCase),
                TermFrequencies: CountFrequencies(tokens),
                TokenCount: Math.Max(1, tokens.Count),
                BaseBonus: 1));
        }

        if (!string.IsNullOrWhiteSpace(markdownGuide))
        {
            string? currentHeading = null;
            var currentLines = new List<string>(10);
            var currentTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void FlushSection()
            {
                if (string.IsNullOrWhiteSpace(currentHeading) && currentLines.Count == 0)
                    return;

                string head = currentHeading ?? "Táctica";
                if (head.Contains("Lista Negra", StringComparison.OrdinalIgnoreCase) ||
                    head.Contains("Blacklist", StringComparison.OrdinalIgnoreCase))
                {
                    currentHeading = null;
                    currentLines.Clear();
                    currentTags.Clear();
                    return;
                }

                string cleanBody = string.Join(" ; ", currentLines.Take(8));
                if (string.IsNullOrWhiteSpace(cleanBody))
                {
                    currentHeading = null;
                    currentLines.Clear();
                    currentTags.Clear();
                    return;
                }

                var inferredTags = InferTagsFromHeadingAndBody(head, cleanBody);
                foreach (var t in inferredTags)
                    currentTags.Add(t);

                string fullForTokens = $"{head} {cleanBody} {string.Join(' ', currentTags)}";
                var tokens = Tokenize(fullForTokens);
                chunks.Add(new TacticalKnowledgeChunk(
                    Id: $"{gameId}-sec-{++seq}",
                    Heading: head,
                    Body: cleanBody,
                    Tags: new HashSet<string>(currentTags, StringComparer.OrdinalIgnoreCase),
                    TermFrequencies: CountFrequencies(tokens),
                    TokenCount: Math.Max(1, tokens.Count),
                    BaseBonus: 0));

                currentHeading = null;
                currentLines.Clear();
                currentTags.Clear();
            }

            foreach (var rawLine in markdownGuide.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("---", StringComparison.Ordinal))
                    continue;

                var hMatch = HeadingRegex().Match(trimmed);
                if (hMatch.Success)
                {
                    FlushSection();
                    string rawHeading = hMatch.Groups[1].Value.Trim();
                    ExtractInlineTags(rawHeading, currentTags, out string strippedHeading);
                    currentHeading = CoachingPersonaBuilder.SanitizeField(strippedHeading.Replace("**", string.Empty, StringComparison.Ordinal), 96);
                    continue;
                }

                if (trimmed.StartsWith("# ", StringComparison.Ordinal))
                    continue;

                ExtractInlineTags(trimmed, currentTags, out string withoutTags);
                var cleanedLine = CoachingPersonaBuilder.SanitizeField(
                    withoutTags.TrimStart('-', '*', '•', ' ').Replace("**", string.Empty, StringComparison.Ordinal),
                    360);
                if (!string.IsNullOrWhiteSpace(cleanedLine))
                    currentLines.Add(cleanedLine);
            }

            FlushSection();
        }

        return new TacticalRagIndex(chunks);
    }

    public IReadOnlyList<(TacticalKnowledgeChunk Chunk, double Score)> Search(TacticalRagQuery query, int topK = 4)
    {
        if (_chunks.Count == 0)
            return [];

        var queryTags = BuildQueryTags(query);
        var queryTokens = Tokenize($"{query.QueryText} {query.ExtraContext} {query.Phase} {query.Role} {query.SkillTier}");
        int nDocs = _chunks.Count;

        var results = new List<(TacticalKnowledgeChunk Chunk, double Score)>(_chunks.Count);
        foreach (var chunk in _chunks)
        {
            double bm25 = 0.0;
            foreach (var term in queryTokens.Distinct(StringComparer.Ordinal))
            {
                if (!chunk.TermFrequencies.TryGetValue(term, out int tf) || tf <= 0)
                    continue;
                int df = _docFreq.GetValueOrDefault(term, 1);
                double idf = Math.Log(1.0 + (nDocs - df + 0.5) / (df + 0.5));
                double denom = tf + Bm25K1 * (1.0 - Bm25B + Bm25B * (chunk.TokenCount / _avgDocLen));
                bm25 += idf * ((tf * (Bm25K1 + 1.0)) / Math.Max(0.01, denom));
            }

            double tagBonus = 0.0;
            foreach (var tag in queryTags)
            {
                if (chunk.Tags.Contains(tag))
                    tagBonus += GetTagWeight(tag);
            }

            // Penalize chunks tailored strictly to a conflicting team mode (e.g. 2v2/3v3 teammate rules during 1v1).
            bool wantsSolo = queryTags.Contains("1v1") && !queryTags.Contains("2v2") && !queryTags.Contains("3v3");
            bool wantsTeam = (queryTags.Contains("2v2") || queryTags.Contains("3v3")) && !queryTags.Contains("1v1");
            if (wantsSolo && (chunk.Tags.Contains("2v2") || chunk.Tags.Contains("3v3")) && !chunk.Tags.Contains("1v1"))
                tagBonus -= 3.5;
            else if (wantsTeam && chunk.Tags.Contains("1v1") && !chunk.Tags.Contains("2v2") && !chunk.Tags.Contains("3v3"))
                tagBonus -= 3.5;

            double score = bm25 + tagBonus + chunk.BaseBonus * 0.35;
            results.Add((chunk, score));
        }

        return results
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Chunk.Id, StringComparer.Ordinal)
            .Take(Math.Clamp(topK, 1, 10))
            .ToList();
    }

    private static double GetTagWeight(string tag) =>
        tag.ToLowerInvariant() switch
        {
            "match" or "play" or "hud" or "rotation" or "telemetry" => 1.2,
            "1v1" or "2v2" or "3v3" or "replay_goal" or "goal_review" or "overtime" or
            "kickoff" or "post_plant" or "buy_phase" or "freeplay" or "training" or "post_match" or
            "entry" or "awp" or "igl" or "jungle" or "support" => 4.2,
            _ => 2.5
        };

    public async Task<IReadOnlyList<(TacticalKnowledgeChunk Chunk, double Score)>> SearchWithOptionalEmbeddingsAsync(
        TacticalRagQuery query,
        ITextEmbeddingClient? embeddingClient,
        int topK = 4,
        CancellationToken ct = default)
    {
        var lexical = Search(query, Math.Max(topK * 2, 6));
        if (embeddingClient is null || lexical.Count <= 1)
            return lexical.Take(topK).ToList();

        var qVec = await embeddingClient.EmbedAsync($"{query.Phase} {query.Role} {query.QueryText} {query.ExtraContext}".Trim(), ct).ConfigureAwait(false);
        if (qVec is null || qVec.Length == 0)
            return lexical.Take(topK).ToList();

        var reranked = new List<(TacticalKnowledgeChunk Chunk, double Score)>(lexical.Count);
        foreach (var (chunk, lexScore) in lexical)
        {
            var cVec = await embeddingClient.EmbedAsync($"{chunk.Heading}: {chunk.Body}", ct).ConfigureAwait(false);
            double sem = cVec is { Length: > 0 } ? Math.Max(0.0, CosineSimilarity(qVec, cVec)) : 0.0;
            reranked.Add((chunk, lexScore + sem * 4.0));
        }

        return reranked
            .OrderByDescending(x => x.Score)
            .Take(Math.Clamp(topK, 1, 10))
            .ToList();
    }

    public string RetrieveBestContext(TacticalRagQuery query, int maxChars = 640, int maxChunks = 3)
    {
        var top = Search(query, Math.Max(maxChunks + 2, 4));
        if (top.Count == 0)
            return string.Empty;

        var sb = new StringBuilder(Math.Min(maxChars, 1024));
        int added = 0;

        foreach (var (chunk, _) in top)
        {
            if (added >= maxChunks || sb.Length >= maxChars - 24)
                break;

            string combined = string.IsNullOrWhiteSpace(chunk.Heading)
                ? chunk.Body
                : $"{chunk.Heading}: {chunk.Body}";

            int remaining = maxChars - sb.Length - (sb.Length > 0 ? 3 : 0);
            if (remaining < 24)
                break;

            int perChunkCap = Math.Min(maxChars >= 720 ? 520 : 360, remaining);
            string snippet = CoachingPersonaBuilder.SanitizeField(combined, perChunkCap);
            if (string.IsNullOrWhiteSpace(snippet))
                continue;

            if (sb.Length > 0)
                sb.Append(" | ");
            sb.Append(snippet);
            added++;
        }

        var result = sb.ToString();
        return result.Length <= maxChars ? result : result[..maxChars];
    }

    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int len = Math.Min(a.Length, b.Length);
        if (len == 0) return 0.0;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        double denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom > 1e-9 ? dot / denom : 0.0;
    }

    private static HashSet<string> BuildQueryTags(TacticalRagQuery query)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(query.Phase))
        {
            var p = query.Phase.Trim().ToLowerInvariant();
            tags.Add(p);
            if (p.Contains("replay", StringComparison.Ordinal) || p.Contains("goal", StringComparison.Ordinal))
                tags.Add("replay_goal");
            if (p.Contains("overtime", StringComparison.Ordinal) || p == "ot")
                tags.Add("overtime");
            if (p.Contains("training", StringComparison.Ordinal) || p.Contains("freeplay", StringComparison.Ordinal))
                tags.Add("training");
            if (p.Contains("kickoff", StringComparison.Ordinal) || p.Contains("saque", StringComparison.Ordinal))
                tags.Add("kickoff");
            if (p.Contains("freeze", StringComparison.Ordinal) || p.Contains("buy", StringComparison.Ordinal))
                tags.Add("economy");
        }

        if (!string.IsNullOrWhiteSpace(query.CoachMode))
        {
            var cm = query.CoachMode.Trim().ToLowerInvariant();
            tags.Add(cm);
            if (cm == "training") tags.Add("freeplay");
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var r = query.Role.Trim().ToLowerInvariant();
            tags.Add(r);
            if (r.Contains("1v1", StringComparison.Ordinal)) tags.Add("1v1");
            if (r.Contains("2v2", StringComparison.Ordinal) || r.Contains("3v3", StringComparison.Ordinal))
            {
                tags.Add("2v2");
                tags.Add("3v3");
            }
            if (r.Contains("awp", StringComparison.Ordinal)) tags.Add("awp");
            if (r.Contains("entry", StringComparison.Ordinal)) tags.Add("entry");
            if (r.Contains("anchor", StringComparison.Ordinal)) tags.Add("anchor");
        }

        if (!string.IsNullOrWhiteSpace(query.SkillTier))
            tags.Add(query.SkillTier.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(query.ExtraContext))
        {
            var ctx = query.ExtraContext.ToLowerInvariant();
            if (ctx.Contains("boost", StringComparison.Ordinal) || ctx.Contains("resource=", StringComparison.Ordinal))
                tags.Add("boost");
            if (ctx.Contains("ot=1", StringComparison.Ordinal) || ctx.Contains("overtime", StringComparison.Ordinal))
                tags.Add("overtime");
            if (ctx.Contains("inreplay=1", StringComparison.Ordinal) || ctx.Contains("goal_replay", StringComparison.Ordinal) || ctx.Contains("gol", StringComparison.Ordinal))
                tags.Add("replay_goal");
            if (ctx.Contains("kickoff", StringComparison.Ordinal) || ctx.Contains("saque", StringComparison.Ordinal))
                tags.Add("kickoff");
            if (ctx.Contains("c4=planted", StringComparison.Ordinal))
                tags.Add("post_plant");
        }

        return tags;
    }

    private static void ExtractInlineTags(string input, HashSet<string> target, out string stripped)
    {
        var m = InlineTagsRegex().Match(input);
        if (!m.Success)
        {
            stripped = input;
            return;
        }

        foreach (var rawTag in m.Groups[1].Value.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var clean = rawTag.Trim().ToLowerInvariant();
            if (clean.Length is >= 2 and <= 32)
                target.Add(clean);
        }

        stripped = InlineTagsRegex().Replace(input, string.Empty).Trim();
    }

    private static HashSet<string> InferTagsFromHeadingAndBody(string heading, string body)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hay = FoldAccents($"{heading} {body}");

        if (hay.Contains("1v1", StringComparison.Ordinal) || hay.Contains("duelo", StringComparison.Ordinal)) tags.Add("1v1");
        if (hay.Contains("2v2", StringComparison.Ordinal) || hay.Contains("3v3", StringComparison.Ordinal) || hay.Contains("back-post", StringComparison.Ordinal) || hay.Contains("backpost", StringComparison.Ordinal))
        {
            tags.Add("2v2");
            tags.Add("3v3");
        }
        if (hay.Contains("boost", StringComparison.Ordinal) || hay.Contains("mini-pad", StringComparison.Ordinal)) tags.Add("boost");
        if (hay.Contains("overtime", StringComparison.Ordinal) || hay.Contains("0:00", StringComparison.Ordinal)) tags.Add("overtime");
        if (hay.Contains("replay", StringComparison.Ordinal) || hay.Contains("causa raiz", StringComparison.Ordinal) || hay.Contains("gol recibido", StringComparison.Ordinal)) tags.Add("replay_goal");
        if (hay.Contains("kickoff", StringComparison.Ordinal) || hay.Contains("saque", StringComparison.Ordinal)) tags.Add("kickoff");
        if (hay.Contains("entrenamiento", StringComparison.Ordinal) || hay.Contains("free play", StringComparison.Ordinal) || hay.Contains("training", StringComparison.Ordinal) || hay.Contains("flip reset", StringComparison.Ordinal))
        {
            tags.Add("training");
            tags.Add("freeplay");
        }
        if (hay.Contains("econom", StringComparison.Ordinal) || hay.Contains("freeze", StringComparison.Ordinal)) tags.Add("economy");
        if (hay.Contains("post-plant", StringComparison.Ordinal) || hay.Contains("retake", StringComparison.Ordinal)) tags.Add("post_plant");
        if (hay.Contains("principiante", StringComparison.Ordinal) || hay.Contains("oro", StringComparison.Ordinal) || hay.Contains("platino", StringComparison.Ordinal))
        {
            tags.Add("beginner");
            tags.Add("casual");
            tags.Add("intermediate");
        }
        if (hay.Contains("diamante", StringComparison.Ordinal) || hay.Contains("champ", StringComparison.Ordinal) || hay.Contains("gc", StringComparison.Ordinal) || hay.Contains("ssl", StringComparison.Ordinal))
        {
            tags.Add("advanced");
            tags.Add("pro");
        }

        return tags;
    }

    private static List<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var folded = FoldAccents(text);
        var tokens = new List<string>(32);
        var sb = new StringBuilder(24);

        foreach (char c in folded)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(c);
            }
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2)
                    tokens.Add(sb.ToString());
                sb.Clear();
            }
        }

        if (sb.Length >= 2)
            tokens.Add(sb.ToString());

        return tokens;
    }

    private static Dictionary<string, int> CountFrequencies(List<string> tokens)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in tokens)
            map[t] = map.GetValueOrDefault(t) + 1;
        return map;
    }

    private static string FoldAccents(string input)
    {
        var formD = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (char c in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static ulong ComputeFastHash(string text)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
