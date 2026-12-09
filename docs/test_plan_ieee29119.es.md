> 🌐 **Idioma / Language:** **[🇪🇸 Español](test_plan_ieee29119.es.md)** | [🇺🇸 English](test_plan_ieee29119.en.md)

# Plan y Reporte de Pruebas de Software — ISO/IEC/IEEE 29119

**Proyecto:** HUDMind Native v1.9.0 (`.NET 9`)  
**Suites Automatizadas:** `native/HUDMind.Tests` (82 casos `net9.0` multiplataforma) + `native/HUDMind.Windows.Tests` (27 casos `net9.0-windows10.0.19041.0`) + `native/HUDMind.UiTests` (12 casos E2E reales de interfaz WPF vía `System.Windows.Automation`) + smoke WPF (`--smoke-startup`)  
**Integración Continua:** [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) (`native-dotnet9-tests` en `ubuntu-latest` + `native-windows-build` en `windows-latest`) + [`.github/workflows/validate-community-packs.yml`](../.github/workflows/validate-community-packs.yml)

---

## 1. Estrategia y Niveles de Prueba

1. **Suite Multiplataforma de Lógica y Seguridad (`HUDMind.Tests` — 82 pruebas):**
   - Cubre todo lo anterior más (`67`–`82`): proveedor **OpenCode Go** (`/usage` + `/embeddings`), registro de **Widgets HUD** (`OverlayWidgetRegistry`), **RAG Táctico Contextual** (`TacticalRagIndex` BM25 + etiquetas + embeddings opcionales), **Módulos Pro por Juego** (`RocketLeague`, `CS2`, `AoE2`, `Universal` + parsers `.replay`/`.dem`/`.aoe2record`), **Analítica de 200 partidas** (`MatchAnalyticsStore`), **Memoria Vectorial Híbrida SIMD** (`HybridVectorMemory`), **Community Pack Hub** (`CommunityPackCodec` cero código ejecutable + `GitHubCommunityHubClient` votos 👍/👎 + rechazo ZIP corrupto/`.ps1`/CWE-22), **Accesibilidad WCAG 2.1 AA/AAA** (`AccessibilityThemeCatalog` verificación matemática de contraste W3C en los 3 temas + escalado OS High Contrast + persistencia `UserConfig`) y **Audio Engine v2** (`AdaptiveMicDsp` HPF 85 Hz + piso adaptativo + AGC + perfiles Auriculares/Parlantes y `WhisperSpeechToTextClient` + `ClassicPttVoiceBridge` para PTT en Modo Clásico).
2. **Suite Nativa Windows / Win32 / Sensores / Audio (`HUDMind.Windows.Tests` — 27 pruebas):**
   - Cubre `W1`–`W27`: dispositivos WinMM/WASAPI sin truncar (`Win32AudioDevices` empate 31 chars), `Win32StreamingPcmPlayer` (incl. hangover dinámico de eco), `WasapiAudioSceneMonitor` dirigido por salida, `InstantSapiVoiceService` + `HybridVoiceService`, `Win32TemporalStoryboardComposer`, `LoopbackGsiService`, `TailLogSensorBase`, `LeagueLiveClientSensor`, `LoopbackWebSocketTelemetrySensor`, `InGameOverlayBridgeSetup`, WinRT OCR/TTS, `Win32DisplayHelper`, `SingleInstancePipeServer` (incl. ráfagas secuenciales de comandos IPC), `InPlaceUpdaterLauncher` CWE-78-safe, `SystemDiagnosticsProbe` (0% GPU y Modo GPU), `Win32DpapiSecretProtector` + aislamiento `.hudpack`, `WindowsStartupManager`, `RuntimeHardeningGuard`, `KnownFolders`, **visión pasiva de medidor de boost multi-resolución (`1080p`/`1440p`, `<1 ms`, `LocalHudVisionAnalyzer`)** y **defensas CWE-78 en `ExternalReplaySidecarRunner`**.
3. **Suite E2E de Interfaz Gráfica WPF (`HUDMind.UiTests` — 12 pruebas UI Automation):**
   - Ejecuta la aplicación real compilada (`HUDMind.Native.exe`) sobre un workspace temporal aislado (`--data-dir --no-update-check`) utilizando `System.Windows.Automation` sin dependencias NuGet (`E1`–`E12`): asistente inicial en 3 pasos + preview de overlay; navegación por los 5 módulos; cambio de idioma en vivo `ES ↔ EN`; modales (*Qué hay de nuevo v1.9.0*, *Diagnóstico*, *Perfiles* con ID `HM-`); preview Overlay desde Ajustes; alternancia **Vista Simple ↔ Vista Avanzada** + región viva `ScreenReaderLiveRegion`; rotación de **contraste WCAG AA/AAA** + zoom `115%→100%` + avisos hablados + persistencia en disco; fijar/previsualizar/eliminar **Widgets HUD**; modal **Community Pack Hub (`.hudpack`)** con detección de pack `[INSTALADO]` y especificaciones; guardado de reglas + refresco de Historial; importación IPC `.hudmind` entre 2 procesos + descifrado AES-256-GCM; y cierre ordenado con `0` logs de crash.
