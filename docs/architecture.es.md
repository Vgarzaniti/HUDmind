> 🌐 **Idioma / Language:** **[🇪🇸 Español](architecture.es.md)** | [🇺🇸 English](architecture.en.md)

# Arquitectura Técnica — HUDMind Native v1.9.0 (ISO/IEC/IEEE 42010)

Este documento describe la arquitectura modular de **HUDMind Native** sobre **.NET 9**, su separación estricta entre lógica pura, capa Win32 y UI WPF, sus motores polimórficos y sus Registros de Decisión de Arquitectura (ADRs).

---

## 1. Principios de Diseño

1. **Separación de Responsabilidades y Portabilidad (`Core` vs `Windows` vs `App`):**
   - `HUDMind.Core` (`net9.0`, 100% multiplataforma): modelos, configuración atómica (`UserConfig` con geometría de ventana, arrastre libre de overlay, `LastSeenAppVersion`, estado de onboarding, widgets HUD, modo GPU opt-in y preferencias WCAG `UiThemeMode`/`UiFontScale`/`SimpleUiMode`/`SpeakUiAnnouncements`) + registro local multi-perfil (`UserProfileStore` con PIN PBKDF2-SHA256) + `ISecretProtector`, backups portables `.hudmind` (`ProfileArchiveCodec`), flujo OAuth PKCE serverless (`OpenRouterOAuthPkceClient`), seguridad SSRF/CWE-22/CWE-77/redacción (`DiagnosticsFormatter`), vault AES-256-GCM (`HUDMind.Vault.bin`), módulos hexagonales Pro por juego (`IGameCoachingModule`, `GameModuleRegistry`, `RocketLeagueCoachingModule`, `Cs2CoachingModule`, `Aoe2CoachingModule`, `UniversalCoachingModule` + parsers nativos `.replay`/`.dem`/`.aoe2record`), RAG táctico contextual (`TacticalRagIndex`), memoria híbrida vectorial SIMD (`HybridVectorMemory`), analítica de hasta 200 partidas (`MatchAnalyticsStore`), Community Pack Hub declarativo (`CommunityPackCodec` / `GitHubCommunityHubClient`), catálogo de accesibilidad WCAG 2.1 AA/AAA (`AccessibilityThemeCatalog`), protocolo compacto, pacing por eventos (`CoachingPacingMode="event_first"`), alertas locales `<5 ms` (`InstantLocalAlert`), briefings de tiempo muerto (`BriefingNote`), contador medible de fugas (`PlayerLeakTracker`), roles en partida (`PlayerRoleTag`), memoria rodante `.md` de `N` partidas, estado del mini-feed HUD (`OverlayFeedBuffer`), módulo `Overlay/` (`OverlayWidgetRegistry`, `CompanionHudServer`, `QrMatrixEncoder`), normalizador `ExternalTelemetryParser`, failover router (incl. OpenCode Go `/usage` + `/embeddings`), buffer dual estilo OBS (`RecentFrameRingBuffer`), cola conversacional sin cortes (`ConversationalSpeechCoordinator`), servicio de actualizaciones (`GitHubReleaseUpdateService` / `AppReleaseHighlights`) y ambos orquestadores (`CoachOrchestrator` y `RealtimeLiveCoachOrchestrator`).
   - `HUDMind.Windows` (`net9.0-windows10.0.19041.0`): captura GDI `StretchBlt`, visión local pasiva de HUD `<1 ms` (`LocalHudVisionAnalyzer`), ejecutor CWE-78-safe de sidecars de replay (`ExternalReplaySidecarRunner`), detección/restauración de ventana cliente + monitor activo + clamping multi-monitor (`Win32DisplayHelper`), WinRT OCR (cacheado preservando telemetría fresca), Valve GSI TCP, Riot TLS client, receptor `LoopbackWebSocketTelemetrySensor` (`ws://127.0.0.1`, configurable), tailers de logs, puente pasivo `LoopbackRconToastBridge` / `InGameOverlayBridgeSetup`, servidor IPC de instancia única por usuario Windows (`SingleInstancePipeServer`, persistente con `Disconnect()` y `WaitForPipeDrain()` para ráfagas `SHOW` / `IMPORT:<ruta>`), diagnóstico integral de salud (`SystemDiagnosticsProbe`), Win32 hotkeys (`F7`–`F10`) / PTT, audio WinMM streaming, monitor pasivo WASAPI (`WasapiAudioSceneMonitor`), tonos `PlaySoundW`, cifrado DPAPI local (`Win32DpapiSecretProtector`), inicio opcional en HKCU (`WindowsStartupManager`), `RuntimeHardeningGuard` y carpetas conocidas (`KnownFolders`).
   - `HUDMind.App` (`net9.0-windows10.0.19041.0` WPF): `App.xaml.cs` (guardián global de excepciones con logs redactados en `logs/crash-*.log` + despertador y apertura `.hudmind` por Named Pipe), `MainWindow` (`MainWindow.DesktopFeatures.cs`: 5 módulos incluyendo `📊 Historial`, Vista Simple vs Avanzada, temas dinámicos WCAG 2.1 AA/AAA + zoom 100–150% + región viva `ScreenReaderLiveRegion` Narrator/NVDA + avisos hablados opcionales, `CommunityHubDialog`, gestor de widgets HUD, toggle GPU opt-in y Visión HUD local, asistente inicial de 3 pasos, diálogo automático "Qué hay de nuevo", diálogo de diagnóstico `🩺`, i18n completa ES/EN en vivo vía `AppLocalizationService` + `Resources/Strings.*.xaml`, importación por doble clic y Drag-and-Drop `.hudmind`, grabador de atajos por foco `HotkeyRecorderHelper` sin hooks globales, reset fábrica, toasts no bloqueantes, persistencia de ventana, perfiles/PIN/backups `.hudmind`, OpenRouter PKCE 1-clic, asistente Gemini Live 2 clics, panel y barras CPU de fugas Hoy vs Anterior, selectores de pacing IGL/rol, `UpdateBanner`, QR LAN 0% GPU y `?mode=obs`), `OverlayWindow` (`WS_EX_TOPMOST` + `WDA_EXCLUDEFROMCAPTURE` + widgets fijados + auto-monitor + arrastre libre personalizado `📌 Mover Overlay` + Quick-Chat `F7`), `PersonalAccountDialogs`, `AppAccessibilityService`, `Win32TrayIcon` y `CoachEngineCoordinator`.
