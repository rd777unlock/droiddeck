/* ==========================================================================
   DroidDeck Debloat Intel (100% Gratuito · Sem Paywall · Sem Root)
   Classifica pacotes Android conhecidos em: Seguro desativar / Cuidado / Essencial
   ========================================================================== */
(() => {
  'use strict';

  const CRITICAL_PATTERNS = [
    /^android$/,
    /^com\.android\.systemui$/,
    /^com\.android\.settings$/,
    /^com\.android\.phone$/,
    /^com\.android\.providers\./,
    /^com\.android\.inputmethod/,
    /^com\.google\.android\.gms$/,
    /^com\.google\.android\.gsf$/,
    /^com\.google\.android\.webview$/,
    /^com\.android\.vending$/,
    /^com\.samsung\.android\.incallui$/,
    /^com\.sec\.android\.app\.launcher$/,
    /^com\.miui\.home$/
  ];

  const SAFE_MAP = [
    { re: /^com\.facebook\.(system|appmanager|services)$/, note: 'Serviço pré-instalado do Facebook (seguro desativar).' },
    { re: /^com\.miui\.analytics$/, note: 'Telemetria MIUI Analytics (seguro desativar).' },
    { re: /^com\.miui\.msa\.global$/, note: 'Serviço de anúncios MIUI (seguro desativar).' },
    { re: /^com\.xiaomi\.mipicks$/, note: 'Loja GetApps pré-instalada (seguro desativar).' },
    { re: /^com\.xiaomi\.glgm$/, note: 'Jogos pré-instalados Xiaomi (seguro desativar).' },
    { re: /^com\.samsung\.android\.bixby\./, note: 'Assistente Bixby (seguro desativar se não usa).' },
    { re: /^com\.samsung\.android\.app\.spage$/, note: 'Samsung Free / Feed lateral (seguro desativar).' },
    { re: /^com\.samsung\.android\.game\.(gametools|gos|gamehome)/, note: 'Serviço de jogos Samsung (desativável se não joga).' },
    { re: /^com\.samsung\.android\.ardrawing$|^com\.samsung\.android\.aremoji/, note: 'AR Emoji / AR Zone (seguro desativar).' },
    { re: /^com\.microsoft\.appmanager$|^com\.microsoft\.skydrive$/, note: 'Integração Microsoft pré-instalada (seguro se não usa).' },
    { re: /^com\.motorola\.genie$|^com\.motorola\.brapps$|^com\.motorola\.demo/, note: 'Apps promocionais/demo Motorola (seguro desativar).' },
    { re: /^com\.aura\.oobe\.|^com\.dti\.|^com\.ironsrc\.aura/, note: 'Instalador promocional de operadora/fabricante (seguro desativar).' },
    { re: /^com\.netflix\.partner\.activation$/, note: 'Ativador promocional Netflix (seguro desativar).' },
    { re: /^com\.google\.android\.videos$|^com\.google\.android\.apps\.tachyon$|^com\.google\.android\.apps\.podcasts/, note: 'App Google opcional (seguro se não usa).' }
  ];

  function classify(pkgName, isSystem) {
    const p = (pkgName || '').trim().toLowerCase();
    if (!p) return { level: 'user', badge: '', note: '' };
    for (const re of CRITICAL_PATTERNS) {
      if (re.test(p)) return { level: 'critical', badge: 'Essencial', note: 'Componente crítico do Android — não desative.' };
    }
    for (const rule of SAFE_MAP) {
      if (rule.re.test(p)) return { level: 'safe', badge: 'Seguro limpar', note: rule.note };
    }
    if (isSystem) {
      return { level: 'caution', badge: 'Sistema', note: 'Pacote do sistema — desative apenas se souber a função.' };
    }
    return { level: 'user', badge: '', note: '' };
  }

  window.DroidDeckDebloat = { classify };
})();
