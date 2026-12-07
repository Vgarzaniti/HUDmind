using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using HUDMind.Core.Modules;
using HUDMind.Core.Pipeline;

namespace HUDMind.Windows.Vision;

/// <summary>
/// Passive, sub-millisecond (&lt;1 ms) local pixel-level HUD vision analyzer operating directly on
/// captured BGRA frame buffers (zero extra screenshot, zero game memory access, 100% Anti-Cheat Safe).
/// Provides deterministic fallback HUD metrics (such as Rocket League's circular boost gauge)
/// whenever external WebSocket / GSI relays are not running.
/// </summary>
public sealed class LocalHudVisionAnalyzer : ILocalHudVisionAnalyzer
{
    public string AnalyzeBitmap(string gameId, Bitmap bitmap)
    {
        if (string.IsNullOrWhiteSpace(gameId) || bitmap.Width < 320 || bitmap.Height < 180)
            return string.Empty;

        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        bool is24 = bitmap.PixelFormat == PixelFormat.Format24bppRgb;
        var lockFmt = is24 ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb;
        int bpp = is24 ? 3 : 4;
        BitmapData? data = null;
        try
        {
            data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, lockFmt);
            int totalBytes = Math.Abs(data.Stride) * bitmap.Height;
            if (totalBytes <= 0 || data.Stride <= 0)
                return string.Empty;

            unsafe
            {
                var span = new ReadOnlySpan<byte>((void*)data.Scan0, totalBytes);
                return AnalyzeRawFrame(gameId, span, bitmap.Width, bitmap.Height, data.Stride, bpp);
            }
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (data is not null)
                bitmap.UnlockBits(data);
        }
    }

    public string AnalyzeBgraFrame(
        string gameId,
        ReadOnlySpan<byte> bgraPixels,
        int width,
        int height,
        int stride) =>
        AnalyzeRawFrame(gameId, bgraPixels, width, height, stride, bytesPerPixel: 4);

    public static string AnalyzeRawFrame(
        string gameId,
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        int stride,
        int bytesPerPixel)
    {
        if (bytesPerPixel is not (3 or 4) || width < 320 || height < 180 ||
            stride < width * bytesPerPixel || pixels.Length < stride * height)
        {
            return string.Empty;
        }

        if (string.Equals(gameId, "rocket_league", StringComparison.OrdinalIgnoreCase))
        {
            if (TryEstimateRocketLeagueBoostPct(pixels, width, height, stride, out int boostPct, bytesPerPixel))
                return $"{ExternalTelemetryParser.TelemetryPrefix} Resource={boostPct}%, Source=PixelVision";
        }

        return string.Empty;
    }

    /// <summary>
    /// Calibrated radial-ring pixel sampler for Rocket League's standard 16:9 bottom-right circular boost meter.
    /// Rejects menus/loading screens via strict gauge-ring confidence checks (lit warm boost pixels vs dark gauge track).
    /// </summary>
    public static bool TryEstimateRocketLeagueBoostPct(
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        int stride,
        out int boostPct,
        int bytesPerPixel = 4)
    {
        boostPct = -1;
        if (bytesPerPixel is not (3 or 4) || width < 320 || height < 180 ||
            stride < width * bytesPerPixel || pixels.Length < stride * height)
        {
            return false;
        }

        // Standard 16:9 Rocket League boost gauge center & ring radius
        double cx = width * 0.892;
        double cy = height * 0.840;
        double radius = height * 0.072;

        const int samples = 36;
        // Gauge sweeps clockwise from bottom-left (140 deg) through top (270 deg) to bottom-right (400 deg = 40 deg)
        const double startDeg = 140.0;
        const double sweepDeg = 260.0;

        int litCount = 0;
        int darkTrackCount = 0;
        int lastLitIdx = -1;
        int transitions = 0;
        bool prevLit = false;

        for (int i = 0; i < samples; i++)
        {
            double angleRad = (startDeg + (sweepDeg * i / (samples - 1))) * (Math.PI / 180.0);
            int px = Math.Clamp((int)Math.Round(cx + Math.Cos(angleRad) * radius), 0, width - 1);
            int py = Math.Clamp((int)Math.Round(cy + Math.Sin(angleRad) * radius), 0, height - 1);

            int offset = py * stride + px * bytesPerPixel;
            byte b = pixels[offset];
            byte g = pixels[offset + 1];
            byte r = pixels[offset + 2];

            int luma = (r * 77 + g * 150 + b * 29) >> 8;
            bool isWarmBoost = r >= 175 && g >= 75 && (r - b) >= 75;
            bool isDarkTrack = luma <= 72 && Math.Abs(r - b) <= 35 && Math.Abs(r - g) <= 35;

            if (isWarmBoost)
            {
                litCount++;
                lastLitIdx = i;
            }
            else if (isDarkTrack)
            {
                darkTrackCount++;
            }

            if (i > 0 && isWarmBoost != prevLit)
                transitions++;
            prevLit = isWarmBoost;
        }

        // Strict confidence guard: ring must match either lit boost arc or dark gauge track (>= 60%)
        // and must not be chaotic noise (<= 4 transitions around the gauge ring).
        int matchedRing = litCount + darkTrackCount;
        if (matchedRing < (int)(samples * 0.60) || transitions > 4)
            return false;

        // Require non-trivial dark/lit signal (avoid all-dark loading screens when litCount == 0 unless center has bright digits)
        if (litCount == 0)
        {
            // Check center of boost gauge for bright HUD digits so we don't confuse a dark screen with 0% boost
            if (!HasBrightGaugeCenter(pixels, width, height, stride, bytesPerPixel, (int)cx, (int)cy, Math.Max(4, (int)(radius * 0.45))))
                return false;
            boostPct = 0;
            return true;
        }

        // Blend contiguous arc progress with lit ratio for smooth, stable boost estimation
        double arcPct = 100.0 * (lastLitIdx + 1) / samples;
        double ratioPct = 100.0 * litCount / samples;
        boostPct = Math.Clamp((int)Math.Round((arcPct * 0.65) + (ratioPct * 0.35)), 0, 100);
        return true;
    }

    private static bool HasBrightGaugeCenter(
        ReadOnlySpan<byte> pixels, int width, int height, int stride, int bytesPerPixel, int cx, int cy, int boxHalf)
    {
        int brightPixels = 0;
        int minY = Math.Max(0, cy - boxHalf);
        int maxY = Math.Min(height - 1, cy + boxHalf);
        int minX = Math.Max(0, cx - boxHalf);
        int maxX = Math.Min(width - 1, cx + boxHalf);

        for (int y = minY; y <= maxY; y += 2)
        {
            int row = y * stride;
            for (int x = minX; x <= maxX; x += 2)
            {
                int o = row + x * bytesPerPixel;
                int luma = (pixels[o + 2] * 77 + pixels[o + 1] * 150 + pixels[o] * 29) >> 8;
                if (luma >= 150)
                    brightPixels++;
            }
        }
        return brightPixels >= 3;
    }
}
