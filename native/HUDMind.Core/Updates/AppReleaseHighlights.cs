namespace HUDMind.Core.Updates;

/// <summary>
/// Cross-platform release changelog highlights, upgrade detection, and backup archive CLI argument validation.
/// Zero UI dependencies so all checks remain testable in Linux CI.
/// </summary>
public static class AppReleaseHighlights
{
    public const long MaxArchiveBytes = 10 * 1024 * 1024;

    public static bool ShouldShowWhatsNew(string? lastSeenVersion, Version currentVersion)
    {
        if (currentVersion is null || string.IsNullOrWhiteSpace(lastSeenVersion))
            return false;

        if (!Version.TryParse(lastSeenVersion.Trim().TrimStart('v', 'V'), out var prev))
            return false;

        var normPrev = Normalize(prev);
        var normCurr = Normalize(currentVersion);
        return normPrev > new Version(0, 0, 0) && normCurr > normPrev;
    }

    public static (string Title, string Body) GetReleaseNotes(Version currentVersion, bool isEnglish)
    {
        var verText = GitHubReleaseUpdateService.FormatVersion(currentVersion);
        if (isEnglish)
        {
            return (
                $"✨ What's New in HUDMind v{verText}",
                "• 🧠 OpenCode Go + Contextual Tactical RAG & SIMD Vector Memory: native OpenCode Go HUD vision + `/embeddings` support, phase/role/rank-aware RAG, and 200-match statistical trend analytics in History.\n" +
                "• 📌 Extensible Anti-Cheat-Safe HUD Widgets & Capture Exclusion: pin notes, checklists, status strips, and live telemetry badges over your game with `WDA_EXCLUDEFROMCAPTURE` anti-feedback protection.\n" +
                "• 🎮 Pro Modular Coaching for Rocket League, CS2, AoE2:DE & Any Game: pre-goal/pre-death clip micro-reviews, live C4 40s & AoE2 Build-Order HUDs, built-in `.replay`/`.dem`/`.aoe2record` parsers (+ optional pro sidecars), and Universal fallback.\n" +
                "• ⚡ Opt-In GPU Mode, Passive Local HUD Vision, `.hudmind` Backups & WinGet: toggle Hardware WPF + 45s ring buffer, sub-1ms passive RL boost pixel reading, double-click `.hudmind` restore, and updated WinGet manifests.\n" +
                "• 🌐 Community Pack Hub (`.hudpack`) + Simple View & WCAG 2.1 AA/AAA Accessibility: browse, rate (👍/👎), export & install SHA-256-verified packs, toggle Simple vs Advanced View, High Contrast Dark/Light AAA themes, 100–150% UI zoom, and Narrator/NVDA live-region announcements.\n" +
                "• 🎙 Audio Engine v2: 85 Hz fan-rumble high-pass filter, adaptive noise floor, gentle speech AGC, Headset/Speakers profiles with dynamic echo hangover, USB/Bluetooth mic auto-reconnect, full WASAPI device names, unified WinRT/SAPI5/WASAPI routing, and Classic Mode Push-to-Talk via Whisper."
            );
        }

        return (
            $"✨ Qué hay de nuevo en HUDMind v{verText}",
            "• 🧠 OpenCode Go + RAG Táctico Contextual y Memoria Vectorial SIMD: soporte nativo de visión HUD + `/embeddings` con OpenCode Go, RAG por fase/rol/rango y analítica estadística de hasta 200 partidas en Historial.\n" +
            "• 📌 Widgets Modulares Anti-Cheat Safe en el HUD + Exclusión de Captura: fija textos, checklists, franjas de estado e indicadores en vivo sobre el juego con `WDA_EXCLUDEFROMCAPTURE` anti-bucle.\n" +
            "• 🎮 Coaching Modular Pro (Rocket League, CS2, AoE2:DE y cualquier juego): micro-revisión pre-gol y pre-muerte, timer C4 40s, *build orders* en HUD, parsers nativos `.replay`/`.dem`/`.aoe2record` (+ sidecars opcionales) y módulo Universal.\n" +
            "• ⚡ Modo GPU Opt-In, Visión Local Pasiva, Backups `.hudmind` y WinGet: activa renderizado hardware + buffer de 45 s, lectura local de boost en `<1 ms`, restauración por doble clic `.hudmind` y manifiestos WinGet actualizados.\n" +
            "• 🌐 Community Pack Hub (`.hudpack`) + Vista Simple y Accesibilidad WCAG 2.1 AA/AAA: descarga, califica (👍/👎), exporta e instala packs verificados por SHA-256, alterna Vista Simple/Avanzada, temas Alto Contraste Oscuro/Claro AAA, zoom 100–150% y anuncios para lectores de pantalla.\n" +
            "• 🎙 Audio Engine v2: filtro pasa-altos de 85 Hz anti-ventilador, piso de ruido adaptativo, AGC suave, perfiles Auriculares/Parlantes con supresión de eco dinámica, auto-reconexión de micrófono USB/Bluetooth, nombres completos WASAPI, enrutamiento WinRT/SAPI5/WASAPI y Push-to-Talk en Modo Clásico vía Whisper."
        );
    }

    public static bool IsValidBackupArchivePath(string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
            return false;

        string trimmed = candidatePath.Trim().Trim('"');
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.Contains('\0'))
        {
            return false;
        }

        return trimmed.EndsWith(".hudmind", StringComparison.OrdinalIgnoreCase);
    }

    private static Version Normalize(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
}
