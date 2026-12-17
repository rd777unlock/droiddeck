/* ==========================================================================
   DroidDeck Smart Tooltips — Explicações claras ao passar o mouse (0% GPU)
   Mostra o que cada botão, aba, switch ou tarefa faz em português simples.
   ========================================================================== */
(() => {
  'use strict';

  const BY_PAGE = {
    overview: {
      title: 'Dispositivo (Início)',
      desc: 'Mostra o celular conectado (Android ou iPhone), espelhamento de tela, laudo de saúde, Wi-Fi e controles rápidos.'
    },
    files: {
      title: 'Arquivos do Celular',
      desc: 'Navega nas pastas do aparelho (Download, DCIM, Documentos) para copiar arquivos do celular para o PC ou enviar do PC para o celular.'
    },
    apps: {
      title: 'Aplicativos e Lojas',
      desc: 'Lista aplicativos instalados, permite instalar arquivos .apk/.ipa, extrair APK, desinstalar e buscar apps na Play Store ou App Store.'
    },
    backups: {
      title: 'Backups Seguros',
      desc: 'Cria cópias locais de segurança das fotos, arquivos e dados do aparelho com verificação de integridade SHA-256.'
    },
    flash: {
      title: 'Flash & Firmware (Odin / IPSW)',
      desc: 'Instala ou restaura o sistema operacional do aparelho: Samsung (Odin), Xiaomi/Motorola/Pixel (Fastboot) e iPhone (IPSW.me oficial).'
    },
    kernels: {
      title: 'Kernels, Bootloader e Root Oficial',
      desc: 'Diagnostica kernel/GKI/slots A-B, desbloqueia bootloader oficialmente com autorização do dono e grava imagens de boot/init_boot.'
    },
    mdm: {
      title: 'MDM Empresarial & Vendas Parceladas',
      desc: 'Aba dedicada para gerenciar aparelhos vendidos parcelados usando Android Enterprise Device Owner real, bloqueio Kiosk transparente e quitação definitiva.'
    },
    ai: {
      title: 'IA Local no Celular',
      desc: 'Baixa e executa modelos de inteligência artificial (GGUF) diretamente no hardware do smartphone, sem depender da internet.'
    },
    harness: {
      title: 'Automação de Tela (Phone Harness)',
      desc: 'Inspeciona botões da tela do Android e executa toques, digitação e tarefas automáticas guiadas por agente.'
    },
    system: {
      title: 'Sistema, Contas e Configurações',
      desc: 'Gerencia sua conta/perfil, preferências do Windows, celular virtual (emulador), servidor MCP para IAs e atualizações automáticas.'
    }
  };

  const BY_SUBTAB = {
    resumo: { title: 'Resumo & Tela', desc: 'Informações principais do celular conectado, espelhamento integrado, teclado do PC e controles rápidos.' },
    saude: { title: 'Saúde & Laudo Técnico', desc: 'Faz uma varredura de bateria, armazenamento, bootloader e patch de segurança, gerando um laudo exportável (HTML/TXT).' },
    conectividade: { title: 'Wi-Fi & Área de Transferência', desc: 'Conecta o Android sem cabo USB (ADB Wi-Fi), sincroniza copiar/colar e lê notificações.' },
    espelhamento: { title: 'Espelhamento & Log', desc: 'Ajusta resolução, FPS, áudio do scrcpy e mostra o registro técnico de atividades em tempo real.' },
    android: { title: 'Android · Odin / Fastboot', desc: 'Grava ROMs oficiais da Samsung (.tar.md5) ou imagens Fastboot (.img/.zip) de Xiaomi, Motorola e Pixel.' },
    iphone: { title: 'iPhone · Smart Flash IPSW.me', desc: 'Consulta firmwares oficiais assinados pela Apple, baixa com verificação SHA-1 e atualiza ou restaura o iPhone.' },
    diagnostico: { title: 'Diagnóstico & Modos', desc: 'Mostra versão do kernel, arquitetura, slot ativo A/B e botões para reiniciar em Fastboot ou Recovery.' },
    bootloader: { title: 'Bootloader & Root Oficial', desc: 'Consulta política da fabricante, desbloqueia bootloader oficialmente e puxa imagens patcheadas pelo Magisk/KernelSU.' },
    instalar: { title: 'Instalar Kernel & Log', desc: 'Testa kernel temporariamente (fastboot boot), grava partições seguras ou envia AnyKernel3 via ADB Sideload.' },
    contas: { title: 'Contas, Perfil & Perfis Rápidos', desc: 'Configura sua conta/oficina, vincula Apple ID, Google Drive e GitHub, escolhe perfis prontos e exporta suas configurações.' },
    drivers: { title: 'Drivers USB & Base de Aparelhos', desc: 'Baixa e instala drivers direto pelo aplicativo (sem redirect), lista drivers baixados/instalados e consulta a base leve de modelos.' },
    comunidade: { title: 'Comunidade & Ajuda Mútua', desc: 'Mural moderado de soluções verificadas por usuários e técnicos, com botões para aplicar cada solução em 1 clique.' },
    vendas: { title: 'Vendas Parceladas & MDM Real (Beta)', desc: 'Gerencia aparelhos vendidos parcelados usando Android Enterprise Device Owner real (bloqueio Kiosk transparente e liberação definitiva na quitação).' },
    geral: { title: 'Atalhos & Windows', desc: 'Atalhos rápidos do Android, comportamento de inicialização, modo leve para PCs antigos, DNS padrão e auditoria periódica.' },
    emulador: { title: 'Celular Virtual (Emulador)', desc: 'Abre um Android virtual leve (1 GB RAM) direto no PC para testar o DroidDeck como se fosse um celular USB físico.' },
    mcp: { title: 'Servidor MCP & Terminal', desc: 'Integra o DroidDeck com Claude Code, Gemini CLI, Codex ou Cursor e testa o handshake local.' },
    sobre: { title: 'Atualizações & Sobre', desc: 'Verifica novas versões do DroidDeck, aplica atualizações silenciosas e mostra os detalhes da instalação.' }
  };

  const BY_ACTION = {
    'refresh': { title: 'Atualizar Conexão', desc: 'Procura novamente por celulares Android e iPhones conectados via USB ou Wi-Fi.' },
    'reconnect': { title: 'Reconectar Aparelho', desc: 'Reinicia a comunicação ADB/USB caso o cabo tenha oscilado ou o aparelho apareça offline.' },
    'mirror-embedded': { title: 'Espelhar Tela Integrada', desc: 'Abre a tela do Android ao lado direito do DroidDeck para controlar com mouse e teclado.' },
    'mirror-popout': { title: 'Espelhar em Janela Solta', desc: 'Abre o espelhamento da tela em uma janela independente que você pode mover para outro monitor.' },
    'mirror-stop': { title: 'Parar Espelhamento', desc: 'Encerra a transmissão da tela do celular e libera memória/CPU.' },
    'mirror-record-toggle': { title: 'Gravar Tela em MP4', desc: 'Inicia ou para a gravação em vídeo da tela do celular (salva em Vídeos\\DroidDeck).' },
    'toggle-phone-keyboard': { title: 'Digitar no Celular pelo PC', desc: 'Ativa ou desativa a digitação direta usando o teclado físico do computador (Esc devolve ao PC).' },
    'open-android-keyboard-settings': { title: 'Layout de Teclado do Android', desc: 'Abre as configurações de teclado físico no celular para ajustar acentos ABNT2.' },
    'capture': { title: 'Capturar Tela (Print)', desc: 'Tira um print em alta qualidade da tela atual do celular e salva em Imagens\\DroidDeck.' },
    'reboot': { title: 'Reiniciar Aparelho', desc: 'Reinicia o celular conectado normalmente.', warn: 'A conexão cairá por alguns segundos durante o reinício.' },
    'open-tutorial': { title: 'Ajuda e Tutorial', desc: 'Abre o guia passo a passo explicando como conectar o celular e usar os recursos principais.' },

    // Saúde & Laudo
    'device-health-scan': { title: 'Gerar Laudo de Saúde', desc: 'Verifica bateria, temperatura, tensão, armazenamento, bootloader e patch de segurança do aparelho.' },
    'device-health-export': { title: 'Exportar Laudo', desc: 'Salva o laudo técnico gerado em arquivo HTML bonito (para imprimir/enviar ao cliente) ou texto TXT.' },

    // Wi-Fi, Clipboard, Notificações, scrcpy
    'wifi-enable': { title: 'Ativar ADB sem Cabo (Wi-Fi)', desc: 'Habilita a porta 5555 no Android conectado via USB para você poder desconectar o cabo e continuar via Wi-Fi.' },
    'wifi-connect': { title: 'Conectar por IP:Porta', desc: 'Conecta o DroidDeck a um celular Android na mesma rede Wi-Fi informando o endereço IP.' },
    'wifi-pair': { title: 'Parear Depuração sem Fio', desc: 'Emparelha Android 11+ usando o IP:porta e código de 6 dígitos das Opções do Desenvolvedor.' },
    'clipboard-to-phone': { title: 'Enviar Texto para o Celular', desc: 'Copia o texto digitado (ou do Ctrl+C do PC) direto para a área de transferência do Android.' },
    'clipboard-from-phone': { title: 'Ler Clipboard do Celular', desc: 'Puxa o texto copiado no Android para a área de transferência do computador.' },
    'load-notifications': { title: 'Carregar Notificações', desc: 'Exibe as notificações ativas no celular diretamente na tela do PC.' },
    'save-mirror-settings': { title: 'Salvar Ajustes do Espelhamento', desc: 'Grava a resolução, taxa de bits, FPS e opção de áudio para os próximos espelhamentos.' },

    // Arquivos
    'list-files': { title: 'Abrir / Atualizar Pasta', desc: 'Lista todos os arquivos e subpastas do diretório informado no aparelho.' },
    'parent-folder': { title: 'Subir uma Pasta', desc: 'Volta para o diretório anterior no celular.' },
    'pull-selected': { title: 'Baixar Selecionados para o PC', desc: 'Copia os arquivos ou pastas marcados do celular para uma pasta do computador.' },
    'push-file': { title: 'Enviar Arquivo do PC', desc: 'Envia um arquivo do seu computador para a pasta aberta atualmente no aparelho.' },
    'push-folder': { title: 'Enviar Pasta Inteira', desc: 'Copia uma pasta completa do computador para o armazenamento do Android.' },

    // Apps e Lojas
    'load-packages': { title: 'Listar Aplicativos', desc: 'Carrega a lista de aplicativos instalados no Android ou iPhone conectado.' },
    'install-apk': { title: 'Instalar APK / IPA Local', desc: 'Escolhe um arquivo .apk (Android) ou .ipa (iPhone) no PC e instala direto no aparelho.' },
    'store-apple-login': { title: 'Vincular Conta Apple ID (2FA)', desc: 'Abre o login oficial seguro via ipatool para baixar aplicativos da App Store (sua senha nunca fica salva no DroidDeck).' },
    'store-search': { title: 'Buscar Aplicativo na Loja', desc: 'Procura o app na App Store (iPhone) ou abre direto na Google Play do celular conectado (Android).' },

    // Backups
    'backup-now': { title: 'Iniciar Backup Agora', desc: 'Copia os arquivos do celular para o PC com verificação criptográfica SHA-256 de cada arquivo.' },
    'cancel-backup': { title: 'Cancelar Backup', desc: 'Interrompe com segurança o backup em andamento.' },
    'verify-backup': { title: 'Verificar Integridade (SHA-256)', desc: 'Confere se todos os arquivos do último backup estão íntegros e sem corrupção.' },
    'choose-backup-folder': { title: 'Escolher Pasta de Backups', desc: 'Define em qual pasta do PC os backups locais serão armazenados.' },
    'choose-cloud-folder': { title: 'Escolher Pasta da Nuvem', desc: 'Seleciona uma pasta sincronizada (Google Drive / OneDrive) para receber cópia automática.' },
    'save-backup-settings': { title: 'Salvar Destino de Backup', desc: 'Salva as configurações de pasta sincronizada e cópia automática em nuvem.' },

    // Flash & Odin & IPSW
    'odin-scan-folder': { title: 'Auto-Detectar Pasta ROM', desc: 'Lê uma pasta baixada e preenche automaticamente BL, AP, CP e HOME_CSC (protegendo seus dados).' },
    'odin-switch-csc': { title: 'Alternar HOME_CSC / CSC', desc: 'Troca entre manter seus dados pessoais (HOME_CSC) ou limpar o aparelho do zero (CSC).' },
    'odin-pick-slot': { title: 'Selecionar Arquivo do Slot', desc: 'Abre o seletor para escolher o arquivo .tar.md5, .img ou .zip correspondente a este slot.' },
    'odin-reboot-download': { title: 'Entrar em Download Mode', desc: 'Reinicia um aparelho Samsung conectado via ADB direto para o Modo Download (Odin).' },
    'odin-status': { title: 'Verificar Porta USB/Fastboot', desc: 'Verifica se o aparelho foi reconhecido em modo ADB, Fastboot ou Download Mode.' },
    'odin-reset-slots': { title: 'Limpar Slots', desc: 'Limpa os caminhos selecionados de BL, AP, CP, CSC e USERDATA sem apagar nenhum arquivo do disco.' },
    'odin-start': { title: 'Iniciar Gravação de Firmware (Start)', desc: 'Inicia o flash dos arquivos selecionados via Odin4 ou Fastboot com confirmação prévia.', warn: 'Não desconecte o cabo USB durante a gravação.' },
    'ipsw-load-catalog': { title: 'Carregar Firmwares IPSW.me', desc: 'Busca no servidor oficial ipsw.me todas as versões do iOS e mostra quais ainda estão assinadas pela Apple.' },
    'ipsw-cancel-download': { title: 'Cancelar Download do IPSW', desc: 'Interrompe o download em andamento e apaga o arquivo temporário incompleto.' },
    'ios-pair': { title: 'Autorizar iPhone (Confiar)', desc: 'Solicita o pareamento USB oficial para liberar leitura de dados, backup e arquivos do iPhone.' },
    'ios-devmode': { title: 'Modo de Desenvolvedor iOS', desc: 'Auxilia a ativar o Modo de Desenvolvedor oficial da Apple (necessário para captura de tela e diagnósticos).' },
    'ios-enter-recovery': { title: 'Entrar em Modo Recovery', desc: 'Coloca o iPhone no modo de recuperação oficial (tela do cabo/computador) para atualização ou restauração.' },
    'ios-exit-recovery': { title: 'Sair do Modo Recovery', desc: 'Tira o iPhone do modo de recuperação e reinicia o aparelho normalmente sem apagar dados.' },
    'ios-ipsw-update': { title: 'Atualizar iOS (Mantendo Dados)', desc: 'Instala um arquivo .ipsw oficial da Apple mantendo fotos, apps e ajustes do iPhone.' },
    'ios-ipsw-restore': { title: 'Restaurar iOS do Zero', desc: 'Reinstala o sistema limpo de fábrica usando um arquivo .ipsw oficial da Apple.', warn: 'Atenção: apaga todos os dados do iPhone.' },
    'ios-backup': { title: 'Backup Local do iPhone', desc: 'Cria um backup completo local do iPhone via USB usando libimobiledevice.' },
    'ios-screenshot': { title: 'Print da Tela do iPhone', desc: 'Captura a tela atual do iPhone em PNG (exige Modo de Desenvolvedor ativo).' },
    'ios-reboot': { title: 'Reiniciar iPhone', desc: 'Envia comando oficial de reinicialização via USB para o iPhone.' },

    // Kernels & Bootloader & Root
    'kernel-probe': { title: 'Diagnosticar Kernel e Bootloader', desc: 'Lê versão do kernel, tag GKI, slot A/B, status do bootloader e partição recomendada (init_boot ou boot).' },
    'kernel-reboot-bootloader': { title: 'Reiniciar em Fastboot / Bootloader', desc: 'Reinicia o Android para a tela do bootloader (Fastboot), necessária para flash de boot/kernel.' },
    'kernel-reboot-recovery': { title: 'Reiniciar em Recovery', desc: 'Reinicia o Android para o modo Recovery (Stock, TWRP ou OrangeFox) para uso de ADB Sideload.' },
    'kernel-fastboot-reboot': { title: 'Sair do Fastboot (Reiniciar Sistema)', desc: 'Reinicia o aparelho que está no modo Fastboot de volta para o Android normal.' },
    'kernel-get-unlock-data': { title: 'Obter Unlock Data (Motorola/OEM)', desc: 'Lê o código de identificação oficial via fastboot oem get_unlock_data e copia para a área de transferência.' },
    'kernel-unlock-bootloader': { title: 'Desbloquear Bootloader Oficial', desc: 'Envia o comando oficial fastboot flashing unlock / oem unlock (requer confirmação física na tela do aparelho).', warn: 'Atenção: o desbloqueio oficial apaga todos os dados do celular.' },
    'kernel-lock-bootloader': { title: 'Rebloquear Bootloader', desc: 'Rebloqueia o bootloader com fastboot flashing lock.', warn: 'Só use com ROM e kernel 100% originais de fábrica.' },
    'kernel-boot-temp': { title: 'Testar Kernel Temporariamente', desc: 'Inicia um arquivo .img pela memória RAM (fastboot boot) sem gravar na partição — basta reiniciar para voltar ao normal.' },
    'kernel-flash-img': { title: 'Gravar Imagem .img na Partição', desc: 'Grava um arquivo .img de kernel ou root patcheado na partição selecionada (boot, init_boot, vendor_boot, dtbo ou vbmeta).', warn: 'Confira se a imagem é exata para o modelo do aparelho.' },
    'kernel-sideload-zip': { title: 'Instalar Kernel .zip (ADB Sideload)', desc: 'Envia um pacote AnyKernel3 (.zip) diretamente para o Recovery em modo ADB Sideload.' },
    'kernel-pull-patched': { title: 'Puxar Imagem Patcheada (Magisk/KSU)', desc: 'Busca automaticamente o arquivo *patched*.img mais recente na pasta Download do celular e copia para o PC.' },
    'kernel-set-slot': { title: 'Alternar Slot A/B', desc: 'Define qual slot de inicialização (A ou B) ficará ativo no próximo boot.' },
    'kernel-open-url': { title: 'Abrir Portal Oficial', desc: 'Abre no navegador a página oficial do projeto ou portal da fabricante.' },

    // IA Local
    'ai-refresh': { title: 'Atualizar Status da IA', desc: 'Verifica se o motor llama-server está instalado no celular e quais modelos .gguf existem lá.' },
    'bench-test-run': { title: 'Teste de Bancada & Pontuação (0–100)', desc: 'Roda 9 testes reais de hardware (bateria/ciclos, tela/painel, Knox/Boot, touch, sensores, câmeras, áudio, rede e memória) e calcula nota estilo 3uTools.' },
    'bench-test-vibrate': { title: 'Testar Vibração & Botão Físico', desc: 'Envia um pulso real de 300 ms ao motor de vibração e testa o retorno de volume no aparelho.' },
    'bench-test-export': { title: 'Exportar Laudo de Pontuação (HTML)', desc: 'Gera um relatório imprimível com a nota 0–100, selo de classificação e tabela de hardware pronta para entregar ao cliente.' },
    'ai-auto-install-runtime': { title: 'Instalar Runtime Oficial (1 Clique)', desc: 'Baixa automaticamente a versão oficial ARM64 do llama-server (ggml-org/llama.cpp) e instala no Android via ADB.' },
    'ai-import-runtime': { title: 'Importar Runtime llama-server Manual', desc: 'Envia arquivos binários ARM64 locais do motor de IA para o celular.' },
    'ai-import-model': { title: 'Importar Modelo .gguf Local', desc: 'Envia um arquivo de modelo de IA (.gguf) do seu computador para o celular.' },
    'ai-download-custom': { title: 'Baixar Modelo por Link HTTPS', desc: 'Baixa um modelo .gguf de uma URL HTTPS e envia direto para o aparelho.' },
    'ai-cancel-download': { title: 'Cancelar Download do Modelo', desc: 'Interrompe o download de IA em andamento.' },
    'ai-start': { title: 'Iniciar Servidor de IA no Celular', desc: 'Carrega o modelo escolhido na memória do Android e abre a ponte para o chat.' },
    'ai-connect-bridge': { title: 'Conectar Ponte ADB da IA', desc: 'Encaminha a porta do servidor de IA já rodando no celular para o computador.' },
    'ai-stop': { title: 'Parar Servidor de IA', desc: 'Encerra o motor de IA no celular para liberar RAM e economizar bateria.' },
    'ai-chat-send': { title: 'Enviar Mensagem para IA', desc: 'Envia sua pergunta para o modelo rodando localmente no smartphone.' },
    'ai-chat-cancel': { title: 'Interromper Resposta', desc: 'Para a geração de texto da IA imediatamente.' },
    'ai-clear-chat': { title: 'Limpar Conversa', desc: 'Apaga o histórico visual do chat atual para começar um novo assunto.' },

    // Automação (Phone Harness)
    'harness-inspect': { title: 'Inspecionar Tela Atual', desc: 'Lê todos os botões e textos visíveis na tela do Android com suas coordenadas.' },
    'harness-mdns': { title: 'Descobrir Celulares na Rede (mDNS)', desc: 'Procura automaticamente aparelhos com Depuração sem Fio anunciados no Wi-Fi.' },
    'harness-awake-toggle': { title: 'Manter Tela Acordada', desc: 'Mantém o visor do celular ligado periodicamente durante automações longas.' },
    'harness-agent-run': { title: 'Executar Agente Autônomo', desc: 'Faz a IA ler a tela e executar passos automaticamente até cumprir o objetivo informado.' },
    'harness-agent-stop': { title: 'Parar Agente', desc: 'Interrompe imediatamente a execução autônoma no celular.' },
    'harness-open-app': { title: 'Abrir App por Nome', desc: 'Encontra e abre um aplicativo instalado digitando apenas o nome (ex.: WhatsApp, Ajustes).' },
    'harness-tap-text': { title: 'Tocar em Texto/Botão', desc: 'Localiza um botão pelo texto visível na tela do celular e toca nele automaticamente.' },
    'harness-type': { title: 'Digitar no Campo em Foco', desc: 'Envia o texto digitado diretamente para a caixa de texto ativa no Android.' },
    'harness-clear-steps': { title: 'Limpar Passos', desc: 'Limpa a lista de ações executadas pelo agente.' },

    // Sistema, Contas, Emulador, MCP, Updates
    'open-settings': { title: 'Abrir Configurações do Android', desc: 'Abre o aplicativo Ajustes/Configurações diretamente na tela do celular.' },
    'open-wifi': { title: 'Abrir Redes Wi-Fi no Celular', desc: 'Abre a tela de gerenciamento de Wi-Fi direto no Android.' },
    'open-bluetooth': { title: 'Abrir Bluetooth no Celular', desc: 'Abre a tela de dispositivos Bluetooth no Android.' },
    'logcat': { title: 'Ler Logcat do Android', desc: 'Captura os últimos 300 eventos técnicos do sistema Android para diagnóstico.' },
    'run-shell': { title: 'Executar Comando ADB Shell', desc: 'Roda o comando digitado diretamente no terminal interno do Android (pede confirmação).' },
    'health-check-now': { title: 'Auditar Módulos Agora', desc: 'Verifica imediatamente se ADB, Fastboot, ferramentas iOS e ponte MCP estão saudáveis.' },
    'apply-default-dns': { title: 'Aplicar DNS Privado', desc: 'Configura o DNS privado do Android (Automático, Cloudflare 1.1.1.1, Google ou Quad9).' },
    'emu-start': { title: 'Abrir Celular Virtual Leve', desc: 'Inicia o emulador Android local (1 GB RAM no modo econômico) e conecta automaticamente como USB.' },
    'emu-stop': { title: 'Parar Celular Virtual', desc: 'Encerra o emulador Android aberto para liberar memória do PC.' },
    'emu-list': { title: 'Atualizar Lista de AVDs', desc: 'Recarrega os aparelhos virtuais disponíveis no Android SDK deste PC.' },
    'mcp-test-handshake': { title: 'Testar Handshake MCP', desc: 'Valida se o servidor DroidDeck.Mcp.exe responde corretamente às IAs de terminal.' },
    'mcp-copy-snippet': { title: 'Copiar Configuração MCP', desc: 'Copia o trecho de configuração pronto para colar no Claude Code, Codex, Gemini CLI ou Cursor.' },
    'update-check': { title: 'Verificar Atualizações', desc: 'Procura novas versões do DroidDeck localmente ou no link de releases configurado.' },
    'update-download': { title: 'Baixar Nova Versão', desc: 'Faz o download seguro via HTTPS do novo instalador com verificação de integridade.' },
    'update-install': { title: 'Aplicar Atualização e Reiniciar', desc: 'Fecha o app, instala a nova versão silenciosamente sem perder configurações e reabre o DroidDeck.' },
    'save-update-settings': { title: 'Salvar Preferências de Update', desc: 'Guarda a verificação automática e o endereço do feed de atualizações.' },
    'ports-refresh': { title: 'Atualizar Portas USB/COM/Fastboot', desc: 'Reescaneia agora todas as portas físicas (ADB, Fastboot, Download COM e iOS).' },

    // Nova Central de Contas & Configurações
    'save-account-settings': { title: 'Salvar Conta e Preferências', desc: 'Salva seu perfil de técnico/usuário, contas de referência, densidade da interface e preferências de dicas.' },
    'apply-usage-preset': { title: 'Aplicar Perfil Pronto', desc: 'Ajusta automaticamente Modo Básico/Pro, desempenho, dicas e monitoramento para o seu cenário de uso.' },
    'export-app-settings': { title: 'Exportar Configurações (.json)', desc: 'Salva todas as suas preferências e perfis em um arquivo JSON para backup ou uso em outro PC.' },
    'import-app-settings': { title: 'Importar Configurações (.json)', desc: 'Restaura suas preferências salvas de um arquivo JSON exportado anteriormente.' },
    'reset-app-settings': { title: 'Restaurar Padrões de Fábrica', desc: 'Volta todas as preferências do aplicativo para o padrão inicial sem apagar seus backups.', warn: 'Suas preferências personalizadas serão redefinidas.' },

    // Drivers USB Diretos & Base
    'drivers-status': { title: 'Atualizar Drivers', desc: 'Reescaneia os drivers baixados em Downloads\\DroidDeck-Drivers e os drivers USB já instalados no Windows.' },
    'drivers-download': { title: 'Baixar / Instalar Driver Direto', desc: 'Baixa e instala o driver oficial diretamente dentro do DroidDeck, sem abrir navegador nem redirecionamento.' },
    'drivers-cancel': { title: 'Cancelar Download do Driver', desc: 'Interrompe o download ou instalação do driver em andamento.' },
    'drivers-install-local': { title: 'Instalar Driver Baixado', desc: 'Executa o instalador (.exe/.msi) ou instala os arquivos .inf diretamente no Windows via pnputil.' },
    'drivers-import': { title: 'Importar Driver do PC', desc: 'Adiciona um arquivo .exe, .msi, .zip ou .inf do seu computador à biblioteca de drivers do DroidDeck.' },
    'drivers-delete': { title: 'Remover Driver Baixado', desc: 'Apaga o instalador baixado da pasta Downloads\\DroidDeck-Drivers para liberar espaço.' },
    'drivers-open-folder': { title: 'Abrir Pasta de Drivers', desc: 'Abre no Windows Explorer a pasta Downloads\\DroidDeck-Drivers com todos os pacotes salvos.' },
    'security-quick-clean': { title: 'Limpar Vírus Agora (1 Clique)', desc: 'Varre o celular, reativa o Play Protect, remove adwares/limpadores falsos e APKs soltos e limpa caches temporários com segurança.' },
    'security-scan-android': { title: 'Só Escanear Celular', desc: 'Inspeciona apps fora da loja, permissões de Acessibilidade/Administrador e APKs soltos sem apagar nada automaticamente.' },
    'security-scan-pc': { title: 'Escanear PC (Windows Defender)', desc: 'Roda o antivírus nativo Windows Defender sob demanda na pasta de transferências do DroidDeck sem pesar o PC.' },
    'finance-check-mdm': { title: 'Verificar Prontidão MDM', desc: 'Verifica se o Android conectado está sem contas Google e pronto para provisionamento oficial Android Enterprise.' },
    'finance-provision-mdm': { title: 'Provisionar MDM Real (Device Owner)', desc: 'Instala o DroidDeck Companion APK e ativa o modo oficial Android Enterprise Device Owner no aparelho recém-formatado.', warn: 'Exige ciência do comprador no contrato e aparelho sem contas Google.' },
    'finance-lock-real': { title: 'Bloquear Aparelho (Kiosk Real)', desc: 'Ativa a tela de bloqueio contratual real (LockTask) exibindo loja, vencimento e botão de suporte.' },
    'finance-unlock-real': { title: 'Desbloquear Aparelho', desc: 'Sai imediatamente do modo Kiosk e libera o uso normal do celular.' },
    'finance-payoff-release': { title: 'Quitar & Remover MDM', desc: 'Remove definitivamente o vínculo Android Enterprise Device Owner após a quitação da venda.' }
  };

  const BY_ID = {
    'pro-mode-switch': { title: 'Alternar Modo Básico / Modo Pro', desc: 'Modo Básico deixa a tela mais limpa para o dia a dia. Modo Pro (gratuito) libera ADB Wi-Fi, Terminal, Logcat e controles avançados.' },
    'device-select': { title: 'Selecionar Aparelho Ativo', desc: 'Alterna rapidamente qual celular Android ou iPhone conectado você deseja controlar agora.' },
    'port-adb': { title: 'Monitor ADB (Android)', desc: 'Indica se há Android conectado via USB ou Wi-Fi. Clique para reescanear todas as portas agora.' },
    'port-fastboot': { title: 'Monitor Fastboot / Bootloader', desc: 'Indica se há um Android em modo Fastboot pronto para gravação. Clique para verificar agora.' },
    'port-download': { title: 'Monitor Download Mode (ID:COM)', desc: 'Detecta porta serial COM da Samsung em Modo Download (Odin). Clique para atualizar.' },
    'port-ios': { title: 'Monitor iOS (Apple USB)', desc: 'Mostra se um iPhone/iPad está conectado em modo Normal, Recovery ou DFU.' },
    'footer-version-pill': { title: 'Versão e Atualizações', desc: 'Mostra a versão atual do DroidDeck. Clique para abrir a aba de atualizações e verificar novidades.' },
    'btn-switch-home-csc': { title: 'HOME_CSC — Mantém Seus Dados', desc: 'Usa o arquivo HOME_CSC da Samsung para atualizar o sistema sem apagar fotos, conversas ou apps.' },
    'btn-switch-wipe-csc': { title: 'CSC — Limpeza Completa de Fábrica', desc: 'Usa o arquivo CSC padrão para zerar completamente o aparelho como novo.', warn: 'Atenção: apaga todos os dados do celular.' },
    'odin-auto-reboot': { title: 'Auto Reboot', desc: 'Reinicia o aparelho automaticamente assim que a gravação terminar com sucesso.' },
    'odin-f-reset': { title: 'F. Reset Time', desc: 'Mantém o comportamento padrão do Odin reiniciando o relógio interno do processo de flash.' },
    'kernel-all-slots': { title: 'Gravar nos Dois Slots (A e B)', desc: 'Aplica a imagem .img simultaneamente nos slots A e B em aparelhos com partição dupla.' },
    'kernel-disable-verity': { title: 'Desativar Verity no vbmeta', desc: 'Usado apenas ao gravar vbmeta para kernels/ROMs personalizadas que exigem verificação desativada.', warn: 'Pode exigir restauração de fábrica em vários modelos.' },
    'start-with-windows': { title: 'Iniciar com o Windows', desc: 'Abre o DroidDeck minimizado na bandeja ao ligar o PC para monitorar seus aparelhos automaticamente.' },
    'auto-reconnect': { title: 'Auto-reconexão ADB', desc: 'Tenta reconectar automaticamente caso o cabo USB ou a rede Wi-Fi oscile.' },
    'persistent-watchdog': { title: 'Auditoria Periódica (60s)', desc: 'Verifica a cada 60 segundos se ADB, Fastboot, iOS e ponte MCP continuam ativos e saudáveis.' },
    'lite-performance-mode': { title: 'Modo Desempenho (PCs DDR2/DDR3)', desc: 'Desativa efeitos de vidro/transparência e animações para rodar leve mesmo em computadores antigos sem placa de vídeo.' },
    'guided-coach-enabled': { title: 'Guia Inteligente para Iniciantes', desc: 'Mostra pequenas dicas contextuais quando detecta dificuldade ou aparelho desconectado.' },
    'tooltips-enabled-toggle': { title: 'Descrições ao Passar o Mouse', desc: 'Exibe este balão explicativo sempre que você descansar o mouse sobre qualquer botão ou tarefa.' },
    'confirm-destructive-toggle': { title: 'Proteção Extra em Ações Críticas', desc: 'Exige confirmação adicional antes de operações que apagam dados ou reiniciam o aparelho.' },
    'auto-mirror': { title: 'Espelhar Automaticamente ao Conectar', desc: 'Abre a tela espelhada do Android sozinho assim que o cabo USB é conectado.' },
    'keep-awake': { title: 'Impedir Suspensão do PC', desc: 'Evita que o Windows entre em modo de espera enquanto um aparelho estiver conectado.' },
    'auto-phone-keyboard': { title: 'Teclado Automático no Celular', desc: 'Quando você toca em um campo de texto no celular, o teclado do PC passa a digitar lá automaticamente.' },
    'brightness-slider': { title: 'Controle de Brilho da Tela', desc: 'Arraste para aumentar ou diminuir o brilho da tela do Android em tempo real.' },
    'emu-lite-check': { title: 'Emulador em Modo Econômico', desc: 'Limita o celular virtual a 1 GB de RAM e 2 núcleos sem áudio/animação para rodar bem em PCs modestos.' },
    'auto-check-updates': { title: 'Verificar Atualizações Automaticamente', desc: 'Procura novas versões ao abrir o DroidDeck para manter o app atualizado sem esforço.' }
  };

  const BY_KEY = {
    '3': { title: 'Botão Início (Home)', desc: 'Volta para a tela inicial do celular.' },
    '4': { title: 'Botão Voltar', desc: 'Simula o botão Voltar do Android.' },
    '187': { title: 'Apps Recentes', desc: 'Abre o alternador de aplicativos recentes no celular.' },
    '26': { title: 'Botão Ligar / Bloquear Tela', desc: 'Liga ou desliga a tela do celular.' },
    '24': { title: 'Aumentar Volume', desc: 'Aumenta o volume do aparelho.' },
    '25': { title: 'Diminuir Volume', desc: 'Diminui o volume do aparelho.' },
    '85': { title: 'Reproduzir / Pausar Mídia', desc: 'Pausa ou retoma música/vídeo no celular.' },
    '87': { title: 'Próxima Faixa', desc: 'Avança para a próxima música ou vídeo.' },
    '88': { title: 'Faixa Anterior', desc: 'Volta para a música ou vídeo anterior.' }
  };

  const BY_BRAND = {
    samsung: { title: 'Samsung (Modo Download / Odin)', desc: 'Seleciona o fluxo de gravação oficial Samsung usando pacotes BL, AP, CP e HOME_CSC.' },
    xiaomi: { title: 'Xiaomi / POCO / Redmi', desc: 'Seleciona o fluxo Fastboot para aparelhos Xiaomi/HyperOS (exige Mi Unlock oficial).' },
    motorola: { title: 'Motorola (Fastboot)', desc: 'Seleciona o fluxo Fastboot oficial para smartphones Motorola.' },
    pixel: { title: 'Google Pixel e Outros Android', desc: 'Seleciona o fluxo padrão Android Fastboot (.zip de fábrica ou imagens .img).' },
    apple: { title: 'Apple iPhone (IPSW.me)', desc: 'Abre o Smart Flash oficial da Apple com catálogo de firmwares assinados e verificação SHA-1.' }
  };

  const BY_ODIN_SLOT = {
    BL: { title: 'Slot BL (Bootloader)', desc: 'Arquivo do carregador de inicialização da ROM Samsung (começa com BL_).' },
    AP: { title: 'Slot AP (Sistema Android)', desc: 'Arquivo principal do sistema operacional Android (começa com AP_, geralmente o maior arquivo).' },
    CP: { title: 'Slot CP (Modem / Sinal)', desc: 'Firmware de rádio, 4G/5G e rede móvel (começa com CP_).' },
    CSC: { title: 'Slot CSC / HOME_CSC (Região)', desc: 'Use HOME_CSC para manter seus dados, ou CSC comum para formatar o aparelho de fábrica.' },
    USERDATA: { title: 'Slot USERDATA (Operadora)', desc: 'Opcional: dados personalizados de operadora.', warn: 'Costuma apagar os dados existentes do aparelho.' }
  };

  const BY_PRESET = {
    workbench: { title: 'Perfil Bancada / Assistência Técnica', desc: 'Ativa Modo Pro, auditoria contínua (60s), auto-reconexão e interface compacta para diagnóstico rápido de clientes.' },
    beginner: { title: 'Perfil Iniciante / Uso Pessoal', desc: 'Ativa Modo Básico limpo, guia interativo passo a passo, dicas ao passar o mouse e backup diário automático.' },
    modest: { title: 'Perfil PC Modesto (DDR2 / DDR3)', desc: 'Desativa efeitos visuais pesados e transparências, mantém emulador em 1 GB RAM e prioriza leveza máxima.' }
  };

  let enabled = true;
  let tipEl = null;
  let activeTarget = null;
  let showTimer = null;

  function ensureTipEl() {
    if (tipEl) return tipEl;
    tipEl = document.createElement('div');
    tipEl.id = 'smart-tooltip';
    tipEl.className = 'smart-tooltip hidden';
    tipEl.setAttribute('role', 'tooltip');
    tipEl.innerHTML = '<div class="smart-tip-title"></div><div class="smart-tip-desc"></div><div class="smart-tip-warn hidden"></div>';
    document.body.appendChild(tipEl);
    return tipEl;
  }

  function resolveInfo(el) {
    if (!el || !(el instanceof Element)) return null;
    const explicitDesc = el.getAttribute('data-tip');
    if (explicitDesc) {
      return {
        title: el.getAttribute('data-tip-title') || (el.textContent || '').trim().slice(0, 48),
        desc: explicitDesc,
        warn: el.getAttribute('data-tip-warn') || ''
      };
    }

    const id = el.id;
    if (id && BY_ID[id]) return BY_ID[id];

    // Checkbox labels wrapping an input with tooltip
    if (el.tagName === 'LABEL') {
      const inner = el.querySelector('input[id], select[id]');
      if (inner && BY_ID[inner.id]) return BY_ID[inner.id];
    }

    const preset = el.getAttribute('data-usage-preset');
    if (preset && BY_PRESET[preset]) return BY_PRESET[preset];

    const page = el.getAttribute('data-page');
    if (page && BY_PAGE[page]) return BY_PAGE[page];

    const subtab = el.getAttribute('data-subtab');
    if (subtab && BY_SUBTAB[subtab]) return BY_SUBTAB[subtab];

    const brand = el.getAttribute('data-brand-flash');
    if (brand && BY_BRAND[brand]) return BY_BRAND[brand];

    const odinSlot = el.getAttribute('data-odin-slot');
    if (odinSlot && BY_ODIN_SLOT[odinSlot]) return BY_ODIN_SLOT[odinSlot];

    const key = el.getAttribute('data-key');
    if (key && BY_KEY[key]) return BY_KEY[key];

    const action = el.getAttribute('data-action');
    if (action && BY_ACTION[action]) return BY_ACTION[action];

    const nativeTitle = el.getAttribute('data-orig-title') || el.getAttribute('title');
    if (nativeTitle && nativeTitle.trim().length > 2) {
      if (el.hasAttribute('title')) {
        el.setAttribute('data-orig-title', nativeTitle);
        el.removeAttribute('title');
      }
      return { title: (el.textContent || '').trim().slice(0, 44) || 'Informação', desc: nativeTitle.trim() };
    }
    return null;
  }

  function findInteractiveTarget(start) {
    if (!start || !(start instanceof Element)) return null;
    const el = start.closest('button, a, label.checkbox-row, label.switch-row, input, select, [data-tip], [data-action], [data-page], [data-subtab], [data-brand-flash], [data-usage-preset]');
    if (!el) return null;
    const info = resolveInfo(el);
    return info ? { el, info } : null;
  }

  function positionTip(targetEl) {
    const tip = ensureTipEl();
    const rect = targetEl.getBoundingClientRect();
    const margin = 10;
    tip.style.left = '0px';
    tip.style.top = '0px';
    tip.classList.remove('hidden');

    const tipRect = tip.getBoundingClientRect();
    const vw = window.innerWidth;
    const vh = window.innerHeight;

    // Prefer above; fallback below; keep inside horizontal viewport
    let top = rect.top - tipRect.height - margin;
    let placement = 'top';
    if (top < 8) {
      top = rect.bottom + margin;
      placement = 'bottom';
    }
    if (top + tipRect.height > vh - 8) {
      top = Math.max(8, vh - tipRect.height - 8);
    }

    let left = rect.left + (rect.width / 2) - (tipRect.width / 2);
    if (left < 10) left = 10;
    if (left + tipRect.width > vw - 10) left = Math.max(10, vw - tipRect.width - 10);

    tip.dataset.placement = placement;
    tip.style.left = `${Math.round(left)}px`;
    tip.style.top = `${Math.round(top)}px`;
  }

  function showFor(targetEl, info) {
    if (!enabled) return;
    const tip = ensureTipEl();
    tip.querySelector('.smart-tip-title').textContent = info.title || '';
    tip.querySelector('.smart-tip-desc').textContent = info.desc || '';
    const warnEl = tip.querySelector('.smart-tip-warn');
    if (info.warn) {
      warnEl.textContent = info.warn;
      warnEl.classList.remove('hidden');
    } else {
      warnEl.textContent = '';
      warnEl.classList.add('hidden');
    }
    positionTip(targetEl);
    requestAnimationFrame(() => tip.classList.add('visible'));
  }

  function hideTip() {
    clearTimeout(showTimer);
    showTimer = null;
    activeTarget = null;
    if (tipEl) {
      tipEl.classList.remove('visible');
      tipEl.classList.add('hidden');
    }
  }

  function scheduleShow(target) {
    if (!enabled) return;
    const hit = findInteractiveTarget(target);
    if (!hit) { hideTip(); return; }
    if (activeTarget === hit.el) return;
    clearTimeout(showTimer);
    activeTarget = hit.el;
    // Prevent native OS title tooltip duplication
    if (hit.el.hasAttribute('title')) {
      hit.el.setAttribute('data-orig-title', hit.el.getAttribute('title') || '');
      hit.el.removeAttribute('title');
    }
    showTimer = setTimeout(() => {
      if (activeTarget === hit.el && document.body.contains(hit.el)) {
        showFor(hit.el, hit.info);
      }
    }, 210);
  }

  document.addEventListener('mouseover', (ev) => scheduleShow(ev.target), true);
  document.addEventListener('focusin', (ev) => scheduleShow(ev.target), true);
  document.addEventListener('mouseout', (ev) => {
    if (!activeTarget) return;
    const related = ev.relatedTarget;
    if (related instanceof Element && activeTarget.contains(related)) return;
    hideTip();
  }, true);
  document.addEventListener('focusout', hideTip, true);
  document.addEventListener('pointerdown', hideTip, true);
  document.addEventListener('scroll', hideTip, true);
  document.addEventListener('keydown', (ev) => { if (ev.key === 'Escape') hideTip(); });

  window.DroidDeckTooltips = {
    setEnabled(val) {
      enabled = val !== false;
      if (!enabled) hideTip();
    },
    isEnabled() { return enabled; },
    hide: hideTip
  };
})();
