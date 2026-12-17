# Plano Mestre — DroidDeck 2.7.0 (Multiplataforma, Persistente, Kernels, Flash Odin & Ultra-Leve)

## 1. Visão Geral da Versão 2.7.0
O **DroidDeck 2.7.0** evolui para uma suíte multiplataforma leve (otimizada inclusive para PCs antigos DDR2/DDR3 sem placa de vídeo dedicada), com foco em **estabilidade persistente**, **auditoria periódica automática**, **gerenciamento completo de Android e iPhone**, **Kernels Personalizados / Bootloader / Root oficial**, **Flash de Software estilo Odin com seletor de fabricantes** e **Emulador Android integrado**.

---

## 2. Entregas Multiplataforma

| Plataforma | Pacote / Projeto | Stack | Status |
|---|---|---|---|
| **Windows (x64)** | `DroidDeck-Setup-2.7.0.exe` + `DeviceHub.exe` + `DroidDeck.Mcp.exe` | .NET 10 WinForms + WebView2 + scrcpy + ADB/Fastboot + libimobiledevice | Compilado e empacotado |
| **Linux (x64)** | `DroidDeck-Linux-2.7.0-x64.tar.gz` (`DroidDeck.Linux` + `DroidDeck.Mcp` + `install-linux.sh`) | .NET 10 nativo `linux-x64` self-contained + UI Liquid Glass embarcada | Compilado nativamente para Linux |
| **Android (APK)** | `DroidDeck-Android-2.7.0.apk` (`android/DroidDeckAndroid/`) | Android SDK 33 (Java + Material leve + Foreground Service + Discovery LAN) | Compilado, assinado e testado no emulador |
| **iOS (Beta / Projeto)** | `ios/DroidDeckIOS/` + `DroidDeck-iOS-Beta-2.7.0.zip` | SwiftUI nativo (Liquid Glass), `Network.framework`, `api.ipsw.me`, XcodeGen + GitHub Actions macOS CI | Projeto completo pronto para Xcode/macOS |

---

## 3. Novos Módulos da Versão 2.7.0

### 3.1 Modo Persistente e Auditoria Periódica (60s)
- **Watchdog contínuo (`MainForm.cs`):** executa auditoria de saúde automática a cada 60 segundos (e sob demanda no botão **Auditar agora**).
- Verifica **ADB**, **Fastboot**, **libimobiledevice/iOS** e a **ponte Named Pipe MCP (`DroidDeck_McpBridge`)** — reiniciando a ponte MCP automaticamente caso pare de responder.
- Mantém o aplicativo na bandeja do sistema com reconexão automática de dispositivos USB/Wi-Fi e inicia junto com o Windows quando habilitado.

### 3.2 Aba "Kernels & Root" (Oficial e Autorizado pelo Dono)
- **Diagnóstico de Kernel e Bootloader:** lê `uname -r`, arquitetura, tag GKI (`android12/13/14/15`), slot A/B (`ro.boot.slot_suffix`), estado do Verified Boot, status `locked/unlocked` e detecção de Magisk / KernelSU.
- **Desbloqueio Oficial de Bootloader (`fastboot`):** consulta `oem get_unlock_data` (Motorola), exibe política oficial por fabricante e executa `fastboot flashing unlock` / `fastboot oem unlock` **somente com Desbloqueio de OEM ativado e confirmação física do dono na tela** (sem exploits ou burlas).
- **Root Oficial por Patch (Magisk / KernelSU):** detecta automaticamente partição recomendada (`init_boot` no Android 13+ GKI vs `boot` em versões anteriores), puxa a imagem `*patched*.img` direto de `/sdcard/Download` para o PC e permite **teste seguro sem gravar (`fastboot boot`)** ou flash confirmado.
- **Instalação de Kernels Personalizados:** suporta imagens `.img` (`boot`, `init_boot`, `vendor_boot`, `dtbo`, `vbmeta` no Modo Pro) e pacotes **AnyKernel3 `.zip` via ADB Sideload** no Recovery, além de troca de slot A/B no Modo Pro.
- *Limite de segurança transparente:* rotinas de jailbreak/exploits de iPhone (ex.: iRa1n/checkm8) **não** são incluídas; para iPhone o app utiliza apenas fluxos oficiais da Apple (`idevicepair`, `api.ipsw.me` + `idevicerestore`, `afcclient`, `idevicebackup2`, `ipatool` 2FA).

### 3.3 Aba "Flash Android (Estilo Odin)" com Logos dos Fabricantes
- **Seletor visual com logomarcas (SVG leve):**
  - **Samsung:** Download Mode via `odin4`/`heimdall` com slots **BL, AP, CP, CSC, USERDATA** (`.tar` / `.tar.md5`).
  - **Xiaomi / Redmi / POCO:** Fastboot / pacotes oficiais `.img` e `.zip`.
  - **Motorola:** Fastboot oficial / Rescue `.img` e `.zip`.
  - **Apple iPhone:** redirecionamento direto para o **Smart Flash IPSW.me** oficial com todas as versões assinadas pela Apple.
  - **Google Pixel / OnePlus / Outros:** `fastboot update` / flash por partição.
- Painel superior **ID:COM / Porta USB**, caixa de resultado (**IDLE / FLASHING / PASS / FAIL**), barra de progresso, opções **Auto Reboot** e **F. Reset Time**, e log ao vivo.

### 3.4 Emulador Android Virtual Integrado (Modo Leve)
- Card dedicado em **Sistema** que lista automaticamente os AVDs locais (ex.: `Small_Phone`) e inicia o emulador com **ADB v41 unificado** (`WorkingDirectory = platform-tools`, evitando conflito com `D:\Windows\adb.exe` v40).
- **Modo Ultra-Leve ativado por padrão:** `-no-audio -no-boot-anim -no-snapshot-save -gpu swiftshader_indirect -memory 1024 -cores 2`, conectando-se ao DroidDeck exatamente como um aparelho físico USB (com espelhamento `scrcpy` integrado).

### 3.5 Auditoria de Leveza (PCs DDR2/DDR3 sem GPU)
- Novo toggle **Modo Ultra-Leve (0% GPU)** que remove `backdrop-filter: blur(...)` em tempo real para máxima fluidez em computadores modestos.
- Guided Coach 100% heurístico em JS (< 1 MB RAM, 0% GPU).
- Logos de fabricantes e ícones de aparelhos renderizados em SVG vetorial leve (< 15 KB no total).

---

## 4. Fluxo de Distribuição (GitHub e Google Drive)
Todos os artefatos finais são consolidados em `Downloads\DroidDeck-2.7.0-Releases\`:
1. `DroidDeck-Setup-2.7.0.exe` (Windows x64)
2. `DroidDeck-Linux-2.7.0-x64.tar.gz` (Linux x64)
3. `DroidDeck-Android-2.7.0.apk` (Android APK assinado)
4. `DroidDeck-iOS-Beta-2.7.0.zip` (Projeto SwiftUI iOS Beta + CI macOS)
5. `PLANO-DROIDDECK-2.7.md` (Esta documentação)
