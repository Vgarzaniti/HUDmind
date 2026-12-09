> 🌐 **Idioma / Language:** **[🇪🇸 Español](standards_compliance.es.md)** | [🇺🇸 English](standards_compliance.en.md)

# Auditoría Técnica de Cumplimiento — Normas ISO, IEEE e IEC (`HUDMind v1.9.0`)

> **Nota de Transparencia Técnica:** Este documento registra una **auto-auditoría de ingeniería y trazabilidad verificable en código, CI y pruebas automatizadas** frente a estándares internacionales **ISO / IEC / IEEE**. **No constituye una certificación formal de terceros** (la certificación oficial requiere auditoría externa acreditada y políticas organizacionales ISMS).

---

## 1. Matriz Ejecutiva de Cumplimiento

| Norma Internacional | Dominio | Estado Técnico | Evidencia Verificada en HUDMind | Brechas Honestas (`PARTIAL`) / Mitigación |
| :--- | :--- | :---: | :--- | :--- |
| **ISO/IEC 25010:2023** | Calidad de Producto Software (9 características, incl. Accesibilidad) | **ALIGNED** | Arquitectura modular `HUDMind.Core` (`net9.0`) + `HUDMind.Windows` + `HUDMind.App`; 0% GPU por defecto (`SoftwareOnly`) + GPU opt-in; cero NuGet de terceros; recuperación ante crash redactada; bilingüe ES/EN en vivo; **accesibilidad WCAG 2.1 AA/AAA** (`modern_dark`, `high_contrast_dark` AAA, `high_contrast_light` AAA + detección `SystemParameters.HighContrast`), zoom global `100%–150%` (`Ctrl +/-/0`), anillos de foco teclado `2.2px`, `AutomationProperties` + `LiveRegionChanged` (Narrator/NVDA/JAWS), lectura en voz alta opcional de avisos UI, `Alt+1..5` y **Vista Simple vs Avanzada** para usuarios no técnicos. | Auditoría formal con usuarios reales de lector de pantalla externo (JAWS/NVDA) recomendada antes de certificación WCAG oficial. |
| **ISO/IEC 27001:2022 & ISO/IEC 27034** | Seguridad de Aplicaciones y Criptografía | **ALIGNED** | DPAPI (`CryptProtectData`) por usuario; bóveda sellada `AES-256-GCM`; backups `.hudmind` con `PBKDF2-SHA256` + `AES-256-GCM`; protección SSRF (`BaseUrlSecurityValidator`), CWE-22 (path/zip-slip), CWE-78 (`ArgumentList`), CWE-409 (zip-bomb), redacción automática de secretos (`SecretRedactor`), verificación `SHA-256` en updates y `.hudpack`, y política **cero código ejecutable** en Community Hub. | Firma Authenticode comercial (`CODESIGN_PFX_BASE64`) es opcional en `release.yml` (modo `$0` usa `SHA256SUMS.txt`). |
| **ISO/IEC/IEEE 29119** | Ingeniería de Pruebas de Software | **ALIGNED** | Pirámide automatizada en 4 niveles (`121` pruebas): Core multiplataforma (`HUDMind.Tests`, 82 pruebas incl. Audio v2 DSP/Whisper PTT y verificación matemática W3C WCAG 2.1 AA/AAA), Integración Windows (`HUDMind.Windows.Tests`, 27 pruebas incl. WASAPI/SAPI5/hangover dinámico), Sistema E2E WPF UI Automation (`HUDMind.UiTests`, 12 escenarios completos: Wizard, 5 módulos, ES/EN en vivo, modales, Overlay, Vista Simple/Avanzada, Contraste/Zoom WCAG, Widgets HUD, Community Hub `.hudpack`, Reglas/Historial, IPC `.hudmind` y cierre limpio) y Smoke (`--smoke-startup`) + CI Linux/Windows (`ci.yml`, `release.yml`, `validate-community-packs.yml`). | Cobertura de código formal (line/branch coverage report XML) no se publica aún como artefacto CI. |
| **ISO/IEC/IEEE 42010:2022** | Descripción de Arquitectura | **ALIGNED** | Documentada en [architecture.es.md](architecture.es.md) con separación estricta de capas, puertos hexagonales (`IGameCoachingModule`, `IExternalReplaySidecar`, `ILocalHudVisionAnalyzer`, `ITextEmbeddingClient`, `ICoachSafetyPipeline`, `ISecretProtector`) e independencia multiplataforma de `HUDMind.Core`. | — |
| **ISO/IEC/IEEE 29148 (IEEE 830)** | Especificación de Requisitos (SRS) | **ALIGNED** | Requisitos funcionales y no funcionales en [srs.es.md](srs.es.md), con trazabilidad directa a pruebas y restricciones innegociables en [AGENTS.es.md](../AGENTS.es.md). | — |
| **IEEE 1012** | Verificación y Validación (V&V) | **ALIGNED** | Compilación con `0 warnings / 0 errors`, validación estática (0 `PackageReference`, 0 `BinaryFormatter`, 0 APIs invasivas de memoria/hooks), pruebas negativas de seguridad y smoke sobre binarios ofuscados `ReadyToRun` antes de publicar release. | — |
| **IEC 62443-4-1** | Ciclo de Vida de Desarrollo Seguro (SDLC) | **PARTIAL → HIGH** | Threat modeling en [SECURITY.es.md](../SECURITY.es.md), `dependabot.yml`, ramas protegidas (`main`), PR obligatorio con plantilla de seguridad, Obfuscar en release, valores por defecto seguros (*opt-in* para Inicio con Windows, LAN Companion, GPU y sidecars externos). | Falta escaneo SAST automatizado (CodeQL) y generación de artefacto SBOM CycloneDX JSON en `release.yml` (aunque el conteo de dependencias runtime NuGet es `0`). |
| **IEC/IEEE 82079-1** | Información para el Usuario | **ALIGNED** | Documentación 100% bilingüe (`*.es.md` + `*.en.md`), guía paso a paso de instalación/actualización/desinstalación, asistente inicial en 3 pasos, diálogo "Qué hay de nuevo" y diagnóstico integrado (`🩺 Diagnóstico`). | — |