4. **Verificación de Arranque WPF (`--smoke-startup`):**
   - Instancia `MainWindow` fuera de pantalla con `RenderMode.SoftwareOnly`, enlaza XAML, bandeja y configuraciones, y cierra limpiamente con código `0` en `windows-latest` (validado también sobre el binario single-file publicado en `release.yml`).

---

## 2. Matriz de Trazabilidad de Requisitos (RTM — ISO/IEC/IEEE 29148 ↔ 29119)

| Requisito | Descripción Resumida | Casos de Prueba Verificados |
| :--- | :--- | :--- |
| **REQ-FUNC-01 / 02** | Perfiles embebidos, reglas custom, manifest y creador/borrado CWE-22 | `HUDMind.Tests` (`06`, `24`, `30`, `32`), `HUDMind.Windows.Tests` (`W6`) |
| **REQ-FUNC-03** | Captura GDI `StretchBlt`, pHash + delta luma (`MeanAbsLumaDelta`), ring buffer OBS dual macro (25s) + ráfaga (~10 FPS), disparo por pico de movimiento, deduplicación WS pasiva, multi-cuadro HD / storyboard `Win32` y pantalla negra | `HUDMind.Tests` (`02`, `34`, `44`, `46`, `48`, `49`, `50`, `55`), `HUDMind.Windows.Tests` (`W6`, `W11`, `W17`) |
| **REQ-FUNC-04** | Modos `conversation`, `coach_voice` (con auto-cadencia proactiva) y `text_only` | `HUDMind.Tests` (`16`, `23`, `48`, `49`, `50`) |
| **REQ-FUNC-05** | Protocolo `FASE\|QUE_VEO\|URG\|CONSEJO`, predictivo 1–3s, conocimiento por juego, descarte post-IA por latencia/fase y supresión menú/replay | `HUDMind.Tests` (`01`, `13`, `29`, `44`, `46`, `55`) |
| **REQ-FUNC-06** | `ProviderRegistry`, failover `429/422`, *Hedged Vision* y *Freshness* | `HUDMind.Tests` (`07`, `08`, `09`, `10`, `11`, `20`, `21`, `28`) |
| **REQ-FUNC-07** | Sensores pasivos GSI TCP, Riot Live TLS, telemetría WebSocket loopback configurable (`LoopbackWebSocketTelemetrySensor` / `ws://127.0.0.1` + `hudmind:telemetry`), logs locales (sin PII), evaluador táctico, Anti-Tilt y OCR con caché manteniendo telemetría fresca | `HUDMind.Tests` (`13`, `39`, `41`, `56`, `58`), `HUDMind.Windows.Tests` (`W2`, `W3`, `W4`, `W5`, `W9`, `W17`, `W18`, `W19`) |
| **REQ-FUNC-08 / 11** | Persona/`coach_soul.md`, roles en partida, escucha continua `event_first` silenciosa por defecto (cero reintentos `2.5s` tras `NONE`), entrenamiento por intentos, tracker de fugas `Hoy vs Anterior` (con agregado `universal`), memoria rodante `N` partidas, `.md` enlazados y post-partida | `HUDMind.Tests` (`03`, `15`, `18`, `19`, `27`, `31`, `33`, `37`, `38`, `40`, `41`, `42`, `47`, `61`, `62`, `66`) |
| **REQ-FUNC-09 / 10 / 12** | Live WebSocket, Audio v2 (`AdaptiveMicDsp` 85 Hz HPF/piso adaptativo/AGC, USB/BT auto-reconexión, nombres WASAPI completos, enrutamiento WinRT/SAPI5/WASAPI, hangover eco dinámico y `ClassicPttVoiceBridge` + Whisper STT), PTT, hotkeys (`F7` Quick-Chat), WinRT TTS/OneCore, overlay translúcido 0% GPU (`OverlayFeedBuffer`, alertas `<5 ms` + arrastre libre personalizado + clamping multi-monitor), Companion Web HUD HTTP SSE (`CompanionHudServer` + `?mode=obs` + `QrMatrixEncoder` + `CompositeOverlayService`), puente Toast RCON loopback asistido (`LoopbackRconToastBridge`), supresión Live `NONE` y frescura `<3.5s`, inicio HKCU opcional, IPC instancia única (`SingleInstancePipeServer` con `SHOW` e `IMPORT:<ruta>`), detección de upgrades (`AppReleaseHighlights`), diagnóstico (`SystemDiagnosticsProbe`), espera WASAPI, DMA WinMM/barge-in y tonos | `HUDMind.Tests` (`12`, `14`, `22`, `23`, `24`, `25`, `26`, `29`, `31`, `43`, `49`, `50`, `51`, `52`, `53`, `54`, `56`, `57`, `58`, `61`, `62`, `63`, `64`, `81`, `82`), `HUDMind.Windows.Tests` (`W1`, `W6`, `W7`, `W10`, `W12`, `W14`, `W15`, `W16`, `W17`, `W18`, `W19`, `W21`, `W22`, `W27`), `HUDMind.UiTests` (`E1`–`E7`), `--smoke-startup` |
| **REQ-FUNC-13 / SEC-06** | Verificador in-app GitHub Releases, descarga/reemplazo in-place sin cuadros de archivo, redirecciones seguras y `SHA-256` | `HUDMind.Tests` (`35`, `36`, `64`, `65`), `HUDMind.Windows.Tests` (`W8`, `W23`) |
| **REQ-FUNC-14 / SEC-01..07** | Perfiles personales `UserProfileStore` (PIN PBKDF2-SHA256), backups portables `.hudmind` AES-256-GCM con metadatos y cuentas opcionales (`ProfileArchiveCodec`, asociación Windows + guard UNC `AppReleaseHighlights`), OpenRouter OAuth PKCE (`OpenRouterOAuthPkceClient`), DPAPI multi-perfil `accounts.json` (`crypt32.dll`), redacción (incl. reportes `DiagnosticsFormatter`), SSRF, CWE-22 (incl. resúmenes post-partida), CWE-77, UNC/ReparsePoint, TLS pinning, Companion CSP/XSS + token LAN, `ICoachSafetyPipeline`, vault AES-256-GCM (`HUDMind.Vault.bin`) y `RuntimeHardeningGuard` | `HUDMind.Tests` (`04`, `05`, `06`, `17`, `24`, `30`, `31`, `32`, `33`, `38`, `45`, `47`, `52`, `54`, `56`, `57`, `58`, `59`, `60`, `62`, `63`, `64`), `HUDMind.Windows.Tests` (`W2`, `W3`, `W5`, `W13`, `W16`, `W18`, `W19`, `W20`, `W21`, `W22`, `W25`, `W26`), `HUDMind.UiTests` (`E11`, `E12`) |
| **REQ-FUNC-15 / 16 / SEC-08** | OpenCode Go, Widgets HUD (`OverlayWidgetRegistry` + `WDA_EXCLUDEFROMCAPTURE`), RAG Táctico, Módulos Pro (`RL`/`CS2`/`AoE2`/`Universal` + `.replay`/`.dem`/`.aoe2record` + sidecars CWE-78), Analítica 200 partidas, SIMD `HybridVectorMemory`, Visión HUD pasiva `<1 ms` y Community Pack Hub declarativo (`.hudpack`, cero código ejecutable, votos 👍/👎, `SHA-256`) | `HUDMind.Tests` (`67`, `68`, `69`, `70`, `71`, `72`, `73`, `74`, `75`, `78`, `79`, `80`), `HUDMind.Windows.Tests` (`W24`, `W25`, `W26`), `HUDMind.UiTests` (`E8`, `E9`, `E10`), `validate-community-packs.yml` |
| **REQ-FUNC-17 / NFR-06** | Accesibilidad WCAG 2.1 AA/AAA (verificación matemática W3C en los 3 temas + OS High Contrast), Vista Simple ↔ Avanzada, zoom `100%–150%`, anillos de foco `2.2px` y anuncios `LiveRegionChanged` (Narrator/NVDA) | `HUDMind.Tests` (`76`, `77`), `HUDMind.UiTests` (`E6`, `E7`) |

---

## 3. Comandos de Ejecución Local y CI

```powershell
# 1. Compilar toda la solución (0 warnings, 0 errors esperado)
dotnet build native/HUDMind.sln -c Release

# 2. Ejecutar suite multiplataforma Core (82 pruebas)
dotnet run --project native/HUDMind.Tests/HUDMind.Tests.csproj -c Release --no-build

# 3. Ejecutar suite nativa Windows / Win32 / Sensores / Audio (27 pruebas)
dotnet run --project native/HUDMind.Windows.Tests/HUDMind.Windows.Tests.csproj -c Release --no-build

# 4. Ejecutar suite E2E de UI WPF real (12 pruebas UI Automation en workspace aislado)
dotnet run --project native/HUDMind.UiTests/HUDMind.UiTests.csproj -c Release --no-build

# 5. Smoke test real de arranque WPF (--smoke-startup)
.\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe --smoke-startup

# 6. Publicar binario single-file win-x64 (o con --self-contained true si falta .NET 9 Runtime)
dotnet publish native/HUDMind.App/HUDMind.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o dist/native
```
