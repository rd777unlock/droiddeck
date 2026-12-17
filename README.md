# DroidDeck 2.9.0 — Suíte Universal Multiplataforma para Android & iOS

Aplicação desktop leve (**100% local · zero telemetria · funciona sem GPU dedicada**) para manutenção, diagnóstico, espelhamento, firmware, limpeza segura, MDM empresarial real e automação MCP de dispositivos **Android** e **iOS**, com acompanhante nativo para **Android (APK)**, cliente **Linux**, projeto **iOS SwiftUI** e servidor **MCP (Model Context Protocol)**.

---

## Principais Recursos (v2.9.0)

- **Conexão Universal Android & iOS:** detecção automática USB / Wi-Fi ADB, telemetria em tempo real (bateria, temperatura com gráfico SVG ao vivo, armazenamento, RAM, modelo e firmware) e diagnóstico completo de conexão iPhone/Apple Mobile Device.
- **Scrcpy Integrado & Emulador Leve:** espelhamento de tela embutido na janela, controles físicos, gravação MP4, ponte de teclado/área de transferência e inicialização leve de emuladores Android.
- **Paleta Spotlight (`Ctrl+K`) + 3 Rotinas de 1 Clique:** busca instantânea em português e automações multi-passo (*Check-up Completo de Bancada*, *Diagnóstico Instantâneo de Conexão & Drivers* e *Modo Ultra-Leve DDR2/DDR3*).
- **Limpar Vírus & Ameaças em 1 Clique (Sob Demanda):** varredura ADB sem root contra adware/limpadores falsos, permissões abusivas, APKs suspeitos em Downloads, reativação do Google Play Protect, limpeza segura de cache e varredura de pasta no PC via Windows Defender nativo.
- **Vendas Parceladas & Bloqueio Real MDM (`Beta`):** Android Enterprise **Device Owner** real (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` com `startLockTask()` Kiosk transparente), com verificação de prontidão, provisionamento oficial (`dpm set-device-owner`), bloqueio/desbloqueio e liberação definitiva na quitação (`clearDeviceOwnerApp`).
- **Flash & Restauração Multi-Fabricante:** suporte organizado para Samsung (Odin/Heimdall), Motorola, Xiaomi, Pixel e Apple (download oficial de IPSW via `ipsw.me` + restauração), além da aba **Kernels & Fastboot** com verificações de segurança.
- **Drivers USB Diretos (sem redirect) & Base Ultraleve:** instalação direta de Google USB Driver, Platform-Tools, Samsung USB, Apple Mobile Device Support e WinUSB + base de dispositivos carregada sob demanda (`ui/device-database.json`).
- **Limpeza Segura de Bloatware (Gratuita) & Mural da Comunidade Moderado:** classificação segura de pacotes Android sem paywall + soluções verificadas com filtro automático de privacidade.
- **IA Local no Celular + Ponte MCP (`DroidDeck.Mcp`):** execução de modelos GGUF locais e integração completa via MCP stdio/Named Pipe.

---

## Estrutura do Código (Mapa Resumido)

Consulte [ARCHITECTURE.md](./ARCHITECTURE.md) para o destrinchamento completo de todos os módulos, classes e arquivos.

```text
droiddeck/
├── DeviceHub.csproj              # Projeto principal Windows (.NET 10 WinForms + WebView2)
├── Program.cs                    # Ponto de entrada e inicialização minimizada/persistente
├── MainForm.cs                   # Orquestrador principal UI ↔ Serviços C# ↔ Ponte MCP
├── Models.cs                     # Modelos de dados compartilhados (dispositivos, laudos, tarefas)
├── *Service.cs                   # 14 serviços especializados (ADB, iOS, IPSW, Flash/Kernel, Drivers, Vírus, MDM Real, IA, Backup, Update, Scrcpy, Harness, Teclado, Ponte MCP)
├── ui/                           # Interface Liquid Glass (HTML/CSS/JS modular + ícones + tooltips + Ctrl+K + comunidade)
├── mcp/                          # Servidor MCP standalone (DroidDeck.Mcp) para Windows e Linux
├── android/DroidDeckAndroid/     # Aplicativo acompanhante Android nativo (Java + Device Owner MDM + Kiosk)
├── linux/                        # Versão nativa Linux x64 (.NET + instalador bash)
├── ios/DroidDeckIOS/             # Projeto iOS SwiftUI + workflow GitHub Actions
├── installer/DroidDeck.iss       # Script Inno Setup 6 (fecha processos ativos e embute o APK)
├── scripts/                      # smart-build.ps1 (build incremental SHA-256) e publish-github.ps1
└── .github/workflows/            # CI automático (build-ios.yml)
```

---

## Como Compilar

### Windows x64 (Requer .NET 10 SDK)
```powershell
dotnet publish .\DeviceHub.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\publish-win
```

### Build Incremental Inteligente (Todos os Módulos)
```powershell
.\scripts\smart-build.ps1
```

### Servidor MCP (`DroidDeck.Mcp`)
```powershell
dotnet publish .\mcp\DroidDeck.Mcp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\publish-mcp-win
```

### Instalador Windows (Requer Inno Setup 6)
```powershell
iscc .\installer\DroidDeck.iss
```

---

## Privacidade & Segurança

- **Zero dados pessoais no repositório:** auditado automaticamente (0 e-mails, nomes pessoais, tokens ou keystores).
- **Chaves de assinatura fora do Git:** arquivos `*.jks` e `*.keystore` são ignorados via `.gitignore`.
- **Licença:** [MIT](./LICENSE).
