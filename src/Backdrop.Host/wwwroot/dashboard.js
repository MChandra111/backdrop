// Dashboard shell: receives the widget layout from the host, mounts each widget (an ES module
// exporting mount(root, ctx)) into its own shadow root, positions it on a grid, and lets the user
// move/resize widgets in "Edit layout" mode. No framework, no build step.
//
// Host → page messages: monitor, power, look, pong, layout, usage, prompt-result, folders, sky, scene.
// Page → host: ping, layout-save, alarm, sound, usage-request, prompt, folders-request, folder-open, sky-request.

const webview = window.chrome?.webview;
const gridEl = document.getElementById("grid");

const PAD = 24;          // CSS px margin around the grid
const BOTTOM_RESERVE = 56; // keep the bottom row clear of the taskbar / toolbar

const state = {
  cell: 96,
  gap: 12,
  powerSaver: false,
  mood: "sunroom",   // "sunroom" | "dusk" (Auto is resolved by the host)
  motion: "gentle",  // "still" | "gentle" | "lively"
  editing: false,
  /** @type {Map<string, {spec: any, el: HTMLElement, instance: any, settingsJson: string, powerListeners: Set<Function>, usageListeners: Set<Function>, lookListeners: Set<Function>}>} */
  widgets: new Map(),
};

function send(message) {
  webview?.postMessage(message);
}

// Open ctx.prompt() calls by request id → resolve(text | null).
const pendingPrompts = new Map();
let promptSeq = 0;

/** Ask the host for a line of text (keyboard input never reaches the wallpaper itself). */
function hostPrompt(title, placeholder) {
  if (!webview) {
    // Opened as a plain web page (testing without the host): the browser's own prompt.
    const text = window.prompt(String(title ?? ""), "");
    return Promise.resolve(text && text.trim() ? text.trim().slice(0, 200) : null);
  }
  const id = `p${++promptSeq}`;
  return new Promise((resolve) => {
    // The host answers every prompt, but a newer prompt closes an older one; settle any
    // still-open request with null so no widget awaits forever.
    for (const [oldId, fn] of pendingPrompts) { pendingPrompts.delete(oldId); fn(null); }
    pendingPrompts.set(id, resolve);
    send({ type: "prompt", id, title: String(title ?? ""), placeholder: String(placeholder ?? "") });
  });
}

// The five folder tiles mount at about the same time and each asks for the list; one request
// (one round of folder checks in the host) answers them all.
let foldersRequestTimer = 0;
function requestFolders() {
  if (foldersRequestTimer) return;
  foldersRequestTimer = setTimeout(() => { foldersRequestTimer = 0; send({ type: "folders-request" }); }, 50);
}

// ---------------------------------------------------------------- scene

// Light motes (fireflies at Dusk): created once, then pure CSS. Positions are fixed (no randomness)
// so every monitor and reload looks the same. CSS shows 10 at Gentle, all at Lively, none at Still.
(function addMotes() {
  const scene = document.getElementById("scene");
  const MOTES = 22;
  for (let i = 0; i < MOTES; i++) {
    const m = document.createElement("i");
    m.className = "mote";
    // Spread across the width and over the lower half (above the hills), varied size/speed/phase.
    m.style.left = `${(i * 37 + 5) % 97}%`;
    m.style.top = `${48 + ((i * 29) % 44)}%`;
    m.style.setProperty("--s", `${4 + (i % 4) * 2}px`);
    m.style.setProperty("--d", `${9 + (i % 7)}s`);
    m.style.setProperty("--dl", `-${((i * 1.7) % 12).toFixed(1)}s`);
    m.style.setProperty("--x", `${(i % 2 ? 1 : -1) * (20 + (i % 5) * 18)}px`);
    scene.append(m);
  }
})();

/** The weather now, as faint hints behind the widgets: {kind, heavy, windy}; kind null = plain scene. */
let weather = { kind: null, heavy: false, windy: false };

