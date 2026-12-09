> 🌐 **Idioma / Language:** **[🇪🇸 Español](AGENTS.es.md)** | [🇺🇸 English](AGENTS.en.md)

# Guía de Contexto para IAs — HUDMind Native

Leé este documento primero antes de modificar código, pruebas, documentación, workflows o abrir un PR en **HUDMind**.

---

## 1. Qué es HUDMind (Modelo Mental en 30 Segundos)

**HUDMind** es un copiloto y coach táctico de videojuegos en tiempo real para **Windows 10/11 (x64)** construido sobre **.NET 9 + WPF + Win32 puro**, distribuido como instalador Windows (`HUDMind-Setup-win-x64.exe`) y ejecutables single-file (`HUDMind.Native-Standalone-win-x64.exe` y `HUDMind.Native-win-x64.exe`) vía GitHub Releases (`Vgarzaniti/HUDmind`).

### Invariantes Arquitectónicos y de Seguridad (NO Violar Nunca)
1. **0% GPU por defecto para HUDMind:** `App.xaml.cs` inicia con `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly` (el Modo GPU es estrictamente *opt-in* vía `EnableGpuAcceleration`). Nunca agregues shaders GPU en WPF (ej. `DropShadowEffect`) ni hooks DXGI/GPU.
2. **Cero Paquetes NuGet Externos:** Todos los `.csproj` usan únicamente la BCL de .NET 9, el SDK inbox de Windows Desktop (`WPF`/`WindowsForms` en capas Windows), WinRT (`net9.0-windows10.0.19041.0`) y P/Invoke Win32 directo (`user32`, `gdi32`, `kernel32`, `winmm`, `shell32`). No agregues dependencias NuGet sin pedido explícito.
3. **100% Pasivo / Anti-Cheat Safe:**
   - Captura externa GDI `StretchBlt` sobre `GetClientRect` (`FastScreenCapture.cs`).
   - Detección de foco por `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` cacheada por `(HWND, PID)` (`Win32WindowDetector.cs`).
   - Atajos globales vía `RegisterHotKey` (`Win32GlobalHotkeyManager.cs`); Push-to-Talk por consulta directa `GetAsyncKeyState` (`Win32KeyStateProbe` en `Win32GlobalHotkeyManager.cs`).
   - **NUNCA** inyectes DLLs, leas/escribas memoria de juegos ni instales hooks globales (`WH_KEYBOARD_LL`, `WH_MOUSE_LL`).
4. **Fronteras Estrictas de Seguridad:**
   - **SSRF / Texto claro (`BaseUrlSecurityValidator` y `SharedHttpFactory`):** Exigir HTTPS remoto (HTTP en loopback permitido solo para Ollama local), mantener `AllowAutoRedirect = false` y bloquear rangos privados/CGNAT/NAT64/Teredo/6to4/metadata.
   - **Actualizaciones GitHub (`GitHubReleaseUpdateService`):** Permitir redirecciones HTTPS (`<= 5` saltos) **solo** hacia `github.com` / `.githubusercontent.com`, limitar tamaño de respuestas y validar `SHA-256` contra `SHA256SUMS.txt` cuando el archivo de checksums existe, es legible y lista el binario descargado (fallando y borrando el archivo si no coincide). Si falta `SHA256SUMS.txt` o no lista el archivo, la descarga finaliza sin verificación y la opción para abrirlo sigue habilitada en `MainWindow`.
   - **Path Traversal (`ConfigRepository` y `LoopbackGsiService`):** Validar IDs (`^[a-z0-9_\-]{1,64}$`), bloquear `..`, rutas UNC y symlinks (`ReparsePoint`); escribir configuraciones de forma atómica (`AtomicWrite`).
   - **Secretos (`SecretRedactor`):** Enmascarar API keys/tokens en logs, errores, backups corruptos y resúmenes Markdown.
   - **Sanitización y Vault Protegido (`CoachingPersonaBuilder.SanitizeField`, `CoachContentGuard`, `ProfileVaultReader`, `RuntimeHardeningGuard`):** Limpiar delimitadores (`|`) y tags XML (`<...>`), aplicar la cadena extensible `ICoachSafetyPipeline` sobre entradas/respuestas/markdown y mantener perfiles de fábrica + reglas sensibles sellados en `HUDMind.Vault.bin` (Brotli + AES-256-GCM empaquetado por `HUDMind.Packer`, con `RuntimeHardeningGuard` activo solo en ejecutables single-file).
