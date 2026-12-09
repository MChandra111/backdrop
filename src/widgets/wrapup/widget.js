// Wrap-up: an end-of-day card. From the set time (default 17:00, weekdays) until midnight it asks
// for "First thing tomorrow" (the host prompt; the wallpaper gets no keyboard). The next active
// morning it shows that note until ticked off. Invisible the rest of the time (.bare, empty), so it
// only needs a spot on the grid ("Edit layout" still shows its outline).
//
// One host notification at card time (ctx.setAlarm: fires even while this page is suspended under
// a fullscreen app). One setTimeout to the next change (card time or midnight), capped at an hour
// so sleep or a clock change corrects itself. No per-minute loop.
const HOUR = 3600000;

export function mount(root, ctx) {
  const cardMin = parseTime(ctx.settings.time) ?? 17 * 60;
  const weekdaysOnly = ctx.settings.weekdaysOnly !== false;
  // note: text for "first thing", noteDay: day it was written, done: ticked off,
  // handledDay: day the evening card was answered (written or "Not today").
  let s = { note: "", noteDay: "", done: false, handledDay: "", ...ctx.storage.get("wrapup", {}) };
  const save = () => ctx.storage.set("wrapup", s);
  let timer = 0;
  let alarmAt;

  const isActive = (d) => !weekdaysOnly || (d.getDay() >= 1 && d.getDay() <= 5);
  const minutesOf = (d) => d.getHours() * 60 + d.getMinutes();

  function view(now) {
    const today = dayKey(now);
    if (!isActive(now)) return "hidden";
    if (minutesOf(now) >= cardMin) {
      if (s.handledDay !== today) return "ask";
      return s.noteDay === today && s.note ? "written" : "hidden";
    }
    return s.note && !s.done && s.noteDay < today ? "morning" : "hidden";
  }

  function draw() {
    const now = new Date();
    const v = view(now);
    root.replaceChildren();
    root.classList.toggle("bare", v === "hidden");
    if (v === "ask") {
      root.append(el("span", "mug", "☕"), el("div", "title", `Wrap up · ${dateLabel(now)}`), el("div", "label ask", "First thing tomorrow?"),
        el("div", "sub", "One small, concrete step."));
      root.append(actions(button("Not today", false, () => answer(null)), button("+ Write it", true, write)));
    } else if (v === "written") {
      root.append(el("span", "mug", "☕"), el("div", "title", "Wrap up"), el("div", "label", "Tomorrow, first"), el("div", "note", s.note));
      root.append(actions(button("Edit", false, write)));
    } else if (v === "morning") {
      root.append(el("div", "title", `Today · ${dateLabel(now)}`), el("div", "label", "First thing"), el("div", "note", s.note));
      root.append(actions(button("✓ Done", true, () => { s.done = true; save(); draw(); })));
    }
    scheduleAlarm(now);
    schedule(now);
  }

  async function write() {
    const text = await ctx.prompt("First thing tomorrow", s.noteDay === dayKey(new Date()) ? s.note : "One small, concrete step");
    if (text != null) answer(text);
  }

  /** Evening card answered: a note for tomorrow, or null for "Not today" (drops any old note too). */
  function answer(text) {
    const today = dayKey(new Date());
    s = { note: text ?? "", noteDay: today, done: false, handledDay: today };
    save();
    draw();
  }

  /** One tray notification at the next card time that still needs an answer. */
  function scheduleAlarm(now) {
    let at = null;
    for (let i = 0; i < 8 && at == null; i++) {
      const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() + i, 0, cardMin);
      if (d > now && isActive(d) && s.handledDay !== dayKey(d)) at = d.getTime();
    }
    if (at !== alarmAt) {
      alarmAt = at;
      ctx.setAlarm(at, "Wrap up: what's the first thing tomorrow?");
    }
  }

  function schedule(now) {
    clearTimeout(timer);
    const cardAt = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, cardMin);
    const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
    const next = cardAt > now ? cardAt : midnight;
    timer = setTimeout(draw, Math.min(next - now + 1000, HOUR));
  }

  function actions(...buttons) {
    const row = el("div", "actions");
    row.append(...buttons);
    return row;
  }

  draw();
  return { unmount: () => { clearTimeout(timer); ctx.setAlarm(null); } };
}

function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}

function button(text, primary, onClick) {
  const b = el("button", primary ? "primary" : "", text);
  b.addEventListener("click", onClick);
  return b;
}

/** Local calendar day as "YYYY-MM-DD" (sorts as text). */
function dayKey(d) {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

function dateLabel(d) {
  return d.toLocaleDateString(undefined, { weekday: "short", day: "numeric", month: "short" });
}

/** "HH:MM" → minutes since midnight, or null. */
function parseTime(text) {
  const m = /^\s*(\d{1,2})[:.](\d{2})\s*$/.exec(String(text ?? ""));
  if (!m) return null;
  const h = Number(m[1]), min = Number(m[2]);
  return h < 24 && min < 60 ? h * 60 + min : null;
}
