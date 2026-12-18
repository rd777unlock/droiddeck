# Arquitetura & Destrinchamento Completo do Código — DroidDeck 2.9.0

Este documento mapeia **100% dos módulos e arquivos-fonte** do DroidDeck, explicando a responsabilidade técnica de cada peça para facilitar leitura, manutenção e contribuição no GitHub.

---

## 1. Camada Desktop Windows — Núcleo & Serviços C# (`.NET 10`)

| Arquivo | Responsabilidade Principal |
|---|---|
| `DeviceHub.csproj` | Definição do projeto Windows (`net10.0-windows`, WinForms + WebView2), embute recursos e empacota a pasta `ui/`. |
| `Program.cs` | Ponto de entrada da aplicação; trata argumento `--minimized`, instância única e inicialização silenciosa. |
| `MainForm.cs` | Controlador central: hospeda o WebView2, despacha ações JSON entre a interface (`ui/app.js`) e os serviços C#, gerencia bandeja do sistema (tray) e responde à ponte MCP. |
| `Models.cs` | DTOs e estruturas tipadas compartilhadas (estado do aparelho, telemetria, backups, apps, tarefas e contratos). |
| `AdbService.cs` | Comunicação ADB (USB e Wi-Fi), descoberta multi-dispositivo, telemetria em tempo real, gestão de apps/arquivos e comandos shell seguros. |
| `IosService.cs` | Detecção e diagnóstico de iPhone/iPad via Apple Mobile Device / libimobiledevice, verificação de pareamento/trust e ações de manutenção iOS. |
| `IpswService.cs` | Consulta oficial à API `ipsw.me`, catálogo completo de modelos/versões de iPhone e download verificado de firmware IPSW com progresso. |
| `KernelService.cs` | Operações de Fastboot, verificação de bootloader, suporte a flash de kernels/imagens e restauração multi-fabricante (Samsung, Motorola, Xiaomi, Pixel). |
| `DriverService.cs` | Gerenciador direto de drivers USB (sem redirect): instala Google USB (`pnputil`), Platform-Tools, Samsung USB, Apple Mobile Device e WinUSB. |
| `SecurityCleanerService.cs` | Módulo **Limpar Vírus & Ameaças (1 Clique)**: varre adware/limpadores falsos via ADB sem root, remove APKs suspeitos em Downloads, reativa Google Play Protect, limpa caches temporários e aciona varredura de pasta no PC via Windows Defender (`MpCmdRun.exe`). |
| `BenchTestService.cs` | Módulo **Teste Automatizado de Bancada & Pontuação (0–100 · Estilo 3uTools)**: executa 9 verificações reais de hardware (ciclos/saúde de bateria, display/painel OEM, Knox `0x0`/Verified Boot, touch, sensores HAL, câmeras Camera2, áudio, rede e memória), pulso físico de vibração e laudo HTML imprimível. |
| `FinanceLockBetaService.cs` | Módulo **Vendas Parceladas & Bloqueio Real MDM (Beta)**: armazena contratos locais, valida prontidão Android Enterprise, instala o APK acompanhante, provisiona `Device Owner` (`dpm set-device-owner`), aplica/remove Kiosk real e libera o vínculo na quitação (`clearDeviceOwnerApp`). |
| `EmbeddedScrcpyHost.cs` | Integra o `scrcpy` diretamente dentro da janela WinForms com controle de FPS, bitrate, gravação MP4, desligamento de tela física e janela destacável. |
| `PhoneKeyboardBridgeService.cs` | Sincronização de teclado PC → Android e área de transferência bidirecional. |
| `PhoneHarnessService.cs` | Automação estruturada de interface Android (leitura de árvore UI, cliques, digitação, screenshots) e integração com emuladores virtuais. |
| `BackupService.cs` | Backup e restauração de dados do aparelho com geração e validação de manifesto `SHA-256`. |
| `DeviceAiService.cs` | Orquestração de IA local (modelos GGUF / `llama-server` no smartphone com streaming no PC). |
| `UpdateService.cs` | Verificador automático de novas versões/releases em segundo plano e aplicação limpa de atualizações. |
| `McpBridgeServer.cs` | Servidor Named Pipe local (`DroidDeck_McpBridge`, `CurrentUserOnly`) que conecta `DroidDeck.Mcp.exe` ao estado vivo do app. |

---

## 2. Interface Gráfica WebView2 (`ui/`) — Estilo Liquid Glass

| Arquivo | Responsabilidade Principal |
|---|---|
| `ui/index.html` | Estrutura completa da interface com navegação híbrida (abas verticais + sub-abas horizontais), modo Normal vs. Modo Pro, cards de Saúde/Vírus, Flash, Kernels, Drivers, Contas/Perfil, Comunidade e Vendas MDM Beta. |
| `ui/styles.css` | Design system **Liquid Glass** (transparências refinadas, modo ultra-leve sem GPU, modo compacto e contraste acessível). |
| `ui/app.js` | Estado do front-end, comunicação `chrome.webview.postMessage`, renderização da telemetria ao vivo, gráfico SVG de bateria/temperatura e handlers de todas as telas. |
| `ui/command-palette.js` | Paleta de Comandos Spotlight (`Ctrl+K`) com busca natural em português e 3 rotinas multi-passo de 1 clique. |
| `ui/tooltips.js` | Sistema de tooltips descritivos inteligentes cobrindo 100% dos botões e controles do aplicativo. |
| `ui/community.js` | Mural da Comunidade & Ajuda Mútua com categorias, votos "Ajudou", aplicação direta de soluções e moderador automático de privacidade. |
| `ui/debloat-intel.js` | Assistente gratuito de classificação segura de pacotes Android (`Seguro limpar`, `Sistema`, `Essencial`). |
| `ui/device-database.json` | Base ultraleve de fabricantes, modelos, chipsets e modos carregada sob demanda (0 KB na inicialização). |
| `ui/device-icons.js` | Biblioteca de ícones vetoriais e logotipos exclusivos de fabricantes (Apple, Samsung, Motorola, Xiaomi, Google etc.). |
| `ui/guided-coach.js` | Assistente guiado passo a passo para fluxos sensíveis (pareamento, recuperação, backups e MDM). |
| `ui/assets/` | Render de estúdio (`device-studio.png`) e 11 ícones exclusivos da barra lateral (`icons/icon-*.png`). |

