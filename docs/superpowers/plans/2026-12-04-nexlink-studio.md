# NexLink Studio Implementation Plan

**Goal:** Build **NexLink Studio**, a zero-dependency, bidirectional Phone ↔ Laptop Screen & Control Hub for Windows with a native C# (.NET Framework 4.8) host, a Laptop Studio Dashboard, and a cross-platform Mobile Web/PWA client (iOS & Android) plus optional native Android ADB/scrcpy bridge.

**Architecture:**
- **Native Windows Host (`NexLink.exe`)**: Compiled via built-in .NET Framework 4.8 `csc.exe` (C# 5 syntax). Uses `TcpListener` (no admin rights required) serving HTTP static assets, REST endpoints, and a custom RFC 6455 WebSocket server supporting text JSON control messages and binary JPEG/media frames, plus optional TLS (`SslStream`) with self-signed certificate support.
- **Native Engines**:
  - `ScreenStreamer`: Multi-monitor GDI `BitBlt` screen capture with cursor rendering, adaptive scale/quality/FPS, and frame-change skip.
  - `InputInjector`: Win32 `SendInput` for absolute touch-to-mouse, relative trackpad deltas, multi-button clicks, scroll wheels, Unicode typing, and system/media hotkeys.
  - `ClipboardBridge`: Thread-safe STA clipboard read/write and change polling.
  - `FileTransferManager`: Safe path-validated 2-way file hub (`ReceivedFiles/` & `SharedFiles/`).
  - `AdbBridge`: Auto-detects `adb.exe` / `scrcpy.exe`, lists connected Android devices, enables ADB over Wi-Fi, and launches scrcpy mirroring.
  - `TrayApp`: Windows system tray icon and Edge `--app` dashboard launcher.
- **Frontend (`web/`)**:
  - `desktop.html/css/js`: Laptop Studio Dashboard with offline QR code pairing, network adapter selector, PIN security, live Phone Mirror/Camera stage, telemetry (FPS/RTT/bandwidth), device roster, clipboard sync, file dropzone, Stream Deck editor, and ADB bridge panel.
  - `mobile.html/css/js` + `manifest.json`: Responsive PWA with 6 modes (Laptop Screen Remote, Precision Trackpad + Keyboard, Neon Stream Deck, Phone -> Laptop Camera/Screen Mirror, AirDrop File Hub, Universal Clipboard), floating collapsible HUD, and PIN pairing.

**Global Constraints:**
- C# 5 compatible syntax only (`.NET Framework 4.8 csc.exe`).
- Zero external runtime/build dependencies required for core app (works out of the box on Windows).
- Path traversal protection on all file endpoints and PIN verification on control WebSocket/REST endpoints.
- Automated test suite (`NexLink.Tests.exe`) + live HTTP/WebSocket E2E verification.

## Milestones
1. Core protocol, HTTP/WebSocket server, ScreenStreamer, InputInjector, ClipboardBridge, FileTransferManager, AdbBridge, CertHelper, TrayApp, Program entry.
2. Offline QR generator (`shared/qrcode.js`), Laptop Studio Dashboard (`desktop.*`), Phone PWA (`mobile.*`, `manifest.json`).
3. Build scripts (`build.ps1`, `build.bat`, `start.bat`), `README.md`, automated test suite (`tests/NexLink.Tests.cs`), and full E2E verification.
