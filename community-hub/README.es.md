> 🌐 **Idioma / Language:** **[🇪🇸 Español](README.es.md)** | [🇺🇸 English](README.en.md)

# HUDMind Community Pack & Model Hub (`.hudpack`)

El **Community Hub** permite a cualquier jugador, coach o desarrollador compartir **cartuchos tácticos RAG**, **build orders**, **presets de HUD** y **modelos de visión locales entrenados (`.onnx`)** para cualquier juego, con **especificaciones claras, verificación `SHA-256` y votación comunitaria 👍 / 👎 vía GitHub** (`$0` servidores).

## Política de Seguridad (ISO/IEC 27034 · 100% Anti-Cheat Safe)
- **Solo archivos declarativos:** un `.hudpack` únicamente puede contener `manifest.json`, `.md`, `.json`, `.txt` y opcionalmente un modelo `.onnx`.
- **Cero código ejecutable:** cualquier archivo `.dll`, `.exe`, `.ps1`, `.bat`, `.py`, `.js`, `.pkl` o ruta con traversal (`..`) es **rechazado automáticamente** tanto por la app como por el workflow de CI.
- **Integridad criptográfica:** cada archivo dentro del `.hudpack` lleva su hash `SHA-256` en `manifest.json`, y el catálogo `index.json` verifica el `SHA-256` del archivo completo descargado únicamente desde hosts HTTPS oficiales de GitHub.

## Cómo contribuir tu pack o modelo entrenado
1. En **HUDMind → Juegos → 🌐 Community Hub (.hudpack)**, pulsa **🚀 Exportar y Subir Pack** para generar tu archivo `.hudpack` con su `SHA-256` calculado automáticamente.
2. Publica el issue/PR prellenado en GitHub indicando **juego, rango objetivo, resolución, requisitos de hardware, especificaciones del modelo (si incluye `.onnx`) y `SHA-256`**.
3. La comunidad puede probarlo, dejar comentarios y votar con **👍 / 👎** directamente en el hilo de GitHub; HUDMind muestra esos contadores en vivo dentro de la app.
