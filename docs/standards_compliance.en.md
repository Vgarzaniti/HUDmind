> 🌐 **Idioma / Language:** [🇪🇸 Español](standards_compliance.es.md) | **[🇺🇸 English](standards_compliance.en.md)**

# Technical Compliance Audit — ISO, IEEE & IEC Standards (`HUDMind v1.9.0`)

> **Technical Transparency Note:** This document records a **verifiable engineering self-audit and code/test traceability matrix** aligned with international **ISO / IEC / IEEE** standards. **It does not represent formal third-party certification**, which requires an accredited external auditor and organizational ISMS governance.

---

## 1. Executive Compliance Matrix

| International Standard | Domain | Technical Status | Verified Evidence in HUDMind | Honest Gaps (`PARTIAL`) / Mitigation |
| :--- | :--- | :---: | :--- | :--- |
| **ISO/IEC 25010:2023** | Software Product Quality (9 characteristics, incl. Accessibility) | **ALIGNED** | Modular `HUDMind.Core` (`net9.0`) + `HUDMind.Windows` + `HUDMind.App`; 0% GPU default (`SoftwareOnly`) + opt-in GPU mode; zero external NuGet dependencies; secret-redacted crash guard; complete live ES/EN localization; **WCAG 2.1 AA/AAA accessibility** (`modern_dark`, `high_contrast_dark` AAA, `high_contrast_light` AAA + Windows `SystemParameters.HighContrast` detection), `100%–150%` global UI zoom (`Ctrl +/-/0`), `2.2px` keyboard focus rings, `AutomationProperties` + `LiveRegionChanged` (Narrator/NVDA/JAWS), optional spoken UI announcements, `Alt+1..5` shortcuts, and **Simple vs Advanced View** for non-technical users. | Manual end-user testing with external screen readers (JAWS/NVDA) recommended prior to any formal third-party WCAG attestation. |
| **ISO/IEC 27001:2022 & ISO/IEC 27034** | Application Security & Cryptography | **ALIGNED** | CurrentUser Windows DPAPI (`CryptProtectData`); sealed `AES-256-GCM` vault; `.hudmind` backups with `PBKDF2-SHA256` + `AES-256-GCM`; SSRF protection (`BaseUrlSecurityValidator`), CWE-22 (path/zip-slip), CWE-78 (`ArgumentList`), CWE-409 (zip-bomb), automatic secret redaction (`SecretRedactor`), `SHA-256` verification on updates & `.hudpack`, and **zero executable code** policy in Community Hub. | Commercial Authenticode signing (`CODESIGN_PFX_BASE64`) is optional in `release.yml` (`$0` mode relies on `SHA256SUMS.txt`). |
| **ISO/IEC/IEEE 29119** | Software Testing | **ALIGNED** | 4-tier automated verification pyramid (`121` tests): cross-platform Core (`HUDMind.Tests`, 82 tests incl. Audio v2 DSP/Whisper PTT & mathematical W3C WCAG 2.1 AA/AAA contrast audit), Windows Integration (`HUDMind.Windows.Tests`, 27 tests incl. WASAPI/SAPI5/dynamic echo hangover), WPF UI Automation System E2E (`HUDMind.UiTests`, 12 end-to-end scenarios: Wizard, 5 modules, live ES/EN, modals, Overlay, Simple/Advanced View, WCAG Contrast/Zoom, HUD Widgets, Community Hub `.hudpack`, Rules/History, `.hudmind` IPC, and clean shutdown), and Startup Smoke (`--smoke-startup`) + Linux/Windows CI (`ci.yml`, `release.yml`, `validate-community-packs.yml`). | Formal line/branch coverage artifact is not yet published in CI. |
| **ISO/IEC/IEEE 42010:2022** | Architecture Description | **ALIGNED** | Documented in [architecture.en.md](architecture.en.md) with strict layered boundaries, hexagonal ports (`IGameCoachingModule`, `IExternalReplaySidecar`, `ILocalHudVisionAnalyzer`, `ITextEmbeddingClient`, `ICoachSafetyPipeline`, `ISecretProtector`), and cross-platform `HUDMind.Core` isolation. | — |
| **ISO/IEC/IEEE 29148 (IEEE 830)** | Software Requirements (SRS) | **ALIGNED** | Functional & non-functional requirements documented in [srs.en.md](srs.en.md), traced to automated verification and non-negotiable rules in [AGENTS.en.md](../AGENTS.en.md). | — |
| **IEEE 1012** | Verification & Validation (V&V) | **ALIGNED** | `0 warnings / 0 errors` Release build, static compliance checks (0 `PackageReference`, 0 `BinaryFormatter`, 0 invasive memory/hook APIs), negative security boundary tests, and post-obfuscation `ReadyToRun` binary smoke tests before release publication. | — |
| **IEC 62443-4-1** | Secure Development Lifecycle (SDLC) | **PARTIAL → HIGH** | Threat boundaries in [SECURITY.en.md](../SECURITY.en.md), `dependabot.yml`, protected `main` branch, mandatory PR security checklist, release IL hardening, and secure-by-default opt-ins (Windows Startup, LAN Companion, GPU Mode, external sidecars all opt-in). | Automated SAST (CodeQL) and CycloneDX JSON SBOM artifact export in `release.yml` are planned next (runtime third-party NuGet count is `0`). |
| **IEC/IEEE 82079-1** | User Information & Documentation | **ALIGNED** | 100% bilingual documentation pairs (`*.es.md` + `*.en.md`), step-by-step install/update/uninstall guide, 3-step onboarding wizard, upgrade "What's New" dialog, and built-in system diagnostics (`🩺 Diagnostics`). | — |

---

## 2. Static Security & Supply-Chain Verification (`v1.9.0`)

Verified directly against the source tree (`native/`):

1. **Runtime third-party dependencies (SBOM):** **`0` external NuGet packages** (`0` `PackageReference` entries across all 7 `.NET 9` projects).
2. **Anti-Cheat Safety / Non-Invasiveness:** **`0` occurrences** of `ReadProcessMemory`, `WriteProcessMemory`, `SetWindowsHookEx`, `CreateRemoteThread`, or `VirtualAllocEx`.
3. **Safe Deserialization (CWE-502):** **`0` usages** of `BinaryFormatter` or unsafe polymorphic deserializers; strictly typed `System.Text.Json` + bounded binary parsers (`.replay`, `.dem`, `.aoe2record`).
4. **Community Pack Hub (`.hudpack`):** declarative allowlist only (`.json`, `.md`, `.txt`, `.onnx`), strict archive & decompression caps (`50 MB` / `64 MB`, CWE-409), flat entry paths rejecting traversal (CWE-22), mandatory per-file & archive `SHA-256`, and GitHub HTTPS allowlist enforcement.
5. **Safe External Process Execution (CWE-78):** `ExternalReplaySidecarRunner` and `InPlaceUpdaterLauncher` enforce `ProcessStartInfo.ArgumentList` with `UseShellExecute = false`, reject UNC paths/symlinks, and enforce strict execution timeouts.

---

## 3. Recommended Next Steps for Enterprise-Grade Assurance
1. Add **GitHub CodeQL (C#)** SAST workflow and automated **CycloneDX SBOM** generation in `.github/workflows/release.yml`.
2. Configure a commercial **Authenticode certificate (`CODESIGN_PFX_BASE64`)** in GitHub Secrets when eliminating Windows SmartScreen warnings is desired.
3. Publish automated coverage summaries in `ci.yml` for quantitative ISO/IEC/IEEE 29119 reporting.