2. **0% GPU por defecto (GPU Opt-In) y Anticheat-Safe por construcción:**
   - Renderizado WPF por CPU (`RenderMode.SoftwareOnly`) por defecto, con aceleración hardware opcional (`EnableGpuAcceleration`) para PCs con margen de GPU.
   - Captura sin hooks invasivos ni inyección de procesos; detección por `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` cacheada por `(HWND, PID)` y PTT mediante consulta directa `GetAsyncKeyState`.
3. **Frescura sobre completitud:**
   - Colas acotadas *Drop-Oldest*, *Freshness Deadline* en consejos automáticos, supresión local de pantallas de menú/carga/replay y memoria semántica anti-repetición.

---

## 2. Diagrama de Flujo y Capas

```text
+-----------------------------------------------------------------------------------+
|                        HUDMind.App (WPF · RenderMode.SoftwareOnly)                |
|  MainWindow (5 pestañas + Toast/Wizard)   | OverlayWindow (WS_EX_TRANSPARENT/Drag)| Tray|
+-----------------------------------------+-----------------------------------------+
                                          |
                                          v
+-----------------------------------------------------------------------------------+
|                    CoachEngineCoordinator (Services/CoachEngineCoordinator.cs)    |
|  - Selecciona polimórficamente ICoachEngine (Live WebSocket o Clásico HTTP/2)      |
|  - Administra LoopbackGsiService (:47315), Win32GlobalHotkeyManager y PTT/Cues     |
+-----------------------+-----------------------------------+-----------------------+
                        |                                   |
        [Live WebSocket ICoachEngine]         [Clásico Turnos ICoachEngine]
                        v                                   v
+---------------------------------------+   +---------------------------------------+
| RealtimeLiveCoachOrchestrator (Core)  |   | CoachOrchestrator (Core)              |
| - GeminiLiveBackend / OpenAIRealtime  |   | - Capture Channel (Bounded DropOldest)|
| - Mic PCM 16kHz + VAD + PTT + BargeIn |   | - ProviderFailoverRouter + Hedged     |
| - Ring OBS 25s/~10 FPS + Encadenado   |   | - ConversationalSpeechCoordinator     |
+-------------------+-------------------+   +-------------------+-------------------+
                    |                                           |
                    +---------------------+---------------------+
                                          v
+-----------------------------------------------------------------------------------+
|                    HUDMind.Windows (Sensores, Audio y Captura)                    |
|  FastScreenCapture (StretchBlt+dHash) | Win32WindowDetector | TextOnlySensorService|
|  Win32StreamingPcmPlayer | WinRt/Sapi | WasapiAudioSceneMonitor (COM Pasivo)      |
|  ValveGsiTelemetrySensor | LeagueLiveClientSensor | RocketLeague/ValorantLogSensor |
+-----------------------------------------------------------------------------------+
```

---

## 3. Patrones de Diseño Aplicados

