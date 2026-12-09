// Cube clock: HH:MM in a 5×7 dot-matrix font where every dot is a 2×2 block of small bevelled
// square cubes on one <canvas>. A column on the right holds the date (top) and half-size seconds
// (bottom, on the digits' baseline), so the main digits get the width. The cursor pushes nearby cubes away, a fast sweep shakes and tumbles them, and springs
// pull them home. When a digit changes, its cubes fly to their new cells (or pop / snap).
//
// Idle cost: requestAnimationFrame runs only while some cube is still moving and stops once all
// have settled. Otherwise the canvas is redrawn by the same per-second / per-minute timeout the
// plain clock uses. Under battery saver: no physics, static cubes, minutes only.
// Mouse input only arrives while the desktop is the foreground window (the host forwards it,
// including a leave event when the cursor goes elsewhere).

// 5×7 font; "1" = a cube. The colon is one column wide.
const FONT = {
  0: ["01110", "10001", "10011", "10101", "11001", "10001", "01110"],
  1: ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
  2: ["01110", "10001", "00001", "00010", "00100", "01000", "11111"],
  3: ["11111", "00010", "00100", "00010", "00001", "10001", "01110"],
  4: ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
  5: ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
  6: ["00110", "01000", "10000", "11110", "10001", "10001", "01110"],
  7: ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
  8: ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
  9: ["01110", "10001", "10001", "01111", "00001", "00010", "01100"],
  ":": ["0", "0", "1", "0", "1", "0", "0"],
};
// Look (Phase 7c): soft rounded cubes in --cube shading down to --cube-shade; the colon and the
// seconds in the second accent (--accent-2, butter / peach). Colours are re-read on a mood change.

// Each font dot is drawn as an SX×SY block of cubes (owner's pick: bold 2×2 strokes).
const SX = 2, SY = 2, GW = 5 * SX, GH = 7 * SY;
const cellsOf = (ch) => FONT[ch].flatMap((row, r) => [...row].flatMap((b, c) => (b !== "1" ? [] :
  Array.from({ length: SX * SY }, (_, i) => [c * SX + (i % SX), r * SY + ((i / SX) | 0)]))));

// Look and feel, tuned on the preview bench. Sizes are fractions of the cell pitch, so they scale
// with the widget.
const GAP = 0.12;        // space between cubes
const SHADE_FROM = 0.55; // gradient: base colour down to here, then towards the shade colour
const ROUND = 0.28;      // corner radius as a fraction of the cube's side
const SHINE = 0.3;       // alpha of the soft highlight along each cube's top
const GHOST = 0.02;      // alpha of unlit cells, in the ink colour (0 = hidden)
const SMALL = 0.5;       // seconds are drawn at this fraction of the main digits
const SIDE_W = 11;       // side column width in main-cell units: two half-size digits + gap
const SIDE_SEP = 3;      // space between the minutes and the side column
const BLEED = 3;         // canvas margin outside the widget, in cells (room for scattered cubes)
const RADIUS = 2.6;      // cursor reach, in cells
const PUSH = 0.55;       // offset at the cursor while hovering, in cells
const SHAKE = 1.0, SPIN = 1.0;
const STIFFNESS = 170;   // spring constant (1/s²)
const BOUNCE = 0.38;     // damping ratio: < 1 overshoots a little
const FLY_STIFFNESS = 450, FLY_BOUNCE = 0.7; // digit changes: quick (~0.35 s), barely overshooting

function hex(value, fallback) {
  const m = /^#([0-9a-f]{6})$/i.exec(value.trim());
  if (!m) return fallback;
  const n = parseInt(m[1], 16);
  return [n >> 16, (n >> 8) & 255, n & 255];
}

