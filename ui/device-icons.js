// DroidDeck 2.5 — Individual Stylized Launch-Model Device Icons & Wallpapers
// Detects exact hardware IDs (Android ro.product.model + Apple ProductType)
// and renders a cohesive stylized device icon with each model's signature launch wallpaper.
(() => {
  const CATALOG = [
    // === APPLE iPHONE (Launch Models + Dynamic Island / Notch) ===
    {
      match: /iPhone18,[12]/i,
      brand: "Apple", family: "iPhone 17 Pro", year: 2025, platform: "iOS",
      cutout: "island", frame: "#8d8a84", frameEdge: "#5e5b56", radius: 28,
      wp: ["#171b24", "#2c3d59", "#c8a173", "#f0d7b8"], style: "titanium-orb",
      badgeBg: ["#324563", "#182233"]
    },
    {
      match: /iPhone18,[34]/i,
      brand: "Apple", family: "iPhone 17", year: 2025, platform: "iOS",
      cutout: "island", frame: "#b9c7db", frameEdge: "#7c8da6", radius: 28,
      wp: ["#dce8f8", "#6d9be8", "#2d5bc4", "#1b3378"], style: "silk-ribbon",
      badgeBg: ["#4c86e8", "#1d45a3"]
    },
    {
      match: /iPhone17,[12]/i,
      brand: "Apple", family: "iPhone 16 Pro", year: 2024, platform: "iOS",
      cutout: "island", frame: "#c5b097", frameEdge: "#8a755c", radius: 28,
      wp: ["#141315", "#4c3626", "#c69463", "#f5dec1"], style: "desert-orb",
      badgeBg: ["#b88454", "#5c3d24"]
    },
    {
      match: /iPhone17,[345]/i,
      brand: "Apple", family: "iPhone 16", year: 2024, platform: "iOS",
      cutout: "island", frame: "#8ea6e8", frameEdge: "#566db2", radius: 28,
      wp: ["#172969", "#2c5be0", "#6da7ff", "#dcecff"], style: "botanical-wave",
      badgeBg: ["#3b6cf0", "#1b3896"]
    },
    {
      match: /iPhone16,[12]/i,
      brand: "Apple", family: "iPhone 15 Pro", year: 2023, platform: "iOS",
      cutout: "island", frame: "#b4b0a8", frameEdge: "#7d7972", radius: 28,
      wp: ["#12141a", "#263348", "#8f9299", "#d5cdc0"], style: "titanium-sand",
      badgeBg: ["#4b5563", "#1f2937"]
    },
    {
      match: /iPhone15,[45]/i,
      brand: "Apple", family: "iPhone 15", year: 2023, platform: "iOS",
      cutout: "island", frame: "#c9d4e3", frameEdge: "#8e9caf", radius: 28,
      wp: ["#eaf2fc", "#a8c7f0", "#7ba6e8", "#f3d9e6"], style: "pastel-ribbon",
      badgeBg: ["#6ca0e8", "#3a6bb8"]
    },
    {
      match: /iPhone15,[23]/i,
      brand: "Apple", family: "iPhone 14 Pro", year: 2022, platform: "iOS",
      cutout: "island", frame: "#6d6478", frameEdge: "#443d4d", radius: 28,
      wp: ["#14111f", "#3e2e66", "#7a63b8", "#c8b8f0"], style: "deep-arc",
      badgeBg: ["#6952a3", "#2b1f4d"]
    },
    {
      match: /iPhone14,[78]/i,
      brand: "Apple", family: "iPhone 14", year: 2022, platform: "iOS",
      cutout: "notch", frame: "#9db4cc", frameEdge: "#687f96", radius: 27,
      wp: ["#edf4fc", "#7db1ea", "#3168c9", "#9b6fd6"], style: "silk-ribbon",
      badgeBg: ["#4882d9", "#244b96"]
    },
    {
      match: /iPhone14,[2345]/i,
      brand: "Apple", family: "iPhone 13", year: 2021, platform: "iOS",
      cutout: "notch", frame: "#a8bfd6", frameEdge: "#6e869e", radius: 27,
      wp: ["#101d3b", "#2454a8", "#f08fb3", "#ffe1ec"], style: "layered-ribbon",
      badgeBg: ["#2d63bf", "#16336e"]
    },
    {
      match: /iPhone13,[1234]/i,
      brand: "Apple", family: "iPhone 12", year: 2020, platform: "iOS",
      cutout: "notch", frame: "#6b85a8", frameEdge: "#405573", radius: 26,
      wp: ["#0f1c36", "#1d4f9c", "#50a5e6", "#f2b880"], style: "desert-orb",
      badgeBg: ["#2563c2", "#14356e"]
    },
    {
      match: /iPhone12,[135]|iPhone11,|iPhone10,|iPhone14,6|iPhone12,8/i,
      brand: "Apple", family: "iPhone", year: 2019, platform: "iOS",
      cutout: "notch", frame: "#c5c7cc", frameEdge: "#8a8d94", radius: 26,
      wp: ["#eef2f7", "#7ab8e8", "#3574c4", "#f2a679"], style: "pastel-ribbon",
      badgeBg: ["#3c7fd1", "#1d4a8a"]
    },

    // === SAMSUNG GALAXY S / Z / A SERIES ===
    {
      match: /SM-S938|S25\s*Ultra/i,
      brand: "Samsung", family: "Galaxy S25 Ultra", year: 2025, platform: "Android",
      cutout: "punch", frame: "#b8c0cc", frameEdge: "#7c8594", radius: 14,
      wp: ["#0e1729", "#1d458a", "#5f98eb", "#d8e9ff"], style: "prism-s",
      badgeBg: ["#2b67c7", "#112b5e"]
    },
    {
      match: /SM-S93[16]|S25/i,
      brand: "Samsung", family: "Galaxy S25", year: 2025, platform: "Android",
      cutout: "punch", frame: "#aebfd6", frameEdge: "#7588a3", radius: 24,
      wp: ["#dce9fa", "#6c9ee8", "#2255b8", "#13295e"], style: "prism-s",
      badgeBg: ["#3975d6", "#18397d"]
    },
    {
      match: /SM-S928|S24\s*Ultra/i,
      brand: "Samsung", family: "Galaxy S24 Ultra", year: 2024, platform: "Android",
      cutout: "punch", frame: "#bcb7ad", frameEdge: "#837e75", radius: 10,
      wp: ["#f2efe9", "#c9bfa8", "#7d776c", "#3b3a38"], style: "crystal-facet",
      badgeBg: ["#8a8376", "#45413b"]
    },
    {
      match: /SM-S92[16]|S24/i,
      brand: "Samsung", family: "Galaxy S24", year: 2024, platform: "Android",
      cutout: "punch", frame: "#c5cbd4", frameEdge: "#8c939e", radius: 24,
      wp: ["#eef1f6", "#b9c4d9", "#6f80a6", "#313c57"], style: "crystal-facet",
      badgeBg: ["#64779e", "#2d3852"]
    },
    {
      match: /SM-S918|S23\s*Ultra/i,
      brand: "Samsung", family: "Galaxy S23 Ultra", year: 2023, platform: "Android",
      cutout: "punch", frame: "#8d968c", frameEdge: "#5c665b", radius: 10,
      wp: ["#151b18", "#354d42", "#88a894", "#dbe6dc"], style: "desert-orb",
      badgeBg: ["#4c6b5a", "#1e3026"]
    },
    {
      match: /SM-S91[16]|S23/i,
      brand: "Samsung", family: "Galaxy S23", year: 2023, platform: "Android",
      cutout: "punch", frame: "#d8d4c8", frameEdge: "#9c988c", radius: 24,
      wp: ["#f5f2ea", "#d5ccb8", "#8f9e93", "#495750"], style: "desert-orb",
      badgeBg: ["#6e7f74", "#36423a"]
    },
    {
      match: /SM-S90[168]|S22/i,
      brand: "Samsung", family: "Galaxy S22", year: 2022, platform: "Android",
      cutout: "punch", frame: "#8f6c72", frameEdge: "#5e4348", radius: 20,
      wp: ["#1c1519", "#663645", "#c47c8e", "#f0d5dc"], style: "crystal-facet",
      badgeBg: ["#8a475a", "#451e29"]
    },
    {
      match: /SM-G99[0168]|S21/i,
      brand: "Samsung", family: "Galaxy S21", year: 2021, platform: "Android",
      cutout: "punch", frame: "#b3a8c7", frameEdge: "#7c7291", radius: 24,
      wp: ["#f4eef8", "#b99ce0", "#7c65b8", "#e8b4c4"], style: "silk-ribbon",
      badgeBg: ["#7e67ba", "#443475"]
    },
    {
      match: /SM-G98[01568]|SM-G78[01]|S20/i,
      brand: "Samsung", family: "Galaxy S20", year: 2020, platform: "Android",
      cutout: "punch", frame: "#c2cad4", frameEdge: "#848d99", radius: 24,
      wp: ["#eef5fc", "#9ec8f2", "#d8b4e8", "#f7d4e2"], style: "s20-petal",
      badgeBg: ["#4c95e8", "#1d5db8"]
    },
    {
      match: /SM-F9|Fold/i,
      brand: "Samsung", family: "Galaxy Z Fold", year: 2024, platform: "Android",
      cutout: "punch", frame: "#8e96a3", frameEdge: "#575f6b", radius: 18,
      wp: ["#121826", "#274b8c", "#6ea8f0", "#d4e6ff"], style: "butterfly-fold",
      badgeBg: ["#3268c2", "#173061"]
    },
    {
      match: /SM-F7|Flip/i,
      brand: "Samsung", family: "Galaxy Z Flip", year: 2024, platform: "Android",
      cutout: "punch", frame: "#b5c9de", frameEdge: "#7a91a8", radius: 22,
      wp: ["#eef5fc", "#89b7e8", "#5080d4", "#d9e7fa"], style: "butterfly-fold",
      badgeBg: ["#5287d9", "#24498a"]
    },
    {
      match: /SM-A|Galaxy\s*A/i,
      brand: "Samsung", family: "Galaxy A", year: 2024, platform: "Android",
      cutout: "punch", frame: "#b6c5d4", frameEdge: "#7c8d9e", radius: 24,
      wp: ["#eaf4fc", "#7ec4eb", "#2c7ed4", "#174380"], style: "pastel-ribbon",
      badgeBg: ["#2f88db", "#165094"]
    },

    // === GOOGLE PIXEL ===
    {
      match: /Pixel\s*9/i,
      brand: "Google", family: "Pixel 9", year: 2024, platform: "Android",
      cutout: "punch", frame: "#c8ccc4", frameEdge: "#8c9188", radius: 28,
      wp: ["#f2f4ef", "#c2d4be", "#7ea37d", "#39523b"], style: "botanical-wave",
      badgeBg: ["#5d8760", "#2f4a31"]
    },
    {
      match: /Pixel/i,
      brand: "Google", family: "Google Pixel", year: 2023, platform: "Android",
      cutout: "punch", frame: "#b8c7d4", frameEdge: "#7e8f9e", radius: 28,
      wp: ["#edf3f8", "#9ec4e8", "#4f8cd6", "#274b80"], style: "botanical-wave",
      badgeBg: ["#4a86cf", "#234a7d"]
    },

    // === MOTOROLA (must precede Xiaomi numeric pattern so XT24xx/XT25xx match Motorola) ===
    {
      match: /motorola|moto|edge|razr|XT\d{4}/i,
      brand: "Motorola", family: "Motorola", year: 2024, platform: "Android",
      cutout: "punch", frame: "#8d99b0", frameEdge: "#566278", radius: 24,
      wp: ["#151b2e", "#2d4c9c", "#6c8ce8", "#c2d6ff"], style: "silk-ribbon",
      badgeBg: ["#3660c4", "#1b3373"]
    },

    // === XIAOMI / REDMI / POCO ===
    {
      match: /Xiaomi|Redmi|POCO|\b(23|24|25)\d{2}[A-Z0-9]{4,}/i,
      brand: "Xiaomi", family: "Xiaomi", year: 2024, platform: "Android",
      cutout: "punch", frame: "#c9c4bc", frameEdge: "#8c877f", radius: 24,
      wp: ["#f5f1eb", "#f0b478", "#d97538", "#3d2922"], style: "desert-orb",
      badgeBg: ["#e07834", "#9c4314"]
    },

    // === ONEPLUS ===
    {
      match: /OnePlus|CPH2|LE21|NE22/i,
      brand: "OnePlus", family: "OnePlus", year: 2024, platform: "Android",
      cutout: "punch", frame: "#8c9c92", frameEdge: "#58665d", radius: 24,
      wp: ["#111c17", "#235c46", "#58b08a", "#d2f0e2"], style: "layered-ribbon",
      badgeBg: ["#29805d", "#144230"]
    },

    // === NOTHING ===
    {
      match: /Nothing|A063|A065|A142/i,
      brand: "Nothing", family: "Nothing Phone", year: 2024, platform: "Android",
      cutout: "punch", frame: "#d2d2d6", frameEdge: "#94949c", radius: 26,
      wp: ["#f4f4f6", "#d4d4d8", "#71717a", "#18181b"], style: "nothing-dots",
      badgeBg: ["#3f3f46", "#18181b"]
    }
  ];

  const DEFAULT_PROFILE = {
    brand: "Android", family: "Smartphone Android", year: null, platform: "Android",
    cutout: "punch", frame: "#c2c5cc", frameEdge: "#858991", radius: 24,
    wp: ["#eef3f8", "#c5d8eb", "#82a8d1", "#dce8f5"], style: "s20-petal",
    badgeBg: ["#389bff", "#0066db"]
  };

  function resolveDeviceProfile(data) {
    if (!data || !data.connected) return null;
    const rawId = String(data.modelId || data.model || "").trim();
    const display = String(data.displayName || "").trim();
    const manufacturer = String(data.manufacturer || "").trim();
    const haystack = `${rawId} ${display} ${manufacturer}`;

    const isIos = String(data.platform || "").toLowerCase() === "ios" || /iPhone|iPad/i.test(haystack);
    const iosMode = String(data.iosMode || "Normal");

    let matched = CATALOG.find(entry => entry.match.test(haystack));
    if (!matched) {
      matched = isIos
        ? CATALOG.find(entry => entry.family === "iPhone") || DEFAULT_PROFILE
        : DEFAULT_PROFILE;
    }

    const label = display || matched.family || "Dispositivo";
    const idBadge = rawId || (isIos ? "iOS" : "Android");
    const osBadge = isIos
      ? (iosMode === "Normal" ? (data.iosVersion ? `iOS ${data.iosVersion}` : "iOS") : (iosMode === "Recovery" ? "Modo Recovery (iTunes)" : "Modo DFU"))
      : (data.android ? `Android ${data.android}` : "Android");

    return {
      ...matched,
      isIos,
      iosMode,
      label,
      idBadge,
      osBadge
    };
  }

  function renderWallpaperSvg(profile, w, h) {
    const [c0, c1, c2, c3] = profile.wp;
    if (profile.isIos && profile.iosMode === "Recovery") {
      return `
        <rect x="0" y="0" width="${w}" height="${h}" fill="#141416"/>
        <rect x="${w * 0.28}" y="${h * 0.34}" width="${w * 0.44}" height="${h * 0.14}" rx="6" fill="none" stroke="#e4e4e7" stroke-width="2.5"/>
        <line x1="${w * 0.22}" y1="${h * 0.49}" x2="${w * 0.78}" y2="${h * 0.49}" stroke="#e4e4e7" stroke-width="2.5" stroke-linecap="round"/>
        <path d="M ${w * 0.5} ${h * 0.67} L ${w * 0.5} ${h * 0.55}" stroke="#3b82f6" stroke-width="2.6" stroke-linecap="round"/>
        <path d="M ${w * 0.44} ${h * 0.59} L ${w * 0.5} ${h * 0.53} L ${w * 0.56} ${h * 0.59}" fill="none" stroke="#3b82f6" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"/>
        <rect x="${w * 0.46}" y="${h * 0.67}" width="${w * 0.08}" height="14" rx="2.5" fill="#e4e4e7"/>
        <text x="${w / 2}" y="${h * 0.80}" text-anchor="middle" fill="#a1a1aa" font-family="Segoe UI, sans-serif" font-size="9.5" font-weight="500">Modo Recovery</text>
      `;
    }

    if (profile.isIos && profile.iosMode === "DFU") {
      return `
        <rect x="0" y="0" width="${w}" height="${h}" fill="#0c0c0e"/>
        <circle cx="${w / 2}" cy="${h * 0.46}" r="22" fill="none" stroke="#3f3f46" stroke-width="2" stroke-dasharray="4 4"/>
        <text x="${w / 2}" y="${h * 0.48}" text-anchor="middle" fill="#e4e4e7" font-family="Consolas, monospace" font-size="11" font-weight="600">DFU</text>
        <text x="${w / 2}" y="${h * 0.76}" text-anchor="middle" fill="#71717a" font-family="Segoe UI, sans-serif" font-size="9">Aguardando IPSW</text>
      `;
    }

    switch (profile.style) {
      case "s20-petal":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <ellipse cx="${w * 0.30}" cy="${h * 0.42}" rx="${w * 0.52}" ry="${h * 0.28}" transform="rotate(-18 ${w * 0.30} ${h * 0.42})" fill="${c1}" opacity="0.72"/>
          <ellipse cx="${w * 0.76}" cy="${h * 0.56}" rx="${w * 0.48}" ry="${h * 0.29}" transform="rotate(22 ${w * 0.76} ${h * 0.56})" fill="${c2}" opacity="0.65"/>
          <ellipse cx="${w * 0.52}" cy="${h * 0.74}" rx="${w * 0.50}" ry="${h * 0.24}" transform="rotate(-12 ${w * 0.52} ${h * 0.74})" fill="${c3}" opacity="0.72"/>
          <path d="M -10 ${h * 0.55} C ${w * 0.28} ${h * 0.30}, ${w * 0.72} ${h * 0.65}, ${w + 10} ${h * 0.38}" fill="none" stroke="#ffffff" stroke-width="1.6" opacity="0.55"/>
        `;
      case "desert-orb":
      case "titanium-orb":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <circle cx="${w * 0.52}" cy="${h * 0.50}" r="${w * 0.46}" fill="url(#wp-orb)"/>
          <circle cx="${w * 0.46}" cy="${h * 0.44}" r="${w * 0.34}" fill="none" stroke="${c3}" stroke-width="1.5" opacity="0.45"/>
          <path d="M ${w * 0.14} ${h * 0.64} Q ${w * 0.52} ${h * 0.46} ${w * 0.88} ${h * 0.34}" fill="none" stroke="${c3}" stroke-width="2" opacity="0.4"/>
        `;
      case "titanium-sand":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <path d="M -8 ${h * 0.78} C ${w * 0.25} ${h * 0.52}, ${w * 0.35} ${h * 0.26}, ${w + 8} ${h * 0.20} L ${w + 8} ${h * 0.48} C ${w * 0.62} ${h * 0.54}, ${w * 0.42} ${h * 0.80}, -8 ${h * 0.96} Z" fill="${c2}" opacity="0.62"/>
          <path d="M -8 ${h * 0.84} C ${w * 0.30} ${h * 0.56}, ${w * 0.44} ${h * 0.36}, ${w + 8} ${h * 0.28}" fill="none" stroke="${c3}" stroke-width="3" opacity="0.65"/>
        `;
      case "crystal-facet":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <polygon points="${w * 0.50},${h * 0.22} ${w * 0.84},${h * 0.46} ${w * 0.56},${h * 0.78} ${w * 0.16},${h * 0.54}" fill="${c1}" opacity="0.78"/>
          <polygon points="${w * 0.50},${h * 0.22} ${w * 0.84},${h * 0.46} ${w * 0.50},${h * 0.52}" fill="${c0}" opacity="0.58"/>
          <polygon points="${w * 0.50},${h * 0.52} ${w * 0.84},${h * 0.46} ${w * 0.56},${h * 0.78}" fill="${c2}" opacity="0.72"/>
          <polygon points="${w * 0.16},${h * 0.54} ${w * 0.50},${h * 0.52} ${w * 0.56},${h * 0.78}" fill="${c3}" opacity="0.45"/>
        `;
      case "prism-s":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <path d="M ${w * 0.78} ${h * 0.24} C ${w * 0.22} ${h * 0.22}, ${w * 0.20} ${h * 0.48}, ${w * 0.52} ${h * 0.52} C ${w * 0.84} ${h * 0.56}, ${w * 0.80} ${h * 0.80}, ${w * 0.24} ${h * 0.78}" fill="none" stroke="${c2}" stroke-width="24" stroke-linecap="round" opacity="0.72"/>
          <path d="M ${w * 0.78} ${h * 0.24} C ${w * 0.22} ${h * 0.22}, ${w * 0.20} ${h * 0.48}, ${w * 0.52} ${h * 0.52} C ${w * 0.84} ${h * 0.56}, ${w * 0.80} ${h * 0.80}, ${w * 0.24} ${h * 0.78}" fill="none" stroke="${c3}" stroke-width="6" stroke-linecap="round" opacity="0.75"/>
        `;
      case "butterfly-fold":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <path d="M ${w * 0.50} ${h * 0.50} C ${w * 0.10} ${h * 0.22}, ${w * 0.04} ${h * 0.62}, ${w * 0.50} ${h * 0.56} C ${w * 0.96} ${h * 0.62}, ${w * 0.90} ${h * 0.22}, ${w * 0.50} ${h * 0.50} Z" fill="${c2}" opacity="0.82"/>
          <path d="M ${w * 0.50} ${h * 0.52} C ${w * 0.16} ${h * 0.58}, ${w * 0.18} ${h * 0.82}, ${w * 0.50} ${h * 0.66} C ${w * 0.82} ${h * 0.82}, ${w * 0.84} ${h * 0.58}, ${w * 0.50} ${h * 0.52} Z" fill="${c3}" opacity="0.62"/>
          <line x1="${w * 0.50}" y1="0" x2="${w * 0.50}" y2="${h}" stroke="#ffffff" stroke-width="0.9" opacity="0.22"/>
        `;
      case "deep-arc":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <circle cx="${w * 0.50}" cy="${h * 0.50}" r="${w * 0.56}" fill="none" stroke="${c2}" stroke-width="24" opacity="0.65"/>
          <circle cx="${w * 0.50}" cy="${h * 0.50}" r="${w * 0.34}" fill="none" stroke="${c3}" stroke-width="14" opacity="0.55"/>
        `;
      case "nothing-dots":
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <circle cx="${w * 0.50}" cy="${h * 0.48}" r="42" fill="none" stroke="${c3}" stroke-width="2.5" stroke-dasharray="3 6" opacity="0.72"/>
          <circle cx="${w * 0.50}" cy="${h * 0.48}" r="24" fill="${c3}" opacity="0.85"/>
          <circle cx="${w * 0.50}" cy="${h * 0.48}" r="8" fill="${c0}"/>
        `;
      default: // silk-ribbon / pastel-ribbon / botanical-wave / layered-ribbon
        return `
          <rect width="${w}" height="${h}" fill="url(#wp-bg)"/>
          <path d="M -12 ${h * 0.32} C ${w * 0.35} ${h * 0.12}, ${w * 0.62} ${h * 0.52}, ${w + 12} ${h * 0.28} L ${w + 12} ${h * 0.62} C ${w * 0.64} ${h * 0.82}, ${w * 0.32} ${h * 0.46}, -12 ${h * 0.68} Z" fill="${c1}" opacity="0.78"/>
          <path d="M -12 ${h * 0.56} C ${w * 0.36} ${h * 0.38}, ${w * 0.66} ${h * 0.78}, ${w + 12} ${h * 0.54} L ${w + 12} ${h + 8} L -12 ${h + 8} Z" fill="${c2}" opacity="0.68"/>
          <path d="M -12 ${h * 0.48} C ${w * 0.34} ${h * 0.26}, ${w * 0.68} ${h * 0.66}, ${w + 12} ${h * 0.42}" fill="none" stroke="${c3}" stroke-width="2.2" opacity="0.75"/>
        `;
    }
  }

  function buildLargeDeviceIconSvg(profile) {
    const w = 152;
    const h = 304;
    const sw = 136;
    const sh = 288;
    const sx = 8;
    const sy = 8;
    const r = profile.radius;
    const sr = Math.max(8, r - 5);
    const [c0, c1, c2, c3] = profile.wp;

    let cutoutSvg = "";
    if (profile.cutout === "island") {
      cutoutSvg = `<rect x="${w / 2 - 20}" y="${sy + 9}" width="40" height="11" rx="5.5" fill="#0d0d10"/>
                   <circle cx="${w / 2 + 12}" cy="${sy + 14.5}" r="2.2" fill="#1e293b"/>`;
    } else if (profile.cutout === "notch") {
      cutoutSvg = `<path d="M ${w / 2 - 26} ${sy} L ${w / 2 + 26} ${sy} L ${w / 2 + 22} ${sy + 11} Q ${w / 2 + 20} ${sy + 14} ${w / 2 + 16} ${sy + 14} L ${w / 2 - 16} ${sy + 14} Q ${w / 2 - 20} ${sy + 14} ${w / 2 - 22} ${sy + 11} Z" fill="#0d0d10"/>`;
    } else {
      cutoutSvg = `<circle cx="${w / 2}" cy="${sy + 12}" r="3.4" fill="#101014"/>
                   <circle cx="${w / 2}" cy="${sy + 12}" r="1.2" fill="#2b3a4d"/>`;
    }

    const sideButtons = profile.isIos
      ? `<rect x="0.5" y="72" width="2.2" height="14" rx="1" fill="${profile.frameEdge}"/>
         <rect x="0.5" y="96" width="2.2" height="24" rx="1" fill="${profile.frameEdge}"/>
         <rect x="0.5" y="126" width="2.2" height="24" rx="1" fill="${profile.frameEdge}"/>
         <rect x="${w - 2.7}" y="94" width="2.2" height="36" rx="1" fill="${profile.frameEdge}"/>`
      : `<rect x="${w - 2.7}" y="76" width="2.2" height="32" rx="1" fill="${profile.frameEdge}"/>
         <rect x="${w - 2.7}" y="118" width="2.2" height="18" rx="1" fill="${profile.frameEdge}"/>`;

    const isDarkWp = c0.startsWith("#0") || c0.startsWith("#1");
    const homeIndicatorColor = isDarkWp ? "rgba(255,255,255,0.68)" : "rgba(23,23,23,0.34)";

    const safeLabel = String(profile.label || "Smartphone").replace(/[&<>"']/g, ch => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" }[ch]));

    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${w} ${h + 12}" width="154" height="312" role="img" aria-label="${safeLabel}">
      <defs>
        <linearGradient id="frame-grad" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stop-color="${profile.frame}"/>
          <stop offset="50%" stop-color="#f2f3f5"/>
          <stop offset="100%" stop-color="${profile.frameEdge}"/>
        </linearGradient>
        <linearGradient id="wp-bg" x1="0" y1="0" x2="0.8" y2="1">
          <stop offset="0%" stop-color="${c0}"/>
          <stop offset="55%" stop-color="${c1}"/>
          <stop offset="100%" stop-color="${c2}"/>
        </linearGradient>
        <radialGradient id="wp-orb" cx="45%" cy="40%" r="55%">
          <stop offset="0%" stop-color="${c3}" stop-opacity="0.95"/>
          <stop offset="55%" stop-color="${c2}" stop-opacity="0.82"/>
          <stop offset="100%" stop-color="${c1}" stop-opacity="0.05"/>
        </radialGradient>
        <linearGradient id="glass-sheen" x1="0" y1="0" x2="1" y2="0.7">
          <stop offset="0%" stop-color="#ffffff" stop-opacity="0.22"/>
          <stop offset="45%" stop-color="#ffffff" stop-opacity="0.03"/>
          <stop offset="100%" stop-color="#ffffff" stop-opacity="0"/>
        </linearGradient>
        <clipPath id="screen-clip">
          <rect x="${sx}" y="${sy}" width="${sw}" height="${sh}" rx="${sr}"/>
        </clipPath>
        <filter id="soft-shadow" x="-15%" y="-10%" width="130%" height="125%">
          <feDropShadow dx="0" dy="6" stdDeviation="6" flood-color="#000000" flood-opacity="0.14"/>
        </filter>
      </defs>

      <g filter="url(#soft-shadow)">
        ${sideButtons}
        <!-- Outer anodized frame -->
        <rect x="2.5" y="2.5" width="${w - 5}" height="${h - 5}" rx="${r}" fill="url(#frame-grad)" stroke="${profile.frameEdge}" stroke-width="1"/>
        <!-- Inner black bezel -->
        <rect x="5" y="5" width="${w - 10}" height="${h - 10}" rx="${Math.max(9, r - 3)}" fill="#121216"/>
        <!-- Screen with launch wallpaper -->
        <g clip-path="url(#screen-clip)">
          <g transform="translate(${sx},${sy})">
            ${renderWallpaperSvg(profile, sw, sh)}
          </g>
          <polygon points="${sx},${sy} ${sx + sw * 0.65},${sy} ${sx + sw * 0.18},${sy + sh} ${sx},${sy + sh}" fill="url(#glass-sheen)"/>
        </g>
        ${cutoutSvg}
        <rect x="${w / 2 - 22}" y="${sy + sh - 9}" width="44" height="3.2" rx="1.6" fill="${homeIndicatorColor}"/>
      </g>
    </svg>`;
  }

  function buildMiniSquircleDataUrl(profile) {
    const [b0, b1] = profile.badgeBg;
    const [c0, c1, c2] = profile.wp;
    const cutout = profile.cutout === "island"
      ? `<rect x="27" y="13.5" width="10" height="2.6" rx="1.3" fill="#111114"/>`
      : (profile.cutout === "notch"
        ? `<rect x="26" y="12" width="12" height="3.2" rx="1.2" fill="#111114"/>`
        : `<circle cx="32" cy="14.5" r="1.4" fill="#111114"/>`);

    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="64" height="64">
      <defs>
        <linearGradient id="bg" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stop-color="${b0}"/>
          <stop offset="100%" stop-color="${b1}"/>
        </linearGradient>
        <linearGradient id="sc" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stop-color="${c0}"/>
          <stop offset="55%" stop-color="${c1}"/>
          <stop offset="100%" stop-color="${c2}"/>
        </linearGradient>
      </defs>
      <rect x="1" y="1" width="62" height="62" rx="14.5" fill="url(#bg)" stroke="rgba(0,0,0,0.12)" stroke-width="1"/>
      <rect x="19" y="9" width="26" height="46" rx="${profile.radius <= 14 ? 3.5 : 6}" fill="#f4f4f6" stroke="#27272a" stroke-width="1.6"/>
      <rect x="21" y="11" width="22" height="42" rx="${profile.radius <= 14 ? 2.2 : 4.5}" fill="url(#sc)"/>
      ${cutout}
    </svg>`;
    return "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
  }

  window.DroidDeckDeviceIcons = {
    resolveDeviceProfile,
    buildLargeDeviceIconSvg,
    buildMiniSquircleDataUrl
  };
})();