---

## 3. Servidor MCP Standalone (`mcp/`)

| Arquivo | Responsabilidade Principal |
|---|---|
| `mcp/DroidDeck.Mcp.csproj` | Projeto .NET 10 single-file compilável para Windows (`win-x64`) e Linux (`linux-x64`). |
| `mcp/Program.cs` | Implementação do protocolo MCP over `stdio` (enquadramento UTF-8 seguro sem BOM), expondo ferramentas de controle Android/iOS, diagnóstico, harness, backup e ponte com o desktop. |

---

## 4. Aplicativo Acompanhante Android Nativo (`android/DroidDeckAndroid/`)

| Arquivo | Responsabilidade Principal |
|---|---|
| `AndroidManifest.xml` | Manifesto v2.9.0 (`versionCode=290`, pacote `com.droiddeck.companion`) registrando serviço persistente, `LockOverlayActivity` (`lockTaskMode="if_whitelisted"`) e `DroidDeckDeviceAdminReceiver` (`BIND_DEVICE_ADMIN`). |
| `java/.../MainActivity.java` | Interface nativa do acompanhante Android (status de conexão, ponte Wi-Fi/USB e informações do dispositivo). |
| `java/.../PersistentBridgeService.java` | Serviço em primeiro plano de baixa memória que mantém a ponte e reconexão estáveis. |
| `java/.../DroidDeckDeviceAdminReceiver.java` | Receiver oficial `DeviceAdminReceiver` habilitando Android Enterprise Device Owner real. |
| `java/.../LockOverlayActivity.java` | Tela contratual real de modo Kiosk (`setLockTaskPackages` + `startLockTask`), exibindo loja, parcelas, botão de suporte e emergência 190, além de `ACTION_UNLOCK` e `ACTION_CLEAR_OWNER` (`clearDeviceOwnerApp`). |
| `res/xml/device_admin_receiver.xml` | Políticas declaradas de administrador de dispositivo (`force-lock`, `disable-keyguard-features`). |
| `res/layout/activity_main.xml` & `res/drawable/*` | Layout Liquid Glass leve nativo sem bibliotecas pesadas (APK final ~95 KB). |

---

## 5. Multiplataforma — Linux (`linux/`) e iOS (`ios/DroidDeckIOS/`)

| Arquivo | Responsabilidade Principal |
|---|---|
| `linux/DroidDeck.Linux.csproj` & `linux/Program.cs` | Servidor/host leve multiplataforma em .NET 10 para Linux x64 servindo a interface `ui/` e integrando ADB/MCP. |
| `linux/install-linux.sh` | Script de instalação local no Linux (`~/.local/bin` + atalho `.desktop`). |
| `ios/DroidDeckIOS/project.yml` & `Sources/*.swift` | Projeto SwiftUI nativo iOS (`DroidDeckApp`, `DeviceDashboardView`, `IpswCheckerView`, `PcBridgeView`, `CompanionNetworkService`). |
| `.github/workflows/build-ios.yml` & `auto-release.yml` | Pipelines GitHub Actions: compilação iOS (`macos-15`) + CI/CD automático Windows/Linux, checagem sintática JS (`node --check`) e auditoria de segredos. |
| `README.md`, `README.pt-BR.md`, `README.ru.md` & `CREDITS.md` | Documentação trilíngue oficial (Inglês principal, Português BR e Russo), atribuições open-source (`Genymobile/scrcpy`, `llama.cpp`, `libimobiledevice`, `ipsw.me`) e matriz de verificação. |

---

## 6. Empacotamento, Build Inteligente & Publicação (`installer/`, `scripts/`)

| Arquivo | Responsabilidade Principal |
|---|---|
| `installer/DroidDeck.iss` | Script Inno Setup 6: encerra processos travados (`DroidDeck.exe`, `adb.exe`, `scrcpy.exe`, `DroidDeck.Mcp.exe`) antes da instalação/remoção e embute o `DroidDeck-Android.apk`. |
| `scripts/smart-build.ps1` | Build incremental por hash SHA-256 de cada módulo (`windows`, `mcp`, `linux`, `android`, `ios`) para evitar recompilações desnecessárias. |
| `scripts/publish-github.ps1` | Automação oficial de publicação no GitHub usando `git` + `gh` CLI (autenticação oficial via navegador, push da branch `main` e criação da Release `v2.9.0`). |

---

## 7. Fluxo de Comunicação Interno

```mermaid
flowchart LR
    UI["Interface Liquid Glass (ui/index.html + app.js)"] <-->|WebView2 postMessage| MF["MainForm.cs (Orquestrador)"]
    MF --> ADB["AdbService / SecurityCleaner / FinanceLock / Kernel / Driver"]
    MF --> IOS["IosService / IpswService"]
    MF --> SCR["EmbeddedScrcpyHost / PhoneHarness"]
    MF <-->|Named Pipe DroidDeck_McpBridge| MCP["DroidDeck.Mcp (stdio MCP)"]
    ADB <-->|USB / Wi-Fi / Device Owner| APK["DroidDeck-Android.apk (com.droiddeck.companion)"]
```
