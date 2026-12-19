(() => {
  // İleride Buy Me a Coffee / Gumroad / Shopier linkini buraya yapıştırman yeterli:
  const COFFEE_URL = "https://buymeacoffee.com/r0bast";

  // ===================== EN / TR =====================
  const i18n = {
    en: {
      headline: "Click. Record. Drop.",
      cta_download: "Download (Win)",
      cta_coffee: "Buy me a coffee",
      meta_line: 'Windows 10 &amp; 11 · 1.4 MB · Free · <a href="https://github.com/egeg-en/fleck/releases/latest/download/Fleck.exe">Direct .exe</a> · <a href="https://github.com/egeg-en/fleck" target="_blank" rel="noopener noreferrer">Open Source (GitHub)</a> · First launch: More info → Run anyway',
      coffee_soon: "Buy me a coffee link coming soon ☕"
    },
    tr: {
      headline: "Tıkla. Kaydet. Bırak.",
      cta_download: "İndir (Win)",
      cta_coffee: "Bir kahve ısmarla",
      meta_line: 'Windows 10 &amp; 11 · 1.4 MB · Ücretsiz · <a href="https://github.com/egeg-en/fleck/releases/latest/download/Fleck.exe">Direkt .exe</a> · <a href="https://github.com/egeg-en/fleck" target="_blank" rel="noopener noreferrer">Açık Kaynak (GitHub)</a> · İlk açılış: Ek bilgi → Yine de çalıştır',
      coffee_soon: "Kahve linki çok yakında eklenecek ☕"
    }
  };

  let lang = localStorage.getItem("fleck_lang") || "en";
  const langBtn = document.getElementById("lang-toggle");

  function applyLang() {
    const dict = i18n[lang];
    document.documentElement.lang = lang;
    langBtn.textContent = lang === "en" ? "TR" : "EN";
    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (dict[key]) el.innerHTML = dict[key];
    });
  }

  langBtn.addEventListener("click", () => {
    lang = lang === "en" ? "tr" : "en";
    localStorage.setItem("fleck_lang", lang);
    applyLang();
  });

  // ===================== CLICK-TO-REVEAL + NATURAL SPIN =====================
  const sceneEl = document.getElementById("scene");
  const titleStackEl = document.querySelector(".title-stack");
  const revealRow = document.getElementById("reveal-row");
  const actionPanel = document.getElementById("action-panel");
  const actor = document.getElementById("fleck-actor");
  const blueImg = document.getElementById("fleck-blue");
  const greenImg = document.getElementById("fleck-green");
  const titleGreen = document.getElementById("title-green");
  const taglineEl = document.querySelector(".tagline");
  const btnDownload = document.getElementById("btn-download");
  const btnCoffee = document.getElementById("btn-coffee");
  const toastEl = document.getElementById("toast");

  function setStageTransition(duration, easing) {
    for (const el of [actor, titleStackEl, taglineEl]) {
      if (!el) continue;
      el.style.transitionDuration = duration;
      el.style.transitionTimingFunction = easing;
    }
  }

  let toastTimer = null;
  function showToast(msg) {
    toastEl.textContent = msg;
    toastEl.classList.add("show");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => toastEl.classList.remove("show"), 2200);
  }

  btnCoffee.addEventListener("click", (e) => {
    if (!COFFEE_URL) {
      e.preventDefault();
      showToast(i18n[lang].coffee_soon);
    } else {
      btnCoffee.href = COFFEE_URL;
      btnCoffee.target = "_blank";
      btnCoffee.rel = "noopener noreferrer";
    }
  });

  let revealTimer = null;
  let state = "idle"; // "idle" | "open" | "arming" | "stopping"
  let angle = 0;
  let angularVel = 0;
  const SNAP_DEG = 60;
  const STOP_SYNC_DURATION = 1.20; // Hem sağa kayış hem 60° freni tam 1.20 sn birlikte bitiyor!
  let stopStartAngle = 0;
  let stopTargetAngle = 0;
  let stopElapsed = 0;
  let stopDuration = STOP_SYNC_DURATION;
  let recBlend = 0;
  let recPhase = 0;

  function beginImmediateStop() {
    let next = Math.ceil((angle + 0.001) / SNAP_DEG) * SNAP_DEG;
    if (next - angle < 18) next += SNAP_DEG;
    stopStartAngle = angle;
    stopTargetAngle = next;
    const dist = stopTargetAngle - stopStartAngle;
    const v0 = Math.max(angularVel, 65);
    stopDuration = Math.max(0.28, Math.min(1.20, (2 * dist) / v0));
    stopElapsed = 0;
    state = "stopping";
  }

  function triggerSyncedReturnStop(startAng, target60) {
    stopStartAngle = startAng;
    stopTargetAngle = target60;
    stopDuration = STOP_SYNC_DURATION;
    stopElapsed = 0;
    state = "stopping";

    // Masaüstünde sağa kayış, mobilde merkeze dönüş ile 60° freni AYNI ANDA başlayıp TAM 1.20s'de birlikte biter!
    setStageTransition(`${STOP_SYNC_DURATION}s`, "cubic-bezier(0.25, 0.46, 0.45, 0.94)");
    revealRow.classList.remove("revealed");
    if (sceneEl) sceneEl.classList.remove("revealed");
  }

  function setOpen(active) {
    const currentlyOpen = state === "open";
    if (active === currentlyOpen) return;
    clearTimeout(revealTimer);

    if (active) {
      state = "open";
      document.body.classList.add("recording");
      auraTarget = 1;
      setStageTransition("1.25s", "cubic-bezier(0.37, 0, 0.28, 1)");
      recPhase = Math.acos(Math.max(-1, Math.min(1, 1 - 2 * recBlend)));
      revealTimer = setTimeout(() => {
        if (state !== "open") return;
        revealRow.classList.add("revealed", "panel-open");
        if (sceneEl) sceneEl.classList.add("revealed");
        actionPanel.setAttribute("aria-hidden", "false");
      }, 140);
    } else {
      const wasShifted = revealRow.classList.contains("revealed");
      document.body.classList.remove("recording");
      auraTarget = 0;
      // Butonlar hemen nazikçe kapanır
      revealRow.classList.remove("panel-open");
      actionPanel.setAttribute("aria-hidden", "true");

      if (wasShifted) {
        // 60° katına tam 1.20s'de oturacak açıya gelene kadar (en fazla ~0.45s) dönüp o an yerine dönüşü başlat!
        state = "arming";
      } else {
        if (sceneEl) sceneEl.classList.remove("revealed");
        beginImmediateStop();
      }
    }
  }

  actor.addEventListener("click", () => setOpen(state !== "open"));

  actor.addEventListener("keydown", (e) => {
    if (e.key === "Enter" || e.key === " ") {
      e.preventDefault();
      setOpen(state !== "open");
    }
  });

  // ===================== BREATHING SKY CANVAS (WIDER WHITE CONTRAST HALO BEHIND LOGO) =====================
  const skyCanvas = document.getElementById("sky-canvas");
  const sctx = skyCanvas.getContext("2d");
  let haloCenterYNorm = 0.52;
  let logoRadiusCss = 130;

  function updateLogoMetrics() {
    const rect = revealRow.getBoundingClientRect();
    if (rect.height > 0 && window.innerHeight > 0) {
      haloCenterYNorm = (rect.top + rect.height * 0.5) / window.innerHeight;
      logoRadiusCss = rect.height * 0.5;
    }
  }

  function lerp(a, b, t) { return a + (b - a) * t; }
  function lerpRgb(c1, c2, t) {
    return [
      Math.round(lerp(c1[0], c2[0], t)),
      Math.round(lerp(c1[1], c2[1], t)),
      Math.round(lerp(c1[2], c2[2], t))
    ];
  }

  // Organik, metronomsuz (irrasyonel frekanslı) dalga fonksiyonu -> 0..1 arası doğal akış
  function organicWave(elapsed, f1, f2, f3, p1, p2, p3) {
    const v =
      0.52 * Math.sin(elapsed * f1 + p1) +
      0.31 * Math.sin(elapsed * f2 + p2) +
      0.17 * Math.sin(elapsed * f3 + p3);
    return Math.max(0, Math.min(1, (v + 1) * 0.5));
  }

  function drawSoftWave(cx, cy, rx, ry, rot, col, peakAlpha) {
    sctx.save();
    sctx.translate(cx, cy);
    sctx.rotate(rot);
    sctx.scale(rx, ry);
    const g = sctx.createRadialGradient(0, 0, 0, 0, 0, 1);
    g.addColorStop(0, `rgba(${col[0]},${col[1]},${col[2]},${peakAlpha.toFixed(3)})`);
    g.addColorStop(0.42, `rgba(${col[0]},${col[1]},${col[2]},${(peakAlpha * 0.56).toFixed(3)})`);
    g.addColorStop(0.75, `rgba(${col[0]},${col[1]},${col[2]},${(peakAlpha * 0.18).toFixed(3)})`);
    g.addColorStop(1, `rgba(${col[0]},${col[1]},${col[2]},0)`);
    sctx.fillStyle = g;
    sctx.beginPath();
    sctx.arc(0, 0, 1, 0, Math.PI * 2);
    sctx.fill();
    sctx.restore();
  }

  function drawSky(dt, elapsed) {
    const w = skyCanvas.width, h = skyCanvas.height;
    const t = recBlend; // 0 = True Fleck glacier blue, 1 = True Fleck crystal emerald

    // Tam metronomik olmayan, irrasyonel frekanslı doğal deniz/sis dalgaları
    const w1 = organicWave(elapsed, 0.43, 0.71, 1.13, 0.2, 1.7, 3.1);
    const w2 = organicWave(elapsed, 0.37, 0.67, 1.01, 2.4, 0.5, 4.2);
    const w3 = organicWave(elapsed, 0.53, 0.89, 1.31, 4.1, 2.3, 0.9);
    const drift = organicWave(elapsed, 0.29, 0.59, 0.97, 0.8, 3.5, 1.4);

    // 1) Genel zemin neredeyse bembeyaz, kenarlara doğru çok hafif buz-mavisi / zümrüt-nane fısıltısı
    const topBlue = lerpRgb([255, 255, 255], [247, 252, 255], drift);
    const botBlue = lerpRgb([246, 251, 255], [234, 246, 255], w2);
    const topEm   = lerpRgb([255, 255, 255], [246, 253, 249], drift);
    const botEm   = lerpRgb([244, 252, 248], [230, 249, 239], w2);

    const topCol = lerpRgb(topBlue, topEm, t);
    const botCol = lerpRgb(botBlue, botEm, t);

    const bg = sctx.createLinearGradient(0, 0, 0, h);
    bg.addColorStop(0, `rgb(${topCol[0]},${topCol[1]},${topCol[2]})`);
    bg.addColorStop(1, `rgb(${botCol[0]},${botCol[1]},${botCol[2]})`);
    sctx.fillStyle = bg;
    sctx.fillRect(0, 0, w, h);

    // 2) Çevrede çok daha hafif, kibar, organik yayılan sıvı dalgalar
    const fleckSky   = lerpRgb([96, 174, 222], [78, 214, 134], t);
    const fleckIce   = lerpRgb([126, 200, 232], [104, 228, 150], t);
    const fleckDeep  = lerpRgb([74, 158, 216], [68, 198, 130], t);

    // Dalga A: Üst-sol kenardan süzülen hafif dalga
    drawSoftWave(
      w * (0.14 + 0.14 * Math.sin(elapsed * 0.27 + 0.4) + 0.05 * Math.cos(elapsed * 0.51)),
      h * (0.10 + 0.07 * Math.cos(elapsed * 0.33 + 1.1)),
      w * (0.58 + 0.11 * w1),
      h * (0.28 + 0.07 * w1),
      -0.16 + 0.08 * Math.sin(elapsed * 0.23),
      fleckSky,
      0.045 + 0.095 * w1
    );

    // Dalga B: Alt kenardan genişçe akıp geçen hafif buz dalgası
    drawSoftWave(
      w * (0.56 + 0.20 * Math.cos(elapsed * 0.24 + 2.1) + 0.07 * Math.sin(elapsed * 0.47)),
      h * (0.88 + 0.06 * Math.sin(elapsed * 0.31 + 0.6)),
      w * (0.74 + 0.12 * w2),
      h * (0.30 + 0.07 * w2),
      0.10 + 0.07 * Math.cos(elapsed * 0.19),
      fleckDeep,
      0.06 + 0.11 * w2
    );

    // Dalga C: Sağ kenardan çapraz süzülen ince buz-parıltı dalgası
    drawSoftWave(
      w * (0.88 + 0.08 * Math.sin(elapsed * 0.35 + 3.4)),
      h * (0.44 + 0.15 * Math.cos(elapsed * 0.28 + 1.5)),
      w * (0.48 + 0.09 * w3),
      h * (0.36 + 0.08 * w3),
      0.24 + 0.09 * Math.sin(elapsed * 0.21),
      fleckIce,
      0.035 + 0.085 * w3
    );

    // 3) Ortadaki arkaplan HER ZAMAN tertemiz saf beyaz kalsın, dışarı doğru iz bırakmadan erisin
    const scaleX = w / Math.max(1, window.innerWidth);
    const scaleY = h / Math.max(1, window.innerHeight);
    const isPortrait = window.innerWidth <= 680;
    const cx = w * 0.5;
    const cy = h * haloCenterYNorm;
    const rx = Math.max(logoRadiusCss * (isPortrait ? 3.5 : 4.15) * scaleX, w * (isPortrait ? 0.66 : 0.54));
    const ry = Math.max(logoRadiusCss * (isPortrait ? 3.2 : 3.15) * scaleY, h * (isPortrait ? 0.42 : 0.44));

    sctx.save();
    sctx.translate(cx, cy);
    sctx.scale(rx, ry);
    const gC = sctx.createRadialGradient(0, 0, 0, 0, 0, 1);
    gC.addColorStop(0, "rgba(255,255,255,0.98)");
    gC.addColorStop(0.32, "rgba(255,255,255,0.92)");
    gC.addColorStop(0.58, "rgba(255,255,255,0.58)");
    gC.addColorStop(0.82, "rgba(255,255,255,0.18)");
    gC.addColorStop(1, "rgba(255,255,255,0)");
    sctx.fillStyle = gC;
    sctx.beginPath();
    sctx.arc(0, 0, 1, 0, Math.PI * 2);
    sctx.fill();
    sctx.restore();
  }

  // ===================== FALLING LIGHT-BLUE DOUBLE MUSICAL NOTES (♫) =====================
  const notesCanvas = document.getElementById("notes-canvas");
  const nctx = notesCanvas.getContext("2d");
  const notes = [];
  let noteDpr = 1;

  function initNotes() {
    notes.length = 0;
    const isMobile = window.innerWidth <= 680;
    const count = isMobile ? 8 : 11;
    for (let i = 0; i < count; i++) {
      // Ekran geneline zarifçe dağılmış (üst üste yığılmayan) başlangıç pozisyonları
      const lane = (i + 0.25 + Math.random() * 0.5) / count;
      notes.push({
        xNorm: lane,
        y: Math.random() * window.innerHeight,
        size: isMobile ? (11 + Math.random() * 6.5) : (13 + Math.random() * 9),
        vy: isMobile ? (12 + Math.random() * 10) : (14 + Math.random() * 12),
        phase: Math.random() * Math.PI * 2,
        amp: isMobile ? (8 + Math.random() * 10) : (12 + Math.random() * 14),
        freq: 0.34 + Math.random() * 0.32,
        rotPhase: Math.random() * Math.PI * 2,
        rotFreq: 0.45 + Math.random() * 0.35,
        rotAmp: 0.14 + Math.random() * 0.08,
        alpha: 0.20 + Math.random() * 0.17
      });
    }
  }

  // Temiz vektörel ikili nota (beamed eighth note pair ♫) çizimi
  function drawDoubleNote(c, x, y, size, rot, col, alpha) {
    c.save();
    c.translate(x, y);
    c.rotate(rot);
    c.scale(size, size);
    const fill = `rgba(${col[0]},${col[1]},${col[2]},${alpha.toFixed(3)})`;
    c.fillStyle = fill;
    c.strokeStyle = fill;

    // 2 eğik oval nota başı
    c.beginPath();
    c.ellipse(-0.32, 0.34, 0.185, 0.13, -0.38, 0, Math.PI * 2);
    c.fill();

    c.beginPath();
    c.ellipse(0.30, 0.24, 0.185, 0.13, -0.38, 0, Math.PI * 2);
    c.fill();

    // 2 ince dikey sap
    c.lineWidth = 0.088;
    c.lineCap = "round";
    c.beginPath();
    c.moveTo(-0.165, 0.30);
    c.lineTo(-0.165, -0.36);
    c.moveTo(0.455, 0.20);
    c.lineTo(0.455, -0.46);
    c.stroke();

    // Üstte şık eğik birleştirici çizgi (ikili nota kirişi)
    c.lineWidth = 0.145;
    c.lineCap = "round";
    c.beginPath();
    c.moveTo(-0.165, -0.355);
    c.lineTo(0.455, -0.455);
    c.stroke();

    c.restore();
  }

  function drawNotes(dt, elapsed) {
    const w = window.innerWidth, h = window.innerHeight;
    nctx.setTransform(noteDpr, 0, 0, noteDpr, 0, 0);
    nctx.clearRect(0, 0, w, h);

    // Açık Fleck buz-mavisi <-> kayıtta açık Fleck nane-yeşili
    const noteCol = lerpRgb([112, 192, 234], [92, 218, 146], recBlend);
    const centerX = w * 0.5;
    const centerY = h * haloCenterYNorm;
    const quietR = Math.max(170, logoRadiusCss * 1.45);

    for (const n of notes) {
      n.y += n.vy * dt;
      if (n.y > h + 30) {
        n.y = -28;
        n.xNorm = 0.05 + Math.random() * 0.90;
      }

      const x = n.xNorm * w + Math.sin(elapsed * n.freq + n.phase) * n.amp;

      // Üstten yumuşak doğuş, alttan yumuşak eriyiş
      let vFade = 1;
      if (n.y < 90) vFade = Math.max(0, n.y / 90);
      else if (n.y > h - 110) vFade = Math.max(0, (h - n.y) / 110);

      // Kristal logonun tam arkasından geçerken hafifçe solsun ki logo tertemiz kalsın
      const distLogo = Math.hypot(x - centerX, n.y - centerY);
      const centerSoft = distLogo < quietR ? 0.35 + 0.65 * (distLogo / quietR) : 1;

      const a = n.alpha * vFade * centerSoft;
      if (a < 0.01) continue;

      const rot = Math.sin(elapsed * n.rotFreq + n.rotPhase) * n.rotAmp;
      drawDoubleNote(nctx, x, n.y, n.size, rot, noteCol, a);
    }
  }

  // ===================== EMERALD EDGE AURA =====================
  const auraCanvas = document.getElementById("aura-canvas");
  const ctx = auraCanvas.getContext("2d");
  let auraFade = 0;
  let auraTarget = 0;

  let lastMobileBucket = window.innerWidth <= 680;
  function resizeCanvases() {
    // Half-res smooth canvas for sky gradients = ultra-fast 144Hz GPU smooth!
    skyCanvas.width = Math.max(320, Math.round(window.innerWidth * 0.5));
    skyCanvas.height = Math.max(240, Math.round(window.innerHeight * 0.5));

    // Full-DPI crisp canvas for falling double musical notes
    noteDpr = Math.min(2, window.devicePixelRatio || 1);
    notesCanvas.width = Math.round(window.innerWidth * noteDpr);
    notesCanvas.height = Math.round(window.innerHeight * noteDpr);

    auraCanvas.width = window.innerWidth;
    auraCanvas.height = window.innerHeight;

    const nowMobile = window.innerWidth <= 680;
    if (nowMobile !== lastMobileBucket) {
      lastMobileBucket = nowMobile;
      initNotes();
    }
    updateLogoMetrics();
  }

  function drawAura(dt, elapsed) {
    const rate = auraTarget > auraFade ? 1.55 : 1.7;
    if (Math.abs(auraTarget - auraFade) <= rate * dt) auraFade = auraTarget;
    else auraFade += Math.sign(auraTarget - auraFade) * rate * dt;

    ctx.clearRect(0, 0, auraCanvas.width, auraCanvas.height);
    if (auraFade <= 0.002) return;

    const w = auraCanvas.width, h = auraCanvas.height;
    // Çok daha hafif, zarif kenar aurası — arka planla birebir mavi <-> yeşil nefes alır
    const pulse = (0.13 + 0.03 * Math.sin(elapsed * 1.6)) * auraFade;
    const auraCol = lerpRgb([96, 178, 228], [72, 212, 134], recBlend);
    const bx = Math.max(46, Math.min(125, w * 0.075));
    const by = Math.max(46, Math.min(118, h * 0.082));

    const edges = [
      [0, 0, 0, by, 0, 0, w, by],
      [0, h, 0, h - by, 0, h - by, w, by],
      [0, 0, bx, 0, 0, 0, bx, h],
      [w, 0, w - bx, 0, w - bx, 0, bx, h]
    ];
    for (const [x0, y0, x1, y1, rx, ry, rw, rh] of edges) {
      const grad = ctx.createLinearGradient(x0, y0, x1, y1);
      grad.addColorStop(0, `rgba(${auraCol[0]},${auraCol[1]},${auraCol[2]},${pulse.toFixed(3)})`);
      grad.addColorStop(1, `rgba(${auraCol[0]},${auraCol[1]},${auraCol[2]},0)`);
      ctx.fillStyle = grad;
      ctx.fillRect(rx, ry, rw, rh);
    }
  }

  // ===================== MAIN LOOP =====================
  let lastT = performance.now();

  function tick(now) {
    const dt = Math.min(0.05, Math.max(0.001, (now - lastT) / 1000));
    lastT = now;
    const elapsed = now / 1000;

    if (state === "open") {
      angularVel = Math.min(132, angularVel + 270 * dt);
      angle = (angle + angularVel * dt) % 360;
      recPhase += dt * 1.75;
      recBlend = (1 - Math.cos(recPhase)) * 0.5;
    } else if (state === "arming") {
      // Tam 1.20s'de 60° katına oturacağı ideal açıyı yakalayıp sağa kayışı + freni BİRLİKTE başlat!
      angularVel = Math.min(132, angularVel + 270 * dt);
      const nextAngle = angle + angularVel * dt;
      const neededDist = (angularVel * STOP_SYNC_DURATION) / 2; // 132°/sn -> tam 79.2°
      const prevEnd = angle + neededDist;
      const curEnd = nextAngle + neededDist;
      if (angularVel >= 110 && Math.floor((prevEnd - 0.0001) / SNAP_DEG) < Math.floor(curEnd / SNAP_DEG)) {
        const target60 = Math.floor(curEnd / SNAP_DEG) * SNAP_DEG;
        angle = nextAngle;
        triggerSyncedReturnStop(nextAngle, target60);
      } else {
        angle = nextAngle % 360;
      }
      recBlend = Math.max(0, recBlend - 1.4 * dt);
    } else if (state === "stopping") {
      // Sağa kayış (1.20s) ile tam eşzamanlı yavaşlayıp 60° katına dimdik oturur
      stopElapsed += dt;
      const u = Math.min(1, stopElapsed / stopDuration);
      const ease = 1 - (1 - u) * (1 - u);
      const dist = stopTargetAngle - stopStartAngle;
      angle = stopStartAngle + dist * ease;
      angularVel = (2 * dist * (1 - u)) / stopDuration;
      if (u >= 1) {
        angle = (Math.round(stopTargetAngle / SNAP_DEG) * SNAP_DEG) % 360;
        angularVel = 0;
        state = "idle";
      }
      recBlend = Math.max(0, recBlend - 1.9 * dt);
    } else {
      recBlend = Math.max(0, recBlend - 2.4 * dt);
    }

    const gentleSway = Math.sin(elapsed * 1.7) * (state === "open" ? 1.8 : 1.1);
    const totalRot = angle + gentleSway;
    blueImg.style.transform = `rotate(${totalRot.toFixed(2)}deg)`;
    greenImg.style.transform = `rotate(${totalRot.toFixed(2)}deg)`;
    greenImg.style.opacity = recBlend.toFixed(3);

    titleGreen.style.opacity = recBlend.toFixed(3);
    if (taglineEl) {
      const tagCol = lerpRgb([130, 196, 230], [116, 223, 160], recBlend);
      taglineEl.style.color = `rgb(${tagCol[0]},${tagCol[1]},${tagCol[2]})`;
    }
    const r1 = Math.round(75 + (72 - 75) * recBlend);
    const g1 = Math.round(168 + (219 - 168) * recBlend);
    const b1 = Math.round(224 + (128 - 224) * recBlend);
    const r2 = Math.round(34 + (38 - 34) * recBlend);
    const g2 = Math.round(121 + (166 - 121) * recBlend);
    const b2 = Math.round(196 + (98 - 196) * recBlend);
    btnDownload.style.background = `linear-gradient(180deg, rgb(${r1},${g1},${b1}) 0%, rgb(${r2},${g2},${b2}) 100%)`;

    drawSky(dt, elapsed);
    drawNotes(dt, elapsed);
    drawAura(dt, elapsed);
    requestAnimationFrame(tick);
  }

  resizeCanvases();
  initNotes();
  applyLang();
  if (document.fonts && document.fonts.ready) {
    document.fonts.ready.then(updateLogoMetrics);
  }
  window.addEventListener("resize", resizeCanvases);
  requestAnimationFrame(tick);
})();
