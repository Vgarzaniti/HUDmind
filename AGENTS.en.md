> 🌐 **Idioma / Language:** [🇪🇸 Español](AGENTS.es.md) | **[🇺🇸 English](AGENTS.en.md)**

# AI Coding Agent Onboarding — HUDMind Native

Read this document first before modifying code, tests, docs, workflows, or PRs in **HUDMind**.

---

## 1. What HUDMind Is (30-Second Mental Model)

**HUDMind** is a real-time tactical eSports AI coach for **Windows 10/11 (x64)** built on **.NET 9 + WPF + pure Win32**, distributed via GitHub Releases (`Vgarzaniti/HUDmind`) as a Windows installer (`HUDMind-Setup-win-x64.exe`) and single-file executables (`HUDMind.Native-Standalone-win-x64.exe` and `HUDMind.Native-win-x64.exe`).

### Non-Negotiable Architectural & Safety Invariants
1. **0% GPU Default for HUDMind:** `App.xaml.cs` starts with `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly` (GPU acceleration is strictly opt-in via `EnableGpuAcceleration`). Never add WPF GPU shader effects (e.g. `DropShadowEffect`) or DXGI/GPU hooks.
2. **Zero External NuGet Dependencies:** All `.csproj` files use only the .NET 9 BCL, inbox Windows Desktop SDK (`WPF`/`WindowsForms` in Windows-only layers), WinRT (`net9.0-windows10.0.19041.0`), and direct Win32 P/Invoke (`user32`, `gdi32`, `kernel32`, `winmm`, `shell32`). Never add NuGet packages unless explicitly requested.
3. **100% Passive / Anti-Cheat Safe:**
   - Capture uses external GDI `StretchBlt` over `GetClientRect` (`FastScreenCapture.cs`).
   - Foreground detection uses `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` cached per `(HWND, PID)` (`Win32WindowDetector.cs`).
   - Global hotkeys use `RegisterHotKey` (`Win32GlobalHotkeyManager.cs`); Push-to-Talk polls `GetAsyncKeyState` (`Win32KeyStateProbe` in `Win32GlobalHotkeyManager.cs`).
   - **NEVER** inject DLLs, read/write game memory, or install global low-level hooks (`WH_KEYBOARD_LL`, `WH_MOUSE_LL`).
4. **Strict Security Boundaries:**
   - **SSRF / Cleartext (`BaseUrlSecurityValidator` & `SharedHttpFactory`):** Enforce HTTPS remotely (loopback HTTP allowed solely for local Ollama), disable `AllowAutoRedirect`, and block private/CGNAT/NAT64/Teredo/6to4/metadata IPs.
   - **GitHub Updates (`GitHubReleaseUpdateService`):** Allow HTTPS redirects (`<= 5` hops) **only** to trusted `github.com` / `.githubusercontent.com` hosts, cap response sizes, and verify `SHA-256` against `SHA256SUMS.txt` when that checksum asset exists, is readable, and lists the downloaded file (failing and deleting the file on mismatch). Otherwise the download completes without verification and launch remains available in `MainWindow`.
   - **Path Traversal (`ConfigRepository` & `LoopbackGsiService`):** Validate game IDs (`^[a-z0-9_\-]{1,64}$`), block `..`, UNC paths, and `ReparsePoint` symlinks; write configs atomically (`AtomicWrite`).
   - **Secrets (`SecretRedactor`):** Mask API keys/tokens in all logs, error messages, corrupt backups, and Markdown match reviews.
   - **Prompt Sanitization & Encrypted Asset Vault (`CoachingPersonaBuilder.SanitizeField`, `CoachContentGuard`, `ProfileVaultReader`, `RuntimeHardeningGuard`):** Strip delimiters (`|`) and XML-like tags (`<...>`), enforce the extensible `ICoachSafetyPipeline` chain across inputs/outputs/markdown, and seal default profiles + sensitive rule templates inside `HUDMind.Vault.bin` (Brotli + AES-256-GCM packed by `HUDMind.Packer`, with `RuntimeHardeningGuard` active strictly in single-file binaries).
