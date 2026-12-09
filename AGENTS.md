> 🌐 **Idioma / Language:** [🇪🇸 Guía completa en Español (`AGENTS.es.md`)](AGENTS.es.md) | [🇺🇸 Full English Guide (`AGENTS.en.md`)](AGENTS.en.md)

# AGENTS.md — HUDMind (.NET 9 Native)

This file provides immediate architectural, security, testing, and workflow context for any AI coding assistant working in **HUDMind**. Read [AGENTS.en.md](AGENTS.en.md) or [AGENTS.es.md](AGENTS.es.md) for the complete reference.

## Project Summary
- **What:** Real-time tactical eSports AI coach for Windows 10/11 (x64) built with **.NET 9 + WPF + pure Win32**, zero external NuGet dependencies, 0% GPU default (`RenderMode.SoftwareOnly`) with opt-in GPU acceleration, WCAG 2.1 AA/AAA accessibility + Simple View, and 100% passive anti-cheat safe observation.
- **Layers (`native/HUDMind.sln`):**
  - `HUDMind.Core` (`net9.0` cross-platform): models, config/user-profiles/SSRF/redaction, redacted diagnostics (`DiagnosticsFormatter`), AES-256-GCM sealed vault profiles (`ProfileVaultReader`/`ProfileVaultCodec`), portable `.hudmind` backup codec (`ProfileArchiveCodec`), serverless 1-click OpenRouter OAuth PKCE (`OpenRouterOAuthPkceClient`), AI adapters/live backends (incl. OpenCode Go `/usage` + `/embeddings` and `WhisperSpeechToTextClient`), `ICoachSafetyPipeline` / `MatchSessionCoordinator`, orchestrators, wire protocol, pipelines (`AdaptiveMicDsp` 85 Hz HPF/noise-floor/AGC, `ClassicPttVoiceBridge`, `TacticalRagIndex`, `HybridVectorMemory` SIMD RRF, `ConversationalSpeechCoordinator`, `ExternalTelemetryParser`, `PlayerLeakTracker`, event-first pacing & `<5 ms` deterministic tactical alerts), `Analytics/` (`MatchAnalyticsStore` 200-match trends), `Modules/` (`IGameCoachingModule`, `GameModuleRegistry`, `RocketLeagueCoachingModule`, `Cs2CoachingModule`, `Aoe2CoachingModule`, `UniversalCoachingModule`, native `.replay`/`.dem`/`.aoe2record` parsers), `Community/` (`CommunityPackCodec` declarative `.hudpack` + `GitHubCommunityHubClient`), `Accessibility/` (`AccessibilityThemeCatalog` W3C WCAG 2.1 AA/AAA palettes & contrast math), `Overlay/` (`OverlayWidgetRegistry`, `CompanionHudServer` SSE/HTTP + `?mode=obs`, `QrMatrixEncoder`, `CompositeOverlayService`, `InGameOverlayBridgeProtocol`), and `GitHubReleaseUpdateService` / `AppReleaseHighlights`.
  - `HUDMind.Windows` (`net9.0-windows10.0.19041.0`): GDI `StretchBlt` capture, passive `<1 ms` `LocalHudVisionAnalyzer`, CWE-78-safe `ExternalReplaySidecarRunner`, Win32 foreground/hotkeys/PTT, WinMM/WASAPI Audio v2 (`Win32AudioDevices` untruncated WASAPI friendly names, `Win32StreamingMicCapture` USB/BT auto-reconnect, `Win32StreamingPcmPlayer` dynamic echo hangover, unified WinRT/SAPI5/WASAPI output routing), WinRT TTS/OCR, passive `WasapiAudioSceneMonitor`, current-user `SingleInstancePipeServer` wakeup & `.hudmind` IPC, `SystemDiagnosticsProbe`, `InPlaceUpdaterLauncher`, `Overlay/` (`LoopbackRconToastBridge`, `InGameOverlayBridgeSetup`), `Sensors/` (`LoopbackWebSocketTelemetrySensor`, GSI TCP, Riot TLS, log tailers), `RuntimeHardeningGuard`, and `KnownFolders`.
  - `HUDMind.App` (`net9.0-windows10.0.19041.0` WPF): `MainWindow` (5 modules incl. `📊 Historial`, Simple View vs Advanced View toggle, live WCAG 2.1 AA/AAA themes `modern_dark`/`high_contrast_dark`/`high_contrast_light` + OS `SystemParameters.HighContrast`, `100%–150%` UI zoom `Ctrl +/-/0`, `Alt+1..5` keyboard nav, `ScreenReaderLiveRegion` Narrator/NVDA live announcements + opt-in spoken UI feedback, Community Pack Hub modal `CommunityHubDialog`, modular HUD widgets panel, opt-in GPU Mode & Local HUD Vision toggles, 3-step first-run wizard, upgrade "What's New" dialog, health diagnostics dialog, complete live ES/EN `ResourceDictionary` & imperative UI localization, `.hudmind` double-click/drag-drop restore, focus-scoped hotkey recorder, factory reset, inline toast banner, window geometry persistence, local multi-profile switcher/PIN lock, 1-click OpenRouter PKCE & 2-step Guided Gemini key assistant, measurable leak bars, role/pacing selectors, `UpdateBanner`, 0% GPU LAN QR & OBS URL copy), global secret-redacted crash handler (`App.xaml.cs`), click-through/draggable custom `OverlayWindow` (`HWND_TOPMOST` re-assert + `WDA_EXCLUDEFROMCAPTURE` + pinned widgets + active monitor tracking), `Win32TrayIcon`, and `CoachEngineCoordinator`.
  - `HUDMind.Packer` (`net9.0` build tool, `IsPublishable=false`): compiles `profiles/**/*` and `ProtectedAssets/` into authenticated `HUDMind.Vault.bin` at build time.
  - `HUDMind.Tests` (`net9.0`, 82 tests), `HUDMind.Windows.Tests` (`net9.0-windows`, 27 tests), & `HUDMind.UiTests` (`net9.0-windows` WPF UI Automation E2E, 12 tests).
  - `community-hub/`, `packaging/winget/` & `native/installer/HUDMind.iss`: `$0` GitHub-backed `.hudpack` registry + CI validator (`.github/workflows/validate-community-packs.yml`), WinGet 1.6 manifests, HKCU `.hudmind` file association, and optional `CODESIGN_PFX_BASE64` Authenticode signing hook in `release.yml`.
  - `profiles/`: 7 game cartridges compiled into sealed `HUDMind.Vault.bin` (`profiles/*/*.md` filenames are runtime resources—never rename them).
  - `docs/`: All developer/project documentation in bilingual pairs (`*.es.md` and `*.en.md`).

