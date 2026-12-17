<div align="center">

![DroidDeck 2.9 — Universal Android & iOS Hub](docs/assets/hero-banner.jpg)

# DroidDeck 2.9.0

**Suíte Universal Leve de Manutenção, Diagnóstico, Limpeza de Vírus, Flash Multi-Fabricante, MDM Real Android Enterprise, IA Local e Ponte MCP para Android & iOS.**

[![Versão](https://img.shields.io/badge/Vers%C3%A3o-2.9.0-22D3EE?style=for-the-badge)](./CHANGELOG.md)
[![Privacidade](https://img.shields.io/badge/100%25%20Local-Zero%20Telemetria-10B981?style=for-the-badge)](#-privacidade--segurança)
[![Plataformas](https://img.shields.io/badge/Windows%20%7C%20Linux%20%7C%20Android%20%7C%20iOS-6366F1?style=for-the-badge)](#-ecossistema-multiplataforma)
[![Licença MIT](https://img.shields.io/badge/Licen%C3%A7a-MIT-F59E0B?style=for-the-badge)](./LICENSE)

[Novidades 2.9.0](#-destaques-da-versão-290) · [Programa de Atualização](#-programa-de-atualização-automática) · [Histórico de Versões](#-resumo-de-versões) · [Arquitetura do Código](./ARCHITECTURE.md) · [Como Compilar](#-como-compilar) · [Downloads / Releases](../../releases)

</div>

---

## Visão Geral dos Recursos

![Recursos Principais do DroidDeck 2.9](docs/assets/features-showcase.jpg)

O **DroidDeck** foi projetado para rodar com **consumo mínimo de memória e 0% de GPU dedicada** (compatível até com PCs DDR2/DDR3), reunindo em uma interface moderna estilo **Liquid Glass** (com Modo Normal simplificado e **Modo Pro** avançado) tudo o que técnicos de bancada, desenvolvedores e usuários avançados precisam no dia a dia.

---

## Destaques da Versão 2.9.0

| Módulo | O que faz na prática |
|---|---|
| **Paleta Spotlight (`Ctrl+K`) + 3 Rotinas** | Busca instantânea em português para qualquer função e 3 automações de 1 clique (*Check-up Completo de Bancada*, *Diagnóstico de Conexão & Drivers* e *Modo Ultra-Leve DDR2/DDR3*). |
| **Limpar Vírus & Ameaças (1 Clique)** | Varredura ADB sob demanda **sem root**: remove adware/limpadores falsos, apaga `.apk` suspeitos em `/sdcard/Download`, audita permissões de Acessibilidade/Admin, reativa o **Google Play Protect**, limpa caches temporários e aciona o **Windows Defender (`MpCmdRun.exe`)** sob demanda em pastas do PC. |
| **Vendas Parceladas & Bloqueio Real MDM (`Beta`)** | **Android Enterprise Device Owner real** embutido no `DroidDeck-Android-2.9.0.apk` (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` com `startLockTask()` Kiosk transparente): *1. Verificar Prontidão → 2. Provisionar MDM Real → 3. Bloquear (Kiosk Real) → 4. Desbloquear → 5. Quitar & Liberar MDM (`clearDeviceOwnerApp`)*. |
| **Flash & Restauração Multi-Fabricante** | Fluxos dedicados com logotipos oficiais para **Samsung (Odin)**, **Motorola**, **Xiaomi**, **Google Pixel** e **Apple iPhone** (catálogo e download oficial direto via **`ipsw.me`** + restauração). |
| **Kernels & Fastboot** | Verificação de estado do bootloader, partições e ferramentas organizadas de manutenção com checagens de segurança. |
| **Drivers USB Diretos (Sem Redirect)** | Instala **Google USB Driver (`pnputil`)**, **Platform-Tools**, **Samsung USB**, **Apple Mobile Device Support** e **WinUSB** direto no app + base ultraleve de dispositivos (`ui/device-database.json`) carregada sob demanda. |
| **Limpeza Segura de Bloatware (100% Grátis)** | Classifica pacotes Android em `Seguro limpar`, `Sistema` e `Essencial` com explicação em português — sem paywall. |
| **Mural da Comunidade Moderado** | Soluções verificadas por categoria com botão *"Aplicar no App"*, votos *"Ajudou"* e filtro automático de privacidade. |
| **Scrcpy Embutido + Emulador + IA Local** | Espelhamento 60–120 FPS direto na janela, gravação MP4, emulador Android leve integrado, IA local GGUF no celular e servidor **MCP (`DroidDeck.Mcp`)** completo. |
| **Saúde & Laudo com Gráfico SVG + Tooltips 100%** | Curva ao vivo de bateria e temperatura em SVG puro (0% GPU), perfil da oficina nos laudos e dicas explicativas ao passar o mouse em cada botão. |

---

## Ecossistema Multiplataforma

![Ecossistema Multiplataforma DroidDeck](docs/assets/multiplatform-ecosystem.jpg)

| Plataforma | Pacote / Projeto | Recursos Principais |
|---|---|---|
| **Windows 10/11 (x64)** | `DroidDeck-Setup-2.9.0.exe` | App principal completo (.NET 10 + WebView2 Liquid Glass), Scrcpy, ADB, iOS/IPSW, Limpar Vírus, MDM Real, Drivers Diretos, MCP e APK acompanhante embutido. |
| **Android (8.0 – 15+)** | `DroidDeck-Android-2.9.0.apk` *(~95 KB, assinado v2+v3)* | Serviço persistente ultraleve (`com.droiddeck.companion`) + **Device Owner MDM real** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` Kiosk). |
| **Linux (x64)** | `DroidDeck-Linux-2.9.0-x64.tar.gz` | Host nativo .NET 10 + interface completa + `DroidDeck.Mcp` + script `install-linux.sh`. |
| **iOS (SwiftUI)** | `ios/DroidDeckIOS/` + `.github/workflows/build-ios.yml` | Aplicativo SwiftUI nativo com painel de telemetria, verificador IPSW e ponte PC, pronto para compilação macOS via GitHub Actions. |
| **Servidor MCP** | `DroidDeck.Mcp` *(Windows & Linux)* | Ponte stdio UTF-8 + Named Pipe (`DroidDeck_McpBridge`) para agentes de IA controlarem dispositivos, diagnósticos, harness e backups. |

---

## Programa de Atualização Automática

O DroidDeck conta com um **programa integrado de atualização contínua (`UpdateService.cs`)** pensado para eliminar reinstalações manuais:

1. **Verificação Silenciosa em Segundo Plano:** ao iniciar (ou sob demanda em **Sistema → Atualizações**), o aplicativo consulta as releases oficiais publicadas neste repositório GitHub sem travar a interface.
2. **Download Verificado & Aplicação Limpa:** ao detectar uma versão superior à instalada, o pacote é baixado de forma segura e o instalador **Inno Setup (`installer/DroidDeck.iss`)** encerra automaticamente processos que travam arquivos (`DroidDeck.exe`, `DroidDeck.Mcp.exe`, `scrcpy.exe`, `adb.exe`) antes de substituir os binários — garantindo atualização com **0 erros** e preservando seus perfis, configurações e histórico local.
3. **Atualização Simultânea do APK Embutido:** cada nova versão Windows já acompanha o `DroidDeck-Android.apk` atualizado na pasta de instalação (`%LocalAppData%\Programs\DroidDeck\DroidDeck-Android.apk`).
4. **Build Incremental para Contribuidores (`scripts/smart-build.ps1`):** calcula hash `SHA-256` por módulo (`windows`, `mcp`, `linux`, `android`, `ios`) e recompila apenas o que realmente foi alterado.

---

## Resumo de Versões

Consulte o histórico detalhado completo em [CHANGELOG.md](./CHANGELOG.md).

| Versão | Marco Principal | Destaques |
|---|---|---|
| **v2.9.0** *(Atual)* | Edição Criativa, Limpeza de Vírus & MDM Real | Limpar Vírus 1-Clique (ADB + Defender), Bloqueio Real MDM Android Enterprise no APK 2.9.0, Paleta `Ctrl+K`, Comunidade Moderada, Debloater gratuito, Drivers diretos sem redirect, Monitor SVG, Tooltips 100%, 0 dados pessoais. |
| **v2.8.0** | Multiplataforma, Kernels, Flash & Auto-Update | Abas verticais + horizontais com 11 ícones exclusivos, Flash multi-fabricante (Samsung/Motorola/Xiaomi/IPSW), aba Kernels, Auto-Update silencioso, builds Linux/Android/iOS e `smart-build.ps1`. |
| **v2.7.0** | Liquid Glass, Modo Pro & Emulador | Design Liquid Glass, diferenciação visual do Modo Pro, fluxo IPSW iPhone e emulador Android virtual integrado. |
| **v2.6.0** | iOS, Ponte MCP & Modo Sem GPU | Suporte inicial iOS, ponte MCP (`DroidDeck.Mcp`) e otimização extrema para máquinas sem placa de vídeo. |
| **v2.5.0** | Base Universal Android | Controle USB/Wi-Fi ADB, Scrcpy embutido, IA local GGUF no celular, gerenciador de apps/arquivos e backup SHA-256. |

---

## Privacidade, Segurança & Transparência MDM

- **100% Local · Zero Telemetria:** nenhuma informação do seu PC ou dos aparelhos dos clientes é enviada para servidores de terceiros.
- **Repositório Limpo & Auditado:** 0 e-mails pessoais, nomes privados, tokens ou chaves de assinatura (`*.jks` / `*.keystore` bloqueados no `.gitignore`).
- **Transparência sobre MDM & Samsung Knox:**
  - O módulo **Vendas MDM (Beta)** utiliza a API oficial **Android Enterprise `Device Owner`** com consentimento contratual explícito do comprador, exibindo o nome da loja, informações da parcela, botão de suporte e discagem de emergência (`190`), e liberando o aparelho definitivamente na quitação (`clearDeviceOwnerApp`).
  - Funciona de forma real via USB/ADB em aparelhos Samsung, Motorola, Xiaomi, Pixel e Android 8–15 recém-formatados (sem contas logadas).
  - O **Samsung Knox Guard / KME** exige credenciamento corporativo oficial junto à Samsung (não pode ser emulado por apps externos). Comandos remotos pela internet fora da loja poderão ser conectados a um servidor nuvem dedicado em versões futuras.

---

## Arquitetura do Código-Fonte

Veja o destrinchamento completo de todos os **78+ arquivos-fonte** em [ARCHITECTURE.md](./ARCHITECTURE.md).

```mermaid
flowchart LR
    UI["Interface Liquid Glass (ui/index.html + app.js)"] <-->|WebView2 postMessage| MF["MainForm.cs (Orquestrador)"]
    MF --> SVC["Serviços C# (ADB · Vírus · MDM · Flash · Drivers · Backup · IA · Update)"]
    MF --> IOS["IosService + IpswService (ipsw.me)"]
    MF --> SCR["EmbeddedScrcpyHost + PhoneHarness"]
    MF <-->|Named Pipe DroidDeck_McpBridge| MCP["DroidDeck.Mcp (stdio MCP)"]
    SVC <-->|USB / Wi-Fi / Device Owner| APK["DroidDeck-Android-2.9.0.apk"]
```

---

## Como Compilar

### Requisitos
- **Windows:** `.NET 10 SDK` + `Inno Setup 6` (para gerar o `.exe` instalador).
- **Android APK:** `JDK 11+` + `Android SDK` (`build-tools` + `android.jar`).
- **Linux:** `.NET 10 SDK`.
- **iOS:** `macOS` + `Xcode` + `XcodeGen` (ou workflow automático `.github/workflows/build-ios.yml`).

### Comandos Rápidos
```powershell
# Build incremental inteligente (Windows, MCP, Linux, Android e iOS)
.\scripts\smart-build.ps1

# Publicar apenas o executável Windows x64 single-file
dotnet publish .\DeviceHub.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\publish-win

# Gerar instalador Windows (Inno Setup 6)
iscc .\installer\DroidDeck.iss
```

---

<div align="center">

Distribuído sob a licença **MIT** — consulte [LICENSE](./LICENSE) para mais detalhes.

</div>
