> 🌐 **Idioma / Language:** [🇪🇸 Español](test_plan_ieee29119.es.md) | **[🇺🇸 English](test_plan_ieee29119.en.md)**

# Software Test Plan and Report — ISO/IEC/IEEE 29119

**Project:** HUDMind Native v1.9.0 (`.NET 9`)  
**Automated Suites:** `native/HUDMind.Tests` (82 cross-platform `net9.0` cases) + `native/HUDMind.Windows.Tests` (27 `net9.0-windows10.0.19041.0` cases) + `native/HUDMind.UiTests` (12 live WPF UI Automation E2E tests) + WPF smoke test (`--smoke-startup`)  
**Continuous Integration:** [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) (`native-dotnet9-tests` on `ubuntu-latest` + `native-windows-build` on `windows-latest`) + [`.github/workflows/validate-community-packs.yml`](../.github/workflows/validate-community-packs.yml)

---

## 1. Test Strategy and Levels

1. **Cross-Platform Core Logic & Security Suite (`HUDMind.Tests` — 82 tests):**
   - Covers all core engine, protocol, audio DSP, safety, vault, backup, and update tests (`01`–`66`) plus (`67`–`82`): **OpenCode Go** preset (`/usage` + `/embeddings`), **Modular HUD Widgets** (`OverlayWidgetRegistry`), **Contextual Tactical RAG** (`TacticalRagIndex` BM25 + tags + optional embeddings), **Hexagonal Pro Game Modules** (`RocketLeague`, `CS2`, `AoE2`, `Universal` + `.replay`/`.dem`/`.aoe2record` parsers), **200-Match Analytics** (`MatchAnalyticsStore`), **SIMD Hybrid Vector Memory** (`HybridVectorMemory`), **Declarative Community Pack Hub** (`CommunityPackCodec` zero-executable policy + `GitHubCommunityHubClient` 👍/👎 votes + corrupt/`.ps1`/CWE-22 rejections), **WCAG 2.1 AA/AAA Accessibility** (`AccessibilityThemeCatalog` mathematical W3C contrast audit across all 3 themes + OS High Contrast escalation + `UserConfig` persistence), and **Audio Engine v2** (`AdaptiveMicDsp` 85 Hz HPF + adaptive noise floor + AGC + Headset/Speakers profiles, and `WhisperSpeechToTextClient` + `ClassicPttVoiceBridge` for Classic Mode PTT).
2. **Native Windows / Win32 / Sensors / Audio Suite (`HUDMind.Windows.Tests` — 27 tests):**
   - Covers `W1`–`W27`: WinMM/WASAPI untruncated audio devices (`Win32AudioDevices` 31-char prefix matching), `Win32StreamingPcmPlayer` (incl. dynamic echo hangover), targeted `WasapiAudioSceneMonitor`, `InstantSapiVoiceService` + `HybridVoiceService`, `Win32TemporalStoryboardComposer`, `LoopbackGsiService`, `TailLogSensorBase`, `LeagueLiveClientSensor`, `LoopbackWebSocketTelemetrySensor`, `InGameOverlayBridgeSetup`, WinRT OCR/TTS, `Win32DisplayHelper`, `SingleInstancePipeServer` (incl. sequential IPC burst delivery), CWE-78-safe `InPlaceUpdaterLauncher`, `SystemDiagnosticsProbe` (0% GPU & GPU Mode), `Win32DpapiSecretProtector` + `.hudpack` isolation, `WindowsStartupManager`, `RuntimeHardeningGuard`, `KnownFolders`, **multi-resolution (`1080p`/`1440p`) `<1 ms` passive pixel boost-gauge vision (`LocalHudVisionAnalyzer`)**, and **CWE-78 command/path injection defenses in `ExternalReplaySidecarRunner`**.
