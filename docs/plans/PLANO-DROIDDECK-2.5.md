# Especificação e Plano de Entregas — DroidDeck 2.5.0

> Documento consolidado de todas as entregas planejadas para o **DroidDeck 2.5.0** (Windows), incluindo o que já está implementado no código-fonte e o que será finalizado, compilado e validado na sequência.

---

## Status atual (transparência)
- **Já criado no código-fonte (ainda não compilado na v2.5.0):**
  - `EmbeddedScrcpyHost.cs` atualizado com auto-foco Win32 de teclado (`AttachThreadInput` + `SetFocus`) e botão indicador de teclado no cabeçalho.
  - `PhoneKeyboardBridgeService.cs` criado (ponte global de teclado PC → Android com detecção de campo de texto, `Ctrl+Alt+K`, pílula flutuante macOS com `Esc` instantâneo e acentos PT-BR).
  - `IosService.cs` criado com suporte a `Apple Mobile Device Service` + `libimobiledevice` / `irecovery` / `idevicerestore` já presentes no seu PC (Normal, Recovery/iTunes, DFU, IPSW, Pareamento e Modo de Desenvolvedor oficial).
  - `ui/device-icons.js` criado com catálogo de IDs de hardware (Android + iPhone) e ícones estilizados com capa de lançamento individual.
- **Ainda pendente de integração, compilação e validação final:**
  - Conectar `PhoneKeyboardBridgeService`, `IosService`, `device-icons.js`, **Guia Inteligente Leve (DDR2/DDR3)**, **DNS padrão** e **diagnóstico de handshake MCP** em `MainForm.cs`, `ui/*` e `mcp/Program.cs`.
  - Compilar `DeviceHub.exe` (2.5.0), `DroidDeck.Mcp.exe` (2.5.0) e `DroidDeck-Setup-2.5.0.exe`.
  - Rodar os **3 agentes de teste** (Experiente, Leigo e Caótico) e avisar você para plugar seu iPhone e testar.

---

## Entrega 1 — Teclado do PC interagindo automaticamente com o celular
**Objetivo:** Digitar no teclado do PC e o texto ir direto para o celular sempre que você estiver mexendo nele, sem precisar configurar nada toda hora.

- **No espelhamento integrado (`scrcpy`):**
  - Correção do foco Win32 (`AttachThreadInput` + `SetFocus` ao clicar ou passar o mouse sobre a tela espelhada) + indicador visual de teclado ativo no cabeçalho do espelhamento.
  - Modo padrão `SDK + --prefer-text` (acentos PT-BR como `ç`, `á`, `é`, `ã` funcionando de imediato) + opção **Teclado físico UHID** e atalho para layout ABNT2 no Android no Modo Pro.
- **No celular físico (mesmo sem espelhar a tela):**
  - Detecção leve via `dumpsys input_method` quando você abre um campo de texto/teclado no aparelho.
  - Pílula flutuante discreta estilo macOS no topo da tela (`Teclado → <Aparelho> · Esc volta ao PC`) que nunca rouba o foco das janelas do Windows.
  - Atalho global **`Ctrl + Alt + K`** para ligar/desligar manualmente e **`Esc`** para devolver o teclado ao PC na hora.
  - Suporte completo a acentos PT-BR (`ToUnicodeEx` com teclas mortas), `Backspace`, `Enter`, `Delete`, `Tab`, setas e `Ctrl+V`.

---

## Entrega 2 — Ícone individual estilizado + Capa de lançamento + ID exato do aparelho
**Objetivo:** Ao plugar qualquer aparelho (Android ou iPhone), o DroidDeck identifica a versão e o **ID exato de hardware** e exibe um **ícone estilizado individual** (no mesmo estilo visual limpo já usado no app, sem fotos genéricas) com a **capa de lançamento** daquele modelo.

- **Registro e exibição do ID exato:**
  - Android: `ro.product.model` + nome comercial + versão exata (ex.: `Samsung Galaxy S20 · ID: SM-G980F · Android 13`).
  - iPhone: `ProductType` + nome comercial + versão exata do iOS (ex.: `iPhone 15 Pro · ID: iPhone16,1 · iOS 18.3`).
- **Ícones estilizados com capa de lançamento individual (`ui/device-icons.js`):**
  - **Samsung:** Galaxy S20, S21, S22, S23/Ultra, S24/Ultra, S25/Ultra, Z Fold, Z Flip e linha A.
  - **Apple iPhone:** iPhone 11, 12, 13, 14/Pro, 15/Pro, 16/Pro, 17/Pro (com Dynamic Island ou Notch fiel ao modelo e papel de parede de lançamento de cada geração), além de ícones dedicados para **Modo Recovery (iTunes)** e **Modo DFU**.
  - **Outras marcas Android:** Google Pixel, Xiaomi / Redmi / Poco, Motorola Edge / Moto, OnePlus e Nothing Phone.
- **Sincronização total:** atualiza o ícone grande da bancada **Dispositivo**, o ícone squircle da barra lateral e o ícone do cabeçalho.

---

## Entrega 3 — Integração iPhone / iOS via USB (Normal, Recovery/iTunes, DFU, IPSW e Modo de Desenvolvedor)
**Objetivo:** Gerenciar iPhones conectados por cabo USB com o mesmo fluxo direto do Android, usando `Apple Mobile Device Service` + `libimobiledevice` / `irecovery` / `idevicerestore` (já detectados e ativos neste computador).