5. **Separación Multiplataforma del Core:** Mantener `native/HUDMind.Core` estrictamente en `net9.0` (sin referencias a `Windows`, `WPF` ni `WinForms`) para que `HUDMind.Tests` corra tanto en `ubuntu-latest` como en `windows-latest`.
6. **Reglas de Archivos Legados y Perfiles Embebidos:**
   - **No** modifiques `archive/legacy_python/` ni reintroduzcas dependencias Python en runtime.
   - **No** renombres `profiles/*/*.md` (`system_prompt.md`, `knowledge_base.md`): se compilan dentro del recurso embebido sellado `HUDMind.Vault.bin` que carga `ConfigRepository`.

---

## 2. Mapa del Repositorio ("Qué es Cada Cosa")

| Ruta | Target / Rol | Tipos Clave y Responsabilidades |
| :--- | :--- | :--- |
| `native/HUDMind.Core/` | Núcleo `net9.0` multiplataforma | Modelos, config atómica, perfiles embebidos, enrutamiento IA, protocolo compacto, pipelines, actualizador |
| `native/HUDMind.Core/Models/DomainModels.cs` | Modelos de dominio | `UserConfig` (preserva `ExtraFields` Python), `ProviderAccount`, `GameProfile`, `GameManifest`, `CoachResponse`, `UrgencyLevel`, `HudSensorSnapshot`, `CoachRuntimeStats` |
| `native/HUDMind.Core/Config/ConfigRepository.cs` | Config y seguridad | `ConfigRepository`, `UserProfileStore` (`users/users.json` con PIN PBKDF2-SHA256 y workspaces aislados), `SecretRedactor`, `BaseUrlSecurityValidator`, `HotkeyParser`, `EnsureDefaultProfilesSeeded` |
| `native/HUDMind.Core/Security/` | Vault AES-256-GCM, OAuth PKCE & Backups | `ProfileVaultCodec` (Brotli + AES-256-GCM), `ProfileVaultReader`, `ProfileArchiveCodec` (`.hudmind` portable cifrado), `OpenRouterOAuthPkceClient` (RFC 8252 loopback), `ISecretProtector` |
| `native/HUDMind.Core/AI/` | Motores IA y adaptadores | `ProviderRegistry`, `ProviderFailoverRouter`, `CoachContentGuard` (`ICoachSafetyPipeline` / `CompositeContentSafetyPipeline`), `SharedHttpFactory`, `CompactWireProtocol`, `CoachingPersonaBuilder`, `LiveCoachEngine` (`RealtimeLiveCoachOrchestrator`), `Adapters/*`, `LiveBackends/*` |
| `native/HUDMind.Core/Engine/` | Coordinación y turnos | `Abstractions.cs` (`ICoachEngine`, etc.), `MatchSessionCoordinator` (epoch/memoria/alertas `<5 ms`/briefings/leaks/ring-buffer compartido), `CoachOrchestrator.cs` |
| `native/HUDMind.Core/Pipeline/` | Utilidades frame/audio/HUD | `PerceptualHasher`, `InterventionMemory`, `RecentFrameRingBuffer`, `ConversationalSpeechCoordinator`, `OverlayFeedBuffer`, `GameKnowledgeCompiler`, `TacticalSignalEvaluator` (`InstantLocalAlert`, `BriefingNote`), `PlayerLeakTracker`, `ExternalTelemetryParser`, `HudPhaseClassifier`, `AudioPcmUtilities`, `BlackScreenDiagnostic` |
| `native/HUDMind.Core/Overlay/` | Companion SSE / Widgets / QR / RCON | `OverlayWidgetRegistry`, `CompanionHudServer` (SSE/HTTP + widgets + `?mode=obs` transparente + auth LAN por token), `QrMatrixEncoder` (QR ISO 0% GPU), `CompositeOverlayService`, `InGameOverlayBridgeProtocol` |
| `native/HUDMind.Core/Modules/` | Módulos Hexagonales Pro por Juego | `IGameCoachingModule`, `GameModuleRegistry`, `RocketLeagueCoachingModule` (parser `.replay` + Goal-Replay), `Cs2CoachingModule` (parser `.dem` + C4 40s), `Aoe2CoachingModule` (Build-Orders + `.aoe2record`), `UniversalCoachingModule` |
| `native/HUDMind.Core/Analytics/` | Analítica Multi-Partida y Memoria SIMD | `MatchAnalyticsStore` (hasta 200 partidas con deltas Últimas-5 vs Previas-15), `HybridVectorMemory` (SIMD `Vector<float>` + RRF BM25) |
| `native/HUDMind.Core/Community/` | Community Pack & Model Hub (`.hudpack`) | `CommunityPackCodec` (política cero código ejecutable, CWE-22/409, `SHA-256` por archivo y paquete), `GitHubCommunityHubClient` (catálogo, votos 👍/👎, allowlist HTTPS GitHub) |
| `native/HUDMind.Core/Accessibility/` | Accesibilidad WCAG 2.1 AA/AAA | `AccessibilityThemeCatalog` (paletas `modern_dark` AA, `high_contrast_dark` AAA, `high_contrast_light` AAA + calculador de contraste W3C) |
| `native/HUDMind.Core/Updates/GitHubReleaseUpdateService.cs` | Verificador y descarga directa in-place | `CheckForUpdatesAsync`, `ParseLatestReleaseJson`, `SelectPreferredAssets`, `IsInstalledSetupDirectory`, `ResolveInPlaceUpdatePlan`, `CleanupStagedUpdateArtifacts`, `DownloadAssetAsync` (allowlist GitHub + `SHA-256`) |
| `native/HUDMind.Windows/` | `net9.0-windows10.0.19041.0` | Captura GDI, visión local pasiva `<1 ms` (`LocalHudVisionAnalyzer`), sidecars CWE-78-safe (`ExternalReplaySidecarRunner`), detección Win32, hotkeys (`F7`–`F10`), audio WinMM, monitor pasivo WASAPI, voz/OCR WinRT, sensores pasivos, IPC instancia única (`SingleInstancePipeServer`), diagnóstico de salud (`SystemDiagnosticsProbe`), reemplazo directo portátil (`InPlaceUpdaterLauncher`), `LoopbackRconToastBridge`, `Win32DpapiSecretProtector`, `WindowsStartupManager`, `RuntimeHardeningGuard`, `KnownFolders` |
| `native/HUDMind.Windows/Sensors/` | Sensores pasivos | `TailLogSensorBase`, `LoopbackWebSocketTelemetrySensor` (`ws://127.0.0.1`), `RocketLeagueLogSensor`, `ValorantLogSensor`, `ValveGsiTelemetrySensor`, `LeagueLiveClientSensor` |
| `native/HUDMind.Windows/Audio/` | Audio nativo v2 WinMM / WinRT / WASAPI | `Win32AudioDevices` (nombres completos WASAPI + empate 31 chars WinMM), `Win32StreamingMicCapture` (16kHz + auto-reconexión USB/BT), `Win32StreamingPcmPlayer` (24kHz + hangover eco dinámico), `WasapiAudioSceneMonitor` (medidor COM pasivo con enrutamiento por salida), `WinRtNaturalVoiceService`, `InstantSapiVoiceService` (salida SAPI5 dirigida), `Win32AudioCue`, `AudioDiagnosticsService` |
| `native/HUDMind.App/` | UI WPF (`HUDMind.Native.exe`) | `App.xaml.cs` (SoftwareOnly default + GPU opt-in + mutex + pipe IPC + manejador global de crash redactado), `MainWindow` (`MainWindow.DesktopFeatures.cs`: 5 módulos con `📊 Historial`, Vista Simple/Avanzada, temas WCAG AA/AAA + zoom 100–150% + Narrator/NVDA `ScreenReaderLiveRegion`, Community Hub `CommunityHubDialog`, widgets HUD, asistente inicial 3 pasos, diagnóstico, i18n ES/EN en vivo, grabador visual de atajos, reset fábrica, toasts, geometría persistida, perfiles/PIN, OpenRouter PKCE, Gemini 2 clics, `.hudmind`, `UpdateBanner` in-place, QR LAN, `?mode=obs`), `OverlayWindow.xaml/.cs` (click-through + `WDA_EXCLUDEFROMCAPTURE` + widgets + arrastre libre), `Controls/` (`PersonalAccountDialogs`, `CommunityHubDialog`), `Services/` (`AppAccessibilityService`, `AppLocalizationService`, `HotkeyRecorderHelper`, `CoachEngineCoordinator`), `Win32TrayIcon.cs` |
| `native/HUDMind.Packer/` | Herramienta build (`net9.0`) | Sella `profiles/**/*` y `ProtectedAssets/` en `HUDMind.Vault.bin` (`IsPublishable=false`, cero NuGet) |
| `native/HUDMind.Tests/` | Suite `net9.0` | 82 pruebas unitarias/integración multiplataforma (`Program.cs`, incl. Audio v2 DSP/Whisper PTT, WCAG 2.1, Community Hub, RAG/SIMD y módulos Pro) |
| `native/HUDMind.Windows.Tests/` | Suite `net9.0-windows` | 27 pruebas nativas de Audio v2 WinMM/WASAPI/SAPI5, visión local pasiva, sidecars CWE-78, GSI, puente RCON loopback, WS telemetry, TLS pinning, DPAPI multi-perfil (`crypt32.dll`), pipe IPC instancia única + ráfagas `.hudmind`, updater directo, diagnóstico, HKCU startup, logs, captura, voz, hardening y `KnownFolders` (`Program.cs`) |
| `native/HUDMind.UiTests/` | Suite E2E WPF UI Automation (`net9.0-windows`) | 12 pruebas E2E reales sobre `HUDMind.Native.exe` aislado (`--data-dir --no-update-check`): asistente 3 pasos, 5 pestañas, idioma ES/EN en vivo, modales, preview Overlay, Vista Simple/Avanzada, Contraste/Zoom WCAG + región viva, Widgets HUD, Community Hub `.hudpack`, Reglas/Historial, importación `.hudmind` por Named Pipe y cierre limpio (`Program.cs`) |
| `community-hub/` | Catálogo Community Pack Hub | `index.json` + guías bilingües `README.es.md`/`README.en.md` validados por `.github/workflows/validate-community-packs.yml` |
| `profiles/` | Cartuchos de juegos | 7 perfiles incluidos (`aoe2_de`, `cs2`, `dota2`, `league_of_legends`, `rob_run`, `rocket_league`, `valorant`) sellados en `HUDMind.Vault.bin` |
| `docs/` | Documentación bilingüe | Todos los docs tienen par `.es.md` y `.en.md` (`architecture`, `srs`, `test_plan_ieee29119`, `standards_compliance`, `game_profiles_guide`, `versioning_and_releases`, `pull_request_guide`) |
| `.github/` | CI/CD y gobernanza | `workflows/ci.yml`, `workflows/release.yml`, `workflows/validate-community-packs.yml`, `PULL_REQUEST_TEMPLATE.md`, `ISSUE_TEMPLATE/*`, `dependabot.yml` |

