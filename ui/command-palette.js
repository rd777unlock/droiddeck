/* ==========================================================================
   DroidDeck Command Palette (Ctrl+K) + Rotinas de 1 Clique (Módulo Criativo)
   Spotlight ultraleve em português natural — 0% GPU, zero dependências.
   ========================================================================== */
(() => {
  'use strict';

  const sendMsg = (action, payload = {}) => {
    window.chrome?.webview?.postMessage({ action, ...payload });
  };

  const navTo = (page, subtab) => {
    document.querySelector(`.nav-item[data-page="${page}"]`)?.click();
    if (subtab) {
      setTimeout(() => {
        document.querySelector(`.seg-tab[data-subtab="${subtab}"]`)?.click();
      }, 40);
    }
  };

  const COMMANDS = [
    // Rotinas Criativas Multi-Passo (Exclusivo DroidDeck)
    {
      group: 'Rotinas de 1 Clique (Exclusivo)',
      title: 'Check-up Completo de Bancada',
      desc: 'Atualiza conexão, escaneia todas as portas USB/Fastboot e gera o Laudo de Saúde automaticamente.',
      keywords: 'checkup bancada laudo diagnostico completo bateria saude rotina',
      badge: 'Rotina',
      run: () => {
        navTo('overview', 'saude');
        sendMsg('refresh');
        sendMsg('ports-refresh', { includeFastboot: true });
        setTimeout(() => sendMsg('device-health-scan'), 350);
      }
    },
    {
      group: 'Rotinas de 1 Clique (Exclusivo)',
      title: 'Diagnóstico Instantâneo de Conexão & Drivers',
      desc: 'Reescaneia portas USB/COM/Fastboot, verifica drivers instalados no Windows e audita ADB/iOS/MCP.',
      keywords: 'nao conecta driver usb cabo offline problema consertar rotina',
      badge: 'Rotina',
      run: () => {
        navTo('system', 'drivers');
        sendMsg('ports-refresh', { includeFastboot: true });
        sendMsg('drivers-status');
        sendMsg('health-check-now');
      }
    },
    {
      group: 'Rotinas de 1 Clique (Exclusivo)',
      title: 'Ativar Modo Ultra-Leve (PC DDR2 / DDR3)',
      desc: 'Aplica instantaneamente o perfil PC Modesto com zero efeitos pesados e interface compacta.',
      keywords: 'leve lento travando pc antigo ddr2 ddr3 desempenho ram',
      badge: 'Rotina',
      run: () => sendMsg('apply-usage-preset', { preset: 'modest' })
    },

    // Ações Diretas Mais Usadas
    { group: 'Ações Rápidas', title: 'Espelhar tela do celular (integrado)', desc: 'Abre o espelhamento scrcpy ao lado da janela.', keywords: 'tela espelhar scrcpy controle mouse', run: () => { navTo('overview', 'resumo'); sendMsg('mirror-embedded'); } },
    { group: 'Ações Rápidas', title: 'Tirar print da tela (PNG)', desc: 'Captura a tela atual do Android ou iPhone.', keywords: 'print captura foto tela screenshot', run: () => sendMsg('capture') },
    { group: 'Ações Rápidas', title: 'Fazer backup seguro agora (SHA-256)', desc: 'Abre Backups e inicia cópia verificada.', keywords: 'backup copia seguranca fotos arquivos', run: () => { navTo('backups'); sendMsg('backup-now'); } },
    { group: 'Ações Rápidas', title: 'Ativar ADB via Wi-Fi (sem cabo)', desc: 'Libera conexão sem fio na porta 5555.', keywords: 'wifi sem fio wireless adb ip', run: () => { navTo('overview', 'conectividade'); sendMsg('wifi-enable'); } },
    { group: 'Ações Rápidas', title: 'Digitar no celular pelo teclado do PC', desc: 'Ativa captura direta do teclado (Ctrl+Alt+K).', keywords: 'teclado digitar escrever pc celular', run: () => sendMsg('toggle-phone-keyboard') },
    { group: 'Ações Rápidas', title: 'Limpar Vírus Agora (1 Clique)', desc: 'Varre adwares, permissões abusivas, APKs soltos e limpa caches no Android.', keywords: 'virus antivirus malware limpar limpeza adware seguranca', run: () => { navTo('overview', 'saude'); sendMsg('security-quick-clean'); } },
    { group: 'Ações Rápidas', title: 'Teste de Bancada & Pontuação (0–100 · Estilo 3uTools)', desc: 'Avalia bateria/ciclos, tela, Knox, sensores, câmeras, áudio e gera nota 0–100 + laudo HTML.', keywords: 'pontuacao 3utools nota bancada teste hardware bateria ciclos tela original laudo', run: () => { navTo('overview', 'saude'); sendMsg('bench-test-run'); } },
    { group: 'Ações Rápidas', title: 'Gerar Laudo Técnico de Saúde', desc: 'Inspeciona bateria, armazenamento, bootloader e patch.', keywords: 'laudo saude bateria ciclos hardware 3utools', run: () => { navTo('overview', 'saude'); sendMsg('device-health-scan'); } },
    { group: 'Manutenção & Flash', title: 'MDM Empresarial & Vendas Parceladas (Beta)', desc: 'Aba dedicada para provisionamento oficial Android Enterprise Device Owner e tela Kiosk contratual.', keywords: 'payjoy mdm knox venda parcelado bloqueio bloqueio remoto empresa loja', run: () => { navTo('mdm'); sendMsg('finance-list'); } },

    // Flash, Kernels, Drivers e Emulador
    { group: 'Manutenção & Flash', title: 'Auto-Detectar Pasta ROM Samsung (Odin)', desc: 'Preenche BL, AP, CP e HOME_CSC automaticamente.', keywords: 'samsung odin rom flash firmware tar md5 home_csc', run: () => { navTo('flash', 'android'); sendMsg('odin-scan-folder'); } },
    { group: 'Manutenção & Flash', title: 'Smart Flash iPhone (IPSW.me oficial)', desc: 'Abre o catálogo oficial Apple de firmwares assinados.', keywords: 'iphone ios ipsw apple restaurar atualizar recovery dfu', run: () => { navTo('flash', 'iphone'); sendMsg('ipsw-load-catalog', { identifier: '' }); } },
    { group: 'Manutenção & Flash', title: 'Diagnosticar Kernel, GKI e Bootloader', desc: 'Lê kernel, slots A/B, init_boot e status de root.', keywords: 'kernel root magisk kernelsu bootloader fastboot slot', run: () => { navTo('kernels', 'diagnostico'); sendMsg('kernel-probe'); } },
    { group: 'Manutenção & Flash', title: 'Baixar e Instalar Drivers USB (Sem Redirect)', desc: 'Abre o gerenciador direto de drivers e a base leve de aparelhos.', keywords: 'driver drivers usb google samsung apple zadig mfdl base aparelhos', run: () => navTo('system', 'drivers') },
    { group: 'Manutenção & Flash', title: 'Abrir Celular Virtual (Emulador Leve)', desc: 'Inicia ou gerencia o emulador Android 1 GB RAM.', keywords: 'emulador virtual avd small_phone testar', run: () => { navTo('system', 'emulador'); sendMsg('emu-list'); } },

    // Contas, Configurações & IA
    { group: 'Sistema & Contas', title: 'Contas, Perfil e Perfis Prontos', desc: 'Configura conta/oficina, Apple ID, Google Drive, tooltips e exportação JSON.', keywords: 'conta login perfil email configuracoes bancada iniciante', run: () => navTo('system', 'contas') },
    { group: 'Sistema & Contas', title: 'Comunidade & Soluções (Ajuda Mútua)', desc: 'Veja e publique soluções moderadas pela comunidade em 1 clique.', keywords: 'comunidade ajuda forum dicas solucoes usuarios', run: () => navTo('system', 'comunidade') },
    { group: 'Sistema & Contas', title: 'Limpeza Segura de Bloatware (Grátis)', desc: 'Abre Aplicativos filtrando pacotes pré-instalados seguros para desativar sem root.', keywords: 'debloat bloatware limpar desativar lixo apps sistema gratis', run: () => { navTo('apps'); setTimeout(() => { const cb = document.getElementById('apps-safe-only'); if (cb && !cb.checked) cb.click(); }, 80); } },
    { group: 'Sistema & Contas', title: 'Alternar Modo Básico / Modo Pro', desc: 'Troca entre interface simplificada e controles técnicos avançados.', keywords: 'pro basico modo avancado interface', run: () => document.getElementById('pro-mode-switch')?.click() },
    { group: 'Sistema & Contas', title: 'Verificar Atualizações do DroidDeck', desc: 'Procura novas versões para aplicação automática silenciosa.', keywords: 'atualizar update versao nova', run: () => { navTo('system', 'sobre'); sendMsg('update-check', { manual: true }); } },
    { group: 'Sistema & Contas', title: 'Testar Servidor MCP (IAs de terminal)', desc: 'Executa teste de handshake com DroidDeck.Mcp.exe.', keywords: 'mcp ia claude gemini codex handshake', run: () => { navTo('system', 'mcp'); sendMsg('mcp-test-handshake'); } },
    { group: 'Sistema & Contas', title: 'IA Local no Celular (GGUF)', desc: 'Abre o chat e modelos rodando direto no smartphone.', keywords: 'ia local llm chat gguf llama', run: () => navTo('ai') },
    { group: 'Sistema & Contas', title: 'Arquivos do Celular', desc: 'Navega pastas e transfere arquivos entre celular e PC.', keywords: 'arquivos pastas download dcim fotos copiar', run: () => navTo('files') },
    { group: 'Sistema & Contas', title: 'Aplicativos e Lojas (Play Store / App Store)', desc: 'Lista, instala APK/IPA, extrai ou desinstala apps.', keywords: 'apps aplicativos apk ipa loja instalar desinstalar', run: () => navTo('apps') }
  ];

  let overlay = null;
  let inputEl = null;
  let listEl = null;
  let selectedIdx = 0;
  let visibleItems = [];

  function ensurePalette() {
    if (overlay) return overlay;
    overlay = document.createElement('div');
    overlay.id = 'cmdk-overlay';
    overlay.className = 'cmdk-overlay hidden';
    overlay.setAttribute('role', 'dialog');
    overlay.setAttribute('aria-modal', 'true');
    overlay.setAttribute('aria-label', 'Busca rápida de funções e rotinas');
    overlay.innerHTML = `
      <div class="cmdk-dialog">
        <div class="cmdk-input-row">
          <input id="cmdk-input" type="search" placeholder="O que você quer fazer? (ex.: bateria, driver, samsung, ipsw, backup, leve…)" autocomplete="off">
          <kbd class="cmdk-esc">Esc</kbd>
        </div>
        <div class="cmdk-results" id="cmdk-results"></div>
        <div class="cmdk-foot">
          <span>↑↓ navegar · Enter executar · Esc fechar</span>
          <span>DroidDeck Spotlight · 0% GPU</span>
        </div>
      </div>`;
    document.body.appendChild(overlay);
    inputEl = overlay.querySelector('#cmdk-input');
    listEl = overlay.querySelector('#cmdk-results');

    overlay.addEventListener('click', (e) => {
      if (e.target === overlay) closePalette();
    });
    inputEl.addEventListener('input', () => {
      selectedIdx = 0;
      renderResults();
    });
    inputEl.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') { e.preventDefault(); closePalette(); return; }
      if (e.key === 'ArrowDown') {
        e.preventDefault();
        if (visibleItems.length) { selectedIdx = (selectedIdx + 1) % visibleItems.length; updateActiveRow(); }
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        if (visibleItems.length) { selectedIdx = (selectedIdx - 1 + visibleItems.length) % visibleItems.length; updateActiveRow(); }
      } else if (e.key === 'Enter') {
        e.preventDefault();
        executeIndex(selectedIdx);
      }
    });
    return overlay;
  }

  function renderResults() {
    const q = (inputEl?.value || '').trim().toLowerCase();
    visibleItems = !q
      ? COMMANDS
      : COMMANDS.filter(c => `${c.title} ${c.desc} ${c.keywords} ${c.group}`.toLowerCase().includes(q));

    listEl.replaceChildren();
    if (!visibleItems.length) {
      listEl.innerHTML = '<div class="empty-state">Nenhuma função encontrada para essa busca.</div>';
      return;
    }

    let lastGroup = '';
    visibleItems.forEach((cmd, idx) => {
      if (cmd.group !== lastGroup) {
        lastGroup = cmd.group;
        const g = document.createElement('div');
        g.className = 'cmdk-group';
        g.textContent = cmd.group;
        listEl.append(g);
      }
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'cmdk-item' + (idx === selectedIdx ? ' active' : '');
      btn.dataset.idx = String(idx);
      const copy = document.createElement('div');
      copy.className = 'cmdk-item-copy';
      const t = document.createElement('strong'); t.textContent = cmd.title;
      const d = document.createElement('small'); d.textContent = cmd.desc;
      copy.append(t, d);
      btn.append(copy);
      if (cmd.badge) {
        const b = document.createElement('span');
        b.className = 'badge active-status';
        b.textContent = cmd.badge;
        btn.append(b);
      }
      btn.addEventListener('mouseenter', () => { selectedIdx = idx; updateActiveRow(); });
      btn.addEventListener('click', () => executeIndex(idx));
      listEl.append(btn);
    });
  }

  function updateActiveRow() {
    if (!listEl) return;
    listEl.querySelectorAll('.cmdk-item').forEach(el => {
      const isCur = Number(el.dataset.idx) === selectedIdx;
      el.classList.toggle('active', isCur);
      if (isCur) el.scrollIntoView({ block: 'nearest' });
    });
  }

  function executeIndex(idx) {
    const cmd = visibleItems[idx];
    if (!cmd) return;
    closePalette();
    try { cmd.run(); } catch {}
  }

  function openPalette() {
    window.DroidDeckTooltips?.hide?.();
    ensurePalette();
    overlay.classList.remove('hidden');
    inputEl.value = '';
    selectedIdx = 0;
    renderResults();
    requestAnimationFrame(() => inputEl.focus());
  }

  function closePalette() {
    if (overlay) overlay.classList.add('hidden');
  }

  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      if (overlay && !overlay.classList.contains('hidden')) closePalette();
      else openPalette();
    }
  });

  document.addEventListener('click', (e) => {
    const trigger = e.target instanceof Element ? e.target.closest('#btn-open-cmdk') : null;
    if (trigger) openPalette();
  });

  window.DroidDeckCommandPalette = { open: openPalette, close: closePalette };
})();
