<div align="center">

![DroidDeck 2.9 — Hub Universal para Android & iOS](docs/assets/hero-banner.jpg)

# DroidDeck 2.9.0

**Suíte Universal Leve para Diagnóstico de Bancada, Pontuação 0–100 (estilo 3uTools), Espelhamento Integrado, Limpeza de Vírus 1-Clique, Flash Multi-Fabricante, MDM Real Android Enterprise, IA Local e Ponte MCP.**

[🇺🇸 English](./README.md) · **🇧🇷 Português (Brasil)** · [🇷🇺 Русский](./README.ru.md)

[![Versão](https://img.shields.io/badge/Vers%C3%A3o-2.9.0-22D3EE?style=for-the-badge)](./CHANGELOG.md)
[![Privacidade](https://img.shields.io/badge/100%25%20Local-Zero%20Telemetria-10B981?style=for-the-badge)](#privacidade-segurança--transparência-mdm)
[![Plataformas](https://img.shields.io/badge/Windows%20%7C%20Linux%20%7C%20Android%20%7C%20iOS-6366F1?style=for-the-badge)](#ecossistema-multiplataforma)
[![Licença MIT](https://img.shields.io/badge/Licen%C3%A7a-MIT-F59E0B?style=for-the-badge)](./LICENSE)

[Novidades 2.9.0](#destaques-da-versão-290) · [Atualização Automática](#programa-de-atualização-automática) · [Créditos & scrcpy](#créditos-open-source--atribuições) · [Matriz de Verificação](./CREDITS.md) · [Arquitetura](./ARCHITECTURE.md) · [Downloads / Releases](https://github.com/rd777unlock/droiddeck/releases)

</div>

---

## Visão Geral

![Recursos Principais do DroidDeck 2.9](docs/assets/features-showcase.jpg)

O **DroidDeck** foi projetado para rodar com **consumo mínimo de RAM/CPU e 0% de GPU dedicada** (funciona liso até em PCs DDR2/DDR3 de bancada), combinando interface moderna estilo **Liquid Glass** (Modo Básico + Modo Pro gratuito) com ferramentas reais e auditadas para técnicos, desenvolvedores e usuários avançados.

---

## Destaques da Versão 2.9.0

| Módulo | O que faz na prática | Status |
| :--- | :--- | :---: |
| **Teste de Bancada & Pontuação (0–100 · Estilo 3uTools)** | Executa 9 testes reais via ADB (ciclos e saúde real da bateria, resolução/painel OEM da tela, Samsung Knox `0x0`, Verified Boot, touchscreen, sensores HAL, câmeras Camera2 HAL, áudio, Wi-Fi/BT/SIM e memória) + pulso físico de vibração + laudo HTML imprimível. | ✅ Testado ao Vivo |
| **Espelhamento Integrado (`scrcpy`) + Foco Inteligente** | Espelhamento 60–120 FPS movido pelo projeto **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** com transição instantânea de teclado por clique: clicou no Android → digita no Android; clicou em qualquer lugar do PC → devolve na hora ao PC. | ✅ Testado ao Vivo |
| **IA Local no Celular (`llama.cpp`)** | Download e instalação automática em 1 clique do binário oficial **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** Android ARM64 (`llama-server`) + modelos GGUF (Qwen 2.5 / Llama 3.2) rodando direto no celular com chat ao vivo no PC. | ✅ Testado ao Vivo |
| **Aba Dedicada MDM & Vendas (Beta)** | **Android Enterprise Device Owner real** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` com `startLockTask()` Kiosk transparente) embutido no `DroidDeck-Android-2.9.0.apk`, com liberação definitiva na quitação (`clearDeviceOwnerApp`). | ✅ APK Verificado |
| **Limpar Vírus & Ameaças em 1 Clique (Sob Demanda)** | Varredura ADB sem root contra adware/limpadores falsos, apps fora da loja, permissões abusivas (Acessibilidade/Admin), `.apk` soltos em Downloads, reativação do Google Play Protect, limpeza segura de cache e varredura no PC via Windows Defender nativo. | ✅ Verificado |
| **Paleta Spotlight (`Ctrl+K`) + 3 Rotinas** | Busca instantânea em português para qualquer função + 3 rotinas de 1 clique (*Check-up Completo de Bancada*, *Diagnóstico de Conexão & Drivers* e *Modo Ultra-Leve DDR2/DDR3*). | ✅ Verificado |
| **Flash Multi-Fabricante, Kernels & Drivers Diretos** | Fluxos dedicados para Samsung (Odin), Motorola, Xiaomi, Pixel e Apple iPhone (catálogo oficial **[IPSW.me](https://ipsw.me/)** com verificação SHA-1), Fastboot/Kernels seguros e drivers USB diretos sem redirect. | ✅ Verificado |
| **Debloater Gratuito & Servidor MCP** | Classificador seguro de pacotes Android 100% gratuito, gráfico SVG ao vivo de bateria/temperatura, backups SHA-256 e servidor **`DroidDeck.Mcp`** (stdio + Named Pipe). | ✅ Testado ao Vivo |

---

## Ecossistema Multiplataforma

![Ecossistema Multiplataforma DroidDeck](docs/assets/multiplatform-ecosystem.jpg)

| Plataforma | Pacote / Projeto | Destaques |
| :--- | :--- | :--- |
| **Windows 10/11 (x64)** | `DroidDeck-Setup-2.9.0.exe` / ZIP Portátil | App principal `.NET 10` + WebView2 Liquid Glass, `scrcpy`, ADB, iOS/IPSW, Pontuação 0–100, Limpar Vírus, MDM Real, Drivers Diretos, MCP e APK acompanhante embutido. |
| **Android (8.0 – 15+)** | `DroidDeck-Android-2.9.0.apk` *(95 KB, assinado v2+v3)* | Aplicativo acompanhante ultraleve (`com.droiddeck.companion`) + **Device Owner MDM real** e Kiosk. |
| **Linux (x64)** | `DroidDeck-Linux-2.9.0-x64.tar.gz` | Host nativo `.NET 10` + interface completa + `DroidDeck.Mcp` + `install-linux.sh`. |
| **iOS (SwiftUI Beta)** | `ios/DroidDeckIOS/` + `.github/workflows/build-ios.yml` | App nativo SwiftUI (telemetria, verificador IPSW e ponte LAN) compilado via GitHub Actions (`macos-15`). |
| **Servidor MCP** | `DroidDeck.Mcp` *(Windows & Linux)* | Ponte stdio UTF-8 + Named Pipe (`DroidDeck_McpBridge`) para agentes de IA. |

---

## Programa de Atualização Automática

O DroidDeck possui **atualização automática contínua em ciclo fechado (`UpdateService.cs`)**:

1. **Feed Oficial Padrão:** consulta automaticamente `https://api.github.com/repos/rd777unlock/droiddeck/releases/latest` (ou pacotes locais em Downloads) sem travar a interface.
2. **Instalação Silenciosa sem Erros:** o script Inno Setup (`installer/DroidDeck.iss`) encerra processos travados (`DroidDeck.exe`, `DroidDeck.Mcp.exe`, `scrcpy.exe`, `adb.exe`) antes da substituição — **0 erros** e preservação total de suas configurações.
3. **CI/CD Automático:** tanto o `scripts/smart-build.ps1` (cache SHA-256 incremental) quanto o `.github/workflows/auto-release.yml` auditam, compilam e publicam novas versões automaticamente.

---

## Créditos Open-Source & Atribuições

O DroidDeck integra e reconhece oficialmente os projetos open-source e ferramentas que tornam esta suíte possível (veja a tabela completa e o status de cada módulo em **[CREDITS.md](./CREDITS.md)**):

- **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** *(Apache-2.0)* — Espelhamento de tela Android de baixa latência, gravação MP4 e entrada nativa (`LICENSE.txt` preservado dentro da pasta `scrcpy/`).
- **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** *(MIT)* — Motor oficial `llama-server` Android ARM64 para IA local GGUF no celular.
- **[Google Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools)** — Comunicação oficial `adb` e `fastboot`.
- **[libimobiledevice](https://github.com/libimobiledevice/libimobiledevice)** *(LGPL-2.1+)* e **[IPSW.me](https://ipsw.me/)** — Diagnóstico iOS e catálogo de firmwares assinados pela Apple.
- **[Android Enterprise DevicePolicyManager](https://developer.android.com/work/dpc/dedicated-devices)**, **[Inno Setup 6](https://jrsoftware.org/isinfo.php)** e **[.NET 10 / WebView2](https://github.com/dotnet/runtime)**.

---

## Privacidade, Segurança & Transparência MDM

- **100% Local · Zero Telemetria:** nenhum dado pessoal ou serial de cliente sai da sua máquina.
- **Repositório Limpo & Auditado:** auditoria automática impede envio de segredos, chaves privadas ou dados pessoais ao Git.
- **Transparência sobre MDM & Samsung Knox:** a aba **MDM & Vendas (Beta)** usa **Android Enterprise Device Owner** oficial com ciência contratual do comprador, tela transparente de suporte/emergência (`190`) e liberação definitiva na quitação (`clearDeviceOwnerApp`). Funciona em aparelhos Android 8–15 recém-formatados sem contas logadas. Já o *Samsung Knox Guard / KME* exige credenciamento corporativo oficial junto à Samsung.
- **Política Estrita de Segurança:** o DroidDeck **não** inclui bypass de FRP, bypass de iCloud, alteração de IMEI ou ferramentas para burlar controles de acesso.

---

## Como Compilar

```powershell
# Build incremental inteligente (Windows, MCP, Linux, Android e iOS)
.\scripts\smart-build.ps1 -NoPublish

# Executável Windows x64 single-file (.NET 10 SDK)
dotnet publish .\DeviceHub.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\publish-win

# Instalador Windows (Inno Setup 6)
iscc .\installer\DroidDeck.iss
```

Consulte **[ARCHITECTURE.md](./ARCHITECTURE.md)** para o mapa completo do código, **[CHANGELOG.md](./CHANGELOG.md)** para o histórico de versões (`v2.5.0` → `v2.9.0`) e **[CREDITS.md](./CREDITS.md)** para créditos e matriz de testes.

---

<div align="center">

Distribuído sob a licença **MIT** — consulte [LICENSE](./LICENSE).

</div>
