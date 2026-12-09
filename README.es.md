<p align="center">
  <img src="assets/hudmind-banner.png" alt="HUDMind — Real-Time AI eSports Coach" width="100%" />
</p>

> 🌐 **Idioma / Language:** **[🇪🇸 Español](README.es.md)** | [🇺🇸 English](README.en.md)

# HUDMind (.NET 9 Native) — Coach Táctico de Videojuegos en Tiempo Real

**HUDMind** es un copiloto y coach táctico en tiempo real para **Windows 10/11 (x64)** construido en **.NET 9 + WPF + Win32 puro**, **0% GPU** (`RenderMode.SoftwareOnly`), **$0 costo de infraestructura**, **cero NuGet externos** y **100% pasivo / Anti-Cheat Safe** (captura GDI externa `GetClientRect` + `PROCESS_QUERY_LIMITED_INFORMATION` + `RegisterHotKey` + APIs/logs oficiales de solo lectura, sin inyección ni lectura de memoria).

---

## Características Principales

- **Doble Motor Conversacional e Instantáneo:**
  - **Live Conversacional (WebSocket bidireccional):** audio 16 kHz ↔ voz nativa 24 kHz + video en vivo con supresión de eco y *barge-in* inteligente, compatible con **Gemini Live**, **OpenAI Realtime** y **xAI Grok Voice**.
  - **Turnos Multi-IA (HTTP/2 Keep-Alive + Hedged Vision Racing):** failover automático entre **Gemini**, **Groq (LPU gratis)**, **OpenCode Go** (visión HUD con sesión `x-opencode-session` y verificación de cuota `/usage`), **OpenAI**, **Claude**, **xAI**, **Mistral**, **OpenRouter**, **Pollinations**, **Airforce** y **Ollama** local + modelos de solo texto alimentados con **Windows WinRT OCR + Logs/APIs oficiales** (`Rocket League`, `VALORANT`, `League of Legends` API `127.0.0.1:2999`, `CS2` y `Dota 2` Valve GSI `127.0.0.1:47315`).
- **3 Modos de Comunicación Separados + Chat Escrito + Audio Engine v2:**
  - `🎙 Charla`: micrófono en vivo (**Mic Abierto con DSP adaptativo —filtro pasa-altos 85 Hz anti-ventilador, umbral de piso de ruido automático y AGC suave—, perfiles *Auto / Auriculares / Parlantes* y supresión de eco dinámica** o **Push-to-Talk** por tecla, incluso en **Modo Clásico** vía Whisper STT con Groq/OpenAI) + voz del coach con **auto-reconexión USB/Bluetooth**, nombres completos WASAPI (sin truncamiento de 31 caracteres) y enrutamiento completo de salida (WinRT + SAPI5 + WASAPI).
  - `🔊 Solo voz del coach`: micrófono apagado, el coach te habla y podés escribir por chat.
  - `💬 Solo texto`: 100% silencioso, solo chat escrito y overlay.
