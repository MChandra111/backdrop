// Timer widget: visual focus timer (shrinking ring + digits) and a stopwatch for flowtime.
// Presets start with one click. At zero nothing is forced: "Keep going" switches to counting up
// (the stopwatch continues from the focus time), "Break 5" starts a short break, "Stop" resets.
//
// Times are stored as absolute timestamps (endAt/startAt), so the display is right after a
// reload, a suspend under a fullscreen app, or sleep. The countdown's notification is scheduled
// on the host (ctx.setAlarm), which keeps running while this page is suspended.
const PRESETS = [5, 10, 15, 25];
const BREAK_MIN = 5;
const RING_R = 52;
const RING_C = 2 * Math.PI * RING_R;

export function mount(root, ctx) {
  const defaultMs = Math.min(24 * 60, Math.max(1, Number(ctx.settings.defaultMinutes) || 10)) * 60000;
  const doneText = String(ctx.settings.doneText || "Time's up — keep going, take a break, or stop");
  const s = load();
  const save = () => ctx.storage.set("state", s);

  root.innerHTML = `
    <div class="dial">
      <svg viewBox="0 0 120 120" aria-hidden="true">
        <circle class="track" cx="60" cy="60" r="${RING_R}"></circle>
        <circle class="disc" cx="60" cy="60" r="${RING_R}"></circle>
        <circle class="ring" cx="60" cy="60" r="${RING_R}" transform="rotate(-90 60 60)"
                stroke-dasharray="${RING_C}"></circle>
      </svg>
      <div class="center"><div class="display num"></div><div class="caption"></div></div>
    </div>
    <div class="side">
      <div class="tabs"><button data-mode="countdown">Timer</button><button data-mode="stopwatch">Stopwatch</button></div>
      <div class="row controls"></div>
    </div>`;
  const display = root.querySelector(".display");
  const caption = root.querySelector(".caption");
  const ring = root.querySelector(".ring");
  const disc = root.querySelector(".disc");
  const controls = root.querySelector(".controls");
  let timer = 0;

  /** Stored state, migrated from the Phase 4 shape ({mode, cd:{durationMs,endAt,remainingMs}, sw}). */
  function load() {
    const v = ctx.storage.get("state", null);
    const num = (x, d) => (Number.isFinite(x) ? x : d);
    const durationMs = num(v?.cd?.durationMs, defaultMs);
    return {
      mode: v?.mode === "stopwatch" ? "stopwatch" : "countdown",
      cd: {
        durationMs,
        endAt: num(v?.cd?.endAt, null),
        remainingMs: num(v?.cd?.remainingMs, durationMs),
        kind: v?.cd?.kind === "break" ? "break" : "focus",
        // Last focus length, so "Back to it" after a break restarts the same amount.
        focusMs: num(v?.cd?.focusMs, durationMs),
      },
      sw: { startAt: num(v?.sw?.startAt, null), elapsedMs: num(v?.sw?.elapsedMs, 0) },
    };
  }

  const now = () => Date.now();
  const cdRemaining = () => (s.cd.endAt != null ? Math.max(0, s.cd.endAt - now()) : s.cd.remainingMs);
  const swElapsed = () => s.sw.elapsedMs + (s.sw.startAt != null ? now() - s.sw.startAt : 0);
  const finished = () => s.cd.endAt == null && s.cd.remainingMs <= 0;
  const running = () => (s.mode === "countdown" ? s.cd.endAt != null : s.sw.startAt != null);

  function fmt(ms, ceil) {
    const total = ceil ? Math.ceil(ms / 1000) : Math.floor(ms / 1000);
    const h = Math.floor(total / 3600), m = Math.floor((total % 3600) / 60), sec = total % 60;
    const mm = String(m).padStart(2, "0"), ss = String(sec).padStart(2, "0");
    return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
  }

  function button(label, onClick, cls = "", title = "") {
    const b = document.createElement("button");
    b.textContent = label;
    b.className = cls;
    if (title) b.title = title;
    b.addEventListener("click", () => { onClick(); save(); render(); });
    return b;
  }

  // ------------------------------------------------------------------ actions

  function startCountdown(ms, kind) {
    s.mode = "countdown";
    s.cd.kind = kind;
    s.cd.durationMs = ms;
    if (kind === "focus") s.cd.focusMs = ms;
    s.cd.remainingMs = ms;
    s.cd.endAt = now() + ms;
    ctx.setAlarm(s.cd.endAt, kind === "break" ? "Break's over — ready when you are" : doneText);
  }

  function pauseCountdown() {
    s.cd.remainingMs = cdRemaining();
    s.cd.endAt = null;
    ctx.setAlarm(null);
  }

  function resumeCountdown() {
    s.cd.endAt = now() + s.cd.remainingMs;
    ctx.setAlarm(s.cd.endAt, s.cd.kind === "break" ? "Break's over — ready when you are" : doneText);
  }

  function stopCountdown() {
    s.cd.endAt = null;
    s.cd.kind = "focus";
    s.cd.durationMs = s.cd.focusMs;
    s.cd.remainingMs = s.cd.durationMs;
    ctx.setAlarm(null);
  }

  /** "Keep going": carry on in flow, counting up from the focus time already spent. */
  function keepGoing() {
    const spent = s.cd.durationMs;
    stopCountdown();
    s.mode = "stopwatch";
    s.sw.elapsedMs = spent;
    s.sw.startAt = now();
  }

  function addFive() {
    s.cd.durationMs += 5 * 60000;
    if (s.cd.endAt != null) {
      s.cd.endAt += 5 * 60000;
      ctx.setAlarm(s.cd.endAt, s.cd.kind === "break" ? "Break's over — ready when you are" : doneText);
    } else {
      s.cd.remainingMs += 5 * 60000;
    }
  }

  // ------------------------------------------------------------------ rendering

  function renderControls() {
    controls.replaceChildren();
    if (s.mode === "countdown") {
      if (finished()) {
        if (s.cd.kind === "break") {
          controls.append(
            button(`Back to it (${Math.round(s.cd.focusMs / 60000)} min)`, () => startCountdown(s.cd.focusMs, "focus"), "primary"),
            button("Stop", stopCountdown));
        } else {
          controls.append(
            button("Keep going", keepGoing, "primary", "Stay in flow: count up from here"),
            button(`Break ${BREAK_MIN}`, () => startCountdown(BREAK_MIN * 60000, "break")),
            button("Stop", stopCountdown));
        }
        return;
      }

      const isRunning = s.cd.endAt != null;
      const idle = !isRunning && s.cd.remainingMs === s.cd.durationMs;
      if (idle) {
        // One click starts: the presets are the main controls.
        for (const m of PRESETS) {
          const cls = m * 60000 === s.cd.durationMs ? "preset primary" : "preset";
          controls.append(button(String(m), () => startCountdown(m * 60000, "focus"), cls, `Start ${m} minutes`));
        }
        if (!PRESETS.includes(s.cd.durationMs / 60000)) {
          controls.append(button("Start", () => startCountdown(s.cd.durationMs, "focus"), "primary"));
        }
      } else {
        controls.append(
          button(isRunning ? "Pause" : "Resume", isRunning ? pauseCountdown : resumeCountdown, "primary"),
          button("+5", addFive, "", "5 more minutes"),
          button("Stop", stopCountdown));
      }
    } else {
      const isRunning = s.sw.startAt != null;
      controls.append(
        button(isRunning ? "Pause" : "Start", () => {
          if (isRunning) { s.sw.elapsedMs = swElapsed(); s.sw.startAt = null; }
          else { s.sw.startAt = now(); }
        }, "primary"),
        button("Reset", () => { s.sw.startAt = null; s.sw.elapsedMs = 0; }));
    }
  }

  // Full redraw after a user action (buttons change with the state).
  function render() {
    renderControls();
    update();
  }

  /** Ring = fraction of the time left (countdown) or of the current hour (stopwatch). */
  function setRing(fraction) {
    const f = Math.min(1, Math.max(0, fraction));
    ring.style.strokeDashoffset = String(RING_C * (1 - f));
    // The filled disc shrinks with the ring: time you can see leaving.
    disc.style.transform = `scale(${0.15 + 0.85 * f})`;
  }

  // Display-only refresh; this is what ticks. Buttons are NOT rebuilt here (except once when the
  // countdown reaches zero): replacing a button between mousedown and mouseup swallows the click.
  function update() {
    clearTimeout(timer);
    for (const b of root.querySelectorAll(".tabs button")) b.classList.toggle("active", b.dataset.mode === s.mode);
    root.classList.toggle("break", s.mode === "countdown" && s.cd.kind === "break");

    if (s.mode === "countdown") {
      const left = cdRemaining();
      if (s.cd.endAt != null && left <= 0) {
        // Reached zero: freeze and offer the choices; the host shows the notification.
        s.cd.endAt = null;
        s.cd.remainingMs = 0;
        save();
        renderControls();
      }
      display.textContent = fmt(left, true);
      setRing(s.cd.durationMs > 0 ? left / s.cd.durationMs : 0);
      caption.textContent = finished()
        ? (s.cd.kind === "break" ? "Break over" : "Time's up")
        : s.cd.kind === "break" ? "Break" : s.cd.endAt != null ? "Focus" : left === s.cd.durationMs ? "Pick minutes" : "Paused";
      root.classList.toggle("done", finished());
    } else {
      const elapsed = swElapsed();
      display.textContent = fmt(elapsed, false);
      setRing((elapsed % 3600000) / 3600000);
      caption.textContent = s.sw.startAt != null ? "In flow" : elapsed > 0 ? "Paused" : "Count up";
      root.classList.remove("done");
    }

    if (running()) {
      // Tick only while something runs; idle otherwise. Coarser under battery saver.
      timer = setTimeout(update, ctx.powerSaver ? 1000 : 250);
    }
  }

  for (const b of root.querySelectorAll(".tabs button")) {
    b.addEventListener("click", () => { s.mode = b.dataset.mode; save(); render(); });
  }

  ctx.onPowerChange(() => render());
  render();
  return { unmount: () => clearTimeout(timer) };
}