## Non-Negotiable Rules
1. **0% GPU Default & Zero NuGet:** Keep `RenderMode.SoftwareOnly` as default (GPU acceleration strictly opt-in via `EnableGpuAcceleration`); never add external NuGet dependencies or WPF shader effects.
2. **100% Passive / Anti-Cheat Safe:** Never inject DLLs, read/write game memory, or install `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks.
3. **Security Boundaries:** Preserve `BaseUrlSecurityValidator` (SSRF/HTTPS), `SecretRedactor`, `ConfigRepository` (CWE-22 + symlink checks + atomic writes), `CoachingPersonaBuilder.SanitizeField`, `CoachContentGuard` / `ICoachSafetyPipeline`, `ProfileVaultReader` / `RuntimeHardeningGuard` (AES-256-GCM vault + single-file integrity), and `GitHubReleaseUpdateService` (GitHub HTTPS redirect allowlist + `SHA-256` verification against `SHA256SUMS.txt` when present and listing the asset).
4. **Keep `HUDMind.Core` Cross-Platform (`net9.0`):** Never reference Windows/WPF/WinForms inside `HUDMind.Core`. Do not edit `archive/legacy_python/`.
5. **Bilingual Docs (`*.es.md` + `*.en.md`):** Every documentation `.md` in root or `docs/` must maintain both Spanish and English versions with top cross-links.
6. **Never Commit Secrets or Build Outputs:** Never stage `.env`, `config/*.json`, `profiles/*/custom_rules.md`, `logs/`, `dist/`, `bin/`, or `obj/`.

## Verification Commands (Must Pass Before Any PR)
```powershell
dotnet build native/HUDMind.sln -c Release
dotnet run --project native/HUDMind.Tests/HUDMind.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.Windows.Tests/HUDMind.Windows.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.UiTests/HUDMind.UiTests.csproj -c Release --no-build
$p = Start-Process -FilePath ".\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe" -ArgumentList "--smoke-startup" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "WPF --smoke-startup failed with exit code $($p.ExitCode)" }
```

## Git & Pull Request Rules
- **`main` is protected:** Always work on a prefixed branch (`feat/`, `fix/`, `bug/`, `refactor/`, `perf/`, `security/`, `docs/`, `test/`, `build/`, `ci/`, `chore/`) and open a PR using [.github/PULL_REQUEST_TEMPLATE.md](.github/PULL_REQUEST_TEMPLATE.md).
- **Required CI Checks:** `native-dotnet9-tests` (`ubuntu-latest`) and `native-windows-build` (`windows-latest`).
- **PR & SemVer Guides:** [docs/pull_request_guide.en.md](docs/pull_request_guide.en.md) ([ES](docs/pull_request_guide.es.md)) · [docs/versioning_and_releases.en.md](docs/versioning_and_releases.en.md) ([ES](docs/versioning_and_releases.es.md)).