- **Calibración por Nivel / Rango, RAG Táctico Contextual, Rol Activo, Escucha Continua · Solo Cuando Hace Falta e Historial de Fugas:** adapta profundidad y vocabulario desde *Principiante* hasta *Pro / GC / Radiant / Faceit 10* en Español o Inglés, selecciona reglas y drills en vivo mediante **RAG táctico local (BM25 + etiquetas por fase/rol/rango + soporte opcional de embeddings OpenCode Go)**, permite elegir tu rol en partida (`1v1`, `2v2/3v3`, `Entry`, `AWP`, `Anchor/IGL`, `Jungla`, etc.), opera por defecto en **Escucha Continua · Solo Cuando Hace Falta (`event_first`)** (silencio absoluto sin relleno ni disparos por reloj durante juego limpio, alertas locales `<5 ms` determinísticas, feedback por intentos en `training` y tarjetas breves en tiempo muerto), y mide fugas repetidas (**Hoy vs Anterior** en `logs/leaks.json`).
- **Cuentas Locales Personales ($0 Servidor) + Conexión IA en 1–2 Clics:** creá o alterná perfiles independientes en la misma PC con **identificador único irrepetible alfanumérico (`HM-XXXX-XXXX-XXXX`)**, avatar, color, juego favorito, bloqueo opcional por **PIN (PBKDF2-SHA256)** y backups portables cifrados **AES-256-GCM (`.hudmind`)** con **apertura por doble clic en Windows o arrastrando a la ventana**; conectá tu IA sin saber programar con **OpenRouter OAuth PKCE en 1 clic** o **asistente guiado Gemini Live en 2 clics**.
- **Accesibilidad WCAG 2.1 AA/AAA + Vista Simple para Usuarios No Técnicos:** alternancia en 1 clic entre **✨ Vista Simple** (guía de 3 pasos sin tecnicismos) y **⚙ Vista Avanzada**, **3 temas en vivo sin reiniciar** (*Oscuro Moderno AA*, *Alto Contraste Oscuro AAA* y *Alto Contraste Claro AAA*, con detección automática de `SystemParameters.HighContrast`), **zoom global de texto e interfaz `100%–150%`** (`Ctrl + / - / 0`), anillos visibles de foco por teclado (`2.2px`), atajos `Alt+1..5`, región viva UI Automation (`LiveRegionChanged`) para **Windows Narrator / NVDA / JAWS** y lectura opcional en voz alta de avisos de la interfaz.
- **Community Pack & Model Hub (`.hudpack`, `$0` sobre GitHub):** explorá, descargá, calificá (`👍`/`👎`), exportá y compartí paquetes tácticos y modelos `.onnx` verificados por `SHA-256` con política estricta **cero código ejecutable** (ISO/IEC 27034) y fusión automática en el RAG táctico. Ver [community-hub/README.es.md](community-hub/README.es.md).
- **Audio Hardware Flexible, Modo GPU Opcional, Tray y Sistema Overlay Híbrido (0% GPU por defecto):** selector de micrófono y salida de audio WinMM, prueba de micrófono con medición RMS, **Modo GPU opt-in** (renderizado hardware WPF + buffer de 45 s a 15 Hz), minimización a **Bandeja del Sistema (Win32 `Shell_NotifyIconW`)** con **reactivación de instancia única por Named Pipe**, inicio opcional con Windows (`--minimized`, **desactivado por defecto**), overlay **PerMonitorV2** transparente estilo Discord con re-assert `WS_EX_TOPMOST`, **widgets modulares persistentes en juego** (*Texto fijo*, *Indicador / Badge*, *Checklist* y *Franja de estado* sobre capa Win32 *click-through* sin hooks ni inyección), **exclusión anti-bucle de capturas (`WDA_EXCLUDEFROMCAPTURE`)** para que la IA no lea su propio overlay, **arrastre libre en pantalla (`📌 Mover Overlay`)** y auto-seguimiento del monitor activo (3 modos: *Solo texto flotante*, *Cápsula* y *Tarjeta*, opacidad `0%–95%` con texto nítido 0% GPU, mini-feed `1–3` mensajes, indicador PTT/ondas en vivo y Quick-Chat `F7` sin Alt-Tab), **Companion Web HUD** por HTTP SSE (2º monitor, **QR en 0% GPU** para abrir en celular por Wi-Fi LAN con token `?k=` o URL transparente **`?mode=obs`** para OBS Browser Source), **puente HUD RCON local** asistido (`127.0.0.1`) para pantalla completa exclusiva, pestaña **`📊 Historial`** (lector Markdown integrado + analítica de hasta 200 partidas + barras visuales CPU de fugas), **asistente de bienvenida en 3 pasos**, **cartel automático "Qué hay de nuevo"** al actualizar, **diagnóstico del sistema (`🩺 Diagnóstico`)**, **GUI completa ES/EN en vivo** (pestañas, combos, overlay y diálogos), **grabador visual de teclas**, **guardián global de errores con logs redactados**, persistencia de ventana, toasts no bloqueantes, manifiestos `packaging/winget/` y botón **`📊 Resumen Partida`** al finalizar.

