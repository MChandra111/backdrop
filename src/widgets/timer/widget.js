// Pomodoro widget: focus → short break → … → long break after every N focus rounds, each phase
// starting by itself. Shrinking ring + digits, round dots for the current set, "N today".
//
// Nothing here relies on page timers running: the state is an anchor (phase index k + the epoch ms
// that phase started), and the current phase is derived by walking phase lengths from the anchor
// to "now". So the widget is right after a reload, a suspend under a fullscreen app, or sleep.
// The notifications are a chain of host alarms (ctx.setAlarm with a list), one per upcoming phase
// end, scheduled whenever the plan changes — the host fires them even while this page is frozen.
const RING_R = 52;
const RING_C = 2 * Math.PI * RING_R;
const MAX_CHAIN = 32;          // host limit per widget instance
const TOP_UP_BELOW = 6;        // endless mode: re-send the chain when fewer phase ends remain

export function mount(root, ctx) {
  const minutes = (v, d) => Math.min(24 * 60, Math.max(1, Number(v) || d));
  const lenMs = {
    focus: minutes(ctx.settings.focusMinutes, 25) * 60000,
    short: minutes(ctx.settings.shortBreakMinutes, 5) * 60000,
    long: minutes(ctx.settings.longBreakMinutes, 15) * 60000,
  };
  const rounds = Math.min(12, Math.max(1, Math.round(Number(ctx.settings.rounds) || 4)));
  const stopAfterSet = ctx.settings.stopAfterSet !== false;
  const setLen = 2 * rounds; // phases per set: focus, break, focus, break, …, focus, long break

  const s = load();
  const save = () => ctx.storage.set("pomodoro", s);

  root.innerHTML = `
    <div class="dial">
      <svg viewBox="0 0 120 120" aria-hidden="true">
        <circle class="track" cx="60" cy="60" r="${RING_R}"></circle>
        <circle class="disc" cx="60" cy="60" r="${RING_R}"></circle>
        <circle class="ring" cx="60" cy="60" r="${RING_R}" transform="rotate(-90 60 60)"
                stroke-dasharray="${RING_C}"></circle>
      </svg>
      <div class="center"><div class="tomato" aria-hidden="true">🍅</div><div class="display num"></div><div class="caption"></div></div>
    </div>
    <div class="side">
      <div class="title">Pomodoro</div>
      <div class="dots"></div>
      <div class="today"></div>
      <div class="row controls"></div>
    </div>`;
  const display = root.querySelector(".display");
  const caption = root.querySelector(".caption");
  const ring = root.querySelector(".ring");
  const disc = root.querySelector(".disc");
  const dots = root.querySelector(".dots");
  const today = root.querySelector(".today");
  const controls = root.querySelector(".controls");
  let tick = 0, midnight = 0;
  let chainEnds = [];      // phase ends currently scheduled on the host (this page's view)
  let shownKey = "";       // status|k last rendered into the controls

  /** status: idle | running | paused. k: phase index (counts across sets). */
  function load() {
    const v = ctx.storage.get("pomodoro", null);
    const num = (x, d) => (Number.isFinite(x) ? x : d);
    return {
      status: ["running", "paused"].includes(v?.status) ? v.status : "idle",
      k: Math.max(0, Math.floor(num(v?.k, 0))),
      phaseStart: num(v?.phaseStart, 0),
      remainingMs: num(v?.remainingMs, 0),
      setDone: !!v?.setDone,
      day: typeof v?.day === "string" ? v.day : "",
      count: Math.max(0, num(v?.count, 0)),
    };
  }

  // ------------------------------------------------------------------ the cycle

  const now = () => Date.now();
  /** focus | short | long for phase index k. */
  function kindOf(k) {
    const i = k % setLen;
    return i % 2 === 0 ? "focus" : i === setLen - 1 ? "long" : "short";
  }
  const dur = (k) => lenMs[kindOf(k)];
  const endsSet = (k) => k % setLen === setLen - 1;
  const dayKey = (ms) => {
    const d = new Date(ms);
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  };

  /** A focus phase finished at `end`: count it for that (local) day. */
  function credit(end) {
    const key = dayKey(end);
    if (key !== s.day) { s.day = key; s.count = 0; }
    s.count++;
  }

  /** Walk the running cycle forward to `now`. Returns true if the phase changed. */
  function catchUp() {
    if (s.status !== "running") return false;
    let moved = false;
    while (now() >= s.phaseStart + dur(s.k)) {
      const end = s.phaseStart + dur(s.k);
      if (kindOf(s.k) === "focus") credit(end);
      moved = true;
      if (stopAfterSet && endsSet(s.k)) {
        // One full set done: wait at the start of the next one.
        s.k++;
        s.status = "idle";
        s.setDone = true;
        break;
      }
      s.k++;
      s.phaseStart = end; // auto-start: the next phase began exactly when this one ended
    }
    if (moved) save();
    return moved;
  }

  /** Text announcing the change at the end of phase k. */
  function endText(k) {
    const next = kindOf(k + 1);
    const mins = (ms) => `${Math.round(ms / 60000)} min`;
    if (kindOf(k) === "focus") {
      return next === "long"
        ? `${rounds} pomodoros done — long break, ${mins(lenMs.long)}`
        : `Pomodoro done — break, ${mins(lenMs.short)}`;
    }
    if (kindOf(k) === "long" && stopAfterSet) return "Long break over — set complete";
    return `Break over — focus, ${mins(lenMs.focus)}`;
  }

  /** (Re)schedule the host's notification chain from the current phase on. */
  function scheduleChain() {
    chainEnds = [];
    if (s.status !== "running") { ctx.setAlarm(null); return; }
    const list = [];
    let k = s.k, end = s.phaseStart + dur(k);
    while (list.length < MAX_CHAIN) {
      if (end > now()) { list.push({ at: end, text: endText(k) }); chainEnds.push(end); }
      if (stopAfterSet && endsSet(k)) break;
      k++;
      end += dur(k);
    }
    ctx.setAlarm(list);
  }

  // ------------------------------------------------------------------ actions

  function start() {
    s.status = "running";
    s.setDone = false;
    s.phaseStart = now();
  }

  function pause() {
    catchUp();
    if (s.status !== "running") return;
    s.remainingMs = Math.max(0, s.phaseStart + dur(s.k) - now());
    s.status = "paused";
  }

  function resume() {
    // Continue the phase where it stopped: shift its start so remainingMs is left.
    s.status = "running";
    s.phaseStart = now() - (dur(s.k) - s.remainingMs);
  }

  function skip() {
    catchUp();
    const wasPaused = s.status === "paused";
    if (stopAfterSet && endsSet(s.k)) { reset(); s.setDone = true; return; } // skipped the long break
    s.k++;
    if (wasPaused) s.remainingMs = dur(s.k);
    else { s.status = "running"; s.phaseStart = now(); s.setDone = false; }
  }

  function reset() {
    s.status = "idle";
    s.k = 0;
    s.setDone = false;
  }

  function button(label, onClick, cls = "", title = "") {
    const b = document.createElement("button");
    b.textContent = label;
    b.className = cls;
    if (title) b.title = title;
    b.addEventListener("click", () => { onClick(); save(); scheduleChain(); render(); });
    return b;
  }

  // ------------------------------------------------------------------ rendering

  function fmt(ms) {
    const total = Math.ceil(ms / 1000);
    const h = Math.floor(total / 3600), m = Math.floor((total % 3600) / 60), sec = total % 60;
    const mm = String(m).padStart(2, "0"), ss = String(sec).padStart(2, "0");
    return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
  }

  function renderControls() {
    shownKey = `${s.status}|${s.k}`;
    controls.replaceChildren();
    if (s.status === "idle") {
      controls.append(button(s.setDone ? "Start again" : "Start", start, "primary"));
      if (s.k % setLen !== 0) controls.append(button("Reset", reset, "", "Back to round 1"));
    } else {
      controls.append(
        s.status === "running" ? button("Pause", pause, "primary") : button("Resume", resume, "primary"),
        button("Skip", skip, "", "End this phase now"),
        button("Reset", reset, "", "Stop and go back to round 1"));
    }
  }

  function renderDots() {
    const i = s.k % setLen;
    const done = Math.floor(i / 2) + (i % 2); // focus rounds finished in this set
    const current = s.status !== "idle" && kindOf(s.k) === "focus" ? Math.floor(i / 2) : -1;
    dots.replaceChildren();
    for (let r = 0; r < rounds; r++) {
      const d = document.createElement("span");
      d.className = r < done ? "dot done" : r === current ? "dot current" : "dot";
      d.textContent = "🍅";
      dots.append(d);
    }
    dots.title = `${done} of ${rounds} before the long break`;
  }

  function render() {
    renderControls();
    update();
  }

  /** Ring = fraction of the phase left. */
  function setRing(fraction) {
    const f = Math.min(1, Math.max(0, fraction));
    ring.style.strokeDashoffset = String(RING_C * (1 - f));
    disc.style.transform = `scale(${0.15 + 0.85 * f})`;
  }

  // Display refresh; this is what ticks. Buttons are only rebuilt when the phase or status changed
  // (replacing a button between mousedown and mouseup would swallow the click).
  function update() {
    clearTimeout(tick);
    catchUp();
    if (`${s.status}|${s.k}` !== shownKey) renderControls();

    const kind = kindOf(s.k);
    const left = s.status === "running" ? s.phaseStart + dur(s.k) - now()
      : s.status === "paused" ? s.remainingMs : dur(s.k);
    display.textContent = fmt(Math.max(0, left));
    setRing(left / dur(s.k));
    const label = { focus: "Focus", short: "Break", long: "Long break" }[kind];
    caption.textContent = s.status === "paused" ? "Paused"
      : s.status === "idle" ? (s.setDone ? "Set done" : "Ready") : label;
    root.classList.toggle("break", kind !== "focus" && s.status !== "idle");
    root.classList.toggle("idle", s.status === "idle");
    root.classList.toggle("running", s.status === "running"); // the dial breathes (CSS)
    renderDots();
    const n = s.day === dayKey(now()) ? s.count : 0;
    today.textContent = n === 1 ? "1 pomodoro today" : `${n} pomodoros today`;

    if (s.status === "running") {
      // Endless mode: keep the host's chain stocked. Done mid-phase (≥ 5 s after a change) so a
      // re-send can never cancel the alarm for a phase end the host is just about to fire.
      const ahead = chainEnds.filter((e) => e > now()).length;
      if (!stopAfterSet && ahead < TOP_UP_BELOW && now() - s.phaseStart > 5000) scheduleChain();
      // Tick only while running; coarser under battery saver.
      tick = setTimeout(update, ctx.powerSaver ? 1000 : 250);
    }
  }

  // "N today" must reset at local midnight even when nothing ticks: one one-shot timer.
  function armMidnight() {
    const next = new Date();
    next.setHours(24, 0, 2, 0);
    midnight = setTimeout(() => { update(); armMidnight(); }, next - new Date());
  }

  ctx.onPowerChange(() => update());
  catchUp();
  scheduleChain(); // after a reload/restart the host has no alarms (or stale ones): re-send
  render();
  armMidnight();
  return {
    unmount: () => {
      clearTimeout(tick);
      clearTimeout(midnight);
      ctx.setAlarm(null); // widget removed (or remounted, which re-sends the chain right after)
    },
  };
}