5. **Cross-Platform Core Split:** Keep `native/HUDMind.Core` strictly `net9.0` (no `Windows`, `WPF`, or `WinForms` imports) so `HUDMind.Tests` runs on both `ubuntu-latest` and `windows-latest`.
6. **Archive & Runtime Assets Rules:**
   - Do **not** modify `archive/legacy_python/` or reintroduce Python runtime dependencies.
   - Do **not** rename `profiles/*/*.md` (`system_prompt.md`, `knowledge_base.md`)—they are compiled into the sealed `HUDMind.Vault.bin` embedded resource loaded by `ConfigRepository`.

---

## 2. Repository Map & Responsibilities

| Path | Target / Role | Key Types & Responsibilities |
| :--- | :--- | :--- |
| `native/HUDMind.Core/` | `net9.0` cross-platform core | Domain models, atomic config, embedded profiles, AI routing, wire protocol, pipelines, update checker |
| `native/HUDMind.Core/Models/DomainModels.cs` | Models | `UserConfig` (preserves Python `ExtraFields`), `ProviderAccount`, `GameProfile`, `GameManifest`, `CoachResponse`, `UrgencyLevel`, `HudSensorSnapshot`, `CoachRuntimeStats` |
| `native/HUDMind.Core/Config/ConfigRepository.cs` | Config & security | `ConfigRepository`, `UserProfileStore` (`users/users.json` with PBKDF2-SHA256 PIN lock & isolated workspaces), `SecretRedactor`, `BaseUrlSecurityValidator`, `HotkeyParser`, `EnsureDefaultProfilesSeeded` |
| `native/HUDMind.Core/Security/` | Vault AES-256-GCM, OAuth PKCE & Backups | `ProfileVaultCodec` (Brotli + AES-256-GCM), `ProfileVaultReader`, `ProfileArchiveCodec` (encrypted portable `.hudmind`), `OpenRouterOAuthPkceClient` (RFC 8252 loopback), `ISecretProtector` |
| `native/HUDMind.Core/AI/` | AI routing & backends | `ProviderRegistry`, `ProviderFailoverRouter`, `CoachContentGuard` (`ICoachSafetyPipeline` / `CompositeContentSafetyPipeline`), `SharedHttpFactory`, `CompactWireProtocol`, `CoachingPersonaBuilder`, `LiveCoachEngine` (`RealtimeLiveCoachOrchestrator`), `Adapters/*`, `LiveBackends/*` |
| `native/HUDMind.Core/Engine/` | Orchestrators | `Abstractions.cs` (`ICoachEngine`, etc.), `MatchSessionCoordinator` (epoch/memory/`<5 ms` alerts/briefings/leaks/shared ring-buffer coordinator), `CoachOrchestrator.cs` |
| `native/HUDMind.Core/Pipeline/` | Frame/audio/HUD utilities | `PerceptualHasher`, `InterventionMemory`, `RecentFrameRingBuffer`, `ConversationalSpeechCoordinator`, `OverlayFeedBuffer`, `GameKnowledgeCompiler`, `TacticalSignalEvaluator` (`InstantLocalAlert`, `BriefingNote`), `PlayerLeakTracker`, `ExternalTelemetryParser`, `HudPhaseClassifier`, `AudioPcmUtilities`, `BlackScreenDiagnostic` |
| `native/HUDMind.Core/Overlay/` | Companion SSE / Widgets / QR / RCON | `OverlayWidgetRegistry`, `CompanionHudServer` (SSE/HTTP + widgets + `?mode=obs` transparent ticker + LAN token auth), `QrMatrixEncoder` (0% GPU ISO QR), `CompositeOverlayService`, `InGameOverlayBridgeProtocol` |
| `native/HUDMind.Core/Modules/` | Hexagonal Pro Game Coaching Modules | `IGameCoachingModule`, `GameModuleRegistry`, `RocketLeagueCoachingModule` (`.replay` parser + Goal-Replay), `Cs2CoachingModule` (`.dem` parser + C4 40s), `Aoe2CoachingModule` (Build-Orders + `.aoe2record`), `UniversalCoachingModule` |
| `native/HUDMind.Core/Analytics/` | Multi-Match Analytics & SIMD Memory | `MatchAnalyticsStore` (200-match Last-5 vs Previous-15 trends), `HybridVectorMemory` (SIMD `Vector<float>` + RRF BM25) |
| `native/HUDMind.Core/Community/` | Community Pack & Model Hub (`.hudpack`) | `CommunityPackCodec` (zero executable code policy, CWE-22/409, per-file & archive `SHA-256`), `GitHubCommunityHubClient` (catalog, 👍/👎 reactions, GitHub HTTPS allowlist) |
| `native/HUDMind.Core/Accessibility/` | WCAG 2.1 AA/AAA Accessibility | `AccessibilityThemeCatalog` (`modern_dark` AA, `high_contrast_dark` AAA, `high_contrast_light` AAA palettes + W3C contrast ratio math) |
| `native/HUDMind.Core/Updates/GitHubReleaseUpdateService.cs` | Self-update check & in-place download | `CheckForUpdatesAsync`, `ParseLatestReleaseJson`, `SelectPreferredAssets`, `IsInstalledSetupDirectory`, `ResolveInPlaceUpdatePlan`, `CleanupStagedUpdateArtifacts`, `DownloadAssetAsync` (GitHub redirect allowlist + `SHA-256`) |
| `native/HUDMind.Windows/` | `net9.0-windows10.0.19041.0` | GDI capture, `<1 ms` passive pixel HUD vision (`LocalHudVisionAnalyzer`), CWE-78-safe replay sidecars (`ExternalReplaySidecarRunner`), Win32 detection, hotkeys (`F7`–`F10`), WinMM audio, WASAPI mixer monitor, WinRT TTS/OCR, passive game sensors, single-instance IPC (`SingleInstancePipeServer`), `SystemDiagnosticsProbe`, `InPlaceUpdaterLauncher`, `LoopbackRconToastBridge`, `Win32DpapiSecretProtector`, `WindowsStartupManager`, `RuntimeHardeningGuard`, `KnownFolders` |
| `native/HUDMind.Windows/Sensors/` | Passive sensors | `TailLogSensorBase`, `LoopbackWebSocketTelemetrySensor` (`ws://127.0.0.1`), `RocketLeagueLogSensor`, `ValorantLogSensor`, `ValveGsiTelemetrySensor`, `LeagueLiveClientSensor` |
| `native/HUDMind.Windows/Audio/` | Pure WinMM / WinRT / WASAPI Audio v2 | `Win32AudioDevices` (untruncated WASAPI names + 31-char WinMM matcher), `Win32StreamingMicCapture` (16kHz + USB/BT auto-reconnect), `Win32StreamingPcmPlayer` (24kHz + dynamic echo hangover), `WasapiAudioSceneMonitor` (passive COM peak monitor targeting selected output), `WinRtNaturalVoiceService`, `InstantSapiVoiceService` (targeted SAPI5 output), `Win32AudioCue`, `AudioDiagnosticsService` |
| `native/HUDMind.App/` | WPF UI (`HUDMind.Native.exe`) | `App.xaml.cs` (SoftwareOnly default + opt-in GPU + mutex + pipe IPC + global secret-redacted crash guard), `MainWindow` (`MainWindow.DesktopFeatures.cs`: 5 modules incl. `📊 History`, Simple/Advanced View, live WCAG AA/AAA themes + 100–150% zoom + Narrator/NVDA `ScreenReaderLiveRegion`, Community Hub `CommunityHubDialog`, HUD widgets, 3-step onboarding wizard, diagnostics, live ES/EN `ResourceDictionary` i18n, focus-scoped hotkey recorder, factory reset, inline toast banner, window geometry persistence, profiles/PIN, 1-click OpenRouter PKCE, 2-click Gemini wizard, `.hudmind` backups, in-place `UpdateBanner`, LAN QR, `?mode=obs`), `OverlayWindow.xaml/.cs` (click-through + `WDA_EXCLUDEFROMCAPTURE` + pinned widgets + free drag mode), `Controls/` (`PersonalAccountDialogs`, `CommunityHubDialog`), `Services/` (`AppAccessibilityService`, `AppLocalizationService`, `HotkeyRecorderHelper`, `CoachEngineCoordinator`), `Win32TrayIcon.cs` |
| `native/HUDMind.Packer/` | Build tool (`net9.0`) | Seals `profiles/**/*` and `ProtectedAssets/` into `HUDMind.Vault.bin` (`IsPublishable=false`, zero NuGets) |
| `native/HUDMind.Tests/` | `net9.0` test suite | 82 cross-platform unit/integration tests (`Program.cs`, incl. Audio v2 DSP/Whisper PTT, WCAG 2.1, Community Hub, RAG/SIMD & Pro modules) |
| `native/HUDMind.Windows.Tests/` | `net9.0-windows` test suite | 27 Windows-native tests for Audio v2 WinMM/WASAPI/SAPI5, local HUD vision, CWE-78 sidecars, GSI, loopback RCON bridge, WS telemetry, TLS pinning, multi-profile DPAPI (`crypt32.dll`), single-instance pipe IPC bursts + `.hudmind` import paths, in-place updater, diagnostics, HKCU startup, logs, capture, voice, hardening, and `KnownFolders` (`Program.cs`) |
| `native/HUDMind.UiTests/` | WPF UI Automation E2E suite (`net9.0-windows`) | 12 live desktop E2E tests against isolated `HUDMind.Native.exe` (`--data-dir --no-update-check`): 3-step wizard, all 5 sidebar tabs, live ES/EN switch, dialogs, Overlay preview, Simple/Advanced View, WCAG Contrast/Zoom + live region, HUD Widgets, Community Hub `.hudpack`, Rules/History, cross-process `.hudmind` Named Pipe import, and graceful close/persistence (`Program.cs`) |
| `community-hub/` | Community Pack Hub catalog | `index.json` + bilingual `README.es.md`/`README.en.md` validated by `.github/workflows/validate-community-packs.yml` |
| `profiles/` | Game cartridges | 7 bundled profiles (`aoe2_de`, `cs2`, `dota2`, `league_of_legends`, `rob_run`, `rocket_league`, `valorant`) sealed inside `HUDMind.Vault.bin` |
| `docs/` | Bilingual technical docs | All docs have `.es.md` & `.en.md` pairs (`architecture`, `srs`, `test_plan_ieee29119`, `standards_compliance`, `game_profiles_guide`, `versioning_and_releases`, `pull_request_guide`) |
| `.github/` | CI/CD & governance | `workflows/ci.yml`, `workflows/release.yml`, `workflows/validate-community-packs.yml`, `PULL_REQUEST_TEMPLATE.md`, `ISSUE_TEMPLATE/*`, `dependabot.yml` |