---

## 3. Cómo Funciona en Tiempo de Ejecución

1. **Arranque y Persistencia:** `App.OnStartup` fija `RenderMode.SoftwareOnly`, protege instancia única con Mutex (`--smoke-startup` lo omite y cierra limpio en `MainWindow_Loaded`), inicializa `ConfigRepository` (`%LocalAppData%\HUDMind` cuando corre standalone, o `profiles/`+`config/` del repo en dev) y extrae los 7 perfiles embebidos si faltan.
2. **Actualizaciones In-App:** Con `CheckUpdatesOnStartup` activo, `MainWindow` consulta `https://api.github.com/repos/Vgarzaniti/HUDmind/releases/latest` al abrir y cada 60 min en reposo (`!_coordinator.IsRunning`). Si hay versión estable mayor, muestra `UpdateBanner` con **⬇ Actualizar aquí**, descarga directo donde ya está HUDMind sin abrir Explorador (`ResolveInPlaceUpdatePlan`), valida `SHA-256` contra `SHA256SUMS.txt`, libera el mutex y reemplaza en su ubicación actual (Setup silencioso `/SILENT /relaunch=1` o swap portátil `InPlaceUpdaterLauncher`).
3. **Selección Polimórfica de Motor (`CoachEngineCoordinator`):**
   - **Live Conversacional (`RealtimeLiveCoachOrchestrator`):** Envía audio de micrófono 16kHz (con `AdaptiveMicDsp` —HPF 85 Hz, piso de ruido automático, AGC suave—, perfiles *Auto/Auriculares/Parlantes*, auto-reconexión USB/BT y supresión de eco dinámica o PTT) + frames GDI periódicos por WebSocket (`GeminiLiveBackend` / `OpenAIRealtimeBackend`) y reproduce voz PCM 24kHz + texto en overlay con *barge-in*.
   - **Turnos Multi-IA (`CoachOrchestrator`):** Captura vía `FastScreenCapture`, filtra estáticos por dHash 64-bit, alimenta un canal `DropOldest` de capacidad 1 (despertar inmediato con `F10`), admite voz Push-to-Talk mediante `ClassicPttVoiceBridge` + `WhisperSpeechToTextClient` (Groq/OpenAI), enruta con `ProviderFailoverRouter` (*Hedged Vision* o `TextOnlySensorService` WinRT OCR + sensores pasivos en modelos sin visión), parsea `CompactWireProtocol`, evita repetidos en `InterventionMemory` y muestra en `OverlayWindow` + `HybridVoiceService`.