3. **Live WPF Desktop UI Automation E2E Suite (`HUDMind.UiTests` — 12 E2E tests):**
   - Drives the real compiled `HUDMind.Native.exe` binary inside an isolated temporary workspace (`--data-dir --no-update-check`) using built-in `System.Windows.Automation` (zero NuGets, `E1`–`E12`): 3-step First-Run Wizard + overlay preview; navigation across all 5 modules; live `ES ↔ EN` localization switch; modals (*What's New v1.9.0*, *Diagnostics*, *Profile Manager* with `HM-` ID); Settings Overlay preview; **Simple View ↔ Advanced View** toggle + `ScreenReaderLiveRegion` live announcements; **WCAG 2.1 AA/AAA contrast cycling** + `115%→100%` UI zoom + spoken UI toggle + disk persistence; pin/preview/delete **Modular HUD Widgets**; **Community Pack Hub (`.hudpack`)** modal with `[INSTALADO]` pack discovery & specs; custom rules save + History refresh; cross-process `.hudmind` Named Pipe import + AES-256-GCM decrypt; and graceful close with `0` crash logs.
4. **WPF Startup Verification (`--smoke-startup`):**
   - Instantiates `MainWindow` off-screen with `RenderMode.SoftwareOnly`, binds XAML, tray icon, and settings, and exits cleanly with code `0` on `windows-latest` (also verified against the published single-file executables in `release.yml`).

---

## 2. Requirements Traceability Matrix (RTM — ISO/IEC/IEEE 29148 ↔ 29119)

| Requirement | Summary Description | Verified Test Cases |
| :--- | :--- | :--- |
| **REQ-FUNC-01 / 02** | Embedded profiles, custom rules, manifest & CWE-22 profile CRUD | `HUDMind.Tests` (`06`, `24`, `30`, `32`), `HUDMind.Windows.Tests` (`W6`) |
| **REQ-FUNC-03** | GDI `StretchBlt` capture, pHash + luma delta (`MeanAbsLumaDelta`), OBS dual-tier macro (~25s) + ~10 FPS burst ring buffer, motion-energy trigger, passive WS frame dedup, multi-frame HD / `Win32` filmstrip & black-screen diagnostic | `HUDMind.Tests` (`02`, `34`, `44`, `46`, `48`, `49`, `50`, `55`), `HUDMind.Windows.Tests` (`W6`, `W11`, `W17`) |
| **REQ-FUNC-04** | `conversation`, `coach_voice` (with auto proactive cadence), and `text_only` communication modes | `HUDMind.Tests` (`16`, `23`, `48`, `49`, `50`) |
| **REQ-FUNC-05** | `FASE\|QUE_VEO\|URG\|CONSEJO` protocol, 1-3s predictive cues, post-AI staleness/phase-switch discard, game knowledge & menu/replay suppression | `HUDMind.Tests` (`01`, `13`, `29`, `44`, `46`, `55`) |
| **REQ-FUNC-06** | `ProviderRegistry`, `429/422` failover, *Hedged Vision* & *Freshness* | `HUDMind.Tests` (`07`, `08`, `09`, `10`, `11`, `20`, `21`, `28`) |
| **REQ-FUNC-07** | Passive sensors: GSI TCP, Riot Live TLS, configurable loopback WebSocket telemetry (`LoopbackWebSocketTelemetrySensor` / `ws://127.0.0.1` + `hudmind:telemetry`), local game logs (PII-stripped), tactical evaluator, Anti-Tilt & cached OCR with fresh telemetry | `HUDMind.Tests` (`13`, `39`, `41`, `56`, `58`), `HUDMind.Windows.Tests` (`W2`, `W3`, `W4`, `W5`, `W9`, `W17`, `W18`, `W19`) |
| **REQ-FUNC-08 / 11** | Rank persona/`coach_soul.md`, active role tags, default silence-first `event_first` continuous watch (zero 2.5s `NONE` retry loops), attempt-based training cadence, Today-vs-Previous leak tracking (incl. `universal` aggregation), rolling `N`-match `.md` memory & post-match review | `HUDMind.Tests` (`03`, `15`, `18`, `19`, `27`, `31`, `33`, `37`, `38`, `40`, `41`, `42`, `47`, `61`, `62`, `66`) |
| **REQ-FUNC-09 / 10 / 12** | Live WebSocket, Audio v2 (`AdaptiveMicDsp` 85 Hz HPF/adaptive noise floor/AGC, USB/BT auto-reconnect, full WASAPI device names, unified WinRT/SAPI5/WASAPI output routing, dynamic echo hangover & `ClassicPttVoiceBridge` + Whisper STT), PTT, hotkeys (`F7` Quick-Chat), WinRT TTS/OneCore, 0% GPU translucent overlay (`OverlayFeedBuffer`, `<5 ms` local tactical alerts, free custom drag & multi-monitor clamping), Companion Web HUD HTTP SSE (`CompanionHudServer` + `?mode=obs` + 0% GPU `QrMatrixEncoder` + `CompositeOverlayService`), assisted loopback RCON Toast bridge (`LoopbackRconToastBridge` / `InGameOverlayBridgeSetup`), Live `NONE` suppression & `<3.5s` freshness, opt-in HKCU startup, current-user single-instance IPC (`SingleInstancePipeServer` with `SHOW` and `IMPORT:<path>`), upgrade changelog (`AppReleaseHighlights`), `SystemDiagnosticsProbe`, WASAPI gap yield & cues | `HUDMind.Tests` (`12`, `14`, `22`, `23`, `24`, `25`, `26`, `29`, `31`, `43`, `49`, `50`, `51`, `52`, `53`, `54`, `56`, `57`, `58`, `61`, `62`, `63`, `64`, `81`, `82`), `HUDMind.Windows.Tests` (`W1`, `W6`, `W7`, `W10`, `W12`, `W14`, `W15`, `W16`, `W17`, `W18`, `W19`, `W21`, `W22`, `W27`), `HUDMind.UiTests` (`E1`–`E7`), `--smoke-startup` |
| **REQ-FUNC-13 / SEC-06** | In-app GitHub Releases updater, in-place download/swap without file dialogs, safe redirects & `SHA-256` | `HUDMind.Tests` (`35`, `36`, `64`, `65`), `HUDMind.Windows.Tests` (`W8`, `W23`) |
| **REQ-FUNC-14 / SEC-01..07** | Personal profiles `UserProfileStore` (PBKDF2-SHA256 PIN), portable `.hudmind` AES-256-GCM backups with metadata & opt-in accounts (`ProfileArchiveCodec`, Windows `.hudmind` association + UNC guard `AppReleaseHighlights`), OpenRouter OAuth PKCE (`OpenRouterOAuthPkceClient`), multi-profile DPAPI `accounts.json` (`crypt32.dll`), secret redaction (incl. `DiagnosticsFormatter`), SSRF, CWE-22 (incl. post-match reviews), CWE-77, UNC/ReparsePoint, loopback TLS pinning, Companion CSP/XSS + LAN token auth, `ICoachSafetyPipeline`, AES-256-GCM vault & `RuntimeHardeningGuard` | `HUDMind.Tests` (`04`, `05`, `06`, `17`, `24`, `30`, `31`, `32`, `33`, `38`, `45`, `47`, `52`, `54`, `56`, `57`, `58`, `59`, `60`, `62`, `63`, `64`), `HUDMind.Windows.Tests` (`W2`, `W3`, `W5`, `W13`, `W16`, `W18`, `W19`, `W20`, `W21`, `W22`, `W25`, `W26`), `HUDMind.UiTests` (`E11`, `E12`) |
| **REQ-FUNC-15 / 16 / SEC-08** | OpenCode Go, Modular HUD Widgets (`OverlayWidgetRegistry` + `WDA_EXCLUDEFROMCAPTURE`), Contextual Tactical RAG, Pro Modules (`RL`/`CS2`/`AoE2`/`Universal` + `.replay`/`.dem`/`.aoe2record` + CWE-78 sidecars), 200-Match Analytics, SIMD `HybridVectorMemory`, `<1 ms` Passive HUD Vision & Declarative Community Pack Hub (`.hudpack`, zero-executable policy, 👍/👎 votes, `SHA-256`) | `HUDMind.Tests` (`67`, `68`, `69`, `70`, `71`, `72`, `73`, `74`, `75`, `78`, `79`, `80`), `HUDMind.Windows.Tests` (`W24`, `W25`, `W26`), `HUDMind.UiTests` (`E8`, `E9`, `E10`), `validate-community-packs.yml` |
| **REQ-FUNC-17 / NFR-06** | WCAG 2.1 AA/AAA Accessibility (mathematical W3C contrast audit across all 3 themes + OS High Contrast), Simple View ↔ Advanced View, `100%–150%` zoom, `2.2px` focus rings & `LiveRegionChanged` announcements (Narrator/NVDA) | `HUDMind.Tests` (`76`, `77`), `HUDMind.UiTests` (`E6`, `E7`) |

---

## 3. Local & CI Execution Commands

```powershell
# 1. Build entire solution (expected: 0 warnings, 0 errors)
dotnet build native/HUDMind.sln -c Release

# 2. Run cross-platform Core test suite (82 tests)
dotnet run --project native/HUDMind.Tests/HUDMind.Tests.csproj -c Release --no-build

# 3. Run native Windows / Win32 / Sensors / Audio suite (27 tests)
dotnet run --project native/HUDMind.Windows.Tests/HUDMind.Windows.Tests.csproj -c Release --no-build

# 4. Run live WPF UI Automation E2E suite (12 tests in isolated workspace)
dotnet run --project native/HUDMind.UiTests/HUDMind.UiTests.csproj -c Release --no-build

# 5. Run live WPF startup smoke test (--smoke-startup)
.\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe --smoke-startup

# 6. Publish single-file win-x64 binary (or pass --self-contained true if .NET 9 Runtime is absent)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o dist/native
```
