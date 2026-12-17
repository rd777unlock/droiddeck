(() => {
  const $ = (selector, root = document) => root.querySelector(selector);
  const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];

  const state = {
    proMode: false,
    onboardingCompleted: true,
    onboardingChecked: false,
    onboardingStep: 1,
    connected: false,
    lastStatus: null,
    lastSettings: null,
    currentPath: "/sdcard/Download",
    files: [],
    packages: [],
    backupRunning: false,
    toastTimer: 0,
    chatMessages: [],
    aiStreaming: false,
    activeAssistantBubble: null,
    harnessNodes: []
  };

  const titles = {
    overview: "Dispositivo",
    files: "Arquivos",
    apps: "Aplicativos",
    backups: "Backups",
    ai: "IA no Celular",
    harness: "Assistente",
    kernels: "Kernels & Root",
    mdm: "MDM & Vendas",
    flash: "Flash & Firmware",
    system: "Sistema"
  };

  const pageIcons = {
    overview: "assets/icons/icon-device.png",
    files: "assets/icons/icon-files.png",
    apps: "assets/icons/icon-apps.png",
    backups: "assets/icons/icon-backups.png",
    ai: "assets/icons/icon-ai.png",
    harness: "assets/icons/icon-harness.png",
    kernels: "assets/icons/icon-kernels.png",
    mdm: "assets/icons/icon-mdm.png",
    flash: "assets/icons/icon-flash.png",
    system: "assets/icons/icon-system.png"
  };

  // Auto-enable lightweight mode on modest CPUs (<= 4 threads) unless user explicitly opted out
  if ((navigator.hardwareConcurrency || 8) <= 4) {
    document.documentElement.classList.add("lite-mode");
  }

  function selectSubTab(group, tabName) {
    const tabs = $$(`.segmented-tabs[data-tab-group="${group}"] .seg-tab`);
    const panels = $$(`.subtab-panel[data-tab-group="${group}"]`);
    if (!tabs.length || !panels.length) return;
    tabs.forEach(t => {
      const act = t.dataset.subtab === tabName;
      t.classList.toggle("active", act);
      t.setAttribute("aria-selected", act ? "true" : "false");
    });
    panels.forEach(p => p.classList.toggle("active", p.dataset.subtabPanel === tabName));
    if (group === "overview" && tabName === "saude") send("device-health-scan");
    if (group === "flash" && tabName === "iphone") {
      const id = state.lastStatus?.platform === "ios" && state.lastStatus?.modelId ? state.lastStatus.modelId : ($("#ipsw-model-select")?.value || "iPhone13,2");
      if (state.lastLoadedIpswId !== id) {
        state.lastLoadedIpswId = id;
        send("ipsw-load-catalog", { identifier: id });
      }
    }
    if (group === "system" && tabName === "drivers") { send("drivers-status"); ensureDeviceDatabaseLoaded(); }
    if (group === "system" && tabName === "contas") send("store-status");
    if (group === "system" && tabName === "emulador") send("emu-list");
    if (group === "system" && tabName === "sobre") send("update-check", { manual: false });
  }

  function send(action, payload = {}) {
    if (!window.chrome?.webview) {
      toast("A ponte com o aplicativo ainda está inicializando.", true);
      return;
    }
    window.chrome.webview.postMessage({ action, ...payload });
  }

  function announce(text) {
    const el = $("#sr-announcer");
    if (!el) return;
    el.textContent = "";
    window.setTimeout(() => { el.textContent = text; }, 40);
  }

  function toast(message, error = false) {
    const el = $("#toast");
    if (!el) return;
    el.textContent = message || "Concluído";
    el.classList.toggle("error", error);
    el.classList.add("show");
    window.clearTimeout(state.toastTimer);
    state.toastTimer = window.setTimeout(() => el.classList.remove("show"), 3600);
  }

  // === BASIC / PRO MODE (free UI preference, never resets settings or stops services) ===
  function applyUiMode(proMode, persist = false) {
    state.proMode = !!proMode;
    document.documentElement.dataset.mode = state.proMode ? "pro" : "basic";
    const sw = $("#pro-mode-switch");
    if (sw) sw.setAttribute("aria-checked", state.proMode ? "true" : "false");
    const footerLabel = $("#footer-mode-label");
    if (footerLabel) {
      footerLabel.textContent = state.proMode
        ? "Modo Pro (gratuito) ativo · controles avançados visíveis"
        : "Modo Básico · alterne para Modo Pro (grátis) no topo";
    }
    const sysLabel = $("#system-mode-summary");
    if (sysLabel) {
      sysLabel.textContent = state.proMode
        ? "Modo Pro gratuito (controles avançados visíveis)"
        : "Modo Básico (interface simplificada)";
    }
    updateBasicProIndicators();
    if (!state.proMode) {
      $$(".segmented-tabs").forEach(bar => {
        const activeTab = $(".seg-tab.active", bar);
        if (activeTab?.classList.contains("pro-only")) {
          const fallback = $(".seg-tab:not(.pro-only)", bar);
          if (fallback) selectSubTab(bar.dataset.tabGroup, fallback.dataset.subtab);
        }
      });
    }
    if (state.packages.length > 0) renderPackages();
    if (persist) {
      try { localStorage.setItem("droiddeck.proMode", state.proMode ? "1" : "0"); } catch { }
      send("set-ui-mode", { proMode: state.proMode });
      const msg = state.proMode ? "Modo Pro (gratuito) ativado" : "Modo Básico ativado";
      toast(msg);
      announce(msg);
    }
  }

  function updateBasicProIndicators() {
    const ovBar = $("#basic-overview-pro-bar");
    if (ovBar) {
      const notes = [];
      if (state.lastStatus?.connected && state.lastStatus?.transport === "Wi-Fi") notes.push("Conectado via ADB Wi-Fi");
      if (state.lastStatus?.mirrorRecording) notes.push("Gravação MP4 em andamento");
      if (state.lastSettings?.mirrorAudio) notes.push("Áudio do espelhamento ativado");
      if (state.lastSettings?.mirrorTurnScreenOff) notes.push("Tela física apagada durante espelhamento");
      if (!state.proMode && notes.length > 0) {
        ovBar.textContent = "Configurações avançadas ativas: " + notes.join(" · ");
        ovBar.classList.remove("hidden");
      } else {
        ovBar.classList.add("hidden");
      }
    }

    const bkBar = $("#basic-backup-pro-bar");
    if (bkBar) {
      const hasCloud = state.lastSettings?.backupToCloud && (state.lastSettings?.cloudFolder || state.lastSettings?.rcloneRemote);
      if (!state.proMode && hasCloud) {
        bkBar.textContent = "Segunda cópia na nuvem ativa nas configurações avançadas";
        bkBar.classList.remove("hidden");
      } else {
        bkBar.classList.add("hidden");
      }
    }
  }

  // === NAVIGATION & RESPONSIVE DRAWER ===
  function setDrawerOpen(open) {
    document.body.classList.toggle("nav-open", open);
    const toggle = $("#nav-toggle");
    const backdrop = $("#nav-backdrop");
    if (toggle) toggle.setAttribute("aria-expanded", open ? "true" : "false");
    if (backdrop) backdrop.hidden = !open;
  }

  function showPage(name) {
    if (!titles[name]) return;
    $$(".nav-item").forEach(item => {
      const active = item.dataset.page === name;
      item.classList.toggle("active", active);
      if (active) item.setAttribute("aria-current", "page");
      else item.removeAttribute("aria-current");
    });
    $$(".page-view").forEach(page => page.classList.toggle("active", page.dataset.view === name));
    $("#page-title").textContent = titles[name];
    const titleIcon = $("#page-title-icon");
    if (titleIcon && pageIcons[name]) titleIcon.src = pageIcons[name];
    document.title = `${titles[name]} | DroidDeck`;
    setDrawerOpen(false);
    const scroller = $(".content-scroll");
    if (scroller) scroller.scrollTop = 0;
    if (name === "backups") send("load-backups");
    if (name === "ai") send("ai-status");
    if (name === "kernels") { send("kernel-probe"); send("ports-refresh", { includeFastboot: true }); }
    if (name === "mdm") { send("finance-list"); }
    if (name === "flash") { send("odin-status"); send("ports-refresh", { includeFastboot: true }); }
    if (name === "system") { send("mcp-info"); send("emu-list"); }
    if (name === "apps") {
      send("store-status");
      if (state.connected && state.packages.length === 0) send("load-packages", { includeSystem: $("#apps-include-system").checked });
    }
    if (name === "files" && state.connected && state.files.length === 0) {
      const defPath = state.lastStatus?.platform === "ios" ? "/" : ($("#remote-path").value.trim() || state.currentPath);
      send("list-files", { path: defPath });
    }
  }

  // === INTERACTIVE FIRST-RUN TUTORIAL (Native <dialog>) ===
  function renderOnboardingStep() {
    const step = state.onboardingStep;
    const total = 3;
    $("#onboarding-step-label").textContent = `Passo ${step} de ${total}`;
    $("#onboarding-progress-fill").style.width = `${(step / total) * 100}%`;
    $$(".onboarding-step").forEach(el => el.classList.toggle("hidden", Number(el.dataset.step) !== step));
    $("#onboarding-prev").classList.toggle("hidden", step === 1);
    $("#onboarding-next").classList.toggle("hidden", step === total);
    $("#onboarding-finish").classList.toggle("hidden", step !== total);
    $("#onboarding-finish").textContent = state.connected ? "Concluir e abrir Dispositivo" : "Concluir e ir para o painel";

    syncOnboardingDeviceState();
    const activeHeading = $(`.onboarding-step[data-step="${step}"] h1, .onboarding-step[data-step="${step}"] h2`);
    if (activeHeading) activeHeading.focus();
  }

  function syncOnboardingDeviceState() {
    const dot = $("#onb-status-dot");
    const title = $("#onb-status-title");
    const desc = $("#onb-status-desc");
    const taskBtnLabel = $("#onb-primary-task-label");
    const usbList = $("#onb-usb-steps");
    if (!dot) return;

    if (state.connected) {
      const isIos = state.lastStatus?.platform === "ios";
      const name = state.lastStatus?.displayName || (isIos ? "Seu iPhone" : "Seu Android");
      dot.className = "status-dot online";
      title.textContent = `Celular pronto: ${name}`;
      desc.textContent = isIos
        ? "iPhone detectado via USB. Você pode conferir firmwares IPSW oficiais, arquivos e backups."
        : "Conexão detectada. No próximo passo você já pode espelhar a tela no PC.";
      if (taskBtnLabel) taskBtnLabel.textContent = isIos ? "Ver Smart Flash IPSW" : "Espelhar tela agora";
      if (usbList) usbList.classList.add("hidden");
    } else {
      dot.className = "status-dot";
      title.textContent = "Nenhum celular conectado ainda";
      desc.textContent = "Conecte um cabo USB ou continue o tutorial para conectar quando preferir.";
      if (taskBtnLabel) taskBtnLabel.textContent = "Verificar conexão agora";
      if (usbList) usbList.classList.remove("hidden");
    }
  }

  function openOnboarding(resetStep = true) {
    const dlg = $("#onboarding-dialog");
    if (!dlg || dlg.open) return;
    if (resetStep) state.onboardingStep = 1;
    $("#onb-task-feedback").textContent = "";
    dlg.showModal();
    renderOnboardingStep();
  }

  function finishOnboarding(completed = true) {
    state.onboardingCompleted = true;
    try { localStorage.setItem("droiddeck.onboardingDone", "1"); } catch { }
    send("set-onboarding-done", { completed: true });
    const dlg = $("#onboarding-dialog");
    if (dlg?.open) dlg.close(completed ? "completed" : "skipped");
    showPage("overview");
  }

  // === STORAGE BAR PARSER (3uTools-style capacity bar) ===
  function updateStorageBar(storageText, connected) {
    const fill = $("#storage-bar-fill");
    const pctLabel = $("#storage-bar-pct");
    const role = $("#storage-bar-role");
    if (!fill || !pctLabel) return;

    if (!connected || !storageText) {
      fill.style.width = "0%";
      pctLabel.textContent = "Sem leitura";
      role?.setAttribute("aria-valuenow", "0");
      return;
    }

    let pct = null;
    const toMb = (val, unit) => {
      const norm = val.includes(",") && val.includes(".")
        ? val.replace(/\./g, "").replace(",", ".")
        : val.replace(",", ".");
      const n = parseFloat(norm);
      if (!Number.isFinite(n)) return 0;
      const u = unit.toUpperCase();
      if (u.startsWith("T")) return n * 1024 * 1024;
      if (u.startsWith("G")) return n * 1024;
      if (u.startsWith("K")) return n / 1024;
      return n;
    };

    const pctMatch = String(storageText).match(/(\d{1,3})\s*%/);
    const freeMatch = String(storageText).match(/([\d.,]+)\s*(TB|GB|MB|KB)\s+livres\s+de\s+([\d.,]+)\s*(TB|GB|MB|KB)/i);
    if (pctMatch) {
      pct = Math.max(0, Math.min(100, Number(pctMatch[1])));
    } else if (freeMatch) {
      const freeMb = toMb(freeMatch[1], freeMatch[2]);
      const totalMb = toMb(freeMatch[3], freeMatch[4]);
      if (totalMb > 0) pct = Math.max(0, Math.min(100, Math.round(((totalMb - freeMb) / totalMb) * 100)));
    } else {
      const nums = String(storageText).match(/([\d.,]+)\s*(TB|GB|MB|KB)\s*\/\s*([\d.,]+)\s*(TB|GB|MB|KB)/i);
      if (nums) {
        const usedMb = toMb(nums[1], nums[2]);
        const totalMb = toMb(nums[3], nums[4]);
        if (totalMb > 0) pct = Math.max(0, Math.min(100, Math.round((usedMb / totalMb) * 100)));
      }
    }

    if (pct !== null) {
      fill.style.width = `${pct}%`;
      pctLabel.textContent = `${pct}% usado · ${storageText}`;
      role?.setAttribute("aria-valuenow", String(pct));
    } else {
      fill.style.width = "0%";
      pctLabel.textContent = storageText;
      role?.setAttribute("aria-valuenow", "0");
    }
  }

  // === STATUS, FILES, APPS, BACKUPS, AI, HARNESS ===
  function addActivity(message, time) {
    const list = $("#activity-list");
    if (!list) return;
    if ($(".empty-state", list)) list.replaceChildren();
    const row = document.createElement("div");
    row.className = "activity-item";
    const clock = document.createElement("time");
    clock.textContent = time || new Date().toLocaleTimeString("pt-BR", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
    const copy = document.createElement("span");
    copy.textContent = message;
    row.append(clock, copy);
    list.prepend(row);
    while (list.children.length > 35) list.lastElementChild.remove();
  }

  function setConnection(data) {
    const wasConnected = state.connected;
    state.connected = !!data.connected;
    state.lastStatus = data;
    const connected = state.connected;
    const isIos = data.platform === "ios";
    const iosMode = data.iosMode || "Normal";

    window.__droidDeckState = {
      connected,
      platform: data.platform || "none",
      iosMode,
      iosPaired: !!data.iosPaired,
      mirrorRunning: !!data.mirrorRunning,
      filesCount: state.files.length,
      packagesCount: state.packages.length
    };
    if (!wasConnected && connected) window.DroidDeckCoach?.notifyConnected?.();

    $("#offline-guide")?.classList.toggle("hidden", connected);
    const badge = $("#connection-badge");
    badge.classList.toggle("connected", connected);
    badge.classList.toggle("waiting", !connected);
    $("#connection-text").textContent = connected
      ? (isIos ? (iosMode === "Normal" ? "iPhone conectado" : `iPhone · ${iosMode}`) : "Conectado")
      : "Aguardando celular";
    $("#battery-text").textContent = data.battery ? `${data.battery}%` : "—%";

    const name = connected ? (data.displayName || data.model || (isIos ? "Apple iPhone" : "Dispositivo Android")) : "Nenhum celular";
    const modelId = data.modelId || data.model || "";
    $("#side-device-name").textContent = name;
    $("#side-device-serial").textContent = connected
      ? (isIos ? `USB · ${iosMode === "Normal" ? (data.iosVersion ? "iOS " + data.iosVersion : "iOS") : iosMode}` : (data.transport || "USB"))
      : "Conecte o cabo USB";
    $("#side-status-dot").classList.toggle("online", connected);

    $("#device-model").textContent = connected ? name : "Nenhum celular conectado";
    const stateBadge = $("#device-state");
    stateBadge.textContent = connected ? (data.state || "Conectado") : "Offline";
    stateBadge.classList.toggle("active-status", connected && (!isIos || (iosMode === "Normal" && data.iosPaired)));
    stateBadge.classList.toggle("warning-status", !connected || (isIos && (!data.iosPaired || iosMode !== "Normal")));

    // Dynamic individual stylized launch-model icon & launch wallpaper (diffed to avoid 3s DOM re-render)
    const visualSlot = $("#device-visual-slot");
    const idChip = $("#device-id-badge");
    const navDevIcon = $("#nav-device-icon");
    const topIcon = $("#page-title-icon");
    const profile = window.DroidDeckDeviceIcons?.resolveDeviceProfile?.(data);
    const visualKey = connected && profile ? `${profile.idBadge}:${profile.year || ""}:${profile.iosMode || ""}` : "offline";

    if (state.lastVisualKey !== visualKey) {
      state.lastVisualKey = visualKey;
      if (connected && profile && visualSlot) {
        visualSlot.innerHTML = window.DroidDeckDeviceIcons.buildLargeDeviceIconSvg(profile);
        if (idChip) {
          idChip.textContent = `ID: ${profile.idBadge}${profile.year ? " · " + profile.year : ""}`;
          idChip.classList.remove("hidden");
        }
        const miniUrl = window.DroidDeckDeviceIcons.buildMiniSquircleDataUrl(profile);
        pageIcons.overview = miniUrl;
        if (navDevIcon) navDevIcon.src = miniUrl;
        if (topIcon && $(".page-view.active")?.dataset?.view === "overview") topIcon.src = miniUrl;
      } else if (visualSlot) {
        visualSlot.innerHTML = '<img class="device-photo" src="assets/device-studio.png" alt="Ícone do smartphone conectado" width="154" height="304" decoding="async">';
        idChip?.classList.add("hidden");
        pageIcons.overview = "assets/icons/icon-device.png";
        if (navDevIcon) navDevIcon.src = "assets/icons/icon-device.png";
        if (topIcon && $(".page-view.active")?.dataset?.view === "overview") topIcon.src = "assets/icons/icon-device.png";
      }
    }

    $("#model-id-value").textContent = connected
      ? (isIos ? `${modelId || "iPhone"}${data.iosModelNumber ? " · " + data.iosModelNumber : ""}` : (modelId || data.serial || "—"))
      : "—";
    $("#android-value").textContent = isIos
      ? (iosMode === "Normal" ? (data.iosVersion ? `iOS ${data.iosVersion}${data.iosBuild ? " (" + data.iosBuild + ")" : ""}` : "iOS") : (iosMode === "Recovery" ? "Modo Recovery (iTunes)" : "Modo DFU"))
      : (data.android ? `Android ${data.android}${data.sdk ? " (API " + data.sdk + ")" : ""}` : "—");
    $("#battery-value").textContent = data.battery ? `${data.battery}%${data.temp ? " · " + data.temp : ""}` : "—";
    const iosSerialRow = $("#ios-serial-row");
    if (iosSerialRow) {
      iosSerialRow.classList.toggle("hidden", !isIos);
      if (isIos) {
        const act = data.iosActivation === "Activated" ? "Ativado" : (data.iosActivation || "—");
        $("#ios-serial-value").textContent = `${data.iosSerialNumber || data.serial || "—"} · ${act}`;
      }
    }
    if ($("#ram-label")) $("#ram-label").textContent = isIos ? "Placa / Capacidade" : "Memória RAM";
    if ($("#ip-label")) $("#ip-label").textContent = isIos ? "Wi-Fi MAC" : "Conexão / IP";
    $("#ram-value").textContent = data.ram || "—";
    $("#ip-value").textContent = data.ipAddress || (connected ? data.transport : "—");
    $("#storage-value").textContent = data.storage || "—";
    updateStorageBar(data.storage, connected);

    // Clear stale Files/Apps/Store lists when switching between Android and iPhone
    const prevPlatform = state.lastPlatform;
    const nextPlatform = isIos ? "ios" : (connected ? "android" : "none");
    if (prevPlatform && prevPlatform !== nextPlatform) {
      state.files = [];
      state.packages = [];
      state.currentPath = isIos ? "/" : "/sdcard/Download";
      if ($("#remote-path")) $("#remote-path").value = state.currentPath;
      renderFiles([], state.currentPath);
      renderPackages();
      const storeBox = $("#store-results-list");
      if (storeBox) { storeBox.replaceChildren(); storeBox.classList.add("hidden"); }
      if (connected) send("store-status");
    }
    state.lastPlatform = nextPlatform;

    // Adapt Files & Apps UI for iPhone vs Android seamlessly
    $("#android-folder-bar")?.classList.toggle("hidden", isIos);
    $("#ios-folder-bar")?.classList.toggle("hidden", !isIos);
    $('[data-action="push-folder"]')?.classList.toggle("hidden", isIos);
    if ($("#btn-install-pkg-label")) $("#btn-install-pkg-label").textContent = isIos ? "Instalar app (.ipa)" : "Instalar app (.apk)";

    // Pre-load IPSW catalog automatically when an iPhone connects (visibility is managed by Flash -> iPhone sub-tab)
    if (isIos && modelId && state.lastLoadedIpswId !== modelId) {
      state.lastLoadedIpswId = modelId;
      send("ipsw-load-catalog", { identifier: modelId });
    }

    // Toggle Android mirror/keyboard/remote controls vs iPhone USB card
    $("#android-stage-actions")?.classList.toggle("hidden", isIos);
    $("#android-stage-pro-actions")?.classList.toggle("hidden", isIos);
    $("#keyboard-bridge-strip")?.classList.toggle("hidden", isIos);
    $(".controls-block")?.classList.toggle("hidden", isIos);
    $("#btn-apple-login")?.classList.toggle("hidden", !isIos && connected);
    const iosCard = $("#ios-control-card");
    if (iosCard) {
      iosCard.classList.toggle("hidden", !isIos);
      if (isIos) {
        $("#ios-card-title").textContent = `${name} (${modelId || "iOS"})`;
        $("#ios-mode-badge").textContent = iosMode === "Normal"
          ? (data.iosPaired ? (data.iosDevMode ? "Autorizado · DevMode ativo" : "Autorizado · Normal") : "Toque em Confiar no iPhone")
          : (iosMode === "Recovery" ? "Modo Recovery (iTunes)" : "Modo DFU");
        $("#btn-ios-enter-rec")?.classList.toggle("hidden", iosMode !== "Normal");
        $("#btn-ios-exit-rec")?.classList.toggle("hidden", iosMode !== "Recovery");
        $$(".ios-normal-only").forEach(btn => { btn.disabled = iosMode !== "Normal"; });
      }
    }

    // Keyboard bridge live indicator
    const kbStrip = $("#keyboard-bridge-strip");
    const kbStatus = $("#keyboard-bridge-status");
    const kbBtn = $("#btn-toggle-phone-keyboard");
    const kbActive = !!data.keyboardCapturing || !!data.scrcpyKeyboardFocused;
    if (kbStrip) kbStrip.classList.toggle("active-kb", kbActive);
    if (kbStatus) {
      kbStatus.textContent = data.scrcpyKeyboardFocused
        ? "Teclado do PC ativo na tela espelhada"
        : (data.keyboardCapturing ? "Teclado conectado ao celular · Esc devolve ao PC" : (data.keyboardModeLabel || "Ativa automaticamente ao digitar no celular"));
    }
    if (kbBtn) kbBtn.textContent = data.keyboardCapturing ? "Devolver teclado ao PC (Esc)" : "Digitar agora (Ctrl+Alt+K)";

    const sel = $("#device-selector");
    const list = Array.isArray(data.devices) ? data.devices : [];
    const currentKey = list.map(d => `${d.serial}:${d.state}`).join("|");
    if (sel.dataset.key !== currentKey) {
      sel.dataset.key = currentKey;
      sel.replaceChildren();
      if (!list.length) {
        const opt = document.createElement("option");
        opt.value = ""; opt.textContent = "Sem aparelho";
        sel.append(opt);
      } else {
        for (const d of list) {
          const opt = document.createElement("option");
          opt.value = d.serial;
          opt.textContent = `${d.serial} (${d.transport} · ${d.state})`;
          if (d.serial === data.serial) opt.selected = true;
          sel.append(opt);
        }
      }
    }

    $("#mirror-status").textContent = isIos
      ? (iosMode === "Normal" ? "iPhone conectado via USB" : `iPhone em Modo ${iosMode}`)
      : (data.mirrorRecording
        ? "Gravando tela em MP4…"
        : (data.mirrorRunning ? (data.mirrorEmbedded ? "Tela aberta ao lado" : "Espelhando em janela solta") : (connected ? "Pronto para espelhar" : "Conecte o celular para espelhar")));
    $("#mirror-dot").classList.toggle("online", !!data.mirrorRunning || (isIos && data.iosPaired));
    $("#btn-stop-mirror").classList.toggle("hidden", !data.mirrorRunning);
    const recLabel = $("#btn-record-mirror-label");
    if (recLabel) recLabel.textContent = data.mirrorRecording ? "Parar MP4" : "Gravar MP4";

    updateBasicProIndicators();
    syncOnboardingDeviceState();
  }

  function renderNotifications(items) {
    const list = $("#notifications-list");
    list.replaceChildren();
    if (!Array.isArray(items) || !items.length) {
      const empty = document.createElement("div"); empty.className = "empty-state"; empty.textContent = "Nenhuma notificação ativa encontrada";
      list.append(empty); return;
    }
    for (const item of items) {
      const row = document.createElement("div"); row.className = "notif-item";
      const header = document.createElement("strong");
      const titleSpan = document.createElement("span"); titleSpan.textContent = item.title || item.pkg;
      const timeSpan = document.createElement("small"); timeSpan.textContent = item.time || "";
      header.append(titleSpan, timeSpan);
      const body = document.createElement("p"); body.textContent = item.text || "";
      row.append(header, body);
      list.append(row);
    }
  }

  function renderFiles(entries, path) {
    state.currentPath = path || $("#remote-path").value.trim() || "/sdcard/Download";
    state.files = Array.isArray(entries) ? entries : [];
    if (window.__droidDeckState) window.__droidDeckState.filesCount = state.files.length;
    $("#remote-path").value = state.currentPath;
    $("#file-count").textContent = `${state.files.length} ${state.files.length === 1 ? "item" : "itens"} em ${state.currentPath}`;
    if ($("#select-all-files")) $("#select-all-files").checked = false;
    const body = $("#file-list");
    body.replaceChildren();
    if (!state.files.length) {
      const row = document.createElement("tr"); row.className = "empty-row";
      const cell = document.createElement("td"); cell.colSpan = 4; cell.textContent = "Esta pasta está vazia";
      row.append(cell); body.append(row); return;
    }
    for (const item of state.files) {
      const row = document.createElement("tr");
      const checkCell = document.createElement("td"); checkCell.className = "check-col pro-only";
      const checkbox = document.createElement("input"); checkbox.type = "checkbox"; checkbox.className = "file-check"; checkbox.dataset.name = item.name; checkbox.setAttribute("aria-label", `Selecionar ${item.name}`); checkCell.append(checkbox);
      const nameCell = document.createElement("td");
      const name = document.createElement("span"); name.className = `file-name${item.isDirectory ? " folder" : ""}`;
      const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg"); icon.classList.add("icon"); icon.setAttribute("aria-hidden", "true");
      const use = document.createElementNS("http://www.w3.org/2000/svg", "use"); use.setAttribute("href", item.isDirectory ? "#i-folder" : "#i-download"); icon.append(use);
      const label = document.createElement("button"); label.type = "button"; label.textContent = item.name;
      if (item.isDirectory) { label.addEventListener("click", () => { const p = `${state.currentPath.replace(/\/$/, "")}/${item.name}`; $("#remote-path").value = p; send("list-files", { path: p }); }); }
      else label.disabled = true;
      name.append(icon, label); nameCell.append(name);
      const typeCell = document.createElement("td"); typeCell.textContent = item.isDirectory ? "Pasta" : "Arquivo";
      const actionCell = document.createElement("td"); actionCell.className = "actions-col";
      if (!item.isDirectory) {
        const pull = document.createElement("button"); pull.type = "button"; pull.className = "row-action";
        pull.textContent = "Baixar"; pull.setAttribute("aria-label", `Baixar ${item.name}`);
        pull.addEventListener("click", () => send("pull-selected", { path: state.currentPath, items: [item.name] }));
        actionCell.append(pull);
      }
      row.append(checkCell, nameCell, typeCell, actionCell); body.append(row);
    }
  }

  function renderPackages() {
    const query = ($("#app-search")?.value || "").trim().toLowerCase();
    const safeOnly = !!$("#apps-safe-only")?.checked;
    const filtered = state.packages.filter(p => {
      if (query && !p.name.toLowerCase().includes(query)) return false;
      const cls = window.DroidDeckDebloat?.classify?.(p.name, p.isSystem) || { level: 'user', badge: '', note: '' };
      if (safeOnly) return cls.level === 'safe';
      return state.proMode || !p.isSystem;
    });
    $("#apps-count").textContent = `${filtered.length} aplicativos`;
    const body = $("#apps-list");
    body.replaceChildren();
    if (!filtered.length) {
      const row = document.createElement("tr"); row.className = "empty-row";
      const cell = document.createElement("td"); cell.colSpan = 3; cell.textContent = safeOnly ? "Nenhum bloatware conhecido na lista atual (marque 'Incluir apps do sistema' e recarregue para ver pacotes pré-instalados)." : "Nenhum aplicativo corresponde à busca";
      row.append(cell); body.append(row); return;
    }
    for (const pkg of filtered) {
      const cls = window.DroidDeckDebloat?.classify?.(pkg.name, pkg.isSystem) || { level: 'user', badge: '', note: '' };
      const row = document.createElement("tr");
      const nameTd = document.createElement("td");
      const nameSpan = document.createElement("span"); nameSpan.textContent = pkg.name;
      nameTd.append(nameSpan);
      if (cls.badge) {
        const b = document.createElement("span");
        b.className = `badge ${cls.level === 'safe' ? 'debloat-safe' : (cls.level === 'critical' ? 'debloat-critical' : '')}`;
        b.style.marginLeft = "6px";
        b.textContent = cls.badge;
        nameTd.append(b);
      }
      if (cls.note) {
        const note = document.createElement("small");
        note.className = "debloat-note";
        note.textContent = cls.note;
        nameTd.append(note);
      }
      const statusTd = document.createElement("td");
      statusTd.textContent = `${pkg.isSystem ? "Sistema" : "Instalado"} · ${pkg.isEnabled ? "Ativo" : "Desativado"}`;
      const actionsTd = document.createElement("td");
      const mkBtn = (txt, act, danger = false, proOnly = false) => {
        const b = document.createElement("button");
        b.type = "button";
        b.className = `row-action${danger ? " danger" : ""}${proOnly ? " pro-only" : ""}`;
        b.textContent = txt;
        b.setAttribute("aria-label", `${txt} ${pkg.name}`);
        b.addEventListener("click", () => send(act, { pkg: pkg.name }));
        return b;
      };
      if (state.lastStatus?.platform === "ios") {
        actionsTd.append(mkBtn("Desinstalar", "app-uninstall", true));
      } else {
        const allowSafeDisable = cls.level === 'safe';
        actionsTd.append(
          mkBtn("Abrir", "app-launch"),
          mkBtn("Parar", "app-stop", false, true),
          mkBtn(pkg.isEnabled ? "Desativar" : "Ativar", pkg.isEnabled ? "app-disable" : "app-enable", false, !allowSafeDisable),
          mkBtn("Extrair APK", "app-extract", false, true),
          mkBtn("Desinstalar", "app-uninstall", true)
        );
      }
      row.append(nameTd, statusTd, actionsTd);
      body.append(row);
    }
  }

  function renderHistory(items) {
    const list = $("#backup-history");
    list.replaceChildren();
    $("#history-count").textContent = `${items?.length || 0} encontrados`;
    if (!Array.isArray(items) || !items.length) {
      const empty = document.createElement("div"); empty.className = "empty-state"; empty.textContent = "Nenhum backup encontrado"; list.append(empty); return;
    }
    for (const item of items) {
      const row = document.createElement("div"); row.className = "history-item";
      const info = document.createElement("div");
      const title = document.createElement("strong"); title.textContent = `${item.model || "Android"} · ${item.createdAt ? new Date(item.createdAt).toLocaleString("pt-BR") : item.name}`;
      const sub = document.createElement("small"); sub.textContent = `${item.fileCount} arquivos · ${item.name}`;
      info.append(title, sub);
      const size = document.createElement("span"); size.className = "tabular"; size.textContent = item.size || "—";
      const result = document.createElement("span"); result.className = "badge active-status"; result.textContent = item.integrity || "Verificado";
      row.append(info, size, result); list.append(row);
    }
  }

  function setBackupProgress(message, running, percent) {
    state.backupRunning = !!running;
    $("#backup-hero-card")?.classList.toggle("running", !!running);
    $("#backup-state-title").textContent = running ? "Salvando backup…" : (message || "Pronto para salvar uma cópia");
    $("#backup-state-badge").textContent = running ? "Executando" : "Local";
    $("#backup-progress-track").classList.toggle("hidden", !running);
    $("#backup-progress-meta").classList.toggle("hidden", !running);
    $("#cancel-backup").classList.toggle("hidden", !running);
    $("#backup-progress-text").textContent = message || "";
    const bar = $("#backup-progress-bar");
    const numeric = Number.isFinite(percent) ? Math.max(0, Math.min(100, percent)) : null;
    bar.classList.toggle("indeterminate", running && numeric === null);
    if (numeric !== null) { bar.style.width = `${numeric}%`; $("#backup-progress-percent").textContent = `${numeric}%`; }
  }

  function applySettings(data) {
    state.lastSettings = data;
    $("#backup-root-display").textContent = data.backupRoot || "Documents\\DroidDeckBackups";
    $("#cloud-folder").value = data.cloudFolder || "";
    $("#rclone-remote").value = data.rcloneRemote || "";
    $("#backup-to-cloud").checked = !!data.backupToCloud;
    $("#backup-daily").checked = !!data.backUpSharedStorage;
    $("#auto-reconnect").checked = !!data.autoReconnect;
    if ($("#persistent-watchdog")) $("#persistent-watchdog").checked = data.persistentWatchdog !== false;
    if ($("#lite-performance-mode")) {
      $("#lite-performance-mode").checked = !!data.litePerformanceMode;
      document.documentElement.classList.toggle("lite-mode", !!data.litePerformanceMode);
    }
    if ($("#auto-check-updates")) $("#auto-check-updates").checked = data.autoCheckUpdates !== false;
    if ($("#update-feed-url")) $("#update-feed-url").value = data.updateFeedUrl || "";
    $("#auto-mirror").checked = !!data.autoMirror;
    $("#start-with-windows").checked = !!data.startWithWindows;
    $("#keep-awake").checked = !!data.keepPcAwake;
    const cloudReady = !!(data.cloudFolder || data.rcloneRemote);
    $("#backup-cloud-warning")?.classList.toggle("hidden", cloudReady);
    $("#cloud-state-badge").textContent = cloudReady ? (data.backupToCloud ? "Configurado" : "Salvo · inativo") : "Não configurado";
    if (data.lastBackup) $("#backup-last-date").textContent = data.lastBackup;

    if (data.mirrorMaxSize != null) $("#mirror-max-size").value = String(data.mirrorMaxSize);
    if (data.mirrorBitRate) $("#mirror-bitrate").value = data.mirrorBitRate;
    if (data.mirrorMaxFps != null) $("#mirror-fps").value = String(data.mirrorMaxFps);
    if (data.mirrorKeyboardMode && $("#mirror-keyboard-mode")) $("#mirror-keyboard-mode").value = data.mirrorKeyboardMode;
    $("#mirror-audio").checked = !!data.mirrorAudio;
    $("#mirror-screen-off").checked = !!data.mirrorTurnScreenOff;
    if ($("#auto-phone-keyboard")) $("#auto-phone-keyboard").checked = data.autoPhoneKeyboard !== false;
    if ($("#guided-coach-enabled")) {
      const coachOn = data.guidedCoachEnabled !== false;
      $("#guided-coach-enabled").checked = coachOn;
      window.DroidDeckCoach?.setEnabled?.(coachOn);
    }
    if ($("#default-dns-select") && data.defaultDnsPreset) $("#default-dns-select").value = data.defaultDnsPreset;

    // Conta, Perfil, Tooltips e Densidade
    const dispName = data.userDisplayName || "";
    const dispEmail = data.userEmail || "";
    if ($("#acc-display-name")) $("#acc-display-name").value = dispName;
    if ($("#acc-email")) $("#acc-email").value = dispEmail;
    if ($("#acc-workshop")) $("#acc-workshop").value = data.workshopName || "";
    if ($("#acc-google-label")) $("#acc-google-label").value = data.googleAccountLabel || "";
    if ($("#acc-github-repo")) $("#acc-github-repo").value = data.gitHubAccount || "";
    if ($("#account-display-preview")) $("#account-display-preview").textContent = dispName || (data.workshopName || "Usuário DroidDeck");
    if ($("#account-email-preview")) $("#account-email-preview").textContent = dispEmail || (data.googleAccountLabel || "Configure seu nome e e-mail abaixo");
    if ($("#account-avatar")) {
      const src = (dispName || data.workshopName || "DD").trim();
      const initials = src.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join("") || "DD";
      $("#account-avatar").textContent = initials;
    }
    if ($("#account-profile-badge")) $("#account-profile-badge").textContent = dispName || dispEmail ? "Conta ativa" : "Perfil Local";
    const tipsOn = data.tooltipsEnabled !== false;
    if ($("#tooltips-enabled-toggle")) $("#tooltips-enabled-toggle").checked = tipsOn;
    window.DroidDeckTooltips?.setEnabled?.(tipsOn);
    if ($("#confirm-destructive-toggle")) $("#confirm-destructive-toggle").checked = data.confirmDestructive !== false;
    const density = data.uiDensity === "compact" ? "compact" : "default";
    if ($("#ui-density-select")) $("#ui-density-select").value = density;
    document.documentElement.classList.toggle("density-compact", density === "compact");
    $$(".preset-card").forEach(btn => btn.classList.toggle("active", btn.dataset.usagePreset === data.activeProfilePreset));

    applyUiMode(!!data.uiProMode, false);
    state.onboardingCompleted = !!data.onboardingCompleted;
    if (!state.onboardingChecked) {
      state.onboardingChecked = true;
      if (!state.onboardingCompleted) openOnboarding(true);
    }
  }

  function applyAiStatus(data) {
    const pill = $("#ai-server-pill");
    pill.classList.toggle("connected", !!data.serverRunning);
    pill.classList.toggle("waiting", !data.serverRunning);
    $("#ai-server-status").textContent = data.serverRunning ? `IA ativa · ${data.activeModel || "Pronta"}` : "IA parada";
    $("#ai-chat-heading").textContent = data.serverRunning ? `Conversando com ${data.activeModel || "IA no Android"}` : "Conversa local";
    const rt = $("#ai-runtime-badge");
    rt.textContent = data.runtimeInstalled ? "Motor pronto" : "Não instalado";
    rt.classList.toggle("active-status", !!data.runtimeInstalled);
    rt.classList.toggle("warning-status", !data.runtimeInstalled);

    const aiBar = $("#basic-ai-pro-bar");
    if (aiBar) {
      if (!state.proMode && data.serverRunning) {
        aiBar.textContent = `IA ativa no celular (porta ${data.devicePort} → PC:${data.localPort})`;
        aiBar.classList.remove("hidden");
      } else aiBar.classList.add("hidden");
    }

    if (data.devicePort) $("#ai-device-port").value = String(data.devicePort);
    if (data.localPort) $("#ai-local-port").value = String(data.localPort);
    if (data.threads) $("#ai-threads").value = String(data.threads);
    if (data.contextSize) $("#ai-ctx").value = String(data.contextSize);
    if (data.systemPrompt && !$("#ai-system-prompt").value) $("#ai-system-prompt").value = data.systemPrompt;

    const sel = $("#ai-model-select");
    const models = Array.isArray(data.deviceModels) ? data.deviceModels : [];
    sel.replaceChildren();
    if (!models.length) {
      const opt = document.createElement("option"); opt.value = ""; opt.textContent = "Nenhum modelo baixado"; sel.append(opt);
    } else {
      for (const m of models) {
        const opt = document.createElement("option"); opt.value = m; opt.textContent = m;
        if (m === data.selectedModel) opt.selected = true;
        sel.append(opt);
      }
    }

    const catalogEl = $("#ai-catalog-list");
    if (Array.isArray(data.catalog) && catalogEl) {
      catalogEl.replaceChildren();
      for (const item of data.catalog) {
        const installed = models.includes(item.fileName);
        const card = document.createElement("div"); card.className = "model-item";
        const info = document.createElement("div");
        const title = document.createElement("strong"); title.textContent = item.name;
        const desc = document.createElement("small"); desc.textContent = item.description;
        const tags = document.createElement("div"); tags.className = "model-tags";
        const t1 = document.createElement("span"); t1.className = "model-tag"; t1.textContent = item.size;
        const t2 = document.createElement("span"); t2.className = "model-tag"; t2.textContent = `RAM ${item.ram}`;
        tags.append(t1, t2);
        info.append(title, desc, tags);
        const btn = document.createElement("button"); btn.type = "button";
        btn.className = installed ? "button secondary compact" : "button primary compact";
        btn.textContent = installed ? "Instalado" : "Baixar";
        btn.disabled = installed;
        btn.setAttribute("aria-label", installed ? `${item.name} já instalado` : `Baixar ${item.name}`);
        btn.addEventListener("click", () => send("ai-download-model", { presetId: item.id }));
        card.append(info, btn);
        catalogEl.append(card);
      }
    }
  }

  function appendChatBubble(role, text) {
    const container = $("#chat-messages");
    $(".chat-welcome", container)?.remove();
    const bubble = document.createElement("div"); bubble.className = `chat-bubble ${role}`;
    const label = document.createElement("span"); label.className = "chat-bubble-role"; label.textContent = role === "user" ? "Você" : "IA no Celular";
    const body = document.createElement("div"); body.textContent = text;
    bubble.append(label, body);
    container.append(bubble);
    container.scrollTop = container.scrollHeight;
    return body;
  }

  function sendChatMessage() {
    if (state.aiStreaming) return;
    const input = $("#ai-chat-input");
    const text = input.value.trim();
    if (!text) return;
    input.value = "";
    state.chatMessages.push({ role: "user", content: text });
    appendChatBubble("user", text);
    state.activeAssistantBubble = appendChatBubble("assistant", "…");
    state.activeAssistantBubble.dataset.raw = "";
    state.aiStreaming = true;
    $("#ai-stop-gen").classList.remove("hidden");
    $("#ai-stats").textContent = "Respondendo…";
    send("ai-chat-send", { messages: state.chatMessages, systemPrompt: $("#ai-system-prompt").value.trim() });
  }

  function renderHarnessNodes() {
    const q = ($("#harness-node-filter")?.value || "").trim().toLowerCase();
    const filtered = state.harnessNodes.filter(n => !q || (n.text || "").toLowerCase().includes(q) || (n.desc || "").toLowerCase().includes(q) || (n.id || "").toLowerCase().includes(q));
    $("#harness-nodes-count").textContent = `${filtered.length} elementos`;
    const list = $("#harness-nodes-list");
    list.replaceChildren();
    if (!filtered.length) {
      const empty = document.createElement("div"); empty.className = "empty-state"; empty.textContent = "Nenhum elemento encontrado"; list.append(empty); return;
    }
    for (const n of filtered.slice(0, 80)) {
      const card = document.createElement("div"); card.className = "model-item";
      const info = document.createElement("div");
      const title = document.createElement("strong"); title.textContent = `#${n.index} · ${n.text || n.desc || "(sem texto)"}`;
      const meta = document.createElement("small"); meta.textContent = `(${n.x}, ${n.y}) · ${n.clickable ? "clicável" : "elemento"}`;
      info.append(title, meta);
      const btn = document.createElement("button"); btn.type = "button"; btn.className = "button secondary compact";
      btn.textContent = "Tocar"; btn.setAttribute("aria-label", `Tocar em ${n.text || n.desc || "elemento " + n.index}`);
      btn.addEventListener("click", () => send("harness-tap", { x: n.x, y: n.y }));
      card.append(info, btn);
      list.append(card);
    }
  }

  function receive(message) {
    const data = message || {};
    switch (data.type) {
      case "status":
        setConnection(data);
        if (data.connected) recordSparkSample(data.battery, data.temp);
        break;
      case "settings": applySettings(data); break;
      case "log": addActivity(data.message, data.time); break;
      case "notifications": renderNotifications(data.items); break;
      case "clipboard": if (data.text) $("#clipboard-input").value = data.text; break;
      case "files": renderFiles(data.entries, data.path); break;
      case "packages":
        state.packages = Array.isArray(data.items) ? data.items : [];
        if (window.__droidDeckState) window.__droidDeckState.packagesCount = state.packages.length;
        renderPackages();
        break;
      case "history": renderHistory(data.items); break;
      case "backup-progress": setBackupProgress(data.message, data.running, data.percent); break;
      case "backup-summary":
        if (data.date) $("#backup-last-date").textContent = data.date;
        if (data.fileCount != null) $("#backup-last-count").textContent = `${data.fileCount} arquivos`;
        if (data.integrity) $("#backup-integrity").textContent = data.integrity;
        if (data.folder) $("#backup-state-description").textContent = `Último backup salvo em ${data.folder}.`;
        break;
      case "shell": $("#shell-output").textContent = data.output || ""; toast(data.message || "Saída atualizada", !!data.error); break;
      case "toast": toast(data.message, !!data.error); break;
      case "ai-status": applyAiStatus(data); break;
      case "ai-download-progress": {
        const active = !!data.active;
        $("#ai-dl-track").classList.toggle("hidden", !active);
        $("#ai-dl-meta").classList.toggle("hidden", !active);
        $("#ai-dl-text").textContent = data.message || "";
        const bar = $("#ai-dl-bar");
        const pct = Number.isFinite(data.percent) ? Math.max(0, Math.min(100, data.percent)) : null;
        bar.classList.toggle("indeterminate", active && pct === null);
        if (pct !== null) bar.style.width = `${pct}%`;
        break;
      }
      case "ai-token":
        if (state.activeAssistantBubble) {
          const next = (state.activeAssistantBubble.dataset.raw || "") + (data.token || "");
          state.activeAssistantBubble.dataset.raw = next;
          state.activeAssistantBubble.textContent = next;
          $("#chat-messages").scrollTop = $("#chat-messages").scrollHeight;
        }
        break;
      case "ai-done":
        if (state.activeAssistantBubble?.dataset.raw) state.chatMessages.push({ role: "assistant", content: state.activeAssistantBubble.dataset.raw });
        state.aiStreaming = false; state.activeAssistantBubble = null;
        $("#ai-stop-gen").classList.add("hidden"); $("#ai-stats").textContent = data.stats || "Concluído";
        break;
      case "ai-error":
        if (state.activeAssistantBubble) state.activeAssistantBubble.textContent = "Erro: " + (data.message || "Não foi possível falar com a IA");
        state.aiStreaming = false; state.activeAssistantBubble = null;
        $("#ai-stop-gen").classList.add("hidden"); $("#ai-stats").textContent = "Erro";
        toast(data.message || "Erro na IA local", true);
        break;
      case "harness-tree":
        state.harnessNodes = Array.isArray(data.nodes) ? data.nodes : [];
        $("#harness-app-badge").textContent = data.locked ? "Tela bloqueada" : `App: ${data.currentApp || "—"}`;
        renderHarnessNodes();
        break;
      case "harness-awake":
        $("#btn-harness-awake").textContent = data.active ? "Acordado: ativo" : "Manter acordado";
        break;
      case "harness-agent-state":
        $("#btn-harness-stop").classList.toggle("hidden", !data.running);
        $("#btn-harness-run").disabled = !!data.running;
        $("#harness-agent-badge").textContent = data.running ? "Executando…" : "Pronto";
        $("#harness-agent-badge").classList.toggle("active-status", !!data.running);
        break;
      case "harness-step": {
        const box = $("#harness-steps");
        $(".chat-welcome", box)?.remove();
        const item = document.createElement("div"); item.className = `chat-bubble ${data.error ? "user" : "assistant"}`;
        const lbl = document.createElement("span"); lbl.className = "chat-bubble-role";
        lbl.textContent = data.done ? (data.error ? "Erro" : "Concluído") : `Passo ${data.step} · ${data.action}`;
        const body = document.createElement("div"); body.textContent = data.detail || "";
        item.append(lbl, body); box.append(item); box.scrollTop = box.scrollHeight;
        break;
      }
      case "harness-mdns":
        if (Array.isArray(data.services) && data.services.length) {
          const first = data.services.find(s => s.kind === "connect") || data.services[0];
          if (first?.endpoint) $("#wifi-endpoint").value = first.endpoint;
          addActivity(`mDNS detectou: ${data.services.map(s => `${s.serial} (${s.endpoint})`).join(", ")}`);
        }
        break;
      case "navigate":
        if (data.page) showPage(data.page);
        break;
      case "mcp-info": {
        const badge = $("#mcp-bridge-badge");
        if (badge) {
          badge.textContent = data.bridgeActive ? "Ponte local ativa" : "Ponte inativa";
          badge.classList.toggle("active-status", !!data.bridgeActive);
          badge.classList.toggle("warning-status", !data.bridgeActive);
        }
        const ipEl = $("#mcp-local-ip");
        if (ipEl && data.localPcIp) ipEl.textContent = data.localPcIp;
        const pathEl = $("#mcp-exe-path");
        if (pathEl && data.exePath) pathEl.textContent = data.exePath;
        const previewEl = $("#mcp-json-preview");
        if (previewEl && data.jsonSnippet) previewEl.textContent = data.jsonSnippet;
        break;
      }
      case "mcp-handshake-result": {
        const bar = $("#mcp-handshake-status");
        if (bar) {
          bar.textContent = data.summary || "";
          bar.classList.remove("hidden", "ok", "err");
          bar.classList.add(data.ok ? "ok" : "err");
        }
        break;
      }
      case "ios-ipsw-progress": {
        const box = $("#ios-ipsw-status");
        if (box) {
          box.textContent = data.message || "";
          box.classList.remove("hidden");
        }
        $("#ipsw-dl-track")?.classList.toggle("hidden", !data.running);
        $("#ipsw-dl-meta")?.classList.toggle("hidden", !data.message);
        if ($("#ipsw-dl-text")) $("#ipsw-dl-text").textContent = data.message || "";
        $("#ipsw-dl-bar")?.classList.toggle("indeterminate", !!data.running);
        break;
      }
      case "ipsw-catalog-loading": {
        populateIpswModels(data.models, data.identifier);
        const list = $("#ipsw-firmware-list");
        if (list) list.innerHTML = '<div class="empty-state">Consultando firmwares oficiais em ipsw.me…</div>';
        break;
      }
      case "ipsw-catalog": {
        populateIpswModels(data.models, data.identifier);
        renderIpswCatalog(data.firmwares || []);
        break;
      }
      case "ipsw-catalog-error": {
        populateIpswModels(data.models, data.identifier);
        const list = $("#ipsw-firmware-list");
        if (list) {
          list.replaceChildren();
          const errDiv = document.createElement("div");
          errDiv.className = "empty-state";
          errDiv.textContent = `Não consegui consultar ipsw.me: ${data.message || "sem conexão"}.`;
          list.append(errDiv);
        }
        break;
      }
      case "ipsw-download-progress": {
        const active = !!data.active;
        $("#ipsw-dl-track")?.classList.toggle("hidden", !active);
        $("#ipsw-dl-meta")?.classList.toggle("hidden", !active);
        if ($("#ipsw-dl-text")) $("#ipsw-dl-text").textContent = data.message || "";
        const bar = $("#ipsw-dl-bar");
        if (bar) {
          const pct = Number.isFinite(data.percent) ? Math.max(0, Math.min(100, data.percent)) : null;
          bar.classList.toggle("indeterminate", active && pct === null);
          if (pct !== null) bar.style.width = `${pct}%`;
        }
        break;
      }
      case "store-status": {
        const badge = $("#store-account-badge");
        const desc = $("#store-account-desc");
        const loginBtn = $("#btn-apple-login");
        const accApple = $("#acc-apple-status");
        if (accApple) {
          accApple.textContent = data.appleEmail
            ? `Conectado como ${data.appleEmail} (2FA ativo via ipatool)`
            : (data.ipatoolInstalled ? "ipatool pronto — clique em Vincular Apple ID para entrar" : "Clique em Vincular Apple ID para configurar login seguro (2FA)");
        }
        if (data.platform === "android") {
          if (badge) { badge.textContent = "Google Play no celular"; badge.className = "badge active-status"; }
          if (desc) desc.textContent = "Digite o nome do app e clique em Buscar na loja para abrir direto na sua conta Google no Android.";
          if (loginBtn) loginBtn.classList.add("hidden");
        } else if (data.appleEmail) {
          if (badge) { badge.textContent = `Apple ID: ${data.appleEmail}`; badge.className = "badge active-status"; }
          if (desc) desc.textContent = "Conta Apple vinculada com segurança via ipatool (2FA). Busque qualquer app para baixar e instalar no iPhone.";
          if (loginBtn) { loginBtn.textContent = "Trocar Apple ID"; loginBtn.classList.remove("hidden"); }
        } else {
          if (badge) { badge.textContent = data.ipatoolInstalled ? "Apple ID não vinculado" : "Instalar ipatool (2FA)"; badge.className = "badge warning-status"; }
          if (loginBtn) { loginBtn.textContent = data.ipatoolInstalled ? "Vincular Apple ID (2FA)" : "Instalar e vincular Apple ID"; loginBtn.classList.remove("hidden"); }
        }
        break;
      }
      case "store-results": {
        const box = $("#store-results-list");
        if (!box) break;
        box.replaceChildren();
        box.classList.remove("hidden");
        const items = Array.isArray(data.items) ? data.items : [];
        if (!items.length) {
          box.innerHTML = '<div class="empty-state">Nenhum aplicativo encontrado na App Store.</div>';
          break;
        }
        for (const app of items) {
          const card = document.createElement("div"); card.className = "model-item";
          const info = document.createElement("div");
          const t = document.createElement("strong"); t.textContent = app.name || app.bundleId;
          const m = document.createElement("small"); m.textContent = `${app.bundleId}${app.version ? " · v" + app.version : ""}`;
          info.append(t, m);
          const btn = document.createElement("button"); btn.type = "button"; btn.className = "button primary compact";
          btn.textContent = "Baixar e instalar";
          btn.addEventListener("click", () => send("store-apple-install", { bundleId: app.bundleId }));
          card.append(info, btn);
          box.append(card);
        }
        break;
      }
      case "health-report": {
        const txt = $("#health-audit-text");
        const bar = $("#health-audit-bar");
        if (txt) txt.textContent = data.summary || "Auditoria concluída";
        if (bar) {
          bar.classList.toggle("ok", !!data.ok);
          bar.classList.toggle("err", !data.ok);
        }
        break;
      }
      case "kernel-status": {
        const badge = $("#kernel-mode-badge");
        if (badge) {
          badge.textContent = data.mode === "fastboot"
            ? `Fastboot · ${data.serial}`
            : (data.mode === "adb" ? `ADB · ${data.model || data.serial}` : "Sem aparelho");
          badge.className = `badge ${data.mode === "none" ? "" : "active-status"}`;
        }
        if ($("#k-release")) $("#k-release").textContent = data.kernelRelease || "—";
        if ($("#k-gki-arch")) $("#k-gki-arch").textContent = `${data.gkiTag || "—"} · ${data.arch || "—"}`;
        if ($("#k-slot")) $("#k-slot").textContent = data.isAbDevice ? `A/B (ativo: ${data.slotSuffix})` : (data.slotSuffix || "—");
        if ($("#k-bootloader")) {
          const bl = data.bootloaderUnlocked === "yes" ? "Desbloqueado (unlocked)" : (data.bootloaderUnlocked === "no" ? "Bloqueado (locked)" : "Desconhecido");
          $("#k-bootloader").textContent = `${bl} · Verified Boot: ${data.verifiedBootState || "—"}`;
        }
        if ($("#k-root-status")) $("#k-root-status").textContent = data.rootStatus || "—";
        if ($("#k-root-part")) $("#k-root-part").textContent = data.recommendedRootPartition || "boot / init_boot";
        if ($("#k-brand-policy")) $("#k-brand-policy").textContent = data.brandUnlockPolicy || "";
        if ($("#kernel-partition-select") && (data.recommendedRootPartition === "init_boot" || data.recommendedRootPartition === "boot")) {
          $("#kernel-partition-select").value = data.recommendedRootPartition;
        }
        break;
      }
      case "kernel-log": {
        const pre = $("#kernel-log-output");
        if (pre) {
          if (pre.textContent.startsWith("Registro do Fastboot")) pre.textContent = "";
          pre.textContent += (pre.textContent ? "\n" : "") + (data.line || "");
          pre.scrollTop = pre.scrollHeight;
        }
        break;
      }
      case "kernel-patched-pulled": {
        const bar = $("#k-patched-path-bar");
        if (bar) {
          bar.classList.remove("hidden");
          bar.classList.add("ok");
          bar.textContent = `Imagem patcheada pronta no PC: ${data.path}`;
        }
        break;
      }
      case "emu-status": {
        const b = $("#emu-state-badge");
        if (b) {
          b.textContent = data.running ? "Emulador Online" : (data.available ? "SDK Pronto" : "Não encontrado");
          b.className = `badge ${data.running ? "active-status" : ""}`;
        }
        if ($("#emu-status-text")) $("#emu-status-text").textContent = data.message || "";
        const sel = $("#emu-avd-select");
        if (sel && Array.isArray(data.avds) && data.avds.length) {
          sel.replaceChildren();
          for (const a of data.avds) {
            const o = document.createElement("option"); o.value = a; o.textContent = a;
            sel.append(o);
          }
        }
        break;
      }
      case "odin-status": {
        if ($("#odin-com-port")) $("#odin-com-port").textContent = data.portLabel || "Aguardando";
        const eng = $("#odin-engine-badge");
        if (eng) eng.textContent = data.odinTool ? `Odin4 (${data.odinTool}) + Fastboot` : (data.fastbootAvailable ? "Fastboot pronto" : "Sem Fastboot/Odin4");
        break;
      }
      case "odin-slot-file": {
        const s = (data.slot || "").toLowerCase();
        if ($(`#odin-path-${s}`)) $(`#odin-path-${s}`).value = data.path || "";
        if ($(`#odin-chk-${s}`)) $(`#odin-chk-${s}`).checked = !!data.path;
        if (s === "csc") {
          const fname = (data.path || "").split(/[\\/]/).pop() || "";
          const banner = $("#odin-csc-banner");
          const txt = $("#odin-csc-banner-text");
          if (banner && txt && fname) {
            const isWipe = !/HOME_CSC/i.test(fname);
            banner.classList.remove("hidden");
            banner.classList.toggle("danger-wipe", isWipe);
            txt.textContent = isWipe
              ? `ATENÇÃO: ${fname} selecionado (sem HOME_CSC) — gravar este CSC apagará todos os dados do aparelho.`
              : `HOME_CSC selecionado (${fname}): seus dados serão preservados.`;
          }
        }
        break;
      }
      case "odin-log": {
        const pre = $("#odin-log-output");
        if (pre) { pre.textContent += "\n" + (data.line || ""); pre.scrollTop = pre.scrollHeight; }
        break;
      }
      case "odin-progress": {
        const box = $("#odin-result-box");
        if (box) {
          box.textContent = data.state || "IDLE";
          box.dataset.state = (data.state || "IDLE").toLowerCase();
        }
        if ($("#odin-progress-bar") && Number.isFinite(data.percent)) {
          $("#odin-progress-bar").style.width = `${Math.max(0, Math.min(100, data.percent))}%`;
        }
        break;
      }
      case "odin-folder-detected": {
        const slots = data.slots || {};
        for (const key of ["BL", "AP", "CP", "CSC", "USERDATA"]) {
          const s = key.toLowerCase();
          const val = slots[key] || "";
          if ($(`#odin-path-${s}`)) $(`#odin-path-${s}`).value = val;
          if ($(`#odin-chk-${s}`)) $(`#odin-chk-${s}`).checked = !!val;
        }
        const banner = $("#odin-csc-banner");
        const txt = $("#odin-csc-banner-text");
        if (banner && txt) {
          banner.classList.remove("hidden");
          banner.classList.toggle("danger-wipe", data.cscMode === "csc");
          txt.textContent = data.warning || "";
          $("#btn-switch-home-csc")?.classList.toggle("hidden", !(data.hasHomeCsc && data.hasWipeCsc));
          $("#btn-switch-wipe-csc")?.classList.toggle("hidden", !(data.hasHomeCsc && data.hasWipeCsc));
        }
        break;
      }
      case "ports-status": {
        const setPill = (id, info) => {
          const el = $(id);
          if (!el || !info) return;
          el.textContent = info.label || "—";
          el.classList.toggle("active", !!info.active);
        };
        setPill("#port-adb", data.adb);
        setPill("#port-fastboot", data.fastboot);
        setPill("#port-download", data.download);
        setPill("#port-ios", data.ios);
        break;
      }
      case "device-health-result": {
        const scoreBadge = $("#health-score-badge");
        const meta = $("#health-device-meta");
        const grid = $("#health-checks-grid");
        if (!data.ok) {
          if (scoreBadge) { scoreBadge.textContent = "Sem aparelho"; scoreBadge.className = "badge warning-status"; }
          if (meta) meta.textContent = data.error || "Conecte um celular para gerar o laudo.";
          break;
        }
        if (scoreBadge) {
          scoreBadge.textContent = `Saúde ${data.overallScore}%`;
          scoreBadge.className = `badge ${data.overallGrade === "healthy" ? "active-status" : "warning-status"}`;
        }
        if (meta) meta.textContent = `${data.device?.name || ""} (${data.device?.modelId || ""}) · ${data.device?.osVersion || ""} · Verificado em ${data.scannedAt}`;
        if (grid) {
          grid.replaceChildren();
          for (const c of (data.checks || [])) {
            const card = document.createElement("div");
            card.className = `health-check-card ${c.status || ""}`;
            const head = document.createElement("div"); head.className = "health-check-head";
            const t = document.createElement("strong"); t.textContent = c.label;
            const st = document.createElement("span"); st.className = `badge ${c.status === "ok" ? "active-status" : (c.status === "warn" ? "warning-status" : "")}`;
            st.textContent = c.status === "ok" ? "OK" : (c.status === "warn" ? "Atenção" : "Info");
            head.append(t, st);
            const v = document.createElement("div"); v.className = "health-check-val"; v.textContent = c.value;
            const d = document.createElement("div"); d.className = "health-check-detail"; d.textContent = c.detail;
            card.append(head, v, d);
            grid.append(card);
          }
        }
        break;
      }
      case "update-status": {
        const badge = $("#update-state-badge");
        const notes = $("#update-release-notes");
        const dlBtn = $("#btn-update-download");
        const instBtn = $("#btn-update-install");
        const pill = $("#footer-version-pill");
        if (badge) {
          badge.textContent = data.state === "ready" ? `v${data.latestVersion} pronta`
            : (data.state === "available" ? `v${data.latestVersion} disponível`
            : (data.state === "checking" ? "Verificando…" : `v${data.currentVersion} atual`));
        }
        if (notes) notes.textContent = data.error || data.releaseNotes || "";
        $("#update-dl-track")?.classList.add("hidden");
        dlBtn?.classList.toggle("hidden", data.state !== "available");
        instBtn?.classList.toggle("hidden", data.state !== "ready");
        if (pill) {
          const hasUpd = data.state === "ready" || data.state === "available";
          pill.classList.toggle("has-update", hasUpd);
          pill.textContent = hasUpd ? `Atualização v${data.latestVersion}` : `DroidDeck ${data.currentVersion || "2.9.0"}`;
        }
        break;
      }
      case "update-progress": {
        $("#update-dl-track")?.classList.remove("hidden");
        if ($("#update-dl-bar")) $("#update-dl-bar").style.width = `${data.percent || 0}%`;
        if ($("#update-release-notes")) $("#update-release-notes").textContent = `Baixando atualização: ${data.percent || 0}% (${data.speedLabel || ""})`;
        break;
      }
      case "drivers-status": {
        renderDriversStatus(data);
        break;
      }
      case "drivers-progress": {
        const track = $("#drivers-dl-track");
        const meta = $("#drivers-dl-meta");
        const bar = $("#drivers-dl-bar");
        const txt = $("#drivers-dl-text");
        track?.classList.toggle("hidden", !data.active);
        meta?.classList.toggle("hidden", !data.active);
        if (txt) txt.textContent = data.message || "";
        if (bar) {
          bar.classList.toggle("indeterminate", !!data.active && data.percent == null);
          if (data.percent != null) bar.style.width = `${data.percent}%`;
        }
        break;
      }
      case "security-scan-result": {
        renderSecurityScan(data);
        break;
      }
      case "security-pc-result": {
        const badge = $("#security-risk-badge");
        const txt = $("#security-summary-text");
        if (badge) { badge.textContent = data.clean ? "PC Limpo" : "Alerta Defender"; badge.className = `badge ${data.clean ? "active-status" : "warning-status"}`; }
        if (txt) txt.textContent = data.summary || "";
        break;
      }
      case "finance-list": {
        renderFinanceList(data.items || []);
        break;
      }
      case "finance-mdm-status": {
        const el = $("#finance-mdm-status-text");
        if (el) el.textContent = data.report || "";
        break;
      }
      case "bench-test-result": {
        renderBenchTestReport(data);
        break;
      }
    }
  }

  function renderBenchTestReport(data) {
    const badge = $("#bench-score-badge");
    const summary = $("#bench-score-summary");
    const list = $("#bench-checks-list");
    const score = Number(data.score ?? 0);
    if (badge) {
      badge.textContent = `${score}/100 · ${data.grade || ""}`;
      badge.className = `badge ${score >= 82 ? "active-status" : score >= 68 ? "warning-status" : "danger-status"}`;
    }
    if (summary) summary.textContent = data.summary || "";
    if (!list) return;
    const checks = Array.isArray(data.checks) ? data.checks : [];
    if (!checks.length) {
      list.innerHTML = `<div class="empty-state">Nenhum item retornado pelo diagnóstico.</div>`;
      return;
    }
    list.innerHTML = checks.map(c => {
      const cls = c.status === "ok" ? "active-status" : c.status === "warn" ? "warning-status" : "danger-status";
      const lbl = c.status === "ok" ? "OK" : c.status === "warn" ? "Atenção" : "Falha";
      return `<div class="driver-row">
        <div class="driver-row-copy">
          <strong>${escapeHtml(c.name)} <span class="badge ${cls}">${lbl} · ${c.points}/${c.maxPoints} pts</span></strong>
          <small>${escapeHtml(c.category)} · ${escapeHtml(c.detail)}</small>
        </div>
      </div>`;
    }).join("");
  }

  function renderSecurityScan(data) {
    const badge = $("#security-risk-badge");
    const txt = $("#security-summary-text");
    const list = $("#security-findings-list");
    if (!data.ok) {
      if (badge) { badge.textContent = "Sem aparelho"; badge.className = "badge warning-status"; }
      if (txt) txt.textContent = data.summary || data.error || "Conecte um celular Android.";
      return;
    }
    if (badge) {
      const clean = (data.riskScore || 0) === 0;
      badge.textContent = clean ? "Seguro · Risco 0%" : `Risco ${data.riskScore}%`;
      badge.className = `badge ${clean ? "active-status" : "warning-status"}`;
    }
    if (txt) txt.textContent = data.summary || "";
    if (!list) return;
    list.replaceChildren();
    const items = data.findings || [];
    if (!items.length) {
      list.innerHTML = '<div class="empty-state">Nenhuma ameaça, permissão abusiva ou APK suspeito detectado!</div>';
      return;
    }
    for (const f of items) {
      const row = document.createElement("div"); row.className = "driver-row";
      const info = document.createElement("div"); info.className = "driver-row-info";
      const t = document.createElement("strong"); t.textContent = f.title;
      const d = document.createElement("small"); d.textContent = f.detail;
      info.append(t, d);
      const act = document.createElement("div"); act.className = "driver-row-actions";
      const sev = document.createElement("span");
      sev.className = `badge ${f.severity === "high" ? "debloat-critical" : (f.severity === "medium" ? "warning-status" : "")}`;
      sev.textContent = f.severity === "high" ? "Alto" : (f.severity === "medium" ? "Revisar" : "Info");
      act.append(sev);
      if (f.recommendedAction && f.recommendedAction !== "none") {
        const b = document.createElement("button");
        b.type = "button"; b.className = `button ${f.severity === "high" ? "primary" : "secondary"} compact`;
        b.textContent = f.actionLabel || "Limpar";
        b.addEventListener("click", () => send("security-fix-item", { fixAction: f.recommendedAction, target: f.target }));
        act.append(b);
      }
      row.append(info, act);
      list.append(row);
    }
  }

  function renderFinanceList(items) {
    const box = $("#finance-devices-list");
    if (!box) return;
    box.replaceChildren();
    if (!items.length) {
      box.innerHTML = '<div class="empty-state">Nenhuma venda parcelada registrada ainda. Preencha ao lado para testar o MDM real.</div>';
      return;
    }
    for (const r of items) {
      const row = document.createElement("div"); row.className = "driver-row";
      const info = document.createElement("div"); info.className = "driver-row-info";
      const t = document.createElement("strong"); t.textContent = `${r.customerName} · ${r.deviceModel}`;
      const d = document.createElement("small"); d.textContent = `Serial: ${r.serial} · Parcelas: ${r.paidInstallments}/${r.totalInstallments} · Venc.: ${r.nextDueDate || "—"} · ${r.deviceOwnerProvisioned ? "MDM Ativo" : "Aguardando MDM"}`;
      info.append(t, d);
      const act = document.createElement("div"); act.className = "driver-row-actions";
      const st = document.createElement("span");
      st.className = `badge ${r.status === "quitado" || r.status === "em_dia" ? "active-status" : "warning-status"}`;
      st.textContent = r.status === "bloqueado" ? "Bloqueado" : (r.status === "quitado" ? "Quitado" : (r.status === "atraso" ? "Atraso" : "Em dia"));
      const bLock = document.createElement("button"); bLock.type = "button"; bLock.className = "button danger-outline compact"; bLock.textContent = "Bloquear";
      bLock.addEventListener("click", () => send("finance-lock-real", { id: r.id }));
      const bUn = document.createElement("button"); bUn.type = "button"; bUn.className = "button secondary compact"; bUn.textContent = "Liberar";
      bUn.addEventListener("click", () => send("finance-unlock-real", { id: r.id }));
      const bPay = document.createElement("button"); bPay.type = "button"; bPay.className = "button ghost compact"; bPay.textContent = "Quitar";
      bPay.addEventListener("click", () => send("finance-payoff-release", { id: r.id }));
      const bDel = document.createElement("button"); bDel.type = "button"; bDel.className = "button ghost compact"; bDel.textContent = "×";
      bDel.addEventListener("click", () => send("finance-delete", { id: r.id }));
      act.append(st, bLock, bUn, bPay, bDel);
      row.append(info, act);
      box.append(row);
    }
  }

  let cachedDeviceDb = null;

  async function ensureDeviceDatabaseLoaded() {
    if (cachedDeviceDb) { renderDeviceDatabase(); return; }
    try {
      const resp = await fetch("device-database.json");
      const json = await resp.json();
      cachedDeviceDb = Array.isArray(json.entries) ? json.entries : [];
      renderDeviceDatabase();
    } catch {
      const box = $("#devdb-list");
      if (box) box.innerHTML = '<div class="empty-state">Não foi possível carregar device-database.json.</div>';
    }
  }

  function renderDeviceDatabase() {
    const list = $("#devdb-list");
    const badge = $("#devdb-count-badge");
    if (!list || !cachedDeviceDb) return;
    const q = ($("#devdb-search")?.value || "").trim().toLowerCase();
    const filtered = !q ? cachedDeviceDb : cachedDeviceDb.filter(e =>
      `${e.brand} ${e.family} ${e.versions} ${e.chipset} ${(e.modes || []).join(" ")} ${e.flashFlow}`.toLowerCase().includes(q)
    );
    if (badge) badge.textContent = `${filtered.length} famílias catalogadas`;
    list.replaceChildren();
    if (!filtered.length) {
      list.innerHTML = '<div class="empty-state">Nenhum aparelho encontrado para esse filtro.</div>';
      return;
    }
    for (const item of filtered) {
      const row = document.createElement("div"); row.className = "devdb-row";
      const info = document.createElement("div"); info.className = "devdb-info";
      const title = document.createElement("strong"); title.textContent = `${item.brand} — ${item.family}`;
      const meta = document.createElement("small"); meta.textContent = `${item.versions} · Chipset: ${item.chipset} · Fluxo: ${item.flashFlow}`;
      const chips = document.createElement("div"); chips.className = "mode-chips";
      for (const m of (item.modes || [])) {
        const sp = document.createElement("span"); sp.className = "mode-chip"; sp.textContent = m; chips.append(sp);
      }
      info.append(title, meta, chips);
      const act = document.createElement("div"); act.className = "driver-row-actions";
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "button secondary compact";
      btn.textContent = "Instalar Driver";
      btn.setAttribute("data-tip", `Baixa e instala diretamente o ${item.driverLabel} para ${item.brand} sem abrir navegador.`);
      btn.addEventListener("click", () => send("drivers-download", { id: item.driverId, autoInstall: true }));
      act.append(btn);
      row.append(info, act);
      list.append(row);
    }
  }

  function renderDriversStatus(data) {
    if ($("#drivers-dir-label") && data.driversDir) $("#drivers-dir-label").textContent = `Pasta local: ${data.driversDir}`;
    const catList = $("#drivers-catalog-list");
    if (catList) {
      catList.replaceChildren();
      for (const item of (data.catalog || [])) {
        const row = document.createElement("div"); row.className = "driver-row";
        const info = document.createElement("div"); info.className = "driver-row-info";
        const t = document.createElement("strong"); t.textContent = `${item.name}${item.downloaded ? " (Baixado)" : ""}`;
        const d = document.createElement("small"); d.textContent = `${item.brand} · ${item.description}`;
        info.append(t, d);
        const actions = document.createElement("div"); actions.className = "driver-row-actions";
        if (item.installMethod !== "winget") {
          const bDl = document.createElement("button");
          bDl.type = "button"; bDl.className = "button ghost compact"; bDl.textContent = "Só baixar";
          bDl.setAttribute("data-tip", `Salva ${item.fileName} em Downloads\\DroidDeck-Drivers sem instalar agora.`);
          bDl.addEventListener("click", () => send("drivers-download", { id: item.id, autoInstall: false }));
          actions.append(bDl);
        }
        const bInst = document.createElement("button");
        bInst.type = "button"; bInst.className = "button primary compact";
        bInst.textContent = item.installMethod === "winget" ? "Instalar Direto" : "Baixar e Instalar";
        bInst.setAttribute("data-tip", `Instala ${item.name} diretamente pelo DroidDeck, sem abrir navegador.`);
        bInst.addEventListener("click", () => send("drivers-download", { id: item.id, autoInstall: true }));
        actions.append(bInst);
        row.append(info, actions);
        catList.append(row);
      }
    }

    const dlList = $("#drivers-downloaded-list");
    if (dlList) {
      dlList.replaceChildren();
      const arr = data.downloaded || [];
      if (!arr.length) {
        dlList.innerHTML = '<div class="empty-state">Nenhum driver baixado ainda em Downloads\\DroidDeck-Drivers.</div>';
      } else {
        for (const d of arr) {
          const row = document.createElement("div"); row.className = "driver-row";
          const info = document.createElement("div"); info.className = "driver-row-info";
          const t = document.createElement("strong"); t.textContent = d.fileName;
          const m = document.createElement("small"); m.textContent = `${d.ext} · ${d.size} · ${d.modifiedAt}`;
          info.append(t, m);
          const actions = document.createElement("div"); actions.className = "driver-row-actions";
          const bInst = document.createElement("button");
          bInst.type = "button"; bInst.className = "button primary compact"; bInst.textContent = "Instalar";
          bInst.setAttribute("data-tip", `Instala diretamente ${d.fileName} no Windows.`);
          bInst.addEventListener("click", () => send("drivers-install-local", { fileName: d.fileName }));
          const bDel = document.createElement("button");
          bDel.type = "button"; bDel.className = "button ghost compact"; bDel.textContent = "Remover";
          bDel.addEventListener("click", () => send("drivers-delete", { fileName: d.fileName }));
          actions.append(bInst, bDel);
          row.append(info, actions);
          dlList.append(row);
        }
      }
    }

    const instList = $("#drivers-installed-list");
    if (instList) {
      instList.replaceChildren();
      const arr = data.installed || [];
      if (!arr.length) {
        instList.innerHTML = '<div class="empty-state">Nenhum driver USB de celular encontrado no repositório do Windows (pnputil).</div>';
      } else {
        for (const i of arr) {
          const row = document.createElement("div"); row.className = "driver-row";
          const info = document.createElement("div"); info.className = "driver-row-info";
          const t = document.createElement("strong"); t.textContent = `${i.provider || "Driver USB"} · ${i.original || i.published}`;
          const m = document.createElement("small"); m.textContent = `${i.cls || "USB"} · ${i.published} · ${i.version || "Instalado"}`;
          info.append(t, m);
          const b = document.createElement("span"); b.className = "badge active-status"; b.textContent = "Ativo";
          row.append(info, b);
          instList.append(row);
        }
      }
    }
  }

  function populateIpswModels(models, selectedId) {
    const sel = $("#ipsw-model-select");
    if (!sel || !Array.isArray(models) || !models.length) return;
    if (sel.options.length !== models.length) {
      sel.replaceChildren();
      for (const m of models) {
        const opt = document.createElement("option");
        opt.value = m.id;
        opt.textContent = `${m.name} (${m.id})`;
        sel.append(opt);
      }
    }
    if (selectedId) sel.value = selectedId;
  }

  function renderIpswCatalog(firmwares) {
    const list = $("#ipsw-firmware-list");
    if (!list) return;
    list.replaceChildren();
    if (!firmwares.length) {
      list.innerHTML = '<div class="empty-state">Nenhum firmware encontrado para este modelo.</div>';
      return;
    }
    for (const fw of firmwares) {
      const card = document.createElement("div"); card.className = "model-item";
      const info = document.createElement("div");
      const title = document.createElement("strong"); title.textContent = `iOS ${fw.version} (Build ${fw.buildId})`;
      const meta = document.createElement("small"); meta.textContent = `${fw.size} · ${fw.releaseDate || "Apple Oficial"}${fw.downloaded ? " · Já baixado no PC" : ""}`;
      const tags = document.createElement("div"); tags.className = "model-tags";
      const signTag = document.createElement("span");
      signTag.className = `badge ${fw.signed ? "active-status" : ""}`;
      signTag.textContent = fw.signed ? "Assinado (Apple)" : "Não assinado";
      tags.append(signTag);
      info.append(title, meta, tags);

      const actions = document.createElement("div"); actions.className = "ipsw-row-actions";
      const dlBtn = document.createElement("button"); dlBtn.type = "button"; dlBtn.className = "button secondary compact";
      dlBtn.textContent = fw.downloaded ? "Baixado" : "Baixar";
      dlBtn.disabled = !!fw.downloaded;
      dlBtn.addEventListener("click", () => send("ipsw-download", { url: fw.url }));

      const flashBtn = document.createElement("button"); flashBtn.type = "button"; flashBtn.className = "button primary compact";
      flashBtn.textContent = fw.downloaded ? "Atualizar" : "Baixar e Atualizar";
      flashBtn.disabled = !fw.signed;
      flashBtn.addEventListener("click", () => send("ipsw-download-flash", { url: fw.url, eraseData: false }));

      actions.append(dlBtn, flashBtn);
      card.append(info, actions);
      list.append(card);
    }
  }

  // === EVENTS ===
  $("#pro-mode-switch")?.addEventListener("click", () => applyUiMode(!state.proMode, true));
  $("#nav-toggle")?.addEventListener("click", () => setDrawerOpen(!document.body.classList.contains("nav-open")));
  $("#nav-close")?.addEventListener("click", () => setDrawerOpen(false));
  $("#nav-backdrop")?.addEventListener("click", () => setDrawerOpen(false));
  document.addEventListener("keydown", e => { if (e.key === "Escape" && document.body.classList.contains("nav-open")) setDrawerOpen(false); });

  const onboardingDialog = $("#onboarding-dialog");
  onboardingDialog?.addEventListener("cancel", () => {
    state.onboardingCompleted = true;
    send("set-onboarding-done", { completed: true });
  });

  document.addEventListener("click", event => {
    if (!(event.target instanceof Element)) return;
    const segTab = event.target.closest(".seg-tab");
    if (segTab) {
      const grp = segTab.closest(".segmented-tabs")?.dataset?.tabGroup;
      if (grp) selectSubTab(grp, segTab.dataset.subtab);
      return;
    }
    const flashBrand = event.target.closest("[data-flash-brand]");
    if (flashBrand) {
      const b = flashBrand.dataset.flashBrand;
      if (b === "apple") { selectSubTab("flash", "iphone"); return; }
      $$(".brand-tile").forEach(el => {
        const active = el.dataset.flashBrand === b;
        el.classList.toggle("active", active);
        el.setAttribute("aria-pressed", active ? "true" : "false");
      });
      const hints = {
        samsung: "Samsung selecionado: coloque em Download Mode e carregue BL, AP, CP e CSC (.tar / .tar.md5) via odin4.",
        xiaomi: "Xiaomi / Redmi / POCO selecionado: coloque em Modo Fastboot e selecione a imagem oficial (.img / pacote .zip fastboot).",
        motorola: "Motorola selecionado: coloque em Modo Fastboot (bootloader desbloqueado oficial) e selecione boot/radio/ROM (.img ou .zip).",
        generic: "Google Pixel / OnePlus / Outros selecionado: coloque em Modo Fastboot e selecione o pacote oficial (.zip fastboot update ou .img)."
      };
      if ($("#flash-brand-hint")) $("#flash-brand-hint").textContent = hints[b] || hints.generic;
      return;
    }
    const page = event.target.closest("[data-page]");
    if (page) {
      showPage(page.dataset.page);
      if (page.dataset.openSubtab) selectSubTab(page.dataset.page, page.dataset.openSubtab);
      return;
    }
    const folderBtn = event.target.closest("[data-folder]");
    if (folderBtn) { $("#remote-path").value = folderBtn.dataset.folder; send("list-files", { path: folderBtn.dataset.folder }); return; }
    const keyBtn = event.target.closest("[data-key]");
    if (keyBtn) { send("hardware-key", { keyCode: Number(keyBtn.dataset.key) }); return; }
    const button = event.target.closest("[data-action]");
    if (!button) return;

    switch (button.dataset.action) {
      case "open-tutorial": openOnboarding(true); break;
      case "onboarding-skip": finishOnboarding(false); break;
      case "onboarding-prev": if (state.onboardingStep > 1) { state.onboardingStep--; renderOnboardingStep(); } break;
      case "onboarding-next": if (state.onboardingStep < 3) { state.onboardingStep++; renderOnboardingStep(); } break;
      case "onboarding-finish": finishOnboarding(true); break;
      case "onboarding-try-task":
        if (state.connected && state.lastStatus?.platform === "ios") {
          finishOnboarding(true);
          showPage("flash");
          selectSubTab("flash", "iphone");
        } else if (state.connected) {
          send("mirror-embedded");
          $("#onb-task-feedback").textContent = "Espelhamento iniciado. Você já pode avançar ou concluir.";
        } else {
          send("refresh");
          $("#onb-task-feedback").textContent = "Verificando conexão USB…";
        }
        break;
      case "refresh": send("refresh"); break;
      case "reconnect": send("reconnect"); break;
      case "mirror-embedded": send("mirror-embedded"); break;
      case "mirror-popout": send("mirror-popout"); break;
      case "mirror-stop": send("mirror-stop"); break;
      case "mirror-record-toggle": send("mirror-record-toggle"); break;
      case "save-mirror-settings":
        send("save-mirror-settings", {
          embedded: true,
          maxSize: Number($("#mirror-max-size").value),
          bitRate: $("#mirror-bitrate").value,
          maxFps: Number($("#mirror-fps").value),
          keyboardMode: $("#mirror-keyboard-mode")?.value || "sdk",
          audio: $("#mirror-audio").checked,
          turnScreenOff: $("#mirror-screen-off").checked
        });
        break;
      case "toggle-phone-keyboard": send("toggle-phone-keyboard"); break;
      case "open-android-keyboard-settings": send("open-android-keyboard-settings"); break;
      case "apply-default-dns": send("apply-default-dns", { preset: $("#default-dns-select")?.value || "auto" }); break;
      case "mcp-test-handshake": send("mcp-test-handshake"); break;
      case "ios-pair": send("ios-pair"); break;
      case "ios-devmode": send("ios-devmode"); break;
      case "ios-ipsw-update": send("ios-ipsw-update"); break;
      case "ios-ipsw-restore": send("ios-ipsw-restore"); break;
      case "ios-enter-recovery": send("ios-enter-recovery"); break;
      case "ios-exit-recovery": send("ios-exit-recovery"); break;
      case "ios-backup": send("ios-backup"); break;
      case "ios-screenshot": send("ios-screenshot"); break;
      case "ios-reboot": send("ios-reboot"); break;
      case "ipsw-load-catalog": send("ipsw-load-catalog", { identifier: $("#ipsw-model-select")?.value || "" }); break;
      case "ipsw-cancel-download": send("ipsw-cancel-download"); break;
      case "store-apple-login": send("store-apple-login"); break;
      case "store-search": send("store-search", { query: $("#store-search-input")?.value || "" }); break;
      case "wifi-enable": send("wifi-enable"); break;
      case "wifi-connect": send("wifi-connect", { endpoint: $("#wifi-endpoint").value.trim() }); break;
      case "wifi-pair": send("wifi-pair", { endpoint: $("#wifi-pair-endpoint").value.trim(), code: $("#wifi-pair-code").value.trim() }); break;
      case "clipboard-to-phone": send("clipboard-to-phone", { text: $("#clipboard-input").value }); break;
      case "clipboard-from-phone": send("clipboard-from-phone"); break;
      case "set-brightness": send("set-brightness", { value: Number($("#brightness-slider").value) }); break;
      case "load-notifications": send("load-notifications"); break;
      case "load-packages": send("load-packages", { includeSystem: $("#apps-include-system").checked }); break;
      case "open-settings": send("open-settings"); break;
      case "open-wifi": send("open-wifi"); break;
      case "open-bluetooth": send("open-bluetooth"); break;
      case "install-apk": send("install-apk"); break;
      case "capture": send("capture"); break;
      case "logcat": selectSubTab("system", "mcp"); send("logcat"); break;
      case "reboot": send("reboot"); break;
      case "run-shell": send("run-shell", { command: $("#shell-command").value }); break;
      case "list-files": send("list-files", { path: $("#remote-path").value.trim() }); break;
      case "parent-folder": {
        const current = $("#remote-path").value.trim().replace(/\/$/, "");
        const parent = current.slice(0, Math.max(1, current.lastIndexOf("/"))) || "/";
        $("#remote-path").value = parent; send("list-files", { path: parent }); break;
      }
      case "pull-selected": {
        const items = $$(".file-check:checked").map(input => input.dataset.name);
        if (!items.length) { toast("Selecione um ou mais itens", true); break; }
        send("pull-selected", { path: state.currentPath, items }); break;
      }
      case "push-file": send("push-file", { path: $("#remote-path").value.trim() }); break;
      case "push-folder": send("push-folder", { path: $("#remote-path").value.trim() }); break;
      case "backup-now": send("backup-now"); break;
      case "cancel-backup": send("cancel-backup"); break;
      case "verify-backup": send("verify-backup"); break;
      case "choose-backup-folder": send("choose-backup-folder"); break;
      case "choose-cloud-folder": send("choose-cloud-folder"); break;
      case "save-backup-settings": send("save-backup-settings", { cloudFolder: $("#cloud-folder").value.trim(), rcloneRemote: $("#rclone-remote").value.trim(), backupToCloud: $("#backup-to-cloud").checked }); break;
      case "ai-refresh": send("ai-status"); break;
      case "ai-import-runtime": send("ai-import-runtime"); break;
      case "ai-auto-install-runtime": send("ai-auto-install-runtime"); break;
      case "ai-import-model": send("ai-import-model"); break;
      case "ai-delete-model": send("ai-delete-model", { fileName: $("#ai-model-select").value }); break;
      case "ai-download-custom": send("ai-download-model", { customUrl: $("#ai-custom-url").value.trim() }); break;
      case "ai-cancel-download": send("ai-cancel-download"); break;
      case "ai-start":
        send("ai-start", {
          model: $("#ai-model-select").value,
          devicePort: Number($("#ai-device-port").value) || 8081,
          localPort: Number($("#ai-local-port").value) || 11435,
          threads: Number($("#ai-threads").value) || 4,
          contextSize: Number($("#ai-ctx").value) || 2048,
          systemPrompt: $("#ai-system-prompt").value.trim()
        });
        break;
      case "ai-connect-bridge":
        send("ai-connect-bridge", { devicePort: Number($("#ai-device-port").value) || 8081, localPort: Number($("#ai-local-port").value) || 11435 });
        break;
      case "ai-stop": send("ai-stop"); break;
      case "ai-chat-send": sendChatMessage(); break;
      case "ai-chat-cancel": send("ai-chat-cancel"); break;
      case "ai-clear-chat":
        state.chatMessages = [];
        $("#chat-messages").innerHTML = '<div class="chat-welcome"><strong>Conversa limpa</strong><p>Envie uma mensagem para conversar com a IA no celular.</p></div>';
        break;
      case "harness-inspect": send("harness-inspect"); break;
      case "harness-awake-toggle": send("harness-awake-toggle"); break;
      case "harness-mdns": send("harness-mdns"); break;
      case "harness-open-app": send("harness-open-app", { app: $("#harness-open-input").value.trim() }); break;
      case "harness-tap-text": send("harness-tap-text", { query: $("#harness-tap-input").value.trim() }); break;
      case "harness-type": send("harness-type", { text: $("#harness-type-input").value }); break;
      case "harness-scroll": send("harness-scroll", { direction: button.dataset.dir || "down" }); break;
      case "harness-swipe": send("harness-swipe", { direction: button.dataset.dir || "up" }); break;
      case "harness-press": send("harness-press", { key: button.dataset.hkey || "enter" }); break;
      case "harness-agent-run":
        send("harness-agent-run", {
          goal: $("#harness-goal").value.trim(),
          endpoint: $("#harness-endpoint").value.trim(),
          apiKey: $("#harness-apikey").value.trim(),
          model: $("#harness-model").value.trim(),
          maxSteps: Number($("#harness-max-steps").value) || 10
        });
        break;
      case "harness-agent-stop": send("harness-agent-stop"); break;
      case "harness-clear-steps":
        $("#harness-steps").innerHTML = '<div class="chat-welcome"><strong>Passos limpos</strong><p>Digite um objetivo acima e clique em Executar tarefa.</p></div>';
        break;
      case "mcp-copy-snippet":
        send("mcp-copy-snippet", { kind: button.dataset.kind || "json" });
        break;
      case "health-check-now": send("health-check-now"); break;
      case "kernel-probe": send("kernel-probe"); break;
      case "kernel-reboot-bootloader": send("kernel-reboot-bootloader"); break;
      case "kernel-reboot-recovery": send("kernel-reboot-recovery"); break;
      case "kernel-fastboot-reboot": send("kernel-fastboot-reboot"); break;
      case "kernel-get-unlock-data": send("kernel-get-unlock-data"); break;
      case "kernel-unlock-bootloader": send("kernel-unlock-bootloader", { oemKey: $("#kernel-oem-key")?.value?.trim() || "" }); break;
      case "kernel-lock-bootloader": send("kernel-lock-bootloader"); break;
      case "kernel-boot-temp": send("kernel-boot-temp"); break;
      case "kernel-flash-img":
        send("kernel-flash-img", {
          partition: $("#kernel-partition-select")?.value || "boot",
          allSlots: !!$("#kernel-all-slots")?.checked,
          disableVerity: !!$("#kernel-disable-verity")?.checked
        });
        break;
      case "kernel-sideload-zip": send("kernel-sideload-zip"); break;
      case "kernel-pull-patched": send("kernel-pull-patched"); break;
      case "kernel-set-slot": send("kernel-set-slot", { slot: button.dataset.slot || "a" }); break;
      case "kernel-open-url": send("kernel-open-url", { target: button.dataset.target || "aosp" }); break;
      case "emu-list": send("emu-list"); break;
      case "emu-start": send("emu-start", { avd: $("#emu-avd-select")?.value || "Small_Phone", liteMode: !!$("#emu-lite-check")?.checked }); break;
      case "emu-stop": send("emu-stop"); break;
      case "odin-status": send("odin-status"); break;
      case "odin-reboot-download": send("odin-reboot-download"); break;
      case "odin-pick-slot": send("odin-pick-slot", { slot: button.dataset.slot || "AP" }); break;
      case "odin-scan-folder": send("odin-scan-folder"); break;
      case "odin-switch-csc": send("odin-switch-csc", { mode: button.dataset.mode || "home_csc" }); break;
      case "device-health-scan": send("device-health-scan"); break;
      case "device-health-export": send("device-health-export", { format: button.dataset.format || "html" }); break;
      case "ports-refresh": send("ports-refresh", { includeFastboot: button.dataset.fastboot === "true" }); break;
      case "update-check": send("update-check", { manual: true }); break;
      case "update-download": send("update-download"); break;
      case "update-install": send("update-install"); break;
      case "save-update-settings":
        send("save-update-settings", {
          autoCheckUpdates: !!$("#auto-check-updates")?.checked,
          updateFeedUrl: $("#update-feed-url")?.value?.trim() || ""
        });
        break;
      case "save-account-settings":
        send("save-account-settings", {
          userDisplayName: $("#acc-display-name")?.value?.trim() || "",
          userEmail: $("#acc-email")?.value?.trim() || "",
          workshopName: $("#acc-workshop")?.value?.trim() || "",
          googleAccountLabel: $("#acc-google-label")?.value?.trim() || "",
          gitHubAccount: $("#acc-github-repo")?.value?.trim() || "",
          tooltipsEnabled: !!$("#tooltips-enabled-toggle")?.checked,
          confirmDestructive: !!$("#confirm-destructive-toggle")?.checked,
          uiDensity: $("#ui-density-select")?.value || "default"
        });
        break;
      case "apply-usage-preset":
        send("apply-usage-preset", { preset: button.dataset.usagePreset || "beginner" });
        break;
      case "export-app-settings": send("export-app-settings"); break;
      case "import-app-settings": send("import-app-settings"); break;
      case "reset-app-settings": send("reset-app-settings"); break;
      case "drivers-status": send("drivers-status"); ensureDeviceDatabaseLoaded(); break;
      case "drivers-cancel": send("drivers-cancel"); break;
      case "drivers-import": send("drivers-import"); break;
      case "drivers-open-folder": send("drivers-open-folder"); break;
      case "security-scan-android": send("security-scan-android"); break;
      case "security-quick-clean": send("security-quick-clean"); break;
      case "security-scan-pc": send("security-scan-pc"); break;
      case "bench-test-run": send("bench-test-run"); break;
      case "bench-test-vibrate": send("bench-test-vibrate"); break;
      case "bench-test-export": send("bench-test-export"); break;
      case "finance-list": send("finance-list"); break;
      case "finance-check-mdm": send("finance-check-mdm"); break;
      case "finance-provision-mdm": send("finance-provision-mdm", { id: "" }); break;
      case "finance-lock-real": send("finance-lock-real", { id: "" }); break;
      case "finance-unlock-real": send("finance-unlock-real", { id: "" }); break;
      case "finance-payoff-release": send("finance-payoff-release", { id: "" }); break;
      case "finance-save":
        send("finance-save", {
          customerName: $("#fin-customer")?.value?.trim() || "",
          storeName: $("#fin-store")?.value?.trim() || "",
          supportContact: $("#fin-contact")?.value?.trim() || "",
          totalInstallments: Number($("#fin-installments")?.value) || 10,
          nextDueDate: $("#fin-due")?.value?.trim() || ""
        });
        if ($("#fin-customer")) $("#fin-customer").value = "";
        break;
      case "odin-reset-slots":
        for (const s of ["bl", "ap", "cp", "csc", "userdata"]) {
          if ($(`#odin-path-${s}`)) $(`#odin-path-${s}`).value = "";
          if ($(`#odin-chk-${s}`)) $(`#odin-chk-${s}`).checked = false;
        }
        $("#odin-csc-banner")?.classList.add("hidden");
        if ($("#odin-result-box")) { $("#odin-result-box").textContent = "IDLE"; $("#odin-result-box").dataset.state = "idle"; }
        if ($("#odin-progress-bar")) $("#odin-progress-bar").style.width = "0%";
        break;
      case "odin-start":
        send("odin-start", {
          bl: $("#odin-chk-bl")?.checked ? $("#odin-path-bl")?.value || "" : "",
          ap: $("#odin-chk-ap")?.checked ? $("#odin-path-ap")?.value || "" : "",
          cp: $("#odin-chk-cp")?.checked ? $("#odin-path-cp")?.value || "" : "",
          csc: $("#odin-chk-csc")?.checked ? $("#odin-path-csc")?.value || "" : "",
          userdata: $("#odin-chk-userdata")?.checked ? $("#odin-path-userdata")?.value || "" : "",
          autoReboot: !!$("#odin-auto-reboot")?.checked,
          fResetTime: !!$("#odin-f-reset")?.checked
        });
        break;
    }
  });

  $("#device-selector")?.addEventListener("change", e => { if (e.currentTarget.value) send("select-device", { serial: e.currentTarget.value }); });
  $("#auto-phone-keyboard")?.addEventListener("change", e => send("set-auto-keyboard", { enabled: e.currentTarget.checked }));
  $("#persistent-watchdog")?.addEventListener("change", e => send("set-persistent-watchdog", { enabled: e.currentTarget.checked }));
  $("#lite-performance-mode")?.addEventListener("change", e => {
    document.documentElement.classList.toggle("lite-mode", e.currentTarget.checked);
    send("set-lite-mode", { enabled: e.currentTarget.checked });
  });
  $("#auto-check-updates")?.addEventListener("change", () => {
    send("save-update-settings", {
      autoCheckUpdates: !!$("#auto-check-updates")?.checked,
      updateFeedUrl: $("#update-feed-url")?.value?.trim() || ""
    });
  });
  $("#guided-coach-enabled")?.addEventListener("change", e => {
    window.DroidDeckCoach?.setEnabled?.(e.currentTarget.checked);
    send("set-guided-coach", { enabled: e.currentTarget.checked });
  });
  $("#tooltips-enabled-toggle")?.addEventListener("change", e => {
    window.DroidDeckTooltips?.setEnabled?.(e.currentTarget.checked);
  });
  $("#ui-density-select")?.addEventListener("change", e => {
    document.documentElement.classList.toggle("density-compact", e.currentTarget.value === "compact");
  });
  $("#devdb-search")?.addEventListener("input", renderDeviceDatabase);
  const sparkSamples = [];
  function recordSparkSample(battRaw, tempRaw) {
    const b = parseInt(String(battRaw || ""), 10);
    const tMatch = String(tempRaw || "").replace(",", ".").match(/(\d+(?:\.\d+)?)/);
    const t = tMatch ? parseFloat(tMatch[1]) : null;
    if (!Number.isFinite(b) && t === null) return;
    sparkSamples.push({ b: Number.isFinite(b) ? Math.max(0, Math.min(100, b)) : null, t });
    if (sparkSamples.length > 24) sparkSamples.shift();

    const battLine = $("#spark-batt-line");
    const tempLine = $("#spark-temp-line");
    const meta = $("#health-spark-meta");
    if (!battLine || !tempLine) return;
    const count = sparkSamples.length;
    const stepX = count > 1 ? 404 / (count - 1) : 0;
    const bPts = [], tPts = [];
    sparkSamples.forEach((s, i) => {
      const x = Math.round(8 + i * stepX);
      if (s.b !== null) bPts.push(`${x},${Math.round(62 - (s.b / 100) * 54)}`);
      if (s.t !== null) {
        const normT = Math.max(0, Math.min(1, (s.t - 15) / 40));
        tPts.push(`${x},${Math.round(62 - normT * 54)}`);
      }
    });
    battLine.setAttribute("points", bPts.join(" "));
    tempLine.setAttribute("points", tPts.join(" "));
    const last = sparkSamples[count - 1];
    if (meta) {
      meta.textContent = `${count} leitura(s) · Bateria (azul): ${last.b ?? "—"}% · Temp (laranja): ${last.t != null ? last.t.toFixed(1) + " °C" : "—"}`;
    }
  }

  $("#app-search")?.addEventListener("input", renderPackages);
  $("#apps-safe-only")?.addEventListener("change", () => {
    if ($("#apps-safe-only").checked && state.connected && !$("#apps-include-system").checked) {
      $("#apps-include-system").checked = true;
      send("load-packages", { includeSystem: true });
    } else {
      renderPackages();
    }
  });
  $("#harness-node-filter")?.addEventListener("input", renderHarnessNodes);
  $("#apps-include-system")?.addEventListener("change", () => send("load-packages", { includeSystem: $("#apps-include-system").checked }));
  $("#select-all-files")?.addEventListener("change", e => $$(".file-check").forEach(i => { i.checked = e.target.checked; }));
  ["backup-daily", "auto-reconnect", "auto-mirror", "start-with-windows", "keep-awake"].forEach(id => {
    $("#" + id)?.addEventListener("change", () => send("save-general-settings", {
      backUpSharedStorage: $("#backup-daily").checked,
      autoReconnect: $("#auto-reconnect").checked,
      autoMirror: $("#auto-mirror").checked,
      startWithWindows: $("#start-with-windows").checked,
      keepPcAwake: $("#keep-awake").checked
    }));
  });
  $("#remote-path")?.addEventListener("keydown", e => { if (e.key === "Enter" && !e.isComposing) send("list-files", { path: e.currentTarget.value.trim() }); });
  $("#shell-command")?.addEventListener("keydown", e => { if ((e.ctrlKey || e.metaKey) && e.key === "Enter" && !e.isComposing) send("run-shell", { command: e.currentTarget.value }); });
  $("#ai-chat-input")?.addEventListener("keydown", e => {
    if (e.key === "Enter" && !e.shiftKey && !e.isComposing) {
      e.preventDefault();
      sendChatMessage();
    }
  });

  if (window.chrome?.webview) window.chrome.webview.addEventListener("message", event => receive(event.data));
  if (document.readyState === "loading") {
    window.addEventListener("DOMContentLoaded", () => { send("ui-ready"); });
  } else {
    send("ui-ready");
  }
})();
