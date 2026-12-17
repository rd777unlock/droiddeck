# Histórico Completo de Versões — DroidDeck

Todas as evoluções marcantes do **DroidDeck**, desde o núcleo portátil de controle Android até a suíte universal multiplataforma **v2.9.0**.

---

## [2.9.0] — Edição Criativa, Limpeza de Vírus, MDM Real & Privacidade *(Atual)*
### Novidades Principais
- **Limpar Vírus & Ameaças em 1 Clique (`Dispositivo → Saúde & Laudo` e `Ctrl+K`):** varredura ADB sob demanda sem root para identificar e remover adware/limpadores falsos, APKs suspeitos em `/sdcard/Download`, permissões abusivas (Acessibilidade/Admin), reativação do **Google Play Protect**, limpeza segura de cache (`pm trim-caches`) e varredura de pasta no PC via **Windows Defender nativo (`MpCmdRun.exe`)**.
- **Vendas Parceladas & Bloqueio Real MDM (`Sistema → Vendas MDM (Beta)`):** implementação **real** de **Android Enterprise Device Owner** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` com `setLockTaskPackages` + `startLockTask()` Kiosk transparente) embutida no **`DroidDeck-Android-2.9.0.apk`**, com 5 passos reais (Verificar Prontidão → Provisionar Device Owner → Bloquear Kiosk → Desbloquear → Quitar & Liberar MDM via `clearDeviceOwnerApp`).
- **Paleta de Comandos Spotlight (`Ctrl+K`) + 3 Rotinas de 1 Clique:** busca instantânea em português e automações multi-passo (*Check-up Completo de Bancada*, *Diagnóstico de Conexão & Drivers* e *Modo Ultra-Leve DDR2/DDR3*).
- **Mural da Comunidade & Ajuda Mútua (`Sistema → Comunidade`):** soluções verificadas por categoria com votos *"Ajudou"*, botão para aplicar direto no app e **moderador automático de privacidade/segurança**.
- **Assistente Gratuito de Limpeza Segura de Bloatware:** classifica pacotes Android em `Seguro limpar`, `Sistema` e `Essencial` com explicação em português — **100% gratuito e sem paywall**.
- **Monitor Gráfico SVG ao Vivo de Bateria & Temperatura:** curva em SVG puro (0% GPU) + selo **100% Local · Zero Telemetria**.
- **Gerenciador Direto de Drivers USB sem Redirect + Base Ultraleve:** instalação direta de Google USB (`pnputil`), Platform-Tools, Samsung USB, Apple Mobile Device e WinUSB + `ui/device-database.json` carregado sob demanda.
- **Central de Contas, Perfis Prontos & Tooltips 100%:** perfil de oficina para laudos, exportação/importação JSON e dicas detalhadas ao passar o mouse em cada controle.
- **Instalador Windows Blindado + APK Embutido:** `DroidDeck-Setup-2.9.0.exe` encerra `adb.exe`, `scrcpy.exe`, `DroidDeck.exe` e `DroidDeck.Mcp.exe` automaticamente antes da atualização (`ExitCode=0`, `0` erros) e instala o `DroidDeck-Android.apk` junto ao programa.
- **Auditoria de Privacidade Zero Leaks:** 0 e-mails, nomes pessoais, tokens ou keystores no código-fonte.

---

## [2.8.0] — Arquitetura Multiplataforma, Kernels, Flash Multi-Fabricante & Auto-Update
- **Navegação Híbrida Simplificada:** abas verticais + sub-abas horizontais + 11 ícones exclusivos sem repetição.
- **Flash & Restauração Multi-Fabricante:** suporte unificado para Samsung (fluxo estilo Odin), Motorola, Xiaomi, Pixel e Apple (download oficial direto via `ipsw.me` + restauração).
- **Aba Kernels & Fastboot:** verificação de bootloader, partições e ferramentas seguras de manutenção.
- **Módulo de Atualização Automática Silenciosa (`UpdateService.cs`):** verifica novas releases em segundo plano e aplica atualizações sem precisar reinstalar manualmente.
- **Expansão Multiplataforma:** versão nativa **Linux x64** (`DroidDeck-Linux`), aplicativo acompanhante **Android** (`APK` assinado v2+v3) e projeto inicial **iOS SwiftUI** com CI GitHub Actions (`macos-latest`).
- **Build Incremental Inteligente (`scripts/smart-build.ps1`):** cache SHA-256 por módulo para recompilar apenas o que mudou.
- **Hardening da Ponte MCP (`DroidDeck.Mcp`):** leitura exata por bytes UTF-8 sem BOM e suporte a payloads acentuados em português.

---

## [2.7.0] — Liquid Glass, Modo Pro Distinto & Emulador Integrado
- **Visual Liquid Glass:** superfícies translúcidas refinadas, contraste aprimorado no Modo Normal e recursos avançados exclusivos com visual próprio no **Modo Pro**.
- **Conexão iPhone / Modo IPSW:** estabilidade aprimorada de pareamento/trust iOS e tela inicial adaptada ao modo IPSW.
- **Lançamento Direto de Emulador Android Leve:** testes e controle de emuladores virtuais integrados como aparelho USB físico.
- **Vinculação de Contas & Validação Completa de Botões:** revisão ponta a ponta de fluxos e botões da interface.

---

## [2.6.0] — Suporte iOS, Ponte MCP & Otimização Sem GPU
- Introdução do suporte iOS (`IosService.cs`), ponte **MCP (`McpBridgeServer.cs` + `DroidDeck.Mcp`)** e refino de consumo mínimo de memória/CPU para máquinas sem placa de vídeo dedicada (PCs DDR2/DDR3).

---

## [2.5.0] — Base Universal Android + Scrcpy Embutido + IA Local
- Primeira grande compilação consolidada com controle multi-dispositivo USB/Wi-Fi ADB, `scrcpy` embutido na janela, IA local GGUF no celular com chat no PC, gerenciador de apps/arquivos e backup com verificação `SHA-256`.