---

## 3. How Runtime Execution Works

1. **Startup & Persistence:** `App.OnStartup` sets `RenderMode.SoftwareOnly`, guards single-instance mutex (`--smoke-startup` bypasses mutex and closes cleanly in `MainWindow_Loaded`), initializes `ConfigRepository` (`%LocalAppData%\HUDMind` when standalone, or local repo `profiles/`+`config/` in dev), and seeds the 7 embedded profiles if missing.
2. **In-App Update Flow:** When `CheckUpdatesOnStartup` is enabled, `MainWindow` queries `https://api.github.com/repos/Vgarzaniti/HUDmind/releases/latest` at startup and every 60 minutes while idle (`!_coordinator.IsRunning`). Newer stable releases show `UpdateBanner` with **⬇ Update Here**, downloading directly in-place (`ResolveInPlaceUpdatePlan`) with zero file picker, verifying `SHA-256` against `SHA256SUMS.txt`, releasing the mutex, and applying either silent Setup (`/SILENT /relaunch=1`) or portable in-place `.exe` swap (`InPlaceUpdaterLauncher`).
3. **Live Engine Selection (`CoachEngineCoordinator`):**
   - **Live Conversational (`RealtimeLiveCoachOrchestrator`):** Streams 16kHz mic audio (with `AdaptiveMicDsp` —85 Hz HPF, adaptive noise floor, gentle AGC—, *Auto/Headset/Speakers* profiles, USB/BT auto-reconnect, and dynamic echo hangover or PTT) + low-FPS GDI JPEGs over WebSocket (`GeminiLiveBackend` / `OpenAIRealtimeBackend`), receiving 24kHz PCM voice and overlay text with barge-in.
   - **Classic Turn Engine (`CoachOrchestrator`):** Captures frames via `FastScreenCapture`, filters unchanged screens via 64-bit dHash, feeds a capacity-1 `DropOldest` channel (instant wakeup on `F10`), accepts Push-to-Talk voice input via `ClassicPttVoiceBridge` + `WhisperSpeechToTextClient` (Groq/OpenAI), routes through `ProviderFailoverRouter` (hedged vision race or lazy `TextOnlySensorService` WinRT OCR + passive sensors for blind models), parses `CompactWireProtocol`, filters duplicates in `InterventionMemory`, and outputs to `OverlayWindow` + `HybridVoiceService`.
