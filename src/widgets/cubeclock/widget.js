// Cube clock: HH:MM(:SS) in a 5×7 dot-matrix font where every dot is a small pseudo-3D cube on one
// <canvas>. The cursor pushes nearby cubes away, a fast sweep shakes and tumbles them, and springs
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
const cellsOf = (ch) => FONT[ch].flatMap((row, r) => [...row].flatMap((b, c) => (b === "1" ? [[c, r]] : [])));

// Look and feel, tuned on the preview bench. Sizes are fractions of the cell pitch, so they scale
// with the widget.
const GAP = 0.16;        // space between cubes
const DEPTH = 0.32;      // how far the receding faces stick out
const GHOST = 0.05;      // alpha of unlit cells (0 = hidden)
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
  root.innerHTML = `<canvas aria-label="Clock"></canvas><div class="date"></div>`;
  const canvas = root.querySelector("canvas");
  const dateEl = root.querySelector(".date");
  const g = canvas.getContext("2d");
  dateEl.hidden = ctx.settings.showDate === false;

  const reaction = Math.max(0, Math.min(3, Number(ctx.settings.reaction ?? 1) || 0));
  const changeMode = ["fly", "pop", "snap"].includes(ctx.settings.digitChange) ? ctx.settings.digitChange : "fly";
  const glow = ctx.settings.glow !== false;
  const css = getComputedStyle(root);
  const INK = hex(css.getPropertyValue("--ink-1"), [238, 240, 242]);
  const ACC = hex(css.getPropertyValue("--accent"), [255, 106, 43]);
  const BG = hex(css.getPropertyValue("--bg-base"), [10, 11, 12]);

  let slots = [], cubes = [], ghosts = [], cols = 0, text = "";
  let P = 10, ox = 0, oy = 0, dpr = 1, cssW = 0, cssH = 0;
  let field = null, lastMove = null, raf = 0, rafAt = 0, lastT = 0, timer = 0;

  // ------------------------------------------------------------ model
  function buildSlots(t) {
    slots = []; cubes = []; let c = 0;
    for (const ch of t) {
      slots.push({ col: c, glyph: null, colon: ch === ":", cubes: [] });
      c += (ch === ":" ? 1 : 5) + 1;
    }
    cols = c - 1;
    ghosts = GHOST > 0 ? slots.flatMap((s) => (s.colon ? [] : Array.from({ length: 35 }, (_, i) => [s.col + (i % 5), (i / 5) | 0]))) : [];
  }

  function spawn(slot, c, r, s) {
    const q = { hx: slot.col + c, hy: r, x: 0, y: 0, vx: 0, vy: 0, a: 0, va: 0, s, st: 1, slot, dying: false, fly: false };
    slot.cubes.push(q); cubes.push(q);
  }

  function prune() {
    const dead = (q) => q.dying && q.s < 0.02;
    if (!cubes.some(dead)) return;
    cubes = cubes.filter((q) => !dead(q));
    for (const s of slots) s.cubes = s.cubes.filter((q) => !dead(q));
  }

  /** Show "HH:MM" or "HH:MM:SS"; only glyphs that changed get new cubes. */
  function setText(t, animate) {
    if (t.length !== text.length || [...t].some((ch, i) => (ch === ":") !== (text[i] === ":"))) {
      buildSlots(t); layout(); animate = false;
    }
    text = t;
    const mode = animate && !ctx.powerSaver ? changeMode : "snap";
    [...t].forEach((ch, i) => {
      const slot = slots[i];
      if (slot.glyph === ch) return;
      slot.glyph = ch;
      const want = cellsOf(ch);
      const key = (c, r) => c * 10 + r;
      const held = new Map(slot.cubes.filter((q) => !q.dying).map((q) => [key(q.hx - slot.col, q.hy), q]));
      const arriving = want.filter(([c, r]) => !held.delete(key(c, r))); // cells already held stay put
      const leaving = [...held.values()];
      if (mode === "fly") {
        // Each new cell takes the nearest freed cube; it keeps its on-screen spot and its spring
        // carries it to the new home. Cells left over pop in.
        for (const [c, r] of arriving) {
          let best = -1, bd = Infinity;
          leaving.forEach((q, j) => {
            const d = (q.hx - slot.col - c) ** 2 + (q.hy - r) ** 2;
            if (d < bd) { bd = d; best = j; }
          });
          if (best < 0) { spawn(slot, c, r, 0); continue; }
          const q = leaving.splice(best, 1)[0];
          q.x += (q.hx - slot.col - c) * P; q.y += (q.hy - r) * P;
          q.hx = slot.col + c; q.hy = r; q.fly = true;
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
    const r = canvas.getBoundingClientRect();
    cssW = r.width; cssH = r.height; dpr = devicePixelRatio || 1;
    canvas.width = Math.max(1, Math.round(cssW * dpr));
    canvas.height = Math.max(1, Math.round(cssH * dpr));
    const extra = (1 - GAP) * DEPTH * 0.71; // receding faces stick out up-right; keep them inside
    P = Math.max(2, Math.min(cssW / (cols + extra + 0.4), cssH / (7 + extra + 0.4)));
    ox = (cssW - cols * P) / 2 - (extra * P) / 2;
    oy = (cssH - 7 * P) / 2 + (extra * P) / 2;
    for (const q of cubes) { q.x = q.y = q.vx = q.vy = 0; }
    draw();
  }

  // ------------------------------------------------------------ physics
  function step(dt) {
    const R = RADIUS * P, push = PUSH * reaction * P;
    let moving = false;
    for (const q of cubes) {
      const k = q.fly ? FLY_STIFFNESS : STIFFNESS, z = q.fly ? FLY_BOUNCE : BOUNCE;
      const c = 2 * z * Math.sqrt(k), ka = k * 1.3, ca = 2 * z * Math.sqrt(ka);
      let ax = -k * q.x - c * q.vx, ay = -k * q.y - c * q.vy;
      if (field && push > 0) {
        // A force that balances the spring at `push` px from home right under the cursor.
        const dx = ox + (q.hx + 0.5) * P - field.x, dy = oy + (q.hy + 0.5) * P - field.y, d = Math.hypot(dx, dy);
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
    if (moving && !ctx.powerSaver) raf = requestAnimationFrame(frame);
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
    const size = P * (1 - GAP), dep = size * DEPTH * 0.71, DX = dep, DY = -dep;
    if (ghosts.length) {
      g.fillStyle = `rgba(255,255,255,${GHOST})`;
      for (const [c, r] of ghosts) g.fillRect(ox + (c + 0.5) * P - size / 2, oy + (r + 0.5) * P - size / 2, size, size);
    }
    const geo = cubes.map((q) => {
      const s = (size * q.s) / 2, cx = ox + (q.hx + 0.5) * P + q.x, cy = oy + (q.hy + 0.5) * P + q.y;
      const co = Math.cos(q.a), si = Math.sin(q.a);
      const pts = [[-s, -s], [s, -s], [s, s], [-s, s]].map(([x, y]) => [cx + x * co - y * si, cy + x * si + y * co]);
      const heat = glow ? Math.min(1, Math.hypot(q.x, q.y) / (P * 0.9) + Math.hypot(q.vx, q.vy) / (P * 16)) : 0;
      return { pts, base: heat > 0.01 ? mix(INK, ACC, heat) : INK, s };
    });
    // Pass 1: receding faces. All cubes share one front plane, so every receding face lies behind
    // every front face: drawing all of them first gives correct overlap without sorting.
    for (const { pts, base, s } of geo) {
      if (s < 0.3 || dep < 0.3) continue;
      for (let i = 0; i < 4; i++) {
        const p = pts[i], n = pts[(i + 1) % 4], nx = n[1] - p[1], ny = p[0] - n[0]; // outward normal
        if (nx * DX + ny * DY <= 0) continue;                                       // faces away
        const up = Math.max(0, -ny / Math.hypot(nx, ny));                          // tops lighter than sides
        g.fillStyle = rgb(mix(BG, base, 0.26 + 0.3 * up));
        g.beginPath(); g.moveTo(p[0], p[1]); g.lineTo(n[0], n[1]);
        g.lineTo(n[0] + DX, n[1] + DY); g.lineTo(p[0] + DX, p[1] + DY); g.fill();
      }
    }
    // Pass 2: front faces.
    for (const { pts, base, s } of geo) {
      if (s < 0.3) continue;
      g.fillStyle = rgb(base);
      g.beginPath(); g.moveTo(pts[0][0], pts[0][1]);
      for (let i = 1; i < 4; i++) g.lineTo(pts[i][0], pts[i][1]);
      g.fill();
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
        const d = Math.hypot(ox + (q.hx + 0.5) * P + q.x - x, oy + (q.hy + 0.5) * P + q.y - y);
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
  canvas.addEventListener("pointermove", onMove);
  canvas.addEventListener("pointerleave", onLeave);

  // ------------------------------------------------------------ clock
  const dateFmt = new Intl.DateTimeFormat(undefined, { weekday: "long", day: "numeric", month: "long", year: "numeric" });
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
    const period = parts.find((p) => p.type === "dayPeriod")?.value; // 12-hour locales: AM/PM goes on the date line
    setText(`${get("hour")}:${get("minute")}${seconds ? ":" + get("second") : ""}`, animate);
    dateEl.textContent = dateFmt.format(now) + (period ? ` · ${period}` : "");
    const delay = seconds
      ? 1000 - now.getMilliseconds() + 5
      : 60000 - now.getSeconds() * 1000 - now.getMilliseconds() + 5;
    timer = setTimeout(tick, delay);
  }

  ctx.onPowerChange(() => { settleNow(); tick(false); });
  const ro = new ResizeObserver(() => layout());
  ro.observe(canvas);
  tick(false);

  return {
    unmount() {
      clearTimeout(timer);
      cancelAnimationFrame(raf);
      ro.disconnect();
      canvas.removeEventListener("pointermove", onMove);
      canvas.removeEventListener("pointerleave", onLeave);
    },
  };
}
