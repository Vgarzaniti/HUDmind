using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HUDMind.Core.Config;
using HUDMind.Core.Models;

namespace HUDMind.Core.AI;

/// <summary>
/// Cross-platform, zero-NuGet Whisper Speech-to-Text adapter enabling Push-to-Talk microphone questions
/// in Classic Turn Mode (Groq `whisper-large-v3-turbo` or OpenAI `whisper-1`).
/// Strictly enforces HTTPS/SSRF validation via <see cref="BaseUrlSecurityValidator"/> and redacts all secrets.
/// </summary>
public sealed class WhisperSpeechToTextClient : IDisposable
{
    public const int MinPcmBytes = 11200;  // 350 ms at 16 kHz 16-bit mono
    public const int MaxPcmBytes = 640000; // 20 s at 16 kHz 16-bit mono

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public WhisperSpeechToTextClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = SharedHttpFactory.CreateSafeClient(allowLoopback: true, timeout: TimeSpan.FromSeconds(15));
            _ownsHttp = true;
        }
    }

    public sealed record WhisperEndpoint(string ProviderId, string EndpointUrl, string Model, string ApiKey);

    public static WhisperEndpoint? TryResolveFromAccounts(IReadOnlyList<ProviderAccount>? accounts)
    {
        if (accounts is null || accounts.Count == 0)
            return null;

        var ready = accounts
            .Where(a => a is not null && a.Enabled && !string.IsNullOrWhiteSpace(a.ApiKey))
            .OrderBy(a => a.Priority)
            .ToList();

        // Prefer Groq whisper-large-v3-turbo (ultra-fast + generous free tier), then OpenAI whisper-1
        var groq = ready.FirstOrDefault(a => string.Equals(a.Provider, "groq", StringComparison.OrdinalIgnoreCase));
        if (groq is not null)
        {
            string url = ResolveTranscriptionUrl(groq.BaseUrl, "https://api.groq.com/openai/v1");
            return new WhisperEndpoint("groq", url, "whisper-large-v3-turbo", groq.ApiKey);
        }

        var openai = ready.FirstOrDefault(a => string.Equals(a.Provider, "openai", StringComparison.OrdinalIgnoreCase));
        if (openai is not null)
        {
            string url = ResolveTranscriptionUrl(openai.BaseUrl, "https://api.openai.com/v1");
            return new WhisperEndpoint("openai", url, "whisper-1", openai.ApiKey);
        }

        return null;
    }

    public static string ResolveTranscriptionUrl(string? customBaseUrl, string defaultBaseUrl)
    {
        string raw = string.IsNullOrWhiteSpace(customBaseUrl) ? defaultBaseUrl : customBaseUrl.Trim();
        raw = raw.TrimEnd('/');
        if (raw.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^"/chat/completions".Length];
        if (raw.EndsWith("/audio/transcriptions", StringComparison.OrdinalIgnoreCase))
            return raw;
        return $"{raw}/audio/transcriptions";
    }

    public static byte[] BuildWav16kMono(ReadOnlySpan<byte> pcm16k)
    {
        int dataBytes = pcm16k.Length & ~1;
        var wav = new byte[44 + dataBytes];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataBytes);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1);     // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), 1);     // Mono
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), 16000); // 16 kHz
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), 32000); // Byte rate
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), 2);     // Block align
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), 16);    // Bits per sample
        Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), dataBytes);
        pcm16k[..dataBytes].CopyTo(wav.AsSpan(44));
        return wav;
    }

    public async Task<(bool Ok, string Transcript, string Error)> TranscribePcm16kAsync(
        byte[] pcm16k,
        WhisperEndpoint endpoint,
        string language = "es",
        CancellationToken ct = default)
    {
        if (pcm16k is null || pcm16k.Length < MinPcmBytes)
            return (false, string.Empty, "Clip de voz demasiado corto.");

        var (urlOk, secErr) = BaseUrlSecurityValidator.Validate(endpoint.EndpointUrl, allowLoopbackHttp: true);
        if (!urlOk)
            return (false, string.Empty, $"Endpoint STT bloqueado: {secErr}");

        int clampedLen = Math.Min(pcm16k.Length, MaxPcmBytes) & ~1;
        var wavBytes = BuildWav16kMono(pcm16k.AsSpan(0, clampedLen));
        string langCode = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint.EndpointUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(wavBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(fileContent, "file", "speech.wav");
        form.Add(new StringContent(endpoint.Model), "model");
        form.Add(new StringContent(langCode), "language");
        form.Add(new StringContent("json"), "response_format");
        req.Content = form;

        try
        {
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (false, string.Empty, SecretRedactor.Redact($"STT HTTP {(int)resp.StatusCode}: {body}", [endpoint.ApiKey]));

            using var doc = JsonDocument.Parse(body);
            string text = doc.RootElement.TryGetProperty("text", out var tProp) && tProp.ValueKind == JsonValueKind.String
                ? (tProp.GetString() ?? string.Empty).Trim()
                : string.Empty;

            if (string.IsNullOrWhiteSpace(text))
                return (false, string.Empty, "No se entendió voz clara en el audio.");

            return (true, text, string.Empty);
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "Transcripción cancelada.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, SecretRedactor.Redact(ex.Message, [endpoint.ApiKey]));
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }
}