4. **Communication Modes (`UserConfig.CommunicationMode`):** Independently controls `conversation` (mic + voice), `coach_voice` (coach speaks, mic off), and `text_only` (silent text chat + overlay, audio cues suppressed).

---

## 4. Build, Test, and Publish Commands

```powershell
# 1. Build entire solution (must pass with 0 warnings / 0 errors)
dotnet build native/HUDMind.sln -c Release

# 2. Run cross-platform Core suite (82 tests), Windows native suite (27), & WPF UI E2E suite (12)
dotnet run --project native/HUDMind.Tests/HUDMind.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.Windows.Tests/HUDMind.Windows.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.UiTests/HUDMind.UiTests.csproj -c Release --no-build

# 3. Run WPF smoke test (must exit 0; use Start-Process -Wait -PassThru because WinExe returns immediately otherwise)
$p = Start-Process -FilePath ".\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe" -ArgumentList "--smoke-startup" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "WPF --smoke-startup failed with exit code $($p.ExitCode)" }

# 4. Publish single-file x64 executable:
#    a) Framework-dependent (requires .NET 9 Desktop Runtime on target PC)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o dist/native
#    b) Portable standalone (no .NET 9 Desktop Runtime required on target PC)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist/native-standalone
```

---

## 5. Git Workflow, PR Rules & Documentation Policy