1. **Strategy / Polimorfismo (`ICoachEngine`, `IAIProvider`, `ILiveRealtimeBackend`, `IGameTelemetrySensor`):**
   - `ICoachEngine` unifica ciclo de vida, pausa, análisis forzado `F10`, chat de texto, cambios en vivo y resumen de partida entre el motor Live WebSocket y el motor Clásico por turnos.
   - `IGameTelemetrySensor` desacopla los sensores locales (`ValveGsiTelemetrySensor`, `LeagueLiveClientSensor`, `RocketLeagueLogSensor`, `ValorantLogSensor`), con jerarquía compartida `TailLogSensorBase` para tailing seguro UTF-8/UTF-16 LE.
2. **Extensible Registry (`ProviderRegistry`):**
   - Centraliza presets (`groq`, `gemini`, `openai`, `xai`, `claude`, `openrouter`, `mistral`, `pollinations`, `airforce`, `ollama`), URLs por defecto, capacidades (`SupportsLiveWebSocket`, `SupportsFastHedgedVision`, `IsKeylessAllowed`) y factorías de adaptadores HTTP/Live en un solo punto.
3. **Failover + Speculative Hedging (`ProviderFailoverRouter`):**
   - Si una cuenta falla o limita cuota (`429`/`402`/`5xx`), rota automáticamente. En proveedores con `SupportsFastHedgedVision`, dispara una carrera especulativa si el primario supera el umbral de latencia, evitando errores no observados y descartando respuestas tardías si expiró la frescura automática.
4. **Sensores Perezosos Ciego-Texto (`TextOnlySensorService` + `HudPhaseClassifier`):**
   - Cuando la cuenta activa soporta visión, el costo OCR es `0 ms`. Solo ante cuentas solo-texto (`SupportsVision == false`) o evaluación de compuerta local en Live ejecuta WinRT OCR por zonas + sensores de juego para describir la partida sin enviar píxeles.
5. **Chain of Responsibility (`ICoachSafetyPipeline` / `CompositeContentSafetyPipeline`) y Coordinador de Sesión (`MatchSessionCoordinator`):**
   - `ICoachSafetyPipeline` permite encadenar y extender reglas de filtrado de idioma/NSFW/alcance sin modificar los orquestadores; `MatchSessionCoordinator` centraliza aislamiento entre juegos, fencing por `epoch`, memoria táctica y `RecentFrameRingBuffer` compartido por ambos motores.

---

## 4. Modelo de Concurrencia

| Subsistema | Primitiva / Hilo | Garantía Principal |
| :--- | :--- | :--- |
| UI Principal & Overlay WPF | Hilo UI (`Dispatcher`) | Actualizaciones no bloqueantes vía `Dispatcher.BeginInvoke`; layout click-through sin robar foco al juego. |
| Captura & Pipeline HTTP | `Channel<CapturedFrameData>` + `Task` async | Política `BoundedChannelFullMode.DropOldest` capacidad `1` con etiqueta `SessionEpoch`; `F10` despierta al instante. |
| Cola de Voz & Juego | `ConversationalSpeechCoordinator` + `WasapiAudioSceneMonitor` | Cola de prioridad capacidad 2 que encadena consejos con conectores naturales sin cortar frases ni tapar ráfagas del juego. |
| Audio Live & PTT Clásico | Threads WinMM / Cola PCM (`AdaptiveMicDsp`, `Win32StreamingMicCapture`, `Win32StreamingPcmPlayer`, `ClassicPttVoiceBridge`) | Captura 16kHz (DSP pasa-altos 85 Hz + piso de ruido adaptativo + AGC + auto-reconexión USB/BT + cola silencio digital 760ms), PTT en Modo Clásico vía Whisper STT (Groq/OpenAI) y salida 24kHz (`PreOpenDevice`, prime 300ms, tail fade 4ms, hangover dinámico 120/480/560ms, enrutamiento WinRT/SAPI5/WASAPI y barge-in). |
| Hotkeys Globales | Hilo dedicado Win32 (`GetMessage`) | `RegisterHotKey` + `PostThreadMessage(WM_QUIT)` en cierre ordenado; `0%` CPU en espera. |
| Receptor GSI CS2/Dota2 | `TcpListener` loopback + `SemaphoreSlim(4)` | Máximo 4 sockets simultáneos con `CancellationTokenSource` acotado y limpieza en `Stop()`. |
| Verificador de Updates | `Task` async + `DispatcherTimer` (60 min en reposo) | Solo consulta en arranque y en reposo (`!IsRunning`); valida redirecciones HTTPS a GitHub y SHA-256 en streaming. |

---

## 5. Registro de Decisiones de Arquitectura (ADRs — ISO/IEC/IEEE 42010)

