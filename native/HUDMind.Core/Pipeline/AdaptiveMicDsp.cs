using System.Buffers.Binary;
using HUDMind.Core.Models;

namespace HUDMind.Core.Pipeline;

/// <summary>
/// Pure-C# 16 kHz mono microphone DSP pipeline (0 NuGet, 0% GPU, cross-platform net9.0):
/// 1) Unity-passband 1st-order 85 Hz High-Pass Filter removing PC fan hum, AC rumble, and desk thumps.
/// 2) Adaptive ambient noise-floor estimator adjusting the open-mic voice gate for each room/mic.
/// 3) Environment-calibrated thresholds (headset vs auto vs speakers) for barge-in &amp; echo hangover.
/// 4) Gentle speech-only Automatic Gain Control (AGC) + soft-knee limiter so quiet mics sound crisp without clipping.
/// </summary>
public sealed class AdaptiveMicDsp
{
    // 1st-order HPF at fc = 85 Hz, fs = 16000 Hz: alpha = 1 / (1 + 2*pi*85/16000) ~= 0.9677
    private const double HpfAlpha = 0.9677;
    private const double HpfInputScale = (1.0 + HpfAlpha) * 0.5; // Exact unity gain at high frequencies

    private readonly object _sync = new();
    private double _prevInput;
    private double _prevOutput;
    private double _noiseFloorRms;
    private int _quietSamplesObserved;
    private double _smoothedAgcGain = 1.0;

    public readonly record struct MicThresholds(
        double OpenMicVoiceRms,
        double OpenMicUiWaveRms,
        double BargeInSustainedRms,
        double BargeInShoutRms,
        double PttBargeInRms,
        int EchoHangoverMs);

