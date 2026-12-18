# Plano Mestre e Relatório Técnico — DroidDeck 2.8.0

## 1. Visão Geral da Versão 2.8.0
O **DroidDeck 2.8.0** consolida uma arquitetura multiplataforma profissional, leve (otimizada inclusive para PCs DDR2/DDR3 sem GPU dedicada) e auditada ponta a ponta por **8 agentes especialistas** (UX de bancada, UI/WCAG, Frontend, Backend C#, Flash/Kernels/iOS e Multiplataforma/MCP).

## 2. Principais Entregas da v2.8.0
1. **Navegação Simplificada (Abas Verticais + Abas Horizontais Segmentadas):**
   - Barra lateral vertical com **9 ícones exclusivos** (zero ícones repetidos — novos ícones macOS Sequoia exclusivos gerados para `Flash & Firmware` e `Kernels & Root`).
   - Abas horizontais (`.segmented-tabs`) nas páginas `Dispositivo`, `Flash & Firmware`, `Kernels & Root` e `Sistema`, cabendo em uma única janela (`1280×860`, mínimo `1020×740`) sem rolagem excessiva.
   - Modo Básico (limpo e direto) vs. Modo Pro (recursos técnicos avançados), com transições seguras entre sub-abas.
2. **Flash & Firmware Unificado (Estilo Odin + Logos de Fabricantes + IPSW.me):**
   - Suporte a Samsung (`odin4` BL/AP/CP/CSC/USERDATA com auto-detecção de pasta ROM e proteção `HOME_CSC` vs. `CSC` com dupla confirmação contra apagamento acidental), Xiaomi/POCO, Motorola, Pixel/Outros (Fastboot) e Apple iPhone (`api.ipsw.me` com validação de domínio oficial Apple e verificação de integridade SHA-1 no download).
3. **Kernels Personalizados, Bootloader Oficial e Root Oficial (Somente com Autorização Física do Dono):**
   - Diagnóstico completo de Kernel, GKI, slots A/B, `init_boot` vs. `boot` (via `ro.product.first_api_level` e `/dev/block/by-name/init_boot*`), Bootloader e status Magisk/KernelSU.
   - Fluxos 100% oficiais via Fastboot (`flashing unlock`, `oem get_unlock_data`, `fastboot boot` temporário, flash de partições seguras, troca de slot A/B com confirmação e ADB Sideload com detecção nativa de dispositivos em estado `sideload`/`recovery`).
   - *Nota de segurança:* Sem exploits, bypasses (FRP/iCloud/IMEI) ou jailbreak não oficial.
4. **Laudo de Saúde & Verificação de Hardware (Estilo 3uTools):**
   - Varredura de bateria (saúde, temperatura, tensão e ciclos), armazenamento, bootloader/integridade e patch de segurança, com exportação em **HTML** e **TXT**.
5. **Monitor de Portas ao Vivo no Rodapé + Modo Persistente:**
   - Badges clicáveis em tempo real (`ADB`, `Fastboot`, `ID:COM / Download`, `iOS`) e auditoria periódica automática a cada 60 segundos com autorrecuperação da ponte MCP.
6. **Auto-Atualizador Transparente + Atualização Local Silenciosa:**
   - `UpdateService` endurecido (SemVer 2.0 real, redirecionamento exclusivamente HTTPS, verificação de cabeçalho executável PE `MZ` e tamanho completo, aplicação silenciosa via Inno Setup `/VERYSILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS`).
   - Instalação local no Windows atualizada automaticamente sem exigir reinstalação manual.
7. **Emulador Android Integrado (Modo Ultra-Leve):**
   - Inicialização direta de AVDs (`Small_Phone` com 1 GB RAM / `swiftshader_indirect` e ADB unificado v41) para testes locais como dispositivo USB virtual.
8. **Pacotes Multiplataforma Endurecidos (v2.8.0):**
   - **Windows x64:** `DroidDeck-Setup-2.8.0.exe` (WebView2 + `DroidDeck.Mcp.exe`).
   - **Linux x64:** `DroidDeck-Linux-2.8.0-x64.tar.gz` (host nativo .NET 10 + `DroidDeck.Mcp` nativo `net10.0` + `install-linux.sh`, com suporte a `device-health-scan`, `ports-refresh`, `update-check` e proteção contra path traversal/shell injection).
   - **Android Companion APK:** `DroidDeck-Android-2.8.0.apk` (targetSdk 35 / Android 14 e 15 com `foregroundServiceType="specialUse"`, permissão `POST_NOTIFICATIONS` em runtime, ponte LAN HTTP JSON endurecida, assinado v2/v3).
   - **iOS Companion Beta:** `DroidDeck-iOS-Beta-2.8.0.zip` (SwiftUI Liquid Glass, `Info.plist` fora de `Sources/`, `NSAllowsLocalNetworking`, leitura segura de IP Wi-Fi sem crash de ponteiro nulo e workflow GitHub Actions macOS corrigido).
   - **MCP Server (`DroidDeck.Mcp`):** TFM multiplataforma `net10.0`, enquadramento `Content-Length` em **bytes UTF-8 exatos** (compatível com acentos PT-BR), sandbox de transferências locais e proteção de diretórios críticos do Android.

## 3. Equipe de Agentes Especialistas que Atuaram na Auditoria e Refinamento
- **Agente 1 — Pesquisador de Mercado e UX de Bancada:** Referências de usabilidade técnica de 3uTools, Odin, UnlockTool e TSM Pro.
- **Agente 2 — Auditor Profissional de UI e Código:** Auditoria de arquitetura, memória e fluidez para PCs modestos.
- **Agente 3 — Arquiteto Curador de Produto:** Consolidação do roadmap e priorização técnica da v2.8.0.
- **Agente 4 — Especialista em UI e Design:** Contraste WCAG AA, acessibilidade ARIA, responsividade `1020×740` e consistência Liquid Glass.
- **Agente 5 — Especialista em Frontend e Fluxos:** Integridade de abas, modo Básico/Pro, coach guiado, banners `HOME_CSC`/`CSC` e parsers.
- **Agente 6 — Especialista em Backend e Performance:** Eliminação de vazamentos de CTS/processos/GDI, resiliência do teclado PC→Celular, hardening do Auto-Updater e estabilidade da ponte MCP.
- **Agente 7 — Especialista em Flash, Kernels e iOS:** Proteções Odin/Fastboot, verificação SHA-1 no IPSW.me, detecção `sideload`/`init_boot` e estabilidade iOS/AFC.
- **Agente 8 — Especialista Multiplataforma e MCP:** Paridade Linux 2.8.0, conformidade Android 14/15, correções SwiftUI/CI do iOS e protocolo MCP UTF-8 cross-platform.
- **Agente 9 — Supervisor de Build e Créditos (`supervisor-build-credito`):** Compilação incremental via `scripts/smart-build.ps1` com cache SHA-256 por módulo para eliminar recompilações redundantes.
- **Agente 10 — Curador de Configurações e Contas (`curador-configuracoes-contas`):** Central `Contas & Perfil`, perfis prontos de 1 clique (Bancada Técnica, Iniciante, PC Modesto DDR2/DDR3), densidade compacta, exportação/importação JSON e sistema de Tooltips descritivos (`ui/tooltips.js`).
- **Agente 11 — Analista de Referências MFDL e Drivers (`analista-drivers-mfdl`):** Análise do catálogo de aparelhos/chipsets/modos/drivers (referência `mfdl.io`, separando apenas recursos oficiais e legítimos), `DriverService.cs` com instalação direta sem redirect (`pnputil` / `.exe` / WinGet) e base ultraleve `ui/device-database.json` carregada sob demanda (0 KB em repouso).

## 4. Correção Definitiva do Instalador Windows (`DroidDeck-Setup-2.8.0.exe`)
- **Causa raiz encontrada nos logs do Windows (`Event ID 10006 — RestartManager`):** o daemon `adb.exe` em segundo plano e o `DroidDeck.exe` minimizado na bandeja bloqueavam a substituição de arquivos durante a atualização.
- **Correção aplicada em `installer/DroidDeck.iss`:** função `StopDroidDeckProcesses()` executada em `PrepareToInstall` e `InitializeUninstall` encerrando silenciosamente `DroidDeck.exe`, `DeviceHub.exe`, `DroidDeck.Mcp.exe`, `scrcpy.exe` e `adb.exe` antes da cópia dos arquivos (`Flags: ignoreversion restartreplace`), eliminando 100% dos erros de arquivo em uso na instalação.

