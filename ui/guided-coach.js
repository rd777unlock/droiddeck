// DroidDeck 2.5 — Guia Inteligente Leve (Heuristic Coach for modest DDR2/DDR3 PCs, 0% GPU, <1MB RAM)
// Monitors user friction quietly every 15s and highlights the exact next step in plain Portuguese.
(() => {
  const coach = {
    enabled: true,
    dismissedKey: "",
    lastActivityAt: Date.now(),
    navBurstTimestamps: [],
    offlineClicks: 0,
    timerId: 0,
    highlightedEl: null,
    currentTip: null
  };

  function $(sel) { return document.querySelector(sel); }

  function clearHighlight() {
    if (coach.highlightedEl) {
      coach.highlightedEl.classList.remove("coach-highlight");
      coach.highlightedEl = null;
    }
  }

  function hideTip() {
    clearHighlight();
    const box = $("#guided-coach-card");
    if (box) box.classList.add("hidden");
    coach.currentTip = null;
  }

  function showTip(tip) {
    if (!coach.enabled || !tip) return;
    if (coach.dismissedKey === tip.key) return;
    const dlg = $("#onboarding-dialog");
    if (dlg && dlg.open) return;

    const box = $("#guided-coach-card");
    if (!box) return;

    coach.currentTip = tip;
    $("#coach-title").textContent = tip.title;
    $("#coach-message").textContent = tip.message;
    const cta = $("#coach-cta");
    if (cta) {
      cta.textContent = tip.ctaLabel || "Mostrar onde clicar";
      cta.classList.toggle("hidden", !tip.ctaLabel);
    }

    clearHighlight();
    if (tip.targetSelector) {
      const el = $(tip.targetSelector);
      if (el && el.offsetParent !== null) {
        el.classList.add("coach-highlight");
        coach.highlightedEl = el;
      }
    }

    box.classList.remove("hidden");
  }

  function evaluateContext() {
    if (!coach.enabled) return;
    const dlg = $("#onboarding-dialog");
    if (dlg && dlg.open) return;

    const appState = window.__droidDeckState || {};
    const activeView = document.querySelector(".page-view.active")?.dataset?.view || "overview";
    const idleSec = (Date.now() - coach.lastActivityAt) / 1000;

    // 1. iPhone waiting for "Confiar neste computador"
    if (appState.connected && appState.platform === "ios" && appState.iosMode === "Normal" && !appState.iosPaired) {
      showTip({
        key: "ios-trust",
        title: "Autorize o iPhone na tela",
        message: "Desbloqueie o iPhone, toque em Confiar neste computador, digite sua senha e clique no botão destacado.",
        targetSelector: '[data-action="ios-pair"]',
        ctaLabel: "Autorizar agora",
        onCta: () => $('[data-action="ios-pair"]')?.click()
      });
      return;
    }

    // 2. iPhone in Recovery or DFU mode
    if (appState.connected && appState.platform === "ios" && (appState.iosMode === "Recovery" || appState.iosMode === "DFU")) {
      showTip({
        key: `ios-${appState.iosMode}`,
        title: appState.iosMode === "Recovery" ? "iPhone no Modo iTunes (Recovery)" : "iPhone em Modo DFU",
        message: appState.iosMode === "Recovery"
          ? "Você pode atualizar com um arquivo .ipsw mantendo seus dados ou sair do modo Recovery com um clique."
          : "Em modo DFU, escolha um arquivo .ipsw oficial para restaurar o sistema do aparelho.",
        targetSelector: '[data-page="flash"]',
        ctaLabel: "Abrir Smart Flash IPSW",
        onCta: () => {
          $('[data-page="flash"]')?.click();
          $('.segmented-tabs[data-tab-group="flash"] [data-subtab="iphone"]')?.click();
        }
      });
      return;
    }

    // 3. User clicked buttons repeatedly while no phone is connected
    if (!appState.connected && coach.offlineClicks >= 2 && coach.dismissedKey !== "offline-clicks") {
      showTip({
        key: "offline-clicks",
        title: "Conecte o cabo USB primeiro",
        message: "Para usar esse recurso, ligue seu Android ou iPhone no computador com um cabo USB e clique em Verificar conexão.",
        targetSelector: '#offline-guide [data-action="refresh"]',
        ctaLabel: "Verificar conexão",
        onCta: () => {
          coach.offlineClicks = 0;
          $('[data-page="overview"]')?.click();
          $('[data-action="refresh"]')?.click();
        }
      });
      return;
    }

    // 4. Rapid tab jumping (>= 4 switches in 15s) indicates user is looking for something
    const now = Date.now();
    coach.navBurstTimestamps = coach.navBurstTimestamps.filter(t => now - t < 16000);
    if (coach.navBurstTimestamps.length >= 4) {
      showTip({
        key: "nav-lost",
        title: "Procurando alguma função?",
        message: "Na tela Dispositivo você encontra a Caixa de ferramentas com ícones grandes para cada função, ou pode reabrir o guia passo a passo.",
        targetSelector: '[data-page="overview"]',
        ctaLabel: "Ir para Dispositivo",
        onCta: () => {
          coach.navBurstTimestamps = [];
          $('[data-page="overview"]')?.click();
          hideTip();
        }
      });
      return;
    }

    // 5. Idle on disconnected overview for > 18 seconds
    if (!appState.connected && activeView === "overview" && idleSec >= 18) {
      showTip({
        key: "idle-offline",
        title: "Precisa de ajuda para conectar?",
        message: "Plugue seu Android (ative Depuração USB) ou seu iPhone (toque em Confiar) no cabo USB. O DroidDeck reconhece sozinho.",
        targetSelector: '[data-action="open-tutorial"]',
        ctaLabel: "Abrir guia passo a passo",
        onCta: () => {
          $('[data-action="open-tutorial"]')?.click();
          hideTip();
        }
      });
      return;
    }

    // 6. Connected Android idle on overview without mirroring started yet
    if (appState.connected && appState.platform === "android" && !appState.mirrorRunning && activeView === "overview" && idleSec >= 16) {
      showTip({
        key: "ready-mirror",
        title: "Seu celular está pronto",
        message: "Clique em Espelhar tela no app para ver e controlar o celular com o mouse e o teclado do computador.",
        targetSelector: '[data-action="mirror-embedded"]',
        ctaLabel: "Espelhar tela agora",
        onCta: () => {
          $('[data-action="mirror-embedded"]')?.click();
          hideTip();
        }
      });
      return;
    }

    // 7. Empty list on Files / Apps when connected
    if (appState.connected && appState.platform === "android" && activeView === "files" && (appState.filesCount || 0) === 0 && idleSec >= 12) {
      showTip({
        key: "files-pick-folder",
        title: "Escolha uma pasta do celular",
        message: "Clique em Downloads ou Fotos e Câmera acima para ver os arquivos do seu aparelho.",
        targetSelector: '[data-folder="/sdcard/Download"]',
        ctaLabel: "Abrir Downloads",
        onCta: () => {
          $('[data-folder="/sdcard/Download"]')?.click();
          hideTip();
        }
      });
      return;
    }

    if (appState.connected && appState.platform === "android" && activeView === "apps" && (appState.packagesCount || 0) === 0 && idleSec >= 12) {
      showTip({
        key: "apps-load-list",
        title: "Carregue a lista de aplicativos",
        message: "Clique em Carregar lista no topo para ver os aplicativos instalados no seu celular.",
        targetSelector: '[data-action="load-packages"]',
        ctaLabel: "Carregar lista",
        onCta: () => {
          $('[data-action="load-packages"]')?.click();
          hideTip();
        }
      });
    }
  }

  document.addEventListener("click", ev => {
    coach.lastActivityAt = Date.now();
    const target = ev.target;
    if (!(target instanceof Element)) return;
    if (target.closest("#guided-coach-card")) {
      if (target.closest("#coach-cta")) {
        coach.currentTip?.onCta?.();
        hideTip();
      } else if (target.closest("#coach-dismiss")) {
        if (coach.currentTip) coach.dismissedKey = coach.currentTip.key;
        hideTip();
      } else if (target.closest("#coach-disable")) {
        coach.enabled = false;
        hideTip();
        const chk = $("#guided-coach-enabled");
        if (chk) { chk.checked = false; chk.dispatchEvent(new Event("change")); }
      }
      return;
    }

    if (target.closest("[data-page]")) {
      coach.navBurstTimestamps.push(Date.now());
      const now = Date.now();
      coach.navBurstTimestamps = coach.navBurstTimestamps.filter(t => now - t < 16000);
      if (coach.navBurstTimestamps.length >= 4) evaluateContext();
    }

    const appState = window.__droidDeckState || {};
    const actionBtn = target.closest("[data-action], [data-key], [data-folder]");
    if (actionBtn && !appState.connected) {
      const act = actionBtn.dataset.action || "";
      if (!["refresh", "open-tutorial", "mcp-copy-snippet", "mcp-test-handshake", "onboarding-skip", "onboarding-next", "onboarding-prev", "onboarding-finish", "onboarding-try-task", "odin-pick-slot", "odin-scan-folder", "odin-reset-slots", "emu-list", "emu-start", "emu-stop", "update-check", "ipsw-load-catalog", "ports-refresh", "choose-backup-folder", "choose-cloud-folder", "save-backup-settings", "kernel-open-url", "health-check-now"].includes(act)) {
        coach.offlineClicks++;
        if (coach.offlineClicks >= 2) evaluateContext();
      }
    }
  }, { passive: true });

  document.addEventListener("keydown", () => { coach.lastActivityAt = Date.now(); }, { passive: true });

  window.DroidDeckCoach = {
    setEnabled(val) {
      coach.enabled = !!val;
      if (!coach.enabled) {
        hideTip();
        if (coach.timerId) { window.clearInterval(coach.timerId); coach.timerId = 0; }
      } else if (!coach.timerId) {
        coach.timerId = window.setInterval(evaluateContext, 15000);
      }
    },
    notifyConnected() {
      coach.offlineClicks = 0;
      coach.dismissedKey = "";
      hideTip();
    },
    evaluateNow: evaluateContext
  };

  document.addEventListener("visibilitychange", () => {
    if (document.hidden && coach.timerId) {
      window.clearInterval(coach.timerId);
      coach.timerId = 0;
    } else if (!document.hidden && coach.enabled && !coach.timerId) {
      coach.timerId = window.setInterval(evaluateContext, 15000);
    }
  });

  // Gentle 15-second cadence — pauses automatically when hidden or disabled
  coach.timerId = window.setInterval(evaluateContext, 15000);
})();