    public double CurrentNoiseFloorRms
    {
        get { lock (_sync) return _noiseFloorRms; }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _prevInput = 0;
            _prevOutput = 0;
            _noiseFloorRms = 0;
            _quietSamplesObserved = 0;
            _smoothedAgcGain = 1.0;
        }
    }

    public static int ResolveEchoHangoverMs(string? audioEnvironmentMode) =>
        UserConfig.NormalizeAudioEnvironmentMode(audioEnvironmentMode) switch
        {
            "headset" => 120,
            "speakers" => 560,
            _ => 480
        };

    public MicThresholds GetThresholds(UserConfig config)
    {
        string env = UserConfig.NormalizeAudioEnvironmentMode(config.AudioEnvironmentMode);
        string sens = UserConfig.NormalizeMicSensitivity(config.MicSensitivity);

        double baseVoice = sens switch
        {
            "high" => 320.0,
            "low" => 820.0,
            _ => 540.0
        };

        double adaptiveVoice = baseVoice;
        if (sens == "auto")
        {
            lock (_sync)
            {
                if (_quietSamplesObserved >= 4 && _noiseFloorRms > 0)
                    adaptiveVoice = Math.Clamp(Math.Max(baseVoice, _noiseFloorRms * 2.15), baseVoice, 1350.0);
            }
        }

        double uiWave = Math.Max(220.0, adaptiveVoice * 0.78);

        return env switch
        {
            "headset" => new MicThresholds(
                OpenMicVoiceRms: adaptiveVoice,
                OpenMicUiWaveRms: uiWave,
                BargeInSustainedRms: Math.Max(950.0, adaptiveVoice * 1.55),
                BargeInShoutRms: 1950.0,
                PttBargeInRms: 420.0,
                EchoHangoverMs: 120),

            "speakers" => new MicThresholds(
                OpenMicVoiceRms: Math.Max(adaptiveVoice, 640.0),
                OpenMicUiWaveRms: Math.Max(uiWave, 480.0),
                BargeInSustainedRms: 2450.0,
                BargeInShoutRms: 3600.0,
                PttBargeInRms: 900.0,
                EchoHangoverMs: 560),

            _ => new MicThresholds(
                OpenMicVoiceRms: adaptiveVoice,
                OpenMicUiWaveRms: uiWave,
                BargeInSustainedRms: Math.Max(1750.0, adaptiveVoice * 2.1),
                BargeInShoutRms: 2850.0,
                PttBargeInRms: 650.0,
                EchoHangoverMs: 480)
        };
    }

    /// <summary>
    /// Applies the 85 Hz high-pass filter (when enabled) and computes post-filter RMS without mutating the input array.
    /// </summary>
    public (byte[] FilteredPcm, double Rms) FilterAndMeasure(byte[] rawPcm16k, bool enableNoiseFilter)
    {
        if (rawPcm16k.Length < 2)
            return (rawPcm16k, 0.0);

        if (!enableNoiseFilter)
            return (rawPcm16k, AudioPcmUtilities.ComputeRms16(rawPcm16k));

        int samples = rawPcm16k.Length / 2;
        var filtered = new byte[samples * 2];
        double sumSq = 0.0;

        lock (_sync)
        {
            double xPrev = _prevInput;
            double yPrev = _prevOutput;

            for (int i = 0; i < samples; i++)
            {
                short x = BinaryPrimitives.ReadInt16LittleEndian(rawPcm16k.AsSpan(i * 2, 2));
                double y = HpfAlpha * yPrev + HpfInputScale * (x - xPrev);
                xPrev = x;
                yPrev = y;

                short outSample = (short)Math.Clamp((int)Math.Round(y), short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(filtered.AsSpan(i * 2, 2), outSample);
                sumSq += outSample * (double)outSample;
            }

            _prevInput = xPrev;
            _prevOutput = yPrev;
        }

        return (filtered, Math.Sqrt(sumSq / samples));
    }

    /// <summary>
    /// Updates the adaptive ambient noise floor strictly on quiet non-speech frames when the coach is silent.
    /// </summary>
    public void ObserveQuietFrame(double rms, bool coachAudible)
    {
        if (coachAudible || rms <= 0.0 || rms > 900.0)
            return;

        lock (_sync)
        {
            if (_quietSamplesObserved == 0)
            {
                _noiseFloorRms = rms;
            }
            else
            {
                // Track downward faster than upward so sudden spikes do not poison the noise floor
                double rate = rms < _noiseFloorRms ? 0.14 : 0.05;
                _noiseFloorRms = (_noiseFloorRms * (1.0 - rate)) + (rms * rate);
            }
            _quietSamplesObserved = Math.Min(_quietSamplesObserved + 1, 1000);
        }
    }

    /// <summary>
    /// Applies gentle automatic gain leveling + soft limiting strictly on active speech chunks
    /// so quiet dynamic microphones remain clearly understood without distorting loud shouts.
    /// </summary>
    public byte[] ApplyGentleVoiceAgc(byte[] pcm16k, double rms, bool enableFilter)
    {
        if (!enableFilter || pcm16k.Length < 2 || rms < 260.0)
            return pcm16k;

        const double targetSpeechRms = 3200.0;
        double desiredGain = rms < targetSpeechRms
            ? Math.Clamp(targetSpeechRms / rms, 1.0, 2.15)
            : 1.0;

        double gain;
        lock (_sync)
        {
            _smoothedAgcGain = (_smoothedAgcGain * 0.72) + (desiredGain * 0.28);
            gain = _smoothedAgcGain;
        }

        if (gain <= 1.04 && rms < 14000.0)
            return pcm16k;

        int samples = pcm16k.Length / 2;
        var leveled = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            short s = BinaryPrimitives.ReadInt16LittleEndian(pcm16k.AsSpan(i * 2, 2));
            double scaled = s * gain;

            // Soft-knee limiter above +/-28000 prevents harsh digital clipping on sudden shouts
            if (Math.Abs(scaled) > 28000.0)
            {
                double excess = Math.Abs(scaled) - 28000.0;
                double compressed = 28000.0 + (4760.0 * Math.Tanh(excess / 8000.0));
                scaled = Math.Sign(scaled) * compressed;
            }

            short outSample = (short)Math.Clamp((int)Math.Round(scaled), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(leveled.AsSpan(i * 2, 2), outSample);
        }
        return leveled;
    }
}