- **Detecção automática dos 3 modos do iPhone:**
  1. **Modo Normal:** identifica UDID, `ProductType`, versão exata do iOS, bateria, armazenamento e status de pareamento. Botão **"Autorizar / Confiar (senha)"** (`idevicepair pair`).
  2. **Modo Recovery (iTunes / Atualização de software):** detectado via `irecovery -q`, exibe estado Recovery + botão **"Sair do Recovery"** (`irecovery -n`) e **"Atualizar via IPSW"**.
  3. **Modo DFU:** detectado via `irecovery -q` com ECID/CPID, pronto para **"Restaurar via IPSW"**.
- **Atualização e Restauração via `.ipsw` (`idevicerestore.exe`):**
  - **Atualizar mantendo dados:** seleciona o arquivo `.ipsw` oficial e atualiza preservando fotos e aplicativos, com barra de progresso ao vivo.
  - **Restaurar do zero:** restauração limpa via `.ipsw` com confirmação explícita antes de apagar.
  - **Entrar em Recovery** (`ideviceenterrecovery`), **Backup local** (`idevicebackup2`), **Captura de tela** (`idevicescreenshot`) e **Reiniciar** (`idevicediagnostics`).
- **Modo de Desenvolvedor oficial da Apple:**
  - Verifica `DeveloperModeStatus` no iPhone desbloqueado e autorizado pelo dono, dispara a ativação oficial (`ios.exe devmode enable`) ou monta a **Developer Disk Image** oficial (`ideviceimagemounter`) para liberar capturas e diagnóstico.
  - *Nota técnica importante:* diferente do Android (`scrcpy`), a Apple não permite injeção de toque/mouse via cabo USB no Windows sem macOS/Xcode; o app deixa isso claro na tela do iPhone enquanto libera todas as funções USB oficiais.

---

## Entrega 4 — MCP local estável, IP local direto e DNS padrão
**Objetivo:** Garantir conexão MCP estável com IAs de console locais (Claude Code, Gemini CLI, Codex CLI, Cursor, Antigravity), reporte exato da versão/ID do aparelho conectado e configuração de rede limpa.

- **MCP (`DroidDeck.Mcp.exe` + `McpBridgeServer`):**
  - Handshake JSON-RPC 2.0 testado em todas as versões suportadas (`2024-11-05`, `2025-03-26`, `2025-06-18`).
  - Reporte exato de `platform` (`Android` / `iOS`), `modelId`, `marketingModel`, `osVersion`, `iosMode` e **`localPcIp`** (IP local da máquina para conexão direta na rede).
  - Botão **"Testar handshake MCP"** na aba **Sistema** com medição de latência (ms) e status ao vivo.
- **DNS padrão (operação natural, sem comportamento robótico):**
  - Seletor limpo na aba **Sistema** para DNS padrão no aparelho conectado (`Automático`, `Cloudflare 1.1.1.1`, `Google 8.8.8.8`, `Quad9 9.9.9.9`) usando `private_dns_mode` nativo do Android, com polling espaçado e natural.

---

## Entrega 5 — Guia Inteligente Leve para usuários leigos (PCs DDR2 / DDR3 sem GPU)
**Objetivo:** Ajudar automaticamente quem tem pouca experiência com computador — sem travar PCs antigos (DDR2/DDR3, sem placa de vídeo, pouca RAM).

- **Arquitetura 100% leve (zero modelo de IA pesado na RAM):**
  - Motor de heurística comportamental estruturado em JavaScript puro (< 1 MB de memória, 0% de GPU, ~0% de CPU em repouso).
  - Observa discretamente em intervalos naturais de **15 segundos** sinais claros de dificuldade:
    - Usuário parado sem conectar aparelho após abrir o app.
    - Cliques repetidos em ações que exigem aparelho conectado ou autorizado (ex.: `Espelhar`, `Arquivos`, `Backup` com celular offline ou iPhone sem "Confiar").
    - Navegação vai-e-volta rápida entre várias abas sem concluir nenhuma ação.
    - Celular em Modo Recovery/DFU ou com busca vazia em Aplicativos/Arquivos.
  - **Ajuda visual direta:** exibe um cartão discreto no canto inferior com **linguagem simples do dia a dia**, destaca com um anel suave exatamente o botão certo para clicar e oferece ação de 1 clique ("Me leve lá" / "Entendi" / "Silenciar guia").
  - Pode ser ligado ou desligado a qualquer momento na aba **Sistema** (ativo por padrão no Modo Básico).

---

## Entrega 6 — Compilação v2.5.0 e QA com 3 Agentes de Teste
Ao concluir a implementação e gerar os binários finais (`DeviceHub.exe`, `DroidDeck.Mcp.exe` e `DroidDeck-Setup-2.5.0.exe`), serão executados **3 agentes de teste independentes**:

1. **Agente Experiente (Técnico / Modo Pro):** valida handshake MCP, ferramentas de edição de arquivos, ponte Named Pipe, teclado PC → celular, detecção Android + iOS (Normal/Recovery/DFU/IPSW), DNS padrão e integridade do código/build.
2. **Agente Leigo (Iniciante comum):** avalia o tutorial inicial, Modo Básico, clareza dos textos, ausência de jargão e o funcionamento do **Guia Inteligente Leve**.
3. **Agente Caótico ("bem burro", sem conhecimento de PC):** simula cliques fora de ordem, ações sem aparelho conectado, entradas vazias/inválidas, alternância brusca de telas e cancelamentos para garantir que o app **nunca trava, nunca exibe erros técnicos crus e sempre orienta com calma**.

Qualquer problema apontado pelos 3 agentes será corrigido antes da entrega final, e então você será avisado para **plugar seu iPhone e testar tudo ao vivo**.
