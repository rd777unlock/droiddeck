# Registro de execução — S20 Device Hub

## Plano

1. Inventariar runtimes, ferramentas, conexão USB e estado básico do S20.
2. Escolher uma arquitetura nativa e registrar limites de segurança/acesso.
3. Implementar painel de conexão persistente, scrcpy, arquivos, ações ADB e backup local/cloud.
4. Publicar o app portátil e habilitar o monitoramento no login.
5. Testar compilação e os fluxos que não apagam nem enviam dados pessoais.
6. Registrar resultados e pré-requisitos que dependem de conta/configuração do usuário.
7. Integrar a referência Stitch, ligar a interface aos dados e ações reais, publicar e verificar a versão atualizada.

## Etapas concluídas

### 1. Inventário

- Windows 11; .NET SDK 10.0.302; ADB Platform Tools 37.0.3; scrcpy 5.0.1 instalado pelo WinGet.
- S20 SM-G980F, Android 13, serial `RQ8N90EY8GK`; listado como `device` no ADB USB.
- `dumpsys battery`: USB alimentando, bateria aproximadamente 75–76%; armazenamento compartilhado com espaço suficiente para a primeira cópia.
- Nenhum processo/variável de OneDrive, Google Drive ou Dropbox e nenhum `rclone` em `PATH` foram detectados.

### 2. Arquitetura

- WinForms nativo em .NET 10, sem serviço web aberto à rede.
- Reutiliza o servidor ADB existente em vez de reiniciá-lo e potencialmente afetar outras ferramentas.
- scrcpy oficial é chamado quando não há uma janela scrcpy aberta; uma instância já ativa é mantida sem duplicação.
- “Acesso total” é limitado pelas permissões concedidas pelo Android ao ADB; o aplicativo não obtém root nem lê dados privados de outros apps.

### 3. Implementação

- Monitoramento USB/Wi‑Fi a cada 3 s, recuperação de transports ADB, scrcpy, transferências, listagem de arquivos, ações do sistema, lista/instalação de apps, captura, logcat e shell com confirmação.
- Backup diário do armazenamento compartilhado `/sdcard`, cópia local não destrutiva, manifesto SHA‑256 e verificação posterior.
- Destino cloud opcional em pasta de sincronização local; upload direto via rclone exige configuração de remote `crypt`, verificado antes do envio.
- Inicialização no login do usuário atual habilitada; app vai para bandeja ao iniciar minimizado e evita suspensão do PC enquanto o telefone está conectado.
- Logs locais limitados; nomes de arquivos copiados pelo backup não são adicionados ao log.

### 4. Publicação

- Executável portátil self-contained Windows x64: `portable/DeviceHub.exe` (aprox. 116 MB).
- Projeto fonte e instruções de uso acompanham o executável neste pacote.
- Processo atual: `S20 Device Hub`, com janela principal aberta. Entrada `S20DeviceHub` gravada em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

### 5. Testes

- `dotnet build -c Release`: passou, 0 avisos e 0 erros.
- Publicação single-file win-x64 self-contained: passou.
- Teste de integração real: app detectou SM-G980F/Android 13 por USB e manteve o monitor ativo; consulta ADB retornou bateria/armazenamento.
- Recuperação: `adb reconnect device`, seguido de 10 s de espera; o serial continuou `device` e o monitor permaneceu ativo.
- Backup local automático: 20 arquivos, 226,06 MB em `Documents/GalaxyS20Backups/GalaxyS20_20261202_032318`.
- Integridade independente: os 20 arquivos conferidos por tamanho e SHA‑256; 237.039.231 bytes, todos iguais ao manifesto.
- Push/pull de um arquivo sintético de 52 bytes via ADB: hashes coincidiram.
- scrcpy: já havia uma janela em execução para SM-G980F, mantida sem criar uma duplicata. A janela e o processo foram detectados.
- Verificação visual por automação de desktop: indisponível nesta execução (`failed to read Node version`, código `0xc0000142`); a janela do app foi confirmada por processo/título, mas não foi possível validar os cliques das abas por automação visual.

### 6. Pendências externas / limites

- Upload real à nuvem não foi executado: esta máquina não tem cliente cloud ou remote autenticado. O app pode copiar para uma pasta que o usuário configure para sincronizar, ou usar um remote rclone crypt.
- A cópia cobre o armazenamento compartilhado acessível por ADB, não `/data/data` nem backup integral do sistema; esses dados exigem privilégios que o app não cria.
- O teste ADB criou `/data/local/tmp/S20DeviceHub-transfer-test.txt` (52 bytes). A tentativa de apagá-lo foi rejeitada pela política local do terminal (“blocked by policy”); o arquivo temporário permanece no aparelho. Não foi feito desvio para contornar a rejeição.
- `adb reconnect device` não simula desconexão física do cabo; essa validação depende de um hotplug físico. Não foi necessário reiniciar o servidor ADB global.

### 7. Interface Stitch integrada

- A tela antiga foi substituída por uma interface local em HTML/CSS/JavaScript dentro do WinForms via WebView2. O estilo usa os tokens do Stitch (azul-bebê, marinho, cinza escuro e cartões translúcidos); nenhuma CDN, fonte remota ou serviço de controle de rede é carregado.
- A ponte WebView2 liga conexão/diagnóstico, scrcpy, navegação e transferência de arquivos, atalhos do Android, instalação APK, captura, logcat, shell com confirmação, reinício confirmado, preferências contínuas e backup/histórico/verificação.
- Os valores ilustrativos do Stitch foram removidos. A tela exibiu os dados atuais do S20: SM-G980F, Android 13, transporte USB, bateria 100% e cerca de 103 GB livres de 108 GB. O estado de cloud aparece como não configurado, e a opção de envio permanece desligada.
- O teste de leitura ADB confirmou `RQ8N90EY8GK` como `device`; `ls -1p /sdcard/Download` retornou `Android_Dex_Windows (1).zip`. Nenhum arquivo foi enviado, apagado ou alterado no telefone nesta etapa.
- Inspeção visual da janela confirmou as páginas Visão geral e Sistema e apps renderizadas em 1600×900, com os valores reais e preferências carregadas. A automação CUA falhou ao iniciar (`failed to read Node version`, `0xc0000142`), então não foi possível automatizar cliques e verificar individualmente cada fluxo pela tela.
- `node --check ui/app.js`: passou. `dotnet clean` e `dotnet build -c Release --no-restore`: passaram, 0 avisos e 0 erros depois de remover a referência WPF não usada do pacote WebView2.
- WebView2 Runtime está instalado neste PC. Para outras máquinas, mantenha a pasta `portable/ui` junto ao executável e instale o Runtime se ainda não estiver disponível.
- Publicação `win-x64`, self-contained e single-file passou. `portable/` contém `DeviceHub.exe` e `ui/index.html`, `ui/styles.css`, `ui/app.js`; o executável publicado tem cerca de 117 MB.
- A versão publicada foi reiniciada. O processo responde e a conexão permaneceu como `device` por USB; a consulta final confirmou USB alimentando, bateria 100% e o armazenamento compartilhado acessível. O scrcpy existente foi mantido sem duplicação.
- Não executei shell, instalação, reinicialização, exclusão, transferência nem backup manual pelos novos botões; são ações com efeito no telefone ou no PC e permanecem com confirmação na interface.
