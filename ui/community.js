/* ==========================================================================
   DroidDeck Comunidade & Ajuda Mútua (Moderado · 100% Local · 0% GPU)
   Guia colaborativo de soluções verificadas + filtro automático de privacidade.
   ========================================================================== */
(() => {
  'use strict';

  const STORAGE_KEY = 'droiddeck_community_posts_v1';
  const VOTES_KEY = 'droiddeck_community_votes_v1';

  const SEED_SOLUTIONS = [
    {
      id: 'sol-iphone-trust',
      category: 'iPhone / IPSW',
      author: 'Comunidade Verificada',
      title: 'iPhone conecta no Windows mas some ou fica Offline no app',
      steps: '1) Instale o driver Apple Mobile Device Support na aba Drivers & Base. 2) Desbloqueie o iPhone, toque em "Confiar neste computador" e digite sua senha. 3) Clique em Autorizar / Confiar.',
      votes: 42,
      actionLabel: 'Abrir Drivers Apple',
      actionType: 'nav',
      page: 'system',
      subtab: 'drivers'
    },
    {
      id: 'sol-samsung-odin',
      category: 'Samsung / Odin',
      author: 'Bancada Colaborativa',
      title: 'Atualizar Samsung no Odin sem perder fotos nem WhatsApp',
      steps: 'Use "Auto-Detectar Pasta ROM" em Flash & Firmware. Confira se a tarja verde mostra HOME_CSC ativo (nunca use CSC comum se quiser preservar seus dados pessoais).',
      votes: 38,
      actionLabel: 'Abrir Flash Samsung',
      actionType: 'nav',
      page: 'flash',
      subtab: 'android'
    },
    {
      id: 'sol-pc-ddr2',
      category: 'Desempenho',
      author: 'Comunidade BR',
      title: 'Deixar o DroidDeck super rápido em PC antigo (DDR2 / DDR3 sem GPU)',
      steps: 'Aplique o perfil "PC Modesto (DDR2/DDR3)" em Contas & Perfil. Ele desliga transparências, ativa densidade compacta e trava o emulador em 1 GB RAM.',
      votes: 35,
      actionLabel: 'Ativar Modo PC Modesto',
      actionType: 'preset',
      preset: 'modest'
    },
    {
      id: 'sol-adb-wifi',
      category: 'Conexão USB',
      author: 'Comunidade Verificada',
      title: 'Usar o celular Android sem cabo (ADB Wi-Fi) sem cair',
      steps: 'Conecte primeiro no cabo USB na mesma rede Wi-Fi do PC, clique em "Ativar ADB Wi-Fi" na aba Wi-Fi & Área, aguarde o IP aparecer e só então desconecte o cabo.',
      votes: 29,
      actionLabel: 'Abrir ADB Wi-Fi',
      actionType: 'nav',
      page: 'overview',
      subtab: 'conectividade'
    },
    {
      id: 'sol-debloat-safe',
      category: 'Limpeza Segura',
      author: 'Comunidade Android',
      title: 'Desativar aplicativos pré-instalados pesados sem fazer Root',
      steps: 'Vá em Aplicativos, carregue a lista, marque "Incluir apps do sistema" e filtre por "Seguros p/ limpeza". Desative apenas os marcados em verde — é 100% reversível.',
      votes: 31,
      actionLabel: 'Abrir Aplicativos',
      actionType: 'nav',
      page: 'apps'
    },
    {
      id: 'sol-fastboot-driver',
      category: 'Kernels / Fastboot',
      author: 'Bancada Colaborativa',
      title: 'Celular em Modo Fastboot não aparece no Windows',
      steps: 'Abra Sistema → Drivers & Base, clique em "Baixar e Instalar" no Google USB Driver (instala direto via pnputil sem abrir navegador) e clique no botão Fastboot no rodapé.',
      votes: 27,
      actionLabel: 'Instalar Google USB',
      actionType: 'driver',
      driverId: 'google-usb'
    }
  ];

  // Moderador automático: impede dados pessoais (e-mail, telefone), senhas e termos inseguros
  function moderateContribution(title, steps) {
    const combined = `${title} ${steps}`;
    if (title.trim().length < 6 || steps.trim().length < 15) {
      return { ok: false, reason: 'Escreva um título claro (mín. 6 letras) e passos objetivos (mín. 15 letras).' };
    }
    if (/[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}/i.test(combined)) {
      return { ok: false, reason: 'Moderação de privacidade: não inclua e-mails pessoais nas dicas da comunidade.' };
    }
    if (/(?:\+?\d{2}\s?)?(?:\(?\d{2}\)?\s?)?9?\d{4}[-.\s]?\d{4}/.test(combined)) {
      return { ok: false, reason: 'Moderação de privacidade: não publique números de telefone ou WhatsApp.' };
    }
    if (/\b(frp\s*bypass|icloud\s*bypass|mudar\s*imei|trocar\s*imei|checkm8|ira1n|jailbreak|crack|keygen|senha\s*:)\b/i.test(combined)) {
      return { ok: false, reason: 'Moderação de segurança: apenas soluções oficiais e legítimas de suporte são permitidas na comunidade.' };
    }
    return { ok: true };
  }

  function loadUserPosts() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      const arr = raw ? JSON.parse(raw) : [];
      return Array.isArray(arr) ? arr : [];
    } catch { return []; }
  }

  function saveUserPosts(posts) {
    try { localStorage.setItem(STORAGE_KEY, JSON.stringify(posts.slice(0, 50))); } catch {}
  }

  function loadVotes() {
    try {
      const raw = localStorage.getItem(VOTES_KEY);
      return raw ? JSON.parse(raw) : {};
    } catch { return {}; }
  }

  function saveVotes(votes) {
    try { localStorage.setItem(VOTES_KEY, JSON.stringify(votes)); } catch {}
  }

  function runSolutionAction(sol) {
    const send = (action, payload = {}) => window.chrome?.webview?.postMessage({ action, ...payload });
    if (sol.actionType === 'nav' && sol.page) {
      document.querySelector(`.nav-item[data-page="${sol.page}"]`)?.click();
      if (sol.subtab) setTimeout(() => document.querySelector(`.seg-tab[data-subtab="${sol.subtab}"]`)?.click(), 50);
    } else if (sol.actionType === 'preset') {
      send('apply-usage-preset', { preset: sol.preset || 'modest' });
    } else if (sol.actionType === 'driver') {
      document.querySelector('.nav-item[data-page="system"]')?.click();
      setTimeout(() => {
        document.querySelector('.seg-tab[data-subtab="drivers"]')?.click();
        send('drivers-download', { id: sol.driverId || 'google-usb', autoInstall: true });
      }, 60);
    }
  }

  function renderCommunity() {
    const listEl = document.getElementById('community-list');
    if (!listEl) return;
    const search = (document.getElementById('community-search')?.value || '').trim().toLowerCase();
    const cat = document.getElementById('community-category-filter')?.value || 'all';
    const votes = loadVotes();
    const all = [...loadUserPosts(), ...SEED_SOLUTIONS];

    const filtered = all.filter(item => {
      if (cat !== 'all' && item.category !== cat) return false;
      if (!search) return true;
      return `${item.title} ${item.steps} ${item.category} ${item.author}`.toLowerCase().includes(search);
    });

    const badge = document.getElementById('community-count-badge');
    if (badge) badge.textContent = `${filtered.length} soluções`;

    listEl.replaceChildren();
    if (!filtered.length) {
      listEl.innerHTML = '<div class="empty-state">Nenhuma solução encontrada para esse filtro. Publique a primeira dica ao lado!</div>';
      return;
    }

    for (const sol of filtered) {
      const card = document.createElement('div');
      card.className = 'community-card';
      const head = document.createElement('div');
      head.className = 'community-card-head';
      const title = document.createElement('strong');
      title.textContent = sol.title;
      const tag = document.createElement('span');
      tag.className = 'badge';
      tag.textContent = sol.category;
      head.append(title, tag);

      const body = document.createElement('p');
      body.className = 'community-card-steps';
      body.textContent = sol.steps;

      const foot = document.createElement('div');
      foot.className = 'community-card-foot';
      const meta = document.createElement('small');
      meta.textContent = `Por ${sol.author || 'Comunidade'}`;

      const actions = document.createElement('div');
      actions.className = 'driver-row-actions';

      const voted = !!votes[sol.id];
      const voteBtn = document.createElement('button');
      voteBtn.type = 'button';
      voteBtn.className = `button ghost compact${voted ? ' active-vote' : ''}`;
      voteBtn.textContent = `Ajudou (${(sol.votes || 0) + (voted ? 1 : 0)})`;
      voteBtn.addEventListener('click', () => {
        const cur = loadVotes();
        cur[sol.id] = !cur[sol.id];
        saveVotes(cur);
        renderCommunity();
      });
      actions.append(voteBtn);

      if (sol.actionLabel) {
        const actBtn = document.createElement('button');
        actBtn.type = 'button';
        actBtn.className = 'button secondary compact';
        actBtn.textContent = sol.actionLabel;
        actBtn.addEventListener('click', () => runSolutionAction(sol));
        actions.append(actBtn);
      }

      foot.append(meta, actions);
      card.append(head, body, foot);
      listEl.append(card);
    }
  }

  function handlePublish() {
    const titleEl = document.getElementById('community-new-title');
    const catEl = document.getElementById('community-new-cat');
    const stepsEl = document.getElementById('community-new-steps');
    const statusEl = document.getElementById('community-mod-status');
    const title = (titleEl?.value || '').trim();
    const steps = (stepsEl?.value || '').trim();
    const category = catEl?.value || 'Conexão USB';

    const check = moderateContribution(title, steps);
    if (!check.ok) {
      if (statusEl) {
        statusEl.textContent = check.reason;
        statusEl.className = 'community-mod-status err';
      }
      return;
    }

    const posts = loadUserPosts();
    posts.unshift({
      id: `user-${Date.now()}`,
      category,
      author: 'Colaborador Local',
      title,
      steps,
      votes: 1
    });
    saveUserPosts(posts);
    if (titleEl) titleEl.value = '';
    if (stepsEl) stepsEl.value = '';
    if (statusEl) {
      statusEl.textContent = 'Solução aprovada pelo moderador e adicionada ao mural!';
      statusEl.className = 'community-mod-status ok';
    }
    renderCommunity();
  }

  function handleExportCommunity() {
    const payload = {
      app: 'DroidDeck 2.9.0',
      exportedAt: new Date().toISOString(),
      solutions: loadUserPosts()
    };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'droiddeck-comunidade-dicas.json';
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  document.addEventListener('DOMContentLoaded', () => {
    document.getElementById('community-search')?.addEventListener('input', renderCommunity);
    document.getElementById('community-category-filter')?.addEventListener('change', renderCommunity);
    document.getElementById('btn-community-publish')?.addEventListener('click', handlePublish);
    document.getElementById('btn-community-export')?.addEventListener('click', handleExportCommunity);
    renderCommunity();
  });

  window.DroidDeckCommunity = { render: renderCommunity };
})();