- **`main` is protected:** **NEVER** push directly to `main`. Create a feature branch (`feat/`, `fix/`, `bug/`, `refactor/`, `perf/`, `security/`, `docs/`, `test/`, `build/`, `ci/`, `chore/`) and open a Pull Request.
- **Required CI checks on PRs:** `native-dotnet9-tests` (`ubuntu-latest`) and `native-windows-build` (`windows-latest`).
- **PR Checklist & Types:** Follow [docs/pull_request_guide.en.md](docs/pull_request_guide.en.md) and fill out [.github/PULL_REQUEST_TEMPLATE.md](.github/PULL_REQUEST_TEMPLATE.md) (explicit PR type `feat`, `fix`/`bug`, `security`, `refactor`, `perf`, `docs`, `test`, `build`, `ci`, `chore`, `revert`, `BREAKING CHANGE`, SemVer impact, test evidence, and security checklist).
- **Versioning (`vMAJOR.MINOR.PATCH`):** Follow [docs/versioning_and_releases.en.md](docs/versioning_and_releases.en.md). Pushing tag `vX.Y.Z` triggers `.github/workflows/release.yml` automatically.
- **Bilingual Documentation Rule:** Every human/developer documentation file in root or `docs/` **must** exist in both `<name>.es.md` and `<name>.en.md` with language-switcher links at the top (verify zero broken links before committing). Never change `profiles/*/*.md` filenames.
- **NEVER Commit Private or Generated Files:** `.env`, `config/accounts.json`, `config/user_config.json`, `config/telemetry.json`, `profiles/*/custom_rules.md`, `logs/`, `dist/`, `bin/`, `obj/`.