| ADR | Decisión | Alternativa Descartada | Justificación |
| :--- | :--- | :--- | :--- |
| **ADR-001** | Migración de Python a **.NET 9 Nativo sin NuGet externos** | Empaquetado Python (`PyInstaller`) o dependencias pesadas | Elimina overhead de intérprete, reduce uso de RAM/arranque, compila a binario único (`HUDMind.Native.exe`) y elimina riesgo de cadena de suministro NuGet. |
| **ADR-002** | `RenderMode.SoftwareOnly` + GDI `StretchBlt` hacia `Bitmap` único reutilizable | WPF Hardware D3D o capturas DXGI pesadas | Deja el **100% de la GPU libre** para el videojuego y evita asignaciones GC repetidas por frame. |
| **ADR-003** | División estricta `HUDMind.Core` (`net9.0`) vs `HUDMind.Windows` (`net9.0-windows`) | Proyecto monolítico acoplado a WinForms/WPF | Permite correr la suite `HUDMind.Tests` tanto en Linux (`ubuntu-latest`) como en Windows en CI/CD. |
| **ADR-004** | `ProviderRegistry` + adaptadores desacoplados con `BaseUrlSecurityValidator` | `switch` dispersos por UI y router | Permite sumar nuevos proveedores o endpoints privados HTTPS en runtime sin duplicar validaciones SSRF. |
| **ADR-005** | Activación perezosa de WinRT OCR y sensores solo en cuentas sin visión o gate Live | Ejecutar OCR en cada frame sin importar el modelo | Ahorra ~50-150 ms de CPU cuando el modelo activo ya ve la pantalla, manteniendo coaching funcional incluso en LLMs solo-texto gratuitos. |
| **ADR-006** | Protocolo `FASE\|QUE_VEO\|URG\|CONSEJO` + `HudPhaseClassifier` | Respuestas verbosas sin estructura | Minimiza tokens de salida (`<= 160`), facilita parseo instantáneo sin fallos de JSON parcial y filtra menús/replays de forma determinista. |
| **ADR-007** | Confirmación sonora vía WAV embebido *pinned* (`Win32AudioCue` + `PlaySoundW`) | Síntesis TTS o archivos WAV externos en disco | Latencia de disparo en microsegundos, cero I/O de disco y silencio garantizado cuando `text_only` o `EnableAudioCues=false`. |
| **ADR-008** | Voz clásica 100% C# (`WinRtNaturalVoiceService` + `InstantSapiVoiceService`) y perfiles embebidos | Subproceso Python archivado o dependencia de carpeta externa obligatoria | Cero procesos Python en runtime, respeto directo al dispositivo `AudioOutputDeviceName` y portabilidad plug-and-play en cualquier PC Windows. |
| **ADR-009** | Actualizador asistido in-app vía GitHub Releases con verificación `SHA-256` sin auto-parcheo en caliente | Scripts `.bat`/PowerShell auto-reemplazando el `.exe` en ejecución | Evita falsos positivos heurísticos de antivirus/SmartScreen, valida redirecciones únicamente a GitHub CDN y permite descargar y lanzar limpiamente el nuevo binario. |
| **ADR-010** | Vault cifrado `HUDMind.Vault.bin` (Brotli + AES-256-GCM en `HUDMind.Packer`) + `ReadyToRun` + single-file comprimido + CLI `Obfuscar` en release | Recursos embebidos `.md`/`.json` en texto plano o dependencias NuGet de ILCompiler | Elimina literales y perfiles legibles con `strings`/`ILSpy` dentro del binario distribuido, preserva cero NuGet en los `.csproj` y protege la apertura del vault vía `RuntimeHardeningGuard` solo en binarios empaquetados. |
| **ADR-011** | Módulos Hexagonales por Juego (`IGameCoachingModule`) + Community Hub declarativo (`.hudpack`, cero código ejecutable) sobre GitHub | Scripts comunitarios ejecutables (`.dll`/Python) o backend pago propio | Permite escalar coaching profundo por juego (RL/CS2/AoE2 + fallback Universal) y compartir packs/modelos `.onnx` con costo `\$0` y riesgo cero de RCE (ISO/IEC 27034). |
| **ADR-012** | Catálogo WCAG 2.1 AA/AAA en `HUDMind.Core` (`AccessibilityThemeCatalog`) + `AppAccessibilityService` + Vista Simple por defecto | Temas oscuros fijos sin soporte de alto contraste ni zoom | Garantiza contraste verificable matemáticamente en CI multiplataforma (`ubuntu-latest` y `windows-latest`), compatibilidad con Narrator/NVDA y baja fricción cognitiva para usuarios no técnicos. |
