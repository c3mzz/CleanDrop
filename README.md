# CleanDrop

**Auto-Expiring Clipboard Guard & File Metadata / Anti-Fingerprint Stripper for Windows.**

A lightweight, zero-dependency portable C# (.NET Framework 4.x WinForms) tray utility compiled directly with Windows' built-in `csc.exe`, featuring atomic config persistence (`config.json` + `config.json.bak`), a local audit log (`cleandrop.log`), and a safe **Dry-Run** mode.

---

## Features

### 1. Auto-Expiring Clipboard Guard
Uses Win32 `AddClipboardFormatListener` (`WM_CLIPBOARDUPDATE`) — zero polling — and **never logs clipboard text contents**.
* **Mode 1 — N-Second Timeout (Default):** Automatically wipes the clipboard `N` seconds after copying (default `30s`; quick tray presets `10s / 15s / 30s / 60s / 120s`, or custom in Settings). Copying a new item resets the timer.
* **Mode 2 — Expire After Paste:** Watches only paste chords (`Ctrl+V`, `Ctrl+Shift+V`, `Shift+Insert`) via `WH_KEYBOARD_LL` (never records keystrokes), waits a configurable grace delay (`250 ms` default) so the target app finishes reading, then wipes the clipboard. Includes an optional safety fallback timeout (`120s` default).
* **Controls:** Tray countdown badge & tooltip, **Wipe Now**, **Keep / Pin Current Item**, **Pause 5m / 15m**, and **Dry-Run Mode**.
* **Windows Clipboard History (`Win+V`):** CleanDrop tags its own sanitized clipboard images with `ExcludeClipboardContentFromMonitorProcessing` and `CanIncludeInClipboardHistory = 0`, and warns in Settings if `Win+V` history is enabled in Windows.

### 2. File Metadata Stripper & Anti-Fingerprint Pipeline
Supports **JPG, JPEG, PNG, BMP, GIF, TIFF, and PDF**.
* **Default Drop Preset — Metadata Only (Fast):** Strips EXIF (GPS, camera make/model/serial, timestamps, author, software), XMP, IPTC, JPEG comments, PNG chunks (`tEXt`, `zTXt`, `iTXt`, `eXIf`, `tIME`, `caBX`/`jumb`), and PDF `/Info` + XMP metadata (preserving PDF `xref` offsets; safely skips encrypted PDFs).
  * **In-place by default:** Replaces the original file atomically in-place (`ReplaceInPlaceMetadata = true`) with no extra `cleaned\` folder created (configurable in **Settings → File & Image Sanitizer**).
  * **Force re-encode (Default ON):** Even when 0 named metadata tags are detected, Metadata Only still re-encodes and replaces the file cleanly (`ForceReencodeMetadata = true`, configurable in Settings).
* **Preset 2 — Stealth (Anti-Fingerprint):** Strips all metadata plus:
  1. Border pixel crop (`2 px` default)
  2. Micro-rotation (`< 1°`, up to `±0.45°` default) with automatic inscribed rectangle crop (zero black corner wedges)
  3. Optional resize adjustment (`99%`, off by default)
  4. Subtle pixel noise (`±2`) + subtle HSL hue/saturation/brightness micro-shift
  5. Clean pixel re-encode (`JpegQuality = 90`)
  * **Non-destructive by default:** Saves to `<source_folder>\cleaned\<original_filename>` (`ReplaceInPlaceStealth = false`) so your original remains intact; optional in-place toggle available in Settings.
* **Instant Cleaning (Diff OFF by default):** `ShowDiffAfterClean` defaults to `false` so cleaning finishes silently without popping up a Before/After Diff window. Toggle **Always show diff** anytime from the **Drop Zone**, the **Diff window**, the **Tray menu**, or **Settings** (when enabled, already-clean files still skip the Diff popup automatically). You can also inspect any file on demand via **Inspect** or **Open in CleanDrop (Choose & Inspect)...**.
* **Drag directly to websites:** After dropping a file into CleanDrop's always-on-top Drop Zone (or opening the Diff view), drag the **"Drag to Website"** tile straight onto Chrome/Edge/Discord/GitHub upload boxes, or click **Copy File** and press `Ctrl+V`.

### 3. Pre-Paste Image & File Guard + Watermark Heuristics
Protects both **raw copied images** (e.g., "Copy Image" from a browser or snipping tool) and **copied image/PDF files from File Explorer** (`Ctrl+C` on `.jpg`, `.png`, `.pdf`, etc. — automatically skipping files already inside `cleaned\` to avoid loops):
* **Default (`Warn & Ask`):** Pops a non-blocking card showing filename/thumbnail, metadata tag count (EXIF/GPS, PNG AI chunks, PDF `/Info` & XMP), and watermark signals with **[Sanitize Now]**, **[Inspect]**, or **[Keep]**.
  * **Clipboard-only ephemeral staging:** Clicking **Sanitize Now** on Explorer-copied file(s) writes the sanitized copy into `%TEMP%\CleanDrop\clip\` and replaces the clipboard with it so `Ctrl+V` pastes clean immediately — **never modifying originals and never creating files in your folder**. Already-clean files are skipped automatically, and staged temp files are auto-deleted as soon as the clipboard expires or changes.
* **Optional (`Auto-Sanitize`):** Automatically cleans copied images and supported Explorer files in the background before pasting (alerting via tray balloon if watermark risk is Medium/High).
* **Watermark Detection Layers:**
  * **Provenance / Metadata (High):** C2PA/JUMBF headers, AI generator tags (`parameters`, `workflow`, Stable Diffusion, ComfyUI, Midjourney, DALL-E, Firefly, SynthID), EXIF GPS/Copyright.
  * **LSB Statistical Anomaly (Medium):** Detects suspiciously uniform bit-0 randomness in smooth image patches.
  * **Periodic Tiled Pattern (Medium):** High-pass residual autocorrelation for repeating grid/tiled watermarks.
  * **Corner Overlay Candidate (Low):** Edge-density spike check in bottom corners.
  * *Limitation:* Proprietary cryptographic/neural watermarks (such as SynthID) cannot be reliably detected without their private detector; CleanDrop reports concrete confidence levels and detected signals.

### 4. Dark & Light Mode + Explorer Right-Click Menu
* **Live Dark / Light Theme:** Starts in **Dark Mode** (`DarkMode = true`). Switch between Dark and Light themes live from the **Tray menu**, the **Drop Zone top-bar button**, or **Settings** — updates all open windows and menus immediately and saves to `config.json`.
* **Explorer Right-Click Menu (Optional Toggle):** Enable **Explorer Right-Click Menu** in the tray or Settings (per-user `HKCU`, no admin required) to register a **`CleanDrop ▸`** submenu on supported file types with 4 actions:
  1. **Clean Metadata Only (Replace File)**
  2. **Clean Metadata Only (Save to `cleaned\`)**
  3. **Clean Stealth (Anti-Fingerprint)**
  4. **Open in CleanDrop (Choose & Inspect)...**

*(On Windows 11, per-user classic shell menus appear under **Show more options** / `Shift+Right-click`.)*

---

## Build & Run

Requires Windows with .NET Framework 4.x (built into Windows 10/11). No Visual Studio or .NET SDK installation is needed — `build.ps1` compiles with Windows' built-in C# 5 compiler (`csc.exe`):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\CleanDrop.exe
```