function drawWeatherHints() {
  const { kind, heavy, windy } = weather;
  if (kind) document.body.dataset.weather = kind; else delete document.body.dataset.weather;
  const pieces = [], front = [];
  const add = (list, cls, style = {}) => {
    const e = document.createElement("div");
    e.className = cls;
    Object.assign(e.style, style);
    list.push(e);
    return e;
  };

  // Extra clouds share one speed, so they keep their distance. Negative delay = already on its way.
  const clouds = { cloud: 4, rain: 4, storm: 5, snow: 4, fog: 2 }[kind] ?? 0;
  for (let i = 0; i < clouds; i++) {
    add(pieces, "cloud", { top: `${6 + ((i * 11) % 23)}%`, width: `${200 + ((i * 70) % 130)}px`, animationDelay: `${-(150 / clouds) * i - 12}s` });
  }
  if (kind === "rain" || kind === "storm" || kind === "snow") {
    const snow = kind === "snow";
    add(front, snow ? "wx-fall snow" : "wx-fall", { backgroundImage: fallTile(snow, heavy) });
  }
  if (kind === "fog") {
    for (let i = 0; i < 3; i++) add(front, "wx-mist", { top: `${52 + i * 14}%`, animationDelay: `${-i * 13}s` });
  }
  if (windy) {
    for (let i = 0; i < 3; i++) {
      add(pieces, "wx-gust", { left: `${12 + i * 30}%`, top: `${22 + ((i * 19) % 40)}%`, animationDelay: `${-i * 3.7}s` })
        .innerHTML = '<svg viewBox="0 -24 80 52"><path d="M0 0H46a9 9 0 1 0-9-9M10 9H66a8 8 0 1 1-8 8"/></svg>';
    }
  }
  document.getElementById("weather").replaceChildren(...pieces);
  document.getElementById("weather-front").replaceChildren(...front);
}

/** A 480 px square of drops or flakes, evenly spread and seamless (see sky/weather.js, tile); the colour comes from the mood's token. */
function fallTile(snow, heavy) {
  const colour = getComputedStyle(document.body).getPropertyValue("--wx-drop").trim();
  const rnd = (i) => { const v = Math.sin(i * 127.1 + 31.7) * 43758.5; return v - Math.floor(v); }; // fixed: same on every monitor
  const count = snow ? 70 : heavy ? 84 : 52;
  let shapes = "";
  for (let i = 0; i < count; i++) {
    const x = Math.round(8 + ((i + rnd(i)) / count) * 464), top = Math.round(((i * 0.618 + rnd(i + 99) * 0.1) % 1) * 480);
    for (const y of top > 450 ? [top, top - 480] : [top]) {
      shapes += snow ? `<circle cx="${x}" cy="${y + 5}" r="${(2 + rnd(i + 7) * 2).toFixed(1)}" fill="#fff"/>`
        : `<path d="M${x} ${y + 2}l-4 18" stroke="${colour}" stroke-width="2.6" stroke-linecap="round"/>`;
    }
  }
  return `url("data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="480" height="480">${shapes}</svg>`)}")`;
}

/** True when one-shot decorative effects may play (not at Still, not under battery saver). */
const effectsOn = () => state.motion !== "still" && !state.powerSaver;

// Ripple shape (Phase 10: the original 3 full-screen rings felt in-your-face). reach = fraction of
// the screen diagonal the rings grow to; peak = their starting opacity.
const RIPPLE = { rings: 2, gap: 0.35, reach: 0.45, peak: 0.5, secs: 1.8 };

/**
 * A soft water ripple from page point (x, y): rings that grow and fade. Small elements scaled
 * up (transform/opacity only, on the compositor); each removes itself when its animation ends,
 * so nothing is left running.
 */
