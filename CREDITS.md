# Open-Source Credits, Attribution & Component Verification Matrix

**[🇺🇸 English](./README.md) · [🇧🇷 Português (Brasil)](./README.pt-BR.md) · [🇷🇺 Русский](./README.ru.md)**

---

## 1. Open-Source Projects & Upstream Attribution

DroidDeck stands on the shoulders of extraordinary open-source projects and official platform tools. Every external project integrated or bundled is explicitly credited below:

| Project / Component | Author / Maintainer | License | How DroidDeck Uses It | Attribution Marked |
| :--- | :--- | :--- | :--- | :---: |
| **[scrcpy](https://github.com/Genymobile/scrcpy)** | [Genymobile](https://github.com/Genymobile) / Romain Vimont | **Apache-2.0** | Embedded low-latency 60–120 FPS Android screen mirroring, MP4 recording, and native keyboard/mouse input (`EmbeddedScrcpyHost.cs`). Original `LICENSE.txt` preserved inside the `scrcpy/` bundle. | ✅ Marked & Preserved |
| **[llama.cpp](https://github.com/ggml-org/llama.cpp)** | [ggml-org](https://github.com/ggml-org) & Contributors | **MIT** | Official Android ARM64 `llama-server` binary downloaded on-demand (`DeviceAiService.cs`) to execute local GGUF language models directly on Android hardware. | ✅ Marked |
| **[Android SDK Platform-Tools (`adb` / `fastboot`)](https://developer.android.com/tools/releases/platform-tools)** | Google / AOSP | **Apache-2.0 / Android SDK License** | Core USB/Wi-Fi communication, hardware diagnostics, bench score 0–100, app/file management, security cleanup, and official Fastboot operations. | ✅ Marked |
| **[libimobiledevice](https://github.com/libimobiledevice/libimobiledevice)** | libimobiledevice Team | **LGPL-2.1+** | Optional native iOS device detection, trust/pairing diagnostics, backup, and restore workflow (`IosService.cs`). | ✅ Marked |
| **[IPSW.me API](https://ipsw.me/)** | IPSW Downloads / Callum Jones | **Public API** | Official Apple-signed IPSW firmware catalog lookup and verified SHA-1 download (`IpswService.cs`). | ✅ Marked |
| **[Android Enterprise `DevicePolicyManager`](https://developer.android.com/work/dpc/dedicated-devices)** | Google Android Open Source Project | **Apache-2.0** | Real `DeviceAdminReceiver` + `LockTask` Kiosk mode + official `clearDeviceOwnerApp()` payoff release inside `DroidDeck-Android.apk`. | ✅ Marked |
| **[Inno Setup 6](https://jrsoftware.org/isinfo.php)** | Jordan Russell & Martijn Laan | **Inno Setup License** | Clean Windows installer (`installer/DroidDeck.iss`) with automatic lock-free process shutdown and silent self-updates. | ✅ Marked |
| **[.NET 10](https://github.com/dotnet/runtime) & [Microsoft Edge WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)** | Microsoft & .NET Foundation | **MIT / WebView2 License** | Lightweight native Windows/Linux runtime and modern Liquid Glass web UI host. | ✅ Marked |

---

## 2. Full Project Verification Matrix (Created · Credited · Tested · Status)

Every module in this repository has been audited for real execution (no fake stubs) and tracked below:

| Module / File | Created | Upstream Credited | Live Tested | Audit Status | Notes |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **Core ADB & Telemetry** (`AdbService.cs`) | ✅ | ✅ Google ADB | ✅ Tested on Galaxy S20 & Android 15 Emulator | **REAL** | USB + Wi-Fi ADB, live battery/temp/RAM/storage. |
| **Embedded Scrcpy + Click Focus** (`EmbeddedScrcpyHost.cs` + `PhoneKeyboardBridgeService.cs`) | ✅ | ✅ Genymobile/scrcpy | ✅ Live tested on Galaxy S20 | **REAL** | Click mirror → Android types; click PC → PC types instantly. |
| **Bench Test & 3uTools-Style Score 0–100** (`BenchTestService.cs`) | ✅ | ✅ Google ADB | ✅ Live tested on Galaxy S20 (`1440x3200`, Knox `0x0`, `1440` cycles) | **REAL** | 9 real hardware checks + vibration pulse + printable HTML report. |
| **On-Device Local AI** (`DeviceAiService.cs`) | ✅ | ✅ ggml-org/llama.cpp | ✅ Live tested on Galaxy S20 (`qwen2.5-3b`, `35s` load, real chat reply) | **REAL** | 1-click official Android ARM64 `llama-server` auto-install. |
| **1-Click Virus & Threat Cleaner** (`SecurityCleanerService.cs`) | ✅ | ✅ ADB + Windows Defender | ✅ Compiled & verified | **REAL (On-Demand)** | ADB heuristic cleaner + Play Protect + native `MpCmdRun.exe`. |
| **Real Enterprise MDM Tab** (`FinanceLockBetaService.cs` + `LockOverlayActivity.java`) | ✅ | ✅ Android Enterprise | ✅ APK 2.9.0 built & signed (v2+v3), manifest verified | **REAL (Prereq)** | Requires freshly reset Android without accounts for `set-device-owner`. |
| **Direct USB Drivers Manager** (`DriverService.cs` + `ui/device-database.json`) | ✅ | ✅ Google / Samsung / Apple / Zadig | ✅ Compiled & verified | **REAL** | Direct downloads & `pnputil`/WinGet install without redirects. |
| **iOS & IPSW.me Integration** (`IosService.cs` + `IpswService.cs`) | ✅ | ✅ libimobiledevice + ipsw.me | ✅ Live tested on iPhone 12 (`iPhone13,2`, 20 versions loaded) | **REAL (Prereq)** | Requires Apple Mobile Device Support / `libimobiledevice` binaries. |
| **Kernels & Fastboot** (`KernelService.cs`) | ✅ | ✅ Google Fastboot | ✅ Compiled & verified | **REAL** | Safe partition allow-list (`boot`, `init_boot`, `vendor_boot`, `dtbo`, `vbmeta`). |
| **SHA-256 Verified Backups** (`BackupService.cs`) | ✅ | ✅ ADB + optional rclone | ✅ Compiled & verified | **REAL** | Per-file SHA-256 manifest verification. |
| **Silent Auto-Updater & CI/CD** (`UpdateService.cs` + `.github/workflows/auto-release.yml`) | ✅ | ✅ GitHub Releases + Inno Setup | ✅ Live tested (`ExitCode=0`, 3× green CI runs) | **REAL** | Defaults to `rd777unlock/droiddeck` releases. |
| **MCP Server & Named Pipe Bridge** (`mcp/Program.cs` + `McpBridgeServer.cs`) | ✅ | ✅ Model Context Protocol | ✅ Live tested (`appVersion: 2.9.0`, UTF-8 verified) | **REAL** | Windows & Linux single-file MCP server. |
| **Android Companion APK 2.9.0** (`android/DroidDeckAndroid/`) | ✅ | ✅ Android SDK | ✅ Built, signed v2+v3 (`95 KB`), bundled in Setup | **REAL** | Includes `DroidDeckDeviceAdminReceiver` + `LockOverlayActivity`. |
| **Linux x64 Client** (`linux/`) | ✅ | ✅ .NET 10 | ✅ Compiled in local build & GitHub Actions | **REAL** | Packaged as `DroidDeck-Linux-2.9.0-x64.tar.gz`. |
| **iOS SwiftUI Companion** (`ios/DroidDeckIOS/` + `build-ios.yml`) | ✅ | ✅ Apple SwiftUI + XcodeGen | 🔄 CI fixed in this commit (`CompanionNetworkService.swift`) | **BETA** | Compiles unsigned `.ipa` via GitHub Actions (`macos-15`). |
| **Local Guides Board** (`ui/community.js`) | ✅ | — | ✅ Verified | **LOCAL ONLY** | Transparently labeled as Local Guides (`localStorage`, no external server). |