---

## Perfiles Incluidos de Fábrica (`profiles/`)

| Perfil (`game_id`) | Juego | Ejecutable Detectado | Sensores Pasivos Opcionales |
| :--- | :--- | :--- | :--- |
| `universal` | **Cualquier Juego (Universal)** | Cualquier juego en foreground | `UniversalCoachingModule`: RAG táctico contextual + memoria híbrida vectorial SIMD + analítica multi-partida + micro-revisión pre-muerte + WinRT OCR + WebSocket loopback (`ws://127.0.0.1:49122`) |
| `rocket_league` | **Rocket League** | `RocketLeague.exe` | `RocketLeagueCoachingModule`: `Launch.log` + WebSocket loopback + **visión local pasiva del medidor de boost (`<1 ms`)** + **micro-revisión pre-gol en Goal Replay** + **parser `.replay`** (+ sidecar `rrrocket`/Boxcars opcional) + puente toast RCON |
| `cs2` | **Counter-Strike 2** | `cs2.exe` | `Cs2CoachingModule`: **Valve GSI oficial** (`127.0.0.1:47315`, economía MR12 + timer C4 de 40 s en HUD) + **micro-revisión pre-muerte** + **parser Source 2 `.dem`** (+ sidecar `demoinfocs` opcional) + RAG contextual |
| `valorant` | **VALORANT** | `VALORANT-Win64-Shipping.exe` | `UniversalCoachingModule`: log oficial `ShooterGame.log` (`MENU`, `PREGAME`, `INGAME`) + WebSocket loopback (`hudmind:telemetry`) + analítica multi-partida |
| `league_of_legends` | **League of Legends** | `League of Legends.exe` | `UniversalCoachingModule`: API oficial **Riot Live Client** (`https://127.0.0.1:2999`) + micro-revisión pre-muerte + analítica multi-partida |
| `dota2` | **Dota 2** | `dota2.exe` | `UniversalCoachingModule`: **Valve GSI oficial** (`127.0.0.1:47315`) + analítica multi-partida |
| `aoe2_de` | **Age of Empires II: DE** | `AoE2DE_s.exe`, `AoE2DE.exe` | `Aoe2CoachingModule`: **motor de *Build Orders* en vivo** (Scouts/Arqueros/Fast Castle/M@A en checklist del HUD) + alertas de *Housed*/inactivos/flotación + **parser `.aoe2record`** (+ sidecar `mgz` opcional) |
| `rob_run` | **ROB RUN** | `ROB RUN.exe` | WinRT OCR + WebSocket loopback |

*(Para CS2 / Dota 2 GSI, podés instalar `gamestate_integration_hudmind.cfg` en 1 clic desde **🎙 Voz y Ajustes → 🎮 Activar conexión CS2 / Dota 2**).*

- **Gestión completa sin tocar JSON:** agregá o **editá** cuentas IA (con `BaseUrl` HTTPS custom y selector de modo `Visión` vs `Solo Texto`), creá o editá **perfiles de juegos** (`EXEs`, `Cooldown`, `pHash` y reglas personales), configurá puerto WebSocket local de telemetría (`49122`), activá el puente HUD local en 1 clic, usá tonos sutiles Win32, abrí tus resúmenes Markdown (`logs/reviews/`) en **`📂 Resúmenes`** y aprovechá diagnóstico automático ante pantallas negras de Fullscreen Exclusivo.
- **100% Portable, Cifrado y Auto-Actualizable:** tus API keys locales se cifran por usuario con **Windows DPAPI (`crypt32.dll`)**, los 7 perfiles y las reglas base vienen sellados en `HUDMind.Vault.bin` (AES-256-GCM) dentro del binario `ReadyToRun` single-file, y al abrir el `.exe` (o cada 60 min en reposo) HUDMind consulta **GitHub Releases** para descargar con **SHA-256** e instalar en 1 clic si usás el Setup.