function ripple(x, y) {
  if (!effectsOn() || !Number.isFinite(x) || !Number.isFinite(y)) return;
  const fx = document.getElementById("fx");
  const SIZE = 240; // CSS px before scaling
  const v = RIPPLE;
  const reach = v.reach * Math.hypot(innerWidth, innerHeight);
  for (let i = 0; i < v.rings; i++) {
    const ring = document.createElement("div");
    ring.className = "ripple";
    ring.style.left = `${x - SIZE / 2}px`;
    ring.style.top = `${y - SIZE / 2}px`;
    ring.style.setProperty("--to", ((2 * reach) / SIZE).toFixed(2));
    ring.style.setProperty("--peak", String(v.peak));
    ring.style.animationDuration = `${v.secs}s`;
    ring.style.animationDelay = `${i * v.gap}s`;
    ring.addEventListener("animationend", () => ring.remove(), { once: true });
    fx.append(ring);
  }
}

// ---------------------------------------------------------------- grid geometry

const pitch = () => state.cell + state.gap;
const gridCols = () => Math.max(1, Math.floor((innerWidth - 2 * PAD + state.gap) / pitch()));
const gridRows = () => Math.max(1, Math.floor((innerHeight - PAD - BOTTOM_RESERVE + state.gap) / pitch()));

function place(el, r) {
  el.style.left = `${PAD + r.x * pitch()}px`;
  el.style.top = `${PAD + r.y * pitch()}px`;
  el.style.width = `${r.w * state.cell + (r.w - 1) * state.gap}px`;
  el.style.height = `${r.h * state.cell + (r.h - 1) * state.gap}px`;
}

const overlaps = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
const inBounds = (r) => r.x >= 0 && r.y >= 0 && r.x + r.w <= gridCols() && r.y + r.h <= gridRows();

function fits(rect, ignoreId) {
  if (!inBounds(rect)) return false;
  for (const [id, w] of state.widgets) {
    if (id !== ignoreId && w.spec.x != null && overlaps(rect, w.spec)) return false;
  }
  return true;
}

/** First free spot, scanning from a third of the way across (the left edge is where desktop icons
 *  live) — or from the top-left corner for widgets whose manifest says placement "topLeft". */
function autoPlace(spec) {
  const cols = gridCols(), rows = gridRows();
  // Pass 1: only the area right of the first third. Pass 2: anywhere.
  const passes = spec.placement === "topLeft" ? [0] : [Math.floor(cols / 3), 0];
  for (const minX of passes) {
    for (let y = 0; y + spec.h <= rows; y++) {
      for (let x = minX; x + spec.w <= cols; x++) {
        const r = { x, y, w: spec.w, h: spec.h };
        if (fits(r, spec.instanceId)) return r;
      }
    }
  }
  return { x: 0, y: 0, w: spec.w, h: spec.h }; // grid full: overlap rather than hide it
}

function saveLayout() {
  const items = [...state.widgets.values()]
    .filter((w) => w.spec.x != null)
    .map(({ spec }) => ({ instanceId: spec.instanceId, x: spec.x, y: spec.y, w: spec.w, h: spec.h }));
  send({ type: "layout-save", items });
}

// ---------------------------------------------------------------- widget lifecycle