export function mount(root, ctx) {
  root.innerHTML = `<canvas aria-label="Clock"></canvas><div class="date"><span class="wd"></span><span class="dm"></span></div>`;
  const canvas = root.querySelector("canvas");
  const dateEl = root.querySelector(".date");
  const g = canvas.getContext("2d");
  const ghostCanvas = document.createElement("canvas");

  const reaction = Math.max(0, Math.min(3, Number(ctx.settings.reaction ?? 1) || 0));
  const changeMode = ["fly", "pop", "snap"].includes(ctx.settings.digitChange) ? ctx.settings.digitChange : "fly";
  const glow = ctx.settings.glow !== false;
  let CUBE, CUBE_SH, ACC2, ACC2_SH, INK, SHADOW;
  function readColours() {
    const css = getComputedStyle(root);
    CUBE = hex(css.getPropertyValue("--cube"), [54, 153, 143]);
    CUBE_SH = hex(css.getPropertyValue("--cube-shade"), [31, 108, 101]);
    ACC2 = hex(css.getPropertyValue("--accent-2"), [242, 185, 91]);
    ACC2_SH = hex(css.getPropertyValue("--accent-2-shade"), [217, 150, 47]);
    INK = hex(css.getPropertyValue("--ink-1"), [45, 58, 56]);
    SHADOW = css.getPropertyValue("--shadow").trim() || "rgba(0,0,0,0.15)";
  }
  readColours();

  let slots = [], cubes = [], cols = 0, mainCols = 0, side = false, shape = "";
  let P = 10, ox = 0, oy = 0, dpr = 1, cssW = 0, cssH = 0;
  const showDate = ctx.settings.showDate !== false;
  let field = null, lastMove = null, raf = 0, rafAt = 0, lastT = 0, timer = 0;

  // ------------------------------------------------------------ model
  // A slot is one glyph. `col` is its left edge in main-cell units; `small` slots are the seconds.
  // layout() gives every slot its pixel origin (x0, y0) and pitch (p).
  function buildSlots(main, secs) {
    slots = []; cubes = []; let c = 0;
    for (const ch of main) {
      slots.push({ col: c, small: false, glyph: null, colon: ch === ":", cubes: [] });
      c += (ch === ":" ? 1 : 5) * SX + SX;
    }
    mainCols = c - SX;
    side = secs.length > 0 || showDate;
    let sc = mainCols + SIDE_SEP;
    for (const ch of secs) { slots.push({ col: sc, small: true, glyph: null, colon: false, cubes: [] }); sc += (GW + SX) * SMALL; }
    cols = mainCols + (side ? SIDE_SEP + SIDE_W : 0);
  }

  function spawn(slot, c, r, s) {
    const q = { hx: c, hy: r, x: 0, y: 0, vx: 0, vy: 0, a: 0, va: 0, s, st: 1, slot, dying: false, fly: false };
    slot.cubes.push(q); cubes.push(q);
  }

  function prune() {
    const dead = (q) => q.dying && q.s < 0.02;
    if (!cubes.some(dead)) return;
    cubes = cubes.filter((q) => !dead(q));
    for (const s of slots) s.cubes = s.cubes.filter((q) => !dead(q));
  }

  /** Show `main` ("12:34") and `secs` ("56" or ""); only glyphs that changed get new cubes. */
  function setText(main, secs, animate) {
    const k = main.replace(/\d/g, "0") + "|" + secs.length;
    if (k !== shape) { shape = k; buildSlots(main, secs); layout(); animate = false; }
    const t = main + secs;
    const mode = animate && !ctx.powerSaver ? changeMode : "snap";
    [...t].forEach((ch, i) => {
      const slot = slots[i];
      if (slot.glyph === ch) return;
      slot.glyph = ch;
      const want = cellsOf(ch);
      const key = (c, r) => c * 100 + r;
      const held = new Map(slot.cubes.filter((q) => !q.dying).map((q) => [key(q.hx, q.hy), q]));
      const arriving = want.filter(([c, r]) => !held.delete(key(c, r))); // cells already held stay put
      const leaving = [...held.values()];
      if (mode === "fly") {
        // Each new cell takes the nearest freed cube; it keeps its on-screen spot and its spring
        // carries it to the new home. Cells left over pop in.
        for (const [c, r] of arriving) {
          let best = -1, bd = Infinity;
          leaving.forEach((q, j) => {
            const d = (q.hx - c) ** 2 + (q.hy - r) ** 2;
            if (d < bd) { bd = d; best = j; }
          });
          if (best < 0) { spawn(slot, c, r, 0); continue; }
          const q = leaving.splice(best, 1)[0];
          q.x += (q.hx - c) * slot.p; q.y += (q.hy - r) * slot.p;
          q.hx = c; q.hy = r; q.fly = true;
          q.va += (Math.random() - 0.5) * 6;
        }
      } else {
        for (const [c, r] of arriving) spawn(slot, c, r, mode === "pop" ? 0 : 1);
      }
      for (const q of leaving) { q.dying = true; q.st = 0; if (mode === "snap") q.s = 0; }
    });
    if (mode === "snap") { prune(); draw(); } else kick();
  }

  function layout() {
    // The digits fill the widget; the canvas reaches BLEED cells past it on every side so cubes
    // knocked over the edge stay visible instead of being clipped (the root doesn't clip either).
    const w = root.clientWidth, h = root.clientHeight;
    dpr = devicePixelRatio || 1;
    P = Math.max(2, Math.min(w / (cols + 0.6), h / (GH + 0.6)));
    const bleed = Math.ceil(BLEED * P);
    cssW = w + 2 * bleed; cssH = h + 2 * bleed;
    Object.assign(canvas.style, { left: `${-bleed}px`, top: `${-bleed}px`, width: `${cssW}px`, height: `${cssH}px` });
    canvas.width = Math.max(1, Math.round(cssW * dpr));
    canvas.height = Math.max(1, Math.round(cssH * dpr));
    ox = bleed + (w - cols * P) / 2;
    oy = bleed + (h - GH * P) / 2;
    for (const sl of slots) {
      sl.p = sl.small ? P * SMALL : P;
      sl.x0 = ox + sl.col * P;
      sl.y0 = sl.small ? oy + GH * P * (1 - SMALL) : oy; // seconds sit on the main digits' baseline
    }
    // Date: top of the side column, two short mono lines, scaled with the digits.
    const sideX = ox + (mainCols + SIDE_SEP) * P;
    dateEl.hidden = !showDate || !side;
    dateEl.style.left = `${sideX - bleed}px`; // the date is positioned in the root, not the canvas
    dateEl.style.top = `${oy - bleed}px`;
    dateEl.style.width = `${SIDE_W * P}px`;
    dateEl.style.fontSize = `${Math.max(13, P * 1.6)}px`;
    // Unlit cells never move: paint them once into an offscreen canvas and blit it per frame
    // (hundreds of rects otherwise, every frame).
    ghostCanvas.width = canvas.width; ghostCanvas.height = canvas.height;
    const gg = ghostCanvas.getContext("2d");
    gg.setTransform(dpr, 0, 0, dpr, 0, 0);
    gg.fillStyle = `rgba(${INK[0]},${INK[1]},${INK[2]},${GHOST})`;
    for (const sl of slots) {
      if (sl.colon || GHOST <= 0) continue;
      const size = sl.p * (1 - GAP);
      for (let i = 0; i < GW * GH; i++) {
        gg.beginPath();
        gg.roundRect(sl.x0 + ((i % GW) + 0.5) * sl.p - size / 2, sl.y0 + (((i / GW) | 0) + 0.5) * sl.p - size / 2, size, size, size * ROUND);
        gg.fill();
      }
    }
    for (const q of cubes) { q.x = q.y = q.vx = q.vy = 0; }
    draw();
  }

  // ------------------------------------------------------------ physics
  const homeX = (q) => q.slot.x0 + (q.hx + 0.5) * q.slot.p;
  const homeY = (q) => q.slot.y0 + (q.hy + 0.5) * q.slot.p;

  function step(dt) {
    const R = RADIUS * P, push = PUSH * reaction * P;
    let moving = false;
    for (const q of cubes) {
      const k = q.fly ? FLY_STIFFNESS : STIFFNESS, z = q.fly ? FLY_BOUNCE : BOUNCE;
      const c = 2 * z * Math.sqrt(k), ka = k * 1.3, ca = 2 * z * Math.sqrt(ka);
      let ax = -k * q.x - c * q.vx, ay = -k * q.y - c * q.vy;
      if (field && push > 0) {
        // A force that balances the spring at `push` px from home right under the cursor.
        const dx = homeX(q) - field.x, dy = homeY(q) - field.y, d = Math.hypot(dx, dy);
        if (d < R) { const f = ((1 - d / R) ** 2 * k * push) / Math.max(d, 1); ax += dx * f; ay += dy * f; }
      }
      q.vx += ax * dt; q.vy += ay * dt; q.x += q.vx * dt; q.y += q.vy * dt;
      q.va += (-ka * q.a - ca * q.va) * dt; q.a += q.va * dt;
      q.s += (q.st - q.s) * (1 - Math.exp(-dt * 16));
      if (Math.abs(q.st - q.s) < 0.01) q.s = q.st;
      // At rest = within half a pixel of where it will end up (the eye can't tell), so the frame
      // loop stops quickly instead of chasing an invisible spring tail.
      const v = Math.abs(q.vx) + Math.abs(q.vy);
      const busy = field ? v > 3 || Math.abs(ax) + Math.abs(ay) > 40 : v > 8 || Math.abs(q.x) + Math.abs(q.y) > 0.5;
      if (busy || Math.abs(q.va) > 0.05 || (!field && Math.abs(q.a) > 0.01) || q.s !== q.st) moving = true;
    }
    if (!moving && !field) for (const q of cubes) { q.x = q.y = q.vx = q.vy = q.a = q.va = 0; q.fly = false; }
    prune();
    return moving;
  }

  function frame(t) {
    raf = 0;
    // The rAF timestamp is when the frame *started*, which can be earlier than the
    // performance.now() taken in kick(). The first frame of a burst therefore uses a fixed 1/60 s;
    // otherwise dt ≤ 0 skipped the physics, the loop stopped, and cubes lit up in place and only
    // jumped on the next mouse move.
    let dt = lastT < 0 ? 1 / 60 : Math.min(0.05, Math.max(0, t - lastT) / 1000);
    let moving = dt === 0; // a zero-length frame decides nothing: just wait for the next one
    lastT = t;
    // Fixed small sub-steps keep the springs stable at any frame rate.
    while (dt > 0) { const h = Math.min(dt, 1 / 120); moving = step(h) || moving; dt -= h; }
    draw();
    if (moving && !ctx.powerSaver) {
      // rafAt = when the pending frame was asked for. Must be refreshed every frame: tick() treats
      // a request older than 1 s as "frames have stopped" and settles all cubes, which during a
      // long hover snapped them home every second.
      rafAt = performance.now();
      raf = requestAnimationFrame(frame);
    }
  }

  function kick() {
    if (ctx.powerSaver || raf) { if (ctx.powerSaver) draw(); return; }
    lastT = -1; // first frame of a burst: see frame()
    rafAt = performance.now();
    raf = requestAnimationFrame(frame);
  }

  function settleNow() {
    cancelAnimationFrame(raf); raf = 0; field = null; lastMove = null;
    for (const q of cubes) { q.x = q.y = q.vx = q.vy = q.a = q.va = 0; q.s = q.st; q.fly = false; }
    prune();
  }

  // ------------------------------------------------------------ drawing
  const mix = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
  const rgb = (c) => `rgb(${c[0] | 0},${c[1] | 0},${c[2] | 0})`;

  function draw() {
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    g.clearRect(0, 0, cssW, cssH);
    if (GHOST > 0) { g.setTransform(1, 0, 0, 1, 0, 0); g.drawImage(ghostCanvas, 0, 0); }
    // Soft rounded cubes: a small drop shadow, a top-to-bottom gradient and a highlight along the
    // top. Drawn in the cube's own frame (translate + rotate via setTransform) so a tumbling cube
    // is just a rotated rounded square.
    for (const q of cubes) {
      const p = q.slot.p, s = (p * (1 - GAP) * q.s) / 2;
      if (s < 0.15) continue;
      const cx = homeX(q) + q.x, cy = homeY(q) + q.y;
      const co = Math.cos(q.a) * dpr, si = Math.sin(q.a) * dpr;
      g.setTransform(co, si, -si, co, cx * dpr, cy * dpr);
      const accent = q.slot.colon || q.slot.small;
      const heat = glow ? Math.min(1, Math.hypot(q.x, q.y) / (p * 0.9) + Math.hypot(q.vx, q.vy) / (p * 16)) : 0;
      // Moving cubes warm up: main cubes towards the second accent, accent cubes towards white.
      let base = accent ? ACC2 : CUBE, shade = accent ? ACC2_SH : CUBE_SH;
      if (heat > 0.01) {
        const to = accent ? mix(ACC2, [255, 255, 255], 0.5) : ACC2;
        base = mix(base, to, heat); shade = mix(shade, to, heat * 0.6);
      }
      const r = 2 * s * ROUND;
      if (s > 2) {
        g.fillStyle = SHADOW;
        g.beginPath(); g.roundRect(-s, -s + s * 0.18, 2 * s, 2 * s, r); g.fill();
      }
      const grad = g.createLinearGradient(0, -s, 0, s);
      grad.addColorStop(0, rgb(base));
      grad.addColorStop(SHADE_FROM, rgb(base));
      grad.addColorStop(1, rgb(shade));
      g.fillStyle = grad;
      g.beginPath(); g.roundRect(-s, -s, 2 * s, 2 * s, r); g.fill();
      if (s > 2) {
        const b = Math.max(1, s * 0.22);
        g.fillStyle = `rgba(255,255,255,${SHINE})`;
        g.beginPath(); g.roundRect(-s + r * 0.6, -s + b * 0.4, 2 * s - r * 1.2, b, b / 2); g.fill();
      }
    }
  }

  // ------------------------------------------------------------ mouse
  function onMove(e) {
    if (ctx.powerSaver || reaction === 0) return;
    const r = canvas.getBoundingClientRect(), x = e.clientX - r.left, y = e.clientY - r.top, now = performance.now();
    field = { x, y };
    if (lastMove && now - lastMove.t < 100) {
      const dt = Math.max(8, now - lastMove.t) / 1000;
      let mvx = (x - lastMove.x) / dt, mvy = (y - lastMove.y) / dt;
      const raw = Math.hypot(mvx, mvy), speed = Math.min(4000, raw);
      if (raw > 0) { mvx *= speed / raw; mvy *= speed / raw; }
      const R = RADIUS * P, hard = Math.max(0, speed - 350) / 2500; // only a fast sweep shakes
      for (const q of cubes) {
        const d = Math.hypot(homeX(q) + q.x - x, homeY(q) + q.y - y);
        if (d >= R) continue;
        const f = (1 - d / R) ** 2 * reaction;
        q.fly = false;
        q.vx += mvx * 0.22 * SHAKE * f; q.vy += mvy * 0.22 * SHAKE * f; // dragged along a little
        const j = SHAKE * f * hard * P * 22, ang = Math.random() * 2 * Math.PI;
        q.vx += Math.cos(ang) * j; q.vy += Math.sin(ang) * j;           // random jolt
        q.va += (Math.random() - 0.5) * 2 * SPIN * f * hard * 14;       // tumble
      }
    }
    lastMove = { x, y, t: now };
    kick();
  }
  function onLeave() { field = null; lastMove = null; kick(); }
  // Listen on the root, not the canvas: the canvas overhangs neighbouring widgets and must not
  // take their mouse input (it has pointer-events: none). Coordinates still map to the canvas.
  root.addEventListener("pointermove", onMove);
  root.addEventListener("pointerleave", onLeave);

  // ------------------------------------------------------------ clock
  const wdFmt = new Intl.DateTimeFormat(undefined, { weekday: "short" });
  const dmFmt = new Intl.DateTimeFormat(undefined, { day: "2-digit", month: "short" });
  const [wdEl, dmEl] = dateEl.children;
  const cap = (str) => str.replace(/\./g, "").replace(/\p{L}+/gu, (w) => w[0].toUpperCase() + w.slice(1));
  function tick(animate = true) {
    clearTimeout(timer);
    // A frame requested over a second ago never ran (page hidden/suspended, rAF paused): settle
    // instantly so the new time is still drawn instead of waiting on a frame that may not come.
    if (raf && performance.now() - rafAt > 1000) settleNow();
    const now = new Date();
    const seconds = ctx.settings.showSeconds !== false && !ctx.powerSaver;
    const parts = new Intl.DateTimeFormat(undefined, { hour: "2-digit", minute: "2-digit", second: seconds ? "2-digit" : undefined })
      .formatToParts(now);
    const get = (type) => parts.find((p) => p.type === type)?.value.padStart(2, "0") ?? "00";
    setText(`${get("hour")}:${get("minute")}`, seconds ? get("second") : "", animate);
    // Short names with a capital first letter ("Tue" / "Dec 08"), even in locales that write them
    // lowercase; no abbreviation dots. 12-hour locales: no AM/PM (owner's choice).
    wdEl.textContent = cap(wdFmt.format(now));
    dmEl.textContent = cap(dmFmt.format(now));
    const delay = seconds
      ? 1000 - now.getMilliseconds() + 5
      : 60000 - now.getSeconds() * 1000 - now.getMilliseconds() + 5;
    timer = setTimeout(tick, delay);
  }

  ctx.onPowerChange(() => { settleNow(); tick(false); });
  // Mood change: new token colours; layout() repaints the unlit cells and the cubes.
  ctx.onLookChange?.(() => { readColours(); layout(); });
  const ro = new ResizeObserver(() => layout());
  ro.observe(root);
  tick(false);

  return {
    unmount() {
      clearTimeout(timer);
      cancelAnimationFrame(raf);
      ro.disconnect();
      root.removeEventListener("pointermove", onMove);
      root.removeEventListener("pointerleave", onLeave);
    },
  };
}