---

## Descarga e Instalación (Windows 10/11 x64)

### 1. ¿Qué archivo descargar de Releases? *(Solo necesitás uno)*

En la página de **[Releases](https://github.com/Vgarzaniti/HUDmind/releases/latest)** vas a ver 4 archivos. **No hace falta bajar todos**: elegí **un solo `.exe`** según cómo quieras usarlo:

| Archivo | Para quién es / Cuándo elegirlo | ¿Necesita instalar .NET 9? |
| :--- | :--- | :--- |
| **`HUDMind-Setup-win-x64.exe`** ⭐ *(Recomendado)* | **Instalador clásico de Windows:** se instala para tu usuario (sin permisos de Admin), crea acceso directo en Menú Inicio, desinstalador limpio y permite actualizar en 1 clic desde la app. | ❌ **No** *(ya viene incluido)* |
| **`HUDMind.Native-Standalone-win-x64.exe`** | **Portable 100% sin instalación:** doble clic y abre directo sin crear accesos directos ni registro en Windows. Ideal para probar o llevar en pendrive. | ❌ **No** *(ya viene incluido)* |
| **`HUDMind.Native-win-x64.exe`** | **Versión liviana (~26 MB):** mismo programa, pero pensada solo para PCs que **ya** tengan instalado [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0). | ✅ **Sí** *(requiere .NET 9)* |
| **`SHA256SUMS.txt`** | Archivo de verificación de firmas `SHA-256` que lee automáticamente el actualizador interno. **No hace falta descargarlo ni abrirlo manualmente.** | — |

### 2. Paso a paso para instalar y arrancar

1. Descargá **`HUDMind-Setup-win-x64.exe`** desde **[Latest Release](https://github.com/Vgarzaniti/HUDmind/releases/latest)** y hacé doble clic.
2. *(Opcional — Windows SmartScreen):* como es un proyecto open-source sin certificado comercial pago, si Windows muestra *"Windows protegió su PC"*, tocá **Más información → Ejecutar de todas formas**.
3. Elegí el idioma del instalador (**Español** o **English**), confirmá la carpeta y tildá si querés un ícono extra en el Escritorio. Al finalizar se abre **HUDMind**.
4. En la app, abrí **🤖 Proveedores IA** y pegá una API Key gratuita de **Groq** o **Gemini** (o configurá **Ollama** local), elegí tu micrófono/audio y listo.

### 3. ¿Qué instala exactamente en tu PC (y qué NO)?

- **Programa y desinstalador:** `%LOCALAPPDATA%\Programs\HUDMind\HUDMind.Native.exe` y `unins000.exe` (instalación por usuario vía `PrivilegesRequired=lowest`, sin tocar `Program Files` salvo que elijas modo Admin manualmente).
- **Accesos directos y desinstalación:** acceso directo en el **Menú Inicio** (`HUDMind` con `AppUserModelID = HUDMind.Native.Desktop`), acceso directo opcional en el **Escritorio** y entrada estándar en *Configuración → Aplicaciones* de Windows.
- **Datos, configuración y reseñas locales (`%LOCALAPPDATA%\HUDMind\`):**
  - `config\accounts.json` *(API keys cifradas por usuario con **Windows DPAPI** / `crypt32.dll`)*
  - `config\user_config.json` y `config\telemetry.json`
  - `profiles\` *(7 perfiles base extraídos del vault sellado + tus reglas/perfiles propios)* y `logs\reviews\` *(logs redactados y resúmenes Markdown post-partida)*
  - *(Si ejecutás una versión portable junto a una carpeta `profiles\` propia o definís `HUDMIND_HOME`, los datos se leen/guardan en esa carpeta).*
- **Qué NO instala ni modifica:**
  - **Cero** drivers de kernel, **cero** servicios en segundo plano, **cero** inyección DLL o lectura de memoria en juegos, y **cero** modificación en carpetas de tus videojuegos.
  - **Inicio automático con Windows desactivado por defecto:** solo se registra bajo `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\HUDMind` (`--minimized`) si activás explícitamente el checkbox en la app.

### 4. Cómo actualizar y desinstalar

- **Actualizar directo donde ya está (sin abrir carpetas):** HUDMind verifica GitHub Releases al abrir (y cada 60 min en reposo), descarga la nueva versión directamente en tu carpeta actual o caché de actualizaciones sin abrir cuadros de "Guardar como", valida el hash **`SHA256SUMS.txt`** y aplica el reemplazo automático reiniciando la app (`⚡ Instalar y Reiniciar` o `🔄 Reemplazar y Reiniciar`).
- **Desinstalar:** desde **Configuración de Windows → Aplicaciones → HUDMind → Desinstalar** (o ejecutando `%LOCALAPPDATA%\Programs\HUDMind\unins000.exe`). Para borrar también tu configuración guardada y reseñas, eliminá `%LOCALAPPDATA%\HUDMind\`.

---

## Compilación, Tests y Ejecución (`.NET 9`)

```powershell
# 1. Compilar solución completa (0 warnings / 0 errors)
dotnet build native\HUDMind.sln -c Release

# 2. Suite Core multiplataforma (82 pruebas) + suite nativa Windows (27) + E2E WPF UI (12) + smoke WPF
dotnet run --project native\HUDMind.Tests\HUDMind.Tests.csproj -c Release --no-build
dotnet run --project native\HUDMind.Windows.Tests\HUDMind.Windows.Tests.csproj -c Release --no-build
dotnet run --project native\HUDMind.UiTests\HUDMind.UiTests.csproj -c Release --no-build
.\native\HUDMind.App\bin\Release\net9.0-windows10.0.19041.0\HUDMind.Native.exe --smoke-startup

# 3. Publicar ejecutable single-file (x64, 0% GPU)
dotnet publish native\HUDMind.App\HUDMind.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o dist\native

# Opcional para PCs sin .NET 9 Desktop Runtime instalado (--self-contained):
dotnet publish native\HUDMind.App\HUDMind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist\native-standalone
```

También podés iniciar directamente con [HUDMind.bat](HUDMind.bat).

---

## Documentación Completa (Español / English)

| Documento | Español (`.es.md`) | English (`.en.md`) |
| :--- | :--- | :--- |
| Guía Principal (README) | [README.es.md](README.es.md) | [README.en.md](README.en.md) |
| Contexto para IAs (`AGENTS`/`CLAUDE`/`GEMINI`) | [AGENTS.es.md](AGENTS.es.md) | [AGENTS.en.md](AGENTS.en.md) |
| Guía de Pull Requests y Contribución | [docs/pull_request_guide.es.md](docs/pull_request_guide.es.md) · [CONTRIBUTING.es.md](CONTRIBUTING.es.md) | [docs/pull_request_guide.en.md](docs/pull_request_guide.en.md) · [CONTRIBUTING.en.md](CONTRIBUTING.en.md) |
| Nomenclatura `vN.N.N` y Releases | [docs/versioning_and_releases.es.md](docs/versioning_and_releases.es.md) | [docs/versioning_and_releases.en.md](docs/versioning_and_releases.en.md) |
| Arquitectura Técnica (IEEE 42010) | [docs/architecture.es.md](docs/architecture.es.md) | [docs/architecture.en.md](docs/architecture.en.md) |
| Requisitos de Software (SRS IEEE 29148) | [docs/srs.es.md](docs/srs.es.md) | [docs/srs.en.md](docs/srs.en.md) |
| Plan y Reporte de Pruebas (IEEE 29119) | [docs/test_plan_ieee29119.es.md](docs/test_plan_ieee29119.es.md) | [docs/test_plan_ieee29119.en.md](docs/test_plan_ieee29119.en.md) |
| Guía de Perfiles de Juegos | [docs/game_profiles_guide.es.md](docs/game_profiles_guide.es.md) | [docs/game_profiles_guide.en.md](docs/game_profiles_guide.en.md) |
| Community Pack & Model Hub (`.hudpack`) | [community-hub/README.es.md](community-hub/README.es.md) | [community-hub/README.en.md](community-hub/README.en.md) |
| Cumplimiento ISO / IEEE / IEC | [docs/standards_compliance.es.md](docs/standards_compliance.es.md) | [docs/standards_compliance.en.md](docs/standards_compliance.en.md) |
| Política de Seguridad | [SECURITY.es.md](SECURITY.es.md) | [SECURITY.en.md](SECURITY.en.md) |

---

## Estructura del Repositorio

```text
.
├── .cursor/rules/                  # Reglas automáticas para Cursor AI
├── .github/
│   ├── ISSUE_TEMPLATE/             # Plantillas bilingües de Bug Report y Feature Request
│   ├── PULL_REQUEST_TEMPLATE.md    # Plantilla obligatoria de PR (tipo, checks, SemVer, seguridad)
│   ├── copilot-instructions.md     # Instrucciones automáticas para GitHub Copilot
│   ├── dependabot.yml              # Actualizaciones mensuales de GitHub Actions
│   └── workflows/
│       ├── ci.yml                  # CI .NET 9 (ubuntu-latest core + windows-latest build/tests/smoke)
│       ├── release.yml             # Release automática Windows x64 (tags v*.*.* o manual + SHA256SUMS)
│       └── validate-community-packs.yml # Validador CI de catálogo y paquetes .hudpack del Community Hub
├── community-hub/                  # Catálogo público index.json y guía bilingüe del Community Pack Hub (.hudpack)
├── AGENTS.md / CLAUDE.md / GEMINI.md # Contexto inmediato multi-IA (+ AGENTS.es.md / AGENTS.en.md)
├── .gitignore                      # Protege .env, config/*.json, custom_rules.md, logs/, bin/obj y dist/
├── HUDMind.bat                     # Lanzador Windows de la app nativa
├── native/
│   ├── HUDMind.sln                 # Solución .NET 9
│   ├── HUDMind.Core/               # Modelos, Config/SSRF/Redaction, Módulos Pro, RAG/SIMD, Community Hub, WCAG, Updates, Motores
│   ├── HUDMind.Windows/            # GDI Capture, Visión HUD local, Sidecars CWE-78, WinMM Audio, WinRT TTS/OCR, GSI, IPC, InPlaceUpdater
│   ├── HUDMind.App/                # UI WPF (0% GPU default / GPU opt-in, Vista Simple, WCAG AA/AAA), Overlay + Widgets, Community Hub
│   ├── HUDMind.Packer/             # Compilador build-time del vault AES-256-GCM (Perfiles + ProtectedAssets -> Vault.bin)
│   ├── HUDMind.Tests/              # Suite de pruebas Core multiplataforma (82 casos)
│   ├── HUDMind.Windows.Tests/      # Suite Win32, Visión local, Sidecars, WASAPI, GSI, RCON, WS, TLS, DPAPI, IPC, Updater & Audio v2 (27 casos)
│   └── HUDMind.UiTests/            # Suite E2E WPF UI Automation sobre HUDMind.Native.exe aislado (12 casos)
├── packaging/winget/               # Manifiestos WinGet 1.6 listos para publicación
├── profiles/                       # Perfiles de juegos y prompts tácticos
├── docs/                           # Documentación técnica bilingüe (*.es.md y *.en.md)
└── archive/legacy_python/          # Código Python legado archivado tras la migración a .NET 9
```
