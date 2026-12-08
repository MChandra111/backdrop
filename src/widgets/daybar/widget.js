// Day bar: the day as a horizontal bar with a now-marker and a few fixed anchors
// ("12:30 Lunch; 17:00 Stop work"), plus "47 min until Lunch" — time made visible for time
// blindness. Neutral on purpose: no "you're behind", no red. Click toggles minutes-left / clock time.
//
// Redraws once a minute (every 5 min under battery saver), aligned to the minute boundary, and
// asks the host for ONE heads-up notification before the next anchor (ctx.setAlarm), which still
// fires while this page is suspended under a fullscreen app.
const MIN = 60000;

export function mount(root, ctx) {
  const anchors = parseAnchors(String(ctx.settings.anchors ?? ""));
  const leadMin = Math.max(0, Number(ctx.settings.alertMinutes) || 0);
  let showClock = ctx.storage.get("showClock", false) === true;
  let timer = 0;
  let alarmAt = undefined; // last value sent to the host, to avoid re-sending every minute

  root.innerHTML = `<div class="text"></div><div class="bar"><div class="passed"></div></div>`;
  root.title = "Click: minutes left ↔ clock time";
  const textEl = root.querySelector(".text");
  const bar = root.querySelector(".bar");
  const passed = root.querySelector(".passed");

  root.addEventListener("click", () => {
    showClock = !showClock;
    ctx.storage.set("showClock", showClock);
    draw();
  });

  /** Minutes since local midnight → Date today. */
  const at = (minutes, base = new Date()) => new Date(base.getFullYear(), base.getMonth(), base.getDate(), 0, minutes);

  function draw() {
    const now = new Date();
    const nowMin = now.getHours() * 60 + now.getMinutes() + now.getSeconds() / 60;

    // Bar range: the configured day, stretched to include every anchor and the current time.
    const times = anchors.map((a) => a.min);
    let start = Math.min(parseTime(ctx.settings.dayStart) ?? 8 * 60, ...times);
    let end = Math.max(parseTime(ctx.settings.dayEnd) ?? 20 * 60, ...times);
    start = Math.min(start, Math.floor(nowMin / 60) * 60);
    end = Math.max(end, Math.ceil(nowMin / 60) * 60);
    if (end <= start) end = start + 60;
    const pct = (m) => `${((m - start) / (end - start)) * 100}%`;

    const next = anchors.find((a) => a.min > nowMin);

    // Text
    textEl.replaceChildren();
    if (!anchors.length) {
      textEl.append(span("Add anchors in Settings, e.g. 12:30 Lunch", "muted"));
    } else if (next) {
      if (showClock) {
        textEl.append(span(`${next.label} at ${hhmm(next.min)}`), span(`  ·  now ${hhmm(Math.floor(nowMin))}`, "muted"));
      } else {
        textEl.append(span(`${duration(Math.ceil(next.min - nowMin))} until ${next.label}`));
      }
    } else {
      textEl.append(span(showClock ? `${hhmm(Math.floor(nowMin))}` : "Nothing else planned today", "muted"));
    }

    // Bar
    for (const t of bar.querySelectorAll(".tick, .nowmark")) t.remove();
    passed.style.width = pct(nowMin);
    for (const a of anchors) {
      const tick = document.createElement("div");
      tick.className = a === next ? "tick next" : "tick";
      tick.style.left = pct(a.min);
      tick.title = `${hhmm(a.min)} ${a.label}`;
      const lbl = document.createElement("span");
      // Keep labels near the ends inside the widget instead of centring them over the tick.
      const pos = (a.min - start) / (end - start);
      lbl.className = pos < 0.08 ? "lbl start" : pos > 0.92 ? "lbl end" : "lbl";
      lbl.textContent = a.label;
      tick.append(lbl);
      bar.append(tick);
    }
    const mark = document.createElement("div");
    mark.className = "nowmark";
    mark.style.left = pct(nowMin);
    bar.append(mark);

    scheduleAlarm(now);
  }

  /** One host notification `leadMin` before the next anchor that is still far enough away. */
  function scheduleAlarm(now) {
    let want = null, text = "";
    if (leadMin > 0) {
      for (const a of anchors) {
        const fireAt = at(a.min, now).getTime() - leadMin * MIN;
        if (fireAt > now.getTime()) {
          want = fireAt;
          text = `${a.label} in ${leadMin} min (${hhmm(a.min)})`;
          break;
        }
      }
    }
    if (want !== alarmAt) {
      alarmAt = want;
      ctx.setAlarm(want, text);
    }
  }

  // Wake at the next minute boundary (or 5-minute boundary under battery saver); a chain of
  // one-shot timeouts, so a suspended page simply catches up on resume.
  function schedule() {
    clearTimeout(timer);
    const step = (ctx.powerSaver ? 5 : 1) * MIN;
    const delay = step - (Date.now() % step) + 500;
    timer = setTimeout(() => { draw(); schedule(); }, delay);
  }

  ctx.onPowerChange(() => schedule());
  draw();
  schedule();
  return { unmount: () => clearTimeout(timer) };
}

function span(text, cls) {
  const s = document.createElement("span");
  if (cls) s.className = cls;
  s.textContent = text;
  return s;
}

/** "HH:MM" (or "H:MM") → minutes since midnight, or null. */
function parseTime(text) {
  const m = /^\s*(\d{1,2})[:.](\d{2})\s*$/.exec(String(text ?? ""));
  if (!m) return null;
  const h = Number(m[1]), min = Number(m[2]);
  return h < 24 && min < 60 ? h * 60 + min : null;
}

/** "12:30 Lunch; 17:00 Stop work" → [{min, label}] sorted by time; malformed parts are skipped. */
function parseAnchors(text) {
  return text.split(";").map((part) => {
    const m = /^\s*(\d{1,2}[:.]\d{2})\s*(.*)$/.exec(part);
    const min = m ? parseTime(m[1]) : null;
    return min == null ? null : { min, label: m[2].trim() || m[1] };
  }).filter(Boolean).sort((a, b) => a.min - b.min);
}

function hhmm(min) {
  return `${String(Math.floor(min / 60) % 24).padStart(2, "0")}:${String(Math.floor(min % 60)).padStart(2, "0")}`;
}

function duration(min) {
  if (min < 60) return `${min} min`;
  const h = Math.floor(min / 60), m = min % 60;
  return m ? `${h} h ${m} min` : `${h} h`;
}
