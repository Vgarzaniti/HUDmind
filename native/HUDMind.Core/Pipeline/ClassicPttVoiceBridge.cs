using System.IO;
using HUDMind.Core.AI;
using HUDMind.Core.Config;
using HUDMind.Core.Engine;
using HUDMind.Core.Models;

namespace HUDMind.Core.Pipeline;

/// <summary>
/// Enables Push-to-Talk microphone voice questions in Classic Turn Mode (Groq, OpenCode Go, Claude, OpenAI, Ollama)
/// by capturing 16 kHz PCM through <see cref="AdaptiveMicDsp"/> while the PTT key is held,
/// transcribing on release via <see cref="WhisperSpeechToTextClient"/>, and routing the question to the active engine.
/// </summary>
public sealed class ClassicPttVoiceBridge : IDisposable
{
    private readonly IStreamingMicCapture _mic;
    private readonly WhisperSpeechToTextClient _stt;
    private readonly WhisperSpeechToTextClient.WhisperEndpoint _endpoint;
    private readonly Func<bool> _isPttKeyPressed;
    private readonly Func<bool> _isPaused;
    private readonly Func<string, CancellationToken, Task<bool>> _onTranscriptAsync;
    private readonly IOverlayOutputService _overlay;
    private readonly Action<string>? _onLog;
    private readonly AdaptiveMicDsp _dsp = new();
    private readonly object _sync = new();
    private readonly MemoryStream _recording = new(65536);
    private readonly CancellationTokenSource _disposeCts = new();

    private UserConfig _config;
    private bool _wasPttHeld;
    private double _peakRecordingRms;
    private int _transcribingFlag;
    private volatile bool _disposed;

    public ClassicPttVoiceBridge(
        UserConfig config,
        IStreamingMicCapture mic,
        WhisperSpeechToTextClient stt,
        WhisperSpeechToTextClient.WhisperEndpoint endpoint,
        Func<bool> isPttKeyPressed,
        Func<bool> isPaused,
        Func<string, CancellationToken, Task<bool>> onTranscriptAsync,
        IOverlayOutputService overlay,
        Action<string>? onLog = null)
    {
        _config = config;
        _mic = mic;
        _stt = stt;
        _endpoint = endpoint;
        _isPttKeyPressed = isPttKeyPressed;
        _isPaused = isPaused;
        _onTranscriptAsync = onTranscriptAsync;
        _overlay = overlay;
        _onLog = onLog;
    }

    public bool IsActive => _mic.IsCapturing;

    public void StartOrSync(UserConfig config)
    {
        if (_disposed) return;
        lock (_sync)
        {
            _config = config;
            if (!config.IsMicActive)
            {
                StopMicLocked();
                return;
            }

            _mic.SetDevice(config.AudioInputDeviceName);
            if (!_mic.IsCapturing)
            {
                _dsp.Reset();
                _recording.SetLength(0);
                _wasPttHeld = false;
                _peakRecordingRms = 0;

                if (_mic.TryStart(OnMicChunk, err => _onLog?.Invoke(err)))
                {
                    _onLog?.Invoke($"🎤 Push-to-Talk en Modo Clásico listo (mantén '{config.PushToTalkKey}' para hablar · STT {_endpoint.ProviderId}/{_endpoint.Model}).");
                }
            }
        }
    }

    private void OnMicChunk(byte[] rawChunk)
    {
        if (_disposed || _disposeCts.IsCancellationRequested || rawChunk.Length < 2)
            return;
        if (!_config.IsMicActive || _isPaused())
            return;

        bool held = false;
        try { held = _isPttKeyPressed(); } catch { }

        byte[]? clipToTranscribe = null;
        string lang = _config.VoiceLanguage;
        bool shouldClearOverlay = false;

        lock (_sync)
        {
            if (_disposed) return;
            var (filtered, rms) = _dsp.FilterAndMeasure(rawChunk, _config.EnableMicNoiseFilter);

            if (held)
            {
                if (!_wasPttHeld)
                {
                    _recording.SetLength(0);
                    _peakRecordingRms = 0;
                    _wasPttHeld = true;
                }

                if (_recording.Length + filtered.Length <= WhisperSpeechToTextClient.MaxPcmBytes)
                {
                    var leveled = _dsp.ApplyGentleVoiceAgc(filtered, rms, _config.EnableMicNoiseFilter);
                    _recording.Write(leveled, 0, leveled.Length);
                    if (rms > _peakRecordingRms)
                        _peakRecordingRms = rms;
                }

                _overlay.UpdateVoiceActivity(true, Math.Clamp(rms / 3200.0, 0.16, 1.0), false, 0.0);
            }
            else if (_wasPttHeld)
            {
                _wasPttHeld = false;
                shouldClearOverlay = true;
                if (_recording.Length >= WhisperSpeechToTextClient.MinPcmBytes && _peakRecordingRms >= 220.0)
                    clipToTranscribe = _recording.ToArray();
                _recording.SetLength(0);
                _peakRecordingRms = 0;
            }
        }

        if (shouldClearOverlay)
            _overlay.UpdateVoiceActivity(false, 0.0, false, 0.0);

        if (clipToTranscribe is not null && Interlocked.CompareExchange(ref _transcribingFlag, 1, 0) == 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var (ok, transcript, err) = await _stt.TranscribePcm16kAsync(
                        clipToTranscribe,
                        _endpoint,
                        lang,
                        _disposeCts.Token).ConfigureAwait(false);

                    if (_disposed || _disposeCts.IsCancellationRequested)
                        return;

                    if (ok && !string.IsNullOrWhiteSpace(transcript))
                    {
                        _onLog?.Invoke($"🎙 [PTT Whisper] \"{transcript}\"");
                        await _onTranscriptAsync(transcript, _disposeCts.Token).ConfigureAwait(false);
                    }
                    else if (!string.IsNullOrWhiteSpace(err))
                    {
                        _onLog?.Invoke($"ℹ️ PTT voz clásico: {err}");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    _onLog?.Invoke($"⚠ Error PTT Whisper: {SecretRedactor.Redact(ex.Message, [_endpoint.ApiKey])}");
                }
                finally
                {
                    Interlocked.Exchange(ref _transcribingFlag, 0);
                }
            });
        }
    }

    private void StopMicLocked()
    {
        _wasPttHeld = false;
        _recording.SetLength(0);
        _peakRecordingRms = 0;
        if (_mic.IsCapturing)
            _mic.Stop();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _disposeCts.Cancel(); } catch { }
        lock (_sync)
        {
            StopMicLocked();
            _recording.Dispose();
        }
        _mic.Dispose();
        _stt.Dispose();
        _disposeCts.Dispose();
    }
}