function makeContext(spec, entry) {
  const prefix = `w:${spec.instanceId}:`;
  return {
    instanceId: spec.instanceId,
    settings: spec.settings ?? {},
    get powerSaver() { return state.powerSaver; },
    /** Called with true/false when battery saver changes. */
    onPowerChange(fn) { entry.powerListeners.add(fn); },
    /** "sunroom" | "dusk": the colour mood in effect (tokens on body already follow it). */
    get mood() { return state.mood; },
    /** "still" | "gentle" | "lively": how much ambient motion the user wants. */
    get motion() { return state.motion; },
    /** Called with {mood, motion} when either changes: for colours read from tokens into a canvas,
     *  or motion done in JS. Plain CSS needs nothing: the tokens switch by themselves. */
    onLookChange(fn) { entry.lookListeners.add(fn); },
    /** Called with {totalSeconds, paused, apps:[{exe,name,seconds,limitSeconds,blocked}]} whenever
     *  the host sends today's usage (each time the desktop comes to the front, and on request). */
    onUsage(fn) { entry.usageListeners.add(fn); },
    /** Ask the host for today's usage now (e.g. right after mount). */
    requestUsage() { send({ type: "usage-request" }); },
    // Per-instance persistent state. localStorage lives in WebView2's user-data folder
    // (%LOCALAPPDATA%\Backdrop\WebView2) and is shared by all monitors (same origin).
    storage: {
      get(key, fallback) {
        try {
          const raw = localStorage.getItem(prefix + key);
          return raw == null ? fallback : JSON.parse(raw);
        } catch { return fallback; }
      },
      set(key, value) { localStorage.setItem(prefix + key, JSON.stringify(value)); },
    },
    /** Ask the host for a tray notification at epoch-ms `at` (null cancels), or pass a list
     *  [{at, text, sound?}, …] (≤ 32) to schedule a chain; sound: "focus-end" | "break-end". Each call replaces this instance's alarms.
     *  Host-side so they still fire while this page is suspended under a fullscreen app. */
    setAlarm(at, text) {
      if (Array.isArray(at)) {
        send({ type: "alarm", id: spec.instanceId, alarms: at.map((a) => ({ at: a.at, text: String(a.text ?? ""), ...(a.sound ? { sound: String(a.sound) } : {}) })) });
      } else {
        send({ type: "alarm", id: spec.instanceId, at, text });
      }
    },
    /** A soft ripple across the wallpaper from page point (x, y) — e.g. a card's centre from
     *  getBoundingClientRect(). Skipped at Still and under battery saver. */
    ripple(x, y) { ripple(x, y); },
    /** The "done" chime, played by the host (Settings → Look → Sounds decides; any motion level). */
    chime() { send({ type: "sound", cue: "done" }); },
    /** Ask the user for one line of text in a small host dialog → Promise<string | null>
     *  (null = cancelled or empty; at most 200 chars). The wallpaper gets no keyboard input. */
    prompt(title, placeholder = "") { return hostPrompt(title, placeholder); },
    /** Called with [{slot, name, set, available}] for all folder slots (Settings → Folders) after
     *  requestFolders(), when the desktop comes to the front and after Settings is saved. */
    onFolders(fn) { entry.folderListeners.add(fn); },
    requestFolders,
    /** Called with the host's {answer: {mode, status, …}, events, eventsRanOut} (StargazingService.Payload)
     *  after requestSky(), on each hourly update and when the desktop comes to the front. */
    onSky(fn) { entry.skyListeners.add(fn); },
    requestSky() { send({ type: "sky-request" }); },
    /** Open folder slot 1…5 in File Explorer (the host keeps the paths). */
    openFolder(slot) { send({ type: "folder-open", slot: Number(slot) }); },
  };
}

async function mountWidget(spec) {
  const el = document.createElement("div");
  el.className = "widget";
  el.dataset.id = spec.instanceId;

  const content = document.createElement("div");
  content.className = "content";
  const shadow = content.attachShadow({ mode: "open" });
  // Shared look first, then the widget's own stylesheet; both scoped to this shadow root.
  shadow.innerHTML = `<link rel="stylesheet" href="/widget-base.css">` +
    (spec.style ? `<link rel="stylesheet" href="${spec.style}">` : "");
  const root = document.createElement("div");
  root.className = "root";
  shadow.append(root);

  const overlay = document.createElement("div");
  overlay.className = "edit-overlay";
  overlay.innerHTML = `<span class="label"></span><div class="resize"></div>`;
  overlay.querySelector(".label").textContent = spec.name;
  overlay.addEventListener("mousedown", (e) => startDrag(e, spec.instanceId, e.target.classList.contains("resize")));

  el.append(content, overlay);
  gridEl.append(el);

  const entry = { spec, el, instance: null, settingsJson: JSON.stringify(spec.settings), powerListeners: new Set(), usageListeners: new Set(), lookListeners: new Set(), folderListeners: new Set(), skyListeners: new Set() };
  state.widgets.set(spec.instanceId, entry);
  place(el, spec);

  try {
    const module = await import(spec.entry);
    if (state.widgets.get(spec.instanceId) !== entry) return; // removed while loading
    entry.instance = (await module.mount(root, makeContext(spec, entry))) ?? null;
  } catch (err) {
    console.error(`Widget ${spec.widgetId} failed`, err);
    root.innerHTML = `<div class="widget-error"></div>`;
    root.firstChild.textContent = `${spec.name}: ${err?.message ?? err}`;
  }
}