## Verification Tests

Run the automated end-to-end test suite (builds `CleanDrop.exe`, generates synthetic EXIF/GPS/watermark JPEG, AI-chunk PNG, and XMP/`/Info` PDF fixtures, and verifies Before/After inspection, stealth corner integrity, PDF `xref` preservation, and `ConfigStore`/`AuditLogger`):

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\verify_cleandrop.ps1
```

---

## Repository Structure

```text
CleanDrop/
├── build.ps1                          # Zero-dependency build script (uses Windows csc.exe)
├── .gitignore                         # Ignores CleanDrop.exe, config.json, cleandrop.log, etc.
├── README.md
├── src/
│   ├── Program.cs                     # Single-instance entry point & CLI/IPC dispatch
│   ├── Clipboard/
│   │   ├── ClipboardMonitor.cs        # Win32 WM_CLIPBOARDUPDATE listener
│   │   ├── ExpiryController.cs        # Timeout & post-paste clipboard expiration state machine
│   │   └── PasteHook.cs               # Low-level paste chord detector (Ctrl+V / Shift+Insert)
│   ├── Config/
│   │   ├── AppConfig.cs               # DataContract config model & defaults
│   │   ├── AuditLogger.cs             # Rotating local audit log (never logs clipboard text)
│   │   ├── ConfigStore.cs             # Atomic config.json + config.json.bak persistence
│   │   ├── ContextMenuManager.cs      # Per-user HKCU Explorer 4-item submenu registration
│   │   └── StartupManager.cs          # Per-user HKCU Run startup registration
│   ├── Sanitizer/
│   │   ├── ImageSanitizer.cs          # Metadata stripping & Stealth anti-fingerprint pipeline
│   │   ├── MetadataInspector.cs       # EXIF/XMP/IPTC/PNG-chunk/PDF metadata inspector
│   │   ├── PdfSanitizer.cs            # PDF /Info & XMP stripper preserving xref offsets
│   │   └── WatermarkDetector.cs       # Provenance, LSB, tiled & corner watermark heuristics
│   └── UI/
│       ├── DiffForm.cs                # Before/After diff & Drag-to-Website dialog
│       ├── DropZoneForm.cs            # Always-on-top drag-and-drop window
│       ├── PasteWarningForm.cs        # Pre-paste guard notification card
│       ├── SettingsForm.cs            # Multi-tab settings dialog
│       ├── TrayApp.cs                 # Tray icon, menu, IPC server & clipboard staging
│       └── UiTheme.cs                 # Live Dark / Light theme engine
└── tests/
    └── verify_cleandrop.ps1           # Automated build & end-to-end verification suite
```

*Runtime files (`config.json`, `config.json.bak`, `cleandrop.log`) and build output (`CleanDrop.exe`) are generated locally and excluded via `.gitignore`.*