4. **Modos de Comunicación (`UserConfig.CommunicationMode`):** Separan en vivo `conversation` (mic + voz), `coach_voice` (solo voz del coach) y `text_only` (chat escrito + overlay, sin audio ni tonos).

---

## 4. Comandos de Compilación, Tests y Publicación

```powershell
# 1. Compilar solución completa (debe pasar con 0 warnings / 0 errors)
dotnet build native/HUDMind.sln -c Release

# 2. Correr suite Core multiplataforma (82 pruebas), nativa Windows (27) y E2E WPF UI Automation (12)
dotnet run --project native/HUDMind.Tests/HUDMind.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.Windows.Tests/HUDMind.Windows.Tests.csproj -c Release --no-build
dotnet run --project native/HUDMind.UiTests/HUDMind.UiTests.csproj -c Release --no-build

# 3. Smoke test WPF real (debe salir con código 0; usar Start-Process -Wait -PassThru porque es WinExe)
$p = Start-Process -FilePath ".\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe" -ArgumentList "--smoke-startup" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "WPF --smoke-startup failed with exit code $($p.ExitCode)" }

# 4. Publicar binario single-file x64:
#    a) Dependiente de framework (requiere .NET 9 Desktop Runtime en la PC destino)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o dist/native
#    b) Portable standalone (no requiere instalar .NET 9 Desktop Runtime en la PC destino)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist/native-standalone
```

