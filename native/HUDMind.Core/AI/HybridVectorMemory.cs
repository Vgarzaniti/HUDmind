using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HUDMind.Core.AI;

public sealed class HybridMemoryDocument
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("game_id")]
    public string GameId { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "match_note"; // "match_note" | "playbook" | "drill"

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    [JsonPropertyName("content_hash")]
    public string ContentHash { get; set; } = string.Empty;

    [JsonPropertyName("embedding")]
    public float[]? Embedding { get; set; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record HybridSearchHit(
    HybridMemoryDocument Document,
    double CombinedScore,
    double LexicalScore,
    double SemanticScore
);

/// <summary>
/// Pure .NET 9 Hybrid Vector + Lexical Memory Index (zero NuGet, SIMD-accelerated cosine similarity
/// via <see cref="Vector{T}"/> + Okapi BM25 + Reciprocal Rank Fusion).
/// Persists document embeddings in <c>logs/rag_vectors.json</c> with SHA-256 content-hash invalidation
/// so live gameplay retrieval runs in &lt;1 ms locally while post-match/chat sessions enrich vectors
/// via OpenCode Go (<c>qwen3-embedding-8b</c>) or any local GPU OpenAI-compatible embedding endpoint.
/// </summary>
public sealed class HybridVectorMemory
{
    public const int MaxDocuments = 400;
    private const long MaxStoreBytes = 12 * 1024 * 1024;
    private const double RrfK = 60.0;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _filePath;
    private List<HybridMemoryDocument> _docs = [];

    public int DocumentCount { get { lock (_lock) return _docs.Count; } }

    public HybridVectorMemory(string filePath)
    {
        _filePath = filePath;
        LoadLocked();
    }

    public async Task UpsertDocumentAsync(
        string id,
        string gameId,
        string kind,
        string title,
        string content,
        IEnumerable<string>? tags = null,
        ITextEmbeddingClient? embeddingClient = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(content))
            return;

        string cleanId = id.Trim();
        string cleanGame = (gameId ?? "universal").Trim().ToLowerInvariant();
        string cleanTitle = (title ?? string.Empty).Trim();
        string cleanContent = content.Trim();
        if (cleanContent.Length > 1400)
            cleanContent = cleanContent[..1400];

        string contentHash = ComputeHash($"{cleanGame}|{cleanTitle}|{cleanContent}");
        float[]? existingEmbedding = null;
        bool unchanged = false;

        lock (_lock)
        {
            var existing = _docs.FirstOrDefault(d => string.Equals(d.Id, cleanId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && string.Equals(existing.ContentHash, contentHash, StringComparison.Ordinal))
            {
                existingEmbedding = existing.Embedding;
                unchanged = existingEmbedding is { Length: > 0 } || embeddingClient is null;
            }
        }

        if (unchanged)
            return;

        float[]? vector = existingEmbedding;
        if (vector is not { Length: > 0 } && embeddingClient is not null)
        {
            try
            {
                vector = await embeddingClient.EmbedAsync($"{cleanTitle}\n{cleanContent}", ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { vector = null; }
        }

        lock (_lock)
        {
            int idx = _docs.FindIndex(d => string.Equals(d.Id, cleanId, StringComparison.OrdinalIgnoreCase));
            var doc = new HybridMemoryDocument
            {
                Id = cleanId,
                GameId = cleanGame,
                Kind = string.IsNullOrWhiteSpace(kind) ? "match_note" : kind.Trim(),
                Title = cleanTitle,
                Content = cleanContent,
                Tags = tags is null
                    ? []
                    : tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim().ToLowerInvariant()).Distinct().ToList(),
                ContentHash = contentHash,
                Embedding = vector,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            if (idx >= 0)
                _docs[idx] = doc;
            else
                _docs.Add(doc);

            if (_docs.Count > MaxDocuments)
            {
                _docs = _docs
                    .OrderByDescending(d => d.UpdatedAtUtc)
                    .Take(MaxDocuments)
                    .ToList();
            }

            SaveAtomicLocked();
        }
    }

    public async Task<IReadOnlyList<HybridSearchHit>> SearchHybridAsync(
        string gameId,
        string queryText,
        ITextEmbeddingClient? embeddingClient = null,
        int topK = 4,
        CancellationToken ct = default)
    {
        float[]? queryVec = null;
        if (embeddingClient is not null && !string.IsNullOrWhiteSpace(queryText))
        {
            try
            {
                queryVec = await embeddingClient.EmbedAsync(queryText, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { queryVec = null; }
        }

        return SearchLocal(gameId, queryText, queryVec, topK);
    }

    public IReadOnlyList<HybridSearchHit> SearchLocal(
        string gameId,
        string queryText,
        float[]? queryVector = null,
        int topK = 4)
    {
        List<HybridMemoryDocument> candidates;
        lock (_lock)
        {
            string targetGame = (gameId ?? string.Empty).Trim();
            candidates = _docs
                .Where(d => string.IsNullOrEmpty(targetGame) ||
                            string.Equals(d.GameId, targetGame, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(d.GameId, "universal", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (candidates.Count == 0)
            return [];

        var queryTokens = Tokenize(queryText);
        var docTokens = new List<Dictionary<string, int>>(candidates.Count);
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        double totalLen = 0;

        foreach (var d in candidates)
        {
            var toks = Tokenize($"{d.Title} {d.Content} {string.Join(' ', d.Tags)}");
            totalLen += Math.Max(1, toks.Count);
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in toks)
                tf[t] = tf.GetValueOrDefault(t) + 1;
            foreach (var term in tf.Keys)
                docFreq[term] = docFreq.GetValueOrDefault(term) + 1;
            docTokens.Add(tf);
        }

        double avgLen = Math.Max(1.0, totalLen / candidates.Count);
        int nDocs = candidates.Count;

        var lexicalScores = new double[candidates.Count];
        var semanticScores = new double[candidates.Count];
        bool hasAnySemantic = queryVector is { Length: > 0 };

        for (int i = 0; i < candidates.Count; i++)
        {
            var tfMap = docTokens[i];
            int docLen = Math.Max(1, tfMap.Values.Sum());
            double bm25 = 0.0;
            foreach (var term in queryTokens.Distinct(StringComparer.Ordinal))
            {
                if (!tfMap.TryGetValue(term, out int tf)) continue;
                int df = docFreq.GetValueOrDefault(term, 1);
                double idf = Math.Log(1.0 + (nDocs - df + 0.5) / (df + 0.5));
                double denom = tf + 1.2 * (0.25 + 0.75 * (docLen / avgLen));
                bm25 += idf * ((tf * 2.2) / Math.Max(0.01, denom));
            }
            lexicalScores[i] = bm25;

            if (hasAnySemantic && candidates[i].Embedding is { Length: > 0 } emb && emb.Length == queryVector!.Length)
                semanticScores[i] = Math.Max(0.0, CosineSimilaritySimd(queryVector, emb));
        }

        var lexRank = Enumerable.Range(0, candidates.Count)
            .OrderByDescending(i => lexicalScores[i])
            .Select((docIdx, rank) => (docIdx, rank))
            .ToDictionary(x => x.docIdx, x => x.rank + 1);

        var semRank = hasAnySemantic
            ? Enumerable.Range(0, candidates.Count)
                .OrderByDescending(i => semanticScores[i])
                .Select((docIdx, rank) => (docIdx, rank))
                .ToDictionary(x => x.docIdx, x => x.rank + 1)
            : null;

        var hits = new List<HybridSearchHit>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            double rrf = 1.0 / (RrfK + lexRank[i]);
            if (semRank is not null && semanticScores[i] > 0.0)
                rrf += 1.35 / (RrfK + semRank[i]);

            // Bonus when semantic match is genuinely strong even if vocabulary differs
            double combined = rrf + lexicalScores[i] * 0.02 + semanticScores[i] * 0.05;
            if (lexicalScores[i] > 0.0 || semanticScores[i] > 0.15)
                hits.Add(new HybridSearchHit(candidates[i], combined, lexicalScores[i], semanticScores[i]));
        }

        return hits
            .OrderByDescending(h => h.CombinedScore)
            .Take(Math.Clamp(topK, 1, 10))
            .ToList();
    }

    public string FormatHitsForPrompt(IReadOnlyList<HybridSearchHit> hits, int maxChars = 420)
    {
        if (hits.Count == 0)
            return string.Empty;

        var sb = new StringBuilder(Math.Min(maxChars, 512));
        foreach (var hit in hits)
        {
            var entry = string.IsNullOrWhiteSpace(hit.Document.Title)
                ? hit.Document.Content
                : $"{hit.Document.Title}: {hit.Document.Content}";
            entry = CompactWireProtocol.SanitizeInline(entry, 190);
            if (string.IsNullOrWhiteSpace(entry)) continue;

            if (sb.Length > 0) sb.Append(" | ");
            if (sb.Length + entry.Length > maxChars)
            {
                int rem = maxChars - sb.Length;
                if (rem > 24) sb.Append(entry[..rem]);
                break;
            }
            sb.Append(entry);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Hardware SIMD-accelerated (<see cref="Vector{T}"/>) cosine similarity over float embeddings.
    /// </summary>
    public static double CosineSimilaritySimd(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int len = Math.Min(a.Length, b.Length);
        if (len == 0) return 0.0;

        int i = 0;
        double dot = 0.0, normA = 0.0, normB = 0.0;

        if (Vector.IsHardwareAccelerated && len >= Vector<float>.Count)
        {
            int simdWidth = Vector<float>.Count;
            var vDot = Vector<float>.Zero;
            var vNormA = Vector<float>.Zero;
            var vNormB = Vector<float>.Zero;
            for (; i <= len - simdWidth; i += simdWidth)
            {
                var va = new Vector<float>(a.Slice(i, simdWidth));
                var vb = new Vector<float>(b.Slice(i, simdWidth));
                vDot += va * vb;
                vNormA += va * va;
                vNormB += vb * vb;
            }
            dot = Vector.Sum(vDot);
            normA = Vector.Sum(vNormA);
            normB = Vector.Sum(vNormB);
        }

        for (; i < len; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 1e-9 ? dot / denom : 0.0;
    }

    private static List<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(24);
        var tokens = new List<string>(24);
        foreach (char c in normalized)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;
            char lc = char.ToLowerInvariant(c);
            if (char.IsLetterOrDigit(lc) || lc == '_')
                sb.Append(lc);
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2) tokens.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length >= 2) tokens.Add(sb.ToString());
        return tokens;
    }

    private static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes.AsSpan(0, 12));
    }

    private void LoadLocked()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath))
                return;
            var fi = new FileInfo(_filePath);
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length > MaxStoreBytes)
                return;
            var parsed = JsonSerializer.Deserialize<List<HybridMemoryDocument>>(File.ReadAllText(_filePath, Encoding.UTF8), JsonOpts);
            if (parsed is not null)
                _docs = parsed;
        }
        catch
        {
            _docs = [];
        }
    }

    private void SaveAtomicLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(_filePath) && (File.GetAttributes(_filePath) & FileAttributes.ReparsePoint) != 0)
                return;

            var tmpPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(_docs, JsonOpts), Encoding.UTF8);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        catch { }
    }
}