function unmountWidget(id) {
  const entry = state.widgets.get(id);
  if (!entry) return;
  state.widgets.delete(id);
  try { entry.instance?.unmount?.(); } catch (err) { console.error(err); }
  entry.el.remove();
}

/** Diff the host's layout against what is mounted: remove, remount on settings change, move. */
function applyLayout(msg) {
  state.cell = msg.grid?.cell ?? state.cell;
  state.gap = msg.grid?.gap ?? state.gap;
  document.body.style.setProperty("--pitch", `${pitch()}px`);
  document.body.style.setProperty("--pad-px", `${PAD}px`); // not --pad: that name is a design token

  const incoming = new Map(msg.widgets.map((w) => [w.instanceId, w]));
  for (const id of [...state.widgets.keys()]) {
    const now = incoming.get(id);
    if (!now || JSON.stringify(now.settings) !== state.widgets.get(id).settingsJson || now.entry !== state.widgets.get(id).spec.entry) {
      unmountWidget(id);
    }
  }

  let placedAny = false;
  for (const spec of msg.widgets) {
    const existing = state.widgets.get(spec.instanceId);
    if (existing) {
      Object.assign(existing.spec, { x: spec.x, y: spec.y, w: spec.w, h: spec.h });
    }
  }
  // Placed widgets first so auto-placement sees them as occupied.
  const ordered = [...msg.widgets].sort((a, b) => (a.x == null) - (b.x == null));
  for (const spec of ordered) {
    if (spec.x == null) {
      Object.assign(spec, autoPlace(spec));
      placedAny = true;
    }
    const existing = state.widgets.get(spec.instanceId);
    if (existing) {
      Object.assign(existing.spec, { x: spec.x, y: spec.y });
      place(existing.el, existing.spec);
    } else {
      mountWidget(spec);
    }
  }

  if (placedAny) saveLayout(); // remember auto-placed positions so they don't move next time
}

// ---------------------------------------------------------------- edit mode (move / resize)

let drag = null;

function startDrag(e, id, resizing) {
  if (e.button !== 0) return;
  e.preventDefault();
  const w = state.widgets.get(id);
  drag = { id, resizing, startX: e.clientX, startY: e.clientY, orig: { ...w.spec, x: w.spec.x, y: w.spec.y }, rect: null };
}

window.addEventListener("mousemove", (e) => {
  if (!drag) return;
  // Forwarded moves carry MK_LBUTTON while the button is held; if the release happened over a
  // window we don't forward to, end the drag at the last valid position.
  if ((e.buttons & 1) === 0) return endDrag();
  const w = state.widgets.get(drag.id);
  if (!w) { drag = null; return; }
  const dx = Math.round((e.clientX - drag.startX) / pitch());
  const dy = Math.round((e.clientY - drag.startY) / pitch());
  const o = drag.orig;
  const rect = drag.resizing
    ? { x: o.x, y: o.y, w: Math.max(1, o.w + dx), h: Math.max(1, o.h + dy) }
    : { x: o.x + dx, y: o.y + dy, w: o.w, h: o.h };
  drag.rect = rect;
  place(w.el, rect);
  w.el.classList.toggle("invalid", !fits(rect, drag.id));
});