---

## 2. Verificación Estática de Seguridad y Cadena de Suministro (`v1.9.0`)

Resultados verificados directamente sobre el árbol fuente (`native/`):

1. **Dependencias externas en runtime (SBOM):** **`0` paquetes NuGet externos** (`0` `PackageReference` en toda la solución `.NET 9`).
2. **Seguridad Anti-Cheat / No Invasividad:** **`0` llamadas** a `ReadProcessMemory`, `WriteProcessMemory`, `SetWindowsHookEx`, `CreateRemoteThread` o `VirtualAllocEx`.
3. **Deserialización segura (CWE-502):** **`0` usos** de `BinaryFormatter` u otros deserializadores polimórficos inseguros; 100% `System.Text.Json` tipado + parsers binarios acotados en memoria (`.replay`, `.dem`, `.aoe2record`).
4. **Community Pack Hub (`.hudpack`):** únicamente extensiones declarativas (`.json`, `.md`, `.txt`, `.onnx`), límite de archivo y descompresión (`50 MB` / `64 MB`, CWE-409), rutas planas sin traversal (CWE-22), `SHA-256` obligatorio por archivo y por paquete, y descargas restringidas a hosts HTTPS oficiales de GitHub.
5. **Ejecución externa segura (CWE-78):** `ExternalReplaySidecarRunner` y `InPlaceUpdaterLauncher` usan estrictamente `ProcessStartInfo.ArgumentList` con `UseShellExecute = false`, validación de directorios locales sin UNC ni symlinks y timeouts acotados.

---

## 3. Recomendaciones Siguientes para Elevación a Nivel Empresarial (Roadmap)
1. Agregar workflow de **CodeQL (C#)** y emisión automática de **SBOM CycloneDX** en `.github/workflows/release.yml`.
2. Configurar certificado **Authenticode (`CODESIGN_PFX_BASE64`)** en GitHub Secrets cuando se requiera eliminar avisos de Windows SmartScreen.
3. Publicar reporte de cobertura (`coverlet` / Cobertura) en `ci.yml` para trazabilidad cuantitativa ISO/IEC/IEEE 29119.
