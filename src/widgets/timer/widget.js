// Timer widget: countdown + stopwatch. Times are stored as absolute timestamps (endAt/startAt),
// so the display is right after a reload, a suspend under a fullscreen app, or sleep.
// The countdown's notification is scheduled on the host (ctx.setAlarm), which keeps running
// while this page is suspended.
export function mount(root, ctx) {
  const defaultMs = Math.max(1, Number(ctx.settings.defaultMinutes) || 25) * 60000;
  const s = ctx.storage.get("state", null) ?? {
    mode: "countdown",
    cd: { durationMs: defaultMs, endAt: null, remainingMs: defaultMs },
    sw: { startAt: null, elapsedMs: 0 },
  };
  const save = () => ctx.storage.set("state", s);

  root.innerHTML = `
    <div class="tabs"><button data-mode="countdown">Countdown</button><button data-mode="stopwatch">Stopwatch</button></div>
    <div class="display num"></div>
    <div class="row controls"></div>`;
  const display = root.querySelector(".display");
  const controls = root.querySelector(".controls");
  let timer = 0;

  const now = () => Date.now();
  const cdRemaining = () => (s.cd.endAt != null ? Math.max(0, s.cd.endAt - now()) : s.cd.remainingMs);
  const swElapsed = () => s.sw.elapsedMs + (s.sw.startAt != null ? now() - s.sw.startAt : 0);
  const running = () => (s.mode === "countdown" ? s.cd.endAt != null && cdRemaining() > 0 : s.sw.startAt != null);

  function fmt(ms, ceil) {
    const total = ceil ? Math.ceil(ms / 1000) : Math.floor(ms / 1000);
    const h = Math.floor(total / 3600), m = Math.floor((total % 3600) / 60), sec = total % 60;
    const mm = String(m).padStart(2, "0"), ss = String(sec).padStart(2, "0");
    return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
  }

  function button(label, onClick, cls = "") {
    const b = document.createElement("button");
    b.textContent = label;
    b.className = cls;
    b.addEventListener("click", () => { onClick(); save(); render(); });
    return b;
  }

  function adjust(deltaMin) {
    s.cd.durationMs = Math.min(24 * 3600000, Math.max(60000, s.cd.durationMs + deltaMin * 60000));
    s.cd.remainingMs = s.cd.durationMs;
  }

  function renderControls() {
    controls.replaceChildren();
    if (s.mode === "countdown") {
      const isRunning = s.cd.endAt != null;
      const idle = !isRunning && s.cd.remainingMs === s.cd.durationMs;
      if (idle) {
        controls.append(button("−5", () => adjust(-5)), button("−1", () => adjust(-1)),
                        button("+1", () => adjust(1)), button("+5", () => adjust(5)));
      }
      controls.append(
        button(isRunning ? "Pause" : "Start", () => {
          if (isRunning) {
            s.cd.remainingMs = cdRemaining();
            s.cd.endAt = null;
            ctx.setAlarm(null);
          } else {
            if (s.cd.remainingMs <= 0) s.cd.remainingMs = s.cd.durationMs;
            s.cd.endAt = now() + s.cd.remainingMs;
            ctx.setAlarm(s.cd.endAt, String(ctx.settings.doneText || "Countdown finished"));
          }
        }, "primary"),
        button("Reset", () => {
          s.cd.endAt = null;
          s.cd.remainingMs = s.cd.durationMs;
          ctx.setAlarm(null);
        }));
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

  // Display-only refresh; this is what ticks. Buttons are NOT rebuilt here: replacing a button
  // between mousedown and mouseup would swallow the click.
  function update() {
    clearTimeout(timer);
    for (const b of root.querySelectorAll(".tabs button")) b.classList.toggle("active", b.dataset.mode === s.mode);

    if (s.mode === "countdown") {
      const left = cdRemaining();
      if (s.cd.endAt != null && left <= 0) {
        // Finished: freeze at 0 and show it; the host shows the notification.
        s.cd.endAt = null;
        s.cd.remainingMs = 0;
        save();
        renderControls();
      }
      display.textContent = fmt(left, true);
      display.classList.toggle("done", s.cd.endAt == null && s.cd.remainingMs === 0);
    } else {
      display.textContent = fmt(swElapsed(), false);
      display.classList.remove("done");
    }

    if (running()) {
      // Only tick while something runs; idle otherwise. Coarser under battery saver.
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
