<div align="center">

![DroidDeck 2.9 — Universal Android & iOS Hub](docs/assets/hero-banner.jpg)

# DroidDeck 2.9.0

**Lightweight Universal Suite for Android & iOS Diagnostics, Bench Scoring (0–100), Embedded Mirroring, 1-Click Security Cleanup, Multi-Brand Flashing, Real Android Enterprise MDM, On-Device AI & MCP Bridge.**

**🇺🇸 English** · [🇧🇷 Português (Brasil)](./README.pt-BR.md) · [🇷🇺 Русский](./README.ru.md)

[![Version](https://img.shields.io/badge/Version-2.9.0-22D3EE?style=for-the-badge)](./CHANGELOG.md)
[![Privacy](https://img.shields.io/badge/100%25%20Local-Zero%20Telemetry-10B981?style=for-the-badge)](#privacy-security--mdm-transparency)
[![Platforms](https://img.shields.io/badge/Windows%20%7C%20Linux%20%7C%20Android%20%7C%20iOS-6366F1?style=for-the-badge)](#cross-platform-ecosystem)
[![License MIT](https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge)](./LICENSE)

[Highlights (v2.9.0)](#highlights-v290) · [Auto-Update Program](#automatic-update-program) · [Credits & scrcpy](#open-source-credits--attribution) · [Verification Matrix](./CREDITS.md) · [Architecture](./ARCHITECTURE.md) · [Releases](https://github.com/rd777unlock/droiddeck/releases)

</div>

---

## Overview

![DroidDeck 2.9 Key Features](docs/assets/features-showcase.jpg)

**DroidDeck** is engineered for **minimal RAM/CPU usage with zero dedicated GPU required** (runs smoothly even on legacy DDR2/DDR3 workbench PCs), combining a refined **Liquid Glass** interface (Basic Mode + free Pro Mode) with real, audited tools for mobile repair technicians, developers, and power users.

---

## Highlights (v2.9.0)

| Module | What It Does | Status |
| :--- | :--- | :---: |
| **Bench Test & 3uTools-Style Score (0–100)** | Runs 9 real ADB hardware checks (battery cycles & health, display/OEM panel ID, Knox Warranty Bit `0x0`, Verified Boot, multitouch, HAL sensors, Camera2 HAL, audio, Wi-Fi/BT/SIM, storage/RAM) + vibration pulse test + printable HTML report. | ✅ Live Tested |
| **Embedded Mirroring (`scrcpy`) + Smart Click Focus** | 60–120 FPS mirroring powered by **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** with seamless click-based keyboard routing: click inside Android → types on Android; click anywhere on PC → instantly returns keyboard to PC. | ✅ Live Tested |
| **On-Device Local AI (`llama.cpp`)** | 1-click automatic download & install of official **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** Android ARM64 `llama-server` + GGUF models (Qwen 2.5 / Llama 3.2) running directly on phone hardware with live PC chat streaming. | ✅ Live Tested |
| **Dedicated MDM & Sales Tab (Beta)** | Real **Android Enterprise Device Owner** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` with `startLockTask()` transparent Kiosk) bundled in `DroidDeck-Android-2.9.0.apk`, including official payoff release (`clearDeviceOwnerApp`). | ✅ Verified APK |
| **1-Click Virus & Threat Cleaner (On-Demand)** | Rootless ADB scan for adware/fake cleaners, sideloaded apps, abusive Accessibility/Admin permissions, stray APKs in `/sdcard/Download`, Google Play Protect check, safe cache trim, plus on-demand PC folder scan via native Windows Defender. | ✅ Verified |
| **Spotlight Command Palette (`Ctrl+K`) + 3 Routines** | Instant search across all functions plus 3 one-click multi-step routines (*Full Bench Check-up*, *Instant USB/Driver Diagnostics*, *Ultra-Lite DDR2/DDR3 Mode*). | ✅ Verified |
| **Multi-Brand Flash, Kernels & Direct USB Drivers** | Organized flows for Samsung (Odin), Motorola, Xiaomi, Pixel, and Apple iPhone (official **[IPSW.me](https://ipsw.me/)** verified SHA-1 download), safe Fastboot/Kernel tools, and direct USB driver installs without browser redirects. | ✅ Verified |
| **Free Safe Bloatware Assistant & MCP Server** | Free Android package safety classifier (no paywall), live SVG battery/temp chart, SHA-256 verified backups, and standalone **`DroidDeck.Mcp`** server (stdio + Named Pipe). | ✅ Live Tested |

---

## Cross-Platform Ecosystem

![DroidDeck Cross-Platform Ecosystem](docs/assets/multiplatform-ecosystem.jpg)

| Platform | Package / Source | Highlights |
| :--- | :--- | :--- |
| **Windows 10/11 (x64)** | `DroidDeck-Setup-2.9.0.exe` / Portable ZIP | Full `.NET 10` + WebView2 Liquid Glass desktop app, `scrcpy`, ADB, iOS/IPSW, Bench Score 0–100, Virus Cleaner, Real MDM, Direct Drivers, MCP & bundled Android APK. |
| **Android (8.0 – 15+)** | `DroidDeck-Android-2.9.0.apk` *(95 KB, signed v2+v3)* | Lightweight persistent companion (`com.droiddeck.companion`) + real **Device Owner MDM** & Kiosk activity. |
| **Linux (x64)** | `DroidDeck-Linux-2.9.0-x64.tar.gz` | Native `.NET 10` host + full UI + `DroidDeck.Mcp` + `install-linux.sh`. |
| **iOS (SwiftUI Beta)** | `ios/DroidDeckIOS/` + `.github/workflows/build-ios.yml` | Native SwiftUI companion (device telemetry, IPSW checker, LAN bridge) built automatically via GitHub Actions (`macos-15`). |
| **MCP Server** | `DroidDeck.Mcp` *(Windows & Linux)* | UTF-8 stdio MCP server + local Named Pipe bridge (`DroidDeck_McpBridge`) for AI coding agents. |

---

## Automatic Update Program

DroidDeck includes an integrated **closed-loop automatic update system (`UpdateService.cs`)**:

1. **Default Official Feed:** Automatically checks `https://api.github.com/repos/rd777unlock/droiddeck/releases/latest` (or local release drops) on startup without blocking the UI.
2. **Lock-Free Silent Installation:** The Inno Setup installer (`installer/DroidDeck.iss`) cleanly terminates active locking processes (`DroidDeck.exe`, `DroidDeck.Mcp.exe`, `scrcpy.exe`, `adb.exe`) before upgrading — zero file-lock errors, keeping your local settings intact.
3. **Automated CI/CD Publishing:** Both `scripts/smart-build.ps1` (SHA-256 incremental cache) and `.github/workflows/auto-release.yml` automatically audit, build, and publish every new release.

---

## Open-Source Credits & Attribution

DroidDeck proudly integrates and credits the following open-source projects and official tools (see the complete table + live test matrix in **[CREDITS.md](./CREDITS.md)**):

- **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** *(Apache-2.0)* — Low-latency Android screen mirroring, video recording, and native input (`LICENSE.txt` preserved inside the `scrcpy/` bundle).
- **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** *(MIT)* — Official Android ARM64 `llama-server` engine for local on-device GGUF AI inference.
- **[Google Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools)** — Official `adb` and `fastboot` communication.
- **[libimobiledevice](https://github.com/libimobiledevice/libimobiledevice)** *(LGPL-2.1+)* & **[IPSW.me](https://ipsw.me/)** — iOS diagnostics and Apple-signed firmware catalog/verification.
- **[Android Enterprise DevicePolicyManager](https://developer.android.com/work/dpc/dedicated-devices)**, **[Inno Setup 6](https://jrsoftware.org/isinfo.php)**, and **[.NET 10 / WebView2](https://github.com/dotnet/runtime)**.

---

## Privacy, Security & MDM Transparency

- **100% Local · Zero Telemetry:** No user data, device serials, or personal telemetry ever leaves your machine.
- **Audited Clean Repository:** Automated checks block secrets, private keys, and personal credentials from entering Git.
- **MDM & Samsung Knox Transparency:** The **MDM & Sales (Beta)** tab uses official **Android Enterprise Device Owner** with explicit buyer consent, transparent store support + emergency (`190`) screen, and permanent release on payoff (`clearDeviceOwnerApp`). It works natively on freshly reset Android 8–15 devices without logged-in accounts. *Samsung Knox Guard / KME* requires an official corporate Samsung account and cannot be emulated by third-party software.
- **Strict Security Policy:** DroidDeck does **not** include FRP bypass, iCloud bypass, IMEI tampering, or unauthorized access-control circumvention tools.

---

## Build From Source

```powershell
# Smart incremental build (Windows, MCP, Linux, Android, iOS)
.\scripts\smart-build.ps1 -NoPublish

# Windows x64 single-file executable (.NET 10 SDK)
dotnet publish .\DeviceHub.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\publish-win

# Windows Installer (Inno Setup 6)
iscc .\installer\DroidDeck.iss
```

See **[ARCHITECTURE.md](./ARCHITECTURE.md)** for the full file-by-file technical map, **[CHANGELOG.md](./CHANGELOG.md)** for version history (`v2.5.0` → `v2.9.0`), and **[CREDITS.md](./CREDITS.md)** for complete attribution and test verification.

---

<div align="center">

Distributed under the **MIT License** — see [LICENSE](./LICENSE).

</div>
