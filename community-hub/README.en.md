> 🌐 **Idioma / Language:** [🇪🇸 Español](README.es.md) | **[🇺🇸 English](README.en.md)**

# HUDMind Community Pack & Model Hub (`.hudpack`)

The **Community Hub** lets players, coaches, and contributors share **tactical RAG playbooks**, **build orders**, **HUD widget presets**, and **trained local HUD vision models (`.onnx`)** for any game, complete with **clear specs, `SHA-256` integrity verification, and live 👍 / 👎 community voting via GitHub** (`$0` backend cost).

## Security Policy (ISO/IEC 27034 · 100% Anti-Cheat Safe)
- **Declarative assets only:** a `.hudpack` archive may contain ONLY `manifest.json`, `.md`, `.json`, `.txt`, and an optional `.onnx` model.
- **Zero executable payloads:** any `.dll`, `.exe`, `.ps1`, `.bat`, `.py`, `.js`, `.pkl`, or path-traversal (`..`) entry is **strictly rejected** both inside HUDMind and by GitHub Actions CI.
- **Cryptographic supply-chain integrity:** every payload file carries its `SHA-256` inside `manifest.json`, and remote downloads from `index.json` require an allowlisted GitHub HTTPS URL plus matching 64-char `SHA-256`.

## How to Publish Your Pack or Trained Model
1. In **HUDMind → Games → 🌐 Community Hub (.hudpack)**, click **🚀 Export & Publish Pack** to build a validated `.hudpack` with its computed `SHA-256`.
2. Submit the pre-filled GitHub issue or PR specifying **game, target rank tier, resolution, hardware requirements, optional `.onnx` specs, and `SHA-256`**.
3. Players can download, test, review, and vote **👍 / 👎** directly on the GitHub thread; HUDMind fetches and displays live vote counts in-app.