---

## 5. Flujo Git, Reglas de PR y Política Documental

- **`main` está protegida:** **NUNCA** pushees directo a `main`. Creá una rama (`feat/`, `fix/`, `bug/`, `refactor/`, `perf/`, `security/`, `docs/`, `test/`, `build/`, `ci/`, `chore/`) y abrí un Pull Request.
- **Checks obligatorios en CI:** `native-dotnet9-tests` (`ubuntu-latest`) y `native-windows-build` (`windows-latest`).
- **Guía y Plantilla de PR:** Seguí [docs/pull_request_guide.es.md](docs/pull_request_guide.es.md) y completá [.github/PULL_REQUEST_TEMPLATE.md](.github/PULL_REQUEST_TEMPLATE.md) (tipo de PR `feat`, `fix`/`bug`, `security`, `refactor`, `perf`, `docs`, `test`, `build`, `ci`, `chore`, `revert`, `BREAKING CHANGE`, impacto SemVer, evidencia de pruebas y checklist de seguridad).
- **Versionado (`vMAJOR.MINOR.PATCH`):** Seguí [docs/versioning_and_releases.es.md](docs/versioning_and_releases.es.md). Subir un tag `vX.Y.Z` dispara `.github/workflows/release.yml` automáticamente.
- **Documentación bilingüe obligatoria:** Todo archivo de documentación nuevo o editado en raíz o `docs/` **debe** mantener su par `<nombre>.es.md` y `<nombre>.en.md` con links cruzados en la cabecera (y verificar 0 links rotos). No renombres `profiles/*/*.md`.
- **NUNCA Commitear Privados ni Artefactos:** `.env`, `config/accounts.json`, `config/user_config.json`, `config/telemetry.json`, `profiles/*/custom_rules.md`, `logs/`, `dist/`, `bin/`, `obj/`.