window.addEventListener("mouseup", () => endDrag());

function endDrag() {
  if (!drag) return;
  const w = state.widgets.get(drag.id);
  const rect = drag.rect;
  drag = null;
  if (!w) return;
  w.el.classList.remove("invalid");
  if (rect && fits(rect, w.spec.instanceId)) {
    Object.assign(w.spec, rect);
    saveLayout();
  }
  place(w.el, w.spec); // snap (or revert an invalid drop)
}

document.getElementById("editBtn").addEventListener("click", () => {
  state.editing = !state.editing;
  document.body.classList.toggle("editing", state.editing);
  document.getElementById("editBtn").textContent = state.editing ? "Done" : "Edit layout";
});

// ---------------------------------------------------------------- host messages


webview?.addEventListener("message", (e) => {
  const msg = e.data;
  switch (msg?.type) {
    case "monitor":
      // Kept as a data attribute (visible in DevTools) now that the debug label is gone.
      document.body.dataset.monitor = `Display ${msg.display} · ${Math.round(msg.scale * 100)}%`;
      break;
    case "power":
      if (state.powerSaver !== !!msg.saver) {
        state.powerSaver = !!msg.saver;
        document.body.classList.toggle("saver", state.powerSaver);
        for (const w of state.widgets.values()) {
          for (const fn of w.powerListeners) {
            try { fn(state.powerSaver); } catch (err) { console.error(err); }
          }
        }
      }
      break;
    case "look": {
      const mood = msg.mood === "dusk" ? "dusk" : "sunroom";
      const motion = ["still", "gentle", "lively"].includes(msg.motion) ? msg.motion : "gentle";
      if (mood === state.mood && motion === state.motion && document.body.dataset.mood) break;
      state.mood = mood;
      state.motion = motion;
      document.body.dataset.mood = mood;
      document.body.dataset.motion = motion;
      if (weather.kind) drawWeatherHints(); // drop colour follows the mood
      for (const w of state.widgets.values()) {
        for (const fn of w.lookListeners) {
          try { fn({ mood, motion }); } catch (err) { console.error(err); }
        }
      }
      break;
    }
    case "pong":
      console.log(`Host replied #${msg.count} (Display ${msg.display})`);
      break;
    case "layout":
      applyLayout(msg);
      break;
    case "prompt-result": {
      const resolve = pendingPrompts.get(msg.id);
      pendingPrompts.delete(msg.id);
      resolve?.(typeof msg.text === "string" && msg.text.trim() ? msg.text.trim().slice(0, 200) : null);
      break;
    }
    case "usage":
      for (const w of state.widgets.values()) {
        for (const fn of w.usageListeners) {
          try { fn(msg); } catch (err) { console.error(err); }
        }
      }
      break;
    case "sky":
      for (const w of state.widgets.values()) {
        for (const fn of w.skyListeners) {
          try { fn(msg); } catch (err) { console.error(err); }
        }
      }
      break;
    case "scene": {
      const next = { kind: typeof msg.kind === "string" ? msg.kind : null, heavy: !!msg.heavy, windy: !!msg.windy };
      // The host repeats itself each time the desktop comes to the front; don't restart the clouds.
      if (JSON.stringify(next) === JSON.stringify(weather)) break;
      weather = next;
      drawWeatherHints();
      break;
    }
    case "folders": {
      const items = Array.isArray(msg.items) ? msg.items : [];
      for (const w of state.widgets.values()) {
        for (const fn of w.folderListeners) {
          try { fn(items); } catch (err) { console.error(err); }
        }
      }
      break;
    }
  }
});

// The window is resized by the host on display changes; re-apply positions (clamped visually).
window.addEventListener("resize", () => {
  for (const w of state.widgets.values()) place(w.el, w.spec);
});
