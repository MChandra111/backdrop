// Focus widget: Now / Next / Later — one thing at a time, for an ADHD brain.
//   Now   exactly one task (large), with an optional "tiny first step" line under it.
//   Next  at most 3 tasks.
//   Later the inbox; collapsed to a count until clicked.
// Mouse only: text comes from the host prompt (ctx.prompt). No drag-and-drop, priorities, due
// dates or overdue colours on purpose — unfinished things just carry over. Every change can be
// undone for a few seconds. State lives in ctx.storage ("state").
const NEXT_MAX = 3;
const LATER_MAX = 200;
const UNDO_MS = 8000;

export function mount(root, ctx) {
  const s = load();
  const save = () => ctx.storage.set("state", s);
  let undo = null;      // { snapshot, label } for the most recent change
  let undoTimer = 0;
  let midnightTimer = 0;
  let laterOpen = false; // view state only; the inbox starts collapsed

  root.innerHTML = `
    <div class="header"><div class="title">Focus</div><div class="done-today num"></div>
      <button class="add" title="Add a task (lands in Later)">+</button></div>
    <section class="now"></section>
    <section class="next"></section>
    <section class="later"></section>
    <div class="undo" hidden><span class="undo-label"></span><button>Undo</button></div>`;
  const nowEl = root.querySelector(".now");
  const nextEl = root.querySelector(".next");
  const laterEl = root.querySelector(".later");
  const doneEl = root.querySelector(".done-today");
  const undoEl = root.querySelector(".undo");

  function load() {
    const v = ctx.storage.get("state", null);
    const items = (a) => (Array.isArray(a) ? a.filter((t) => t && typeof t.text === "string") : []);
    return {
      now: v?.now && typeof v.now.text === "string" ? v.now : null,
      next: items(v?.next).slice(0, NEXT_MAX),
      later: items(v?.later),
      doneDay: typeof v?.doneDay === "string" ? v.doneDay : today(),
      doneCount: Number(v?.doneCount) || 0,
    };
  }

  function today() {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  }

  const newItem = (text) => ({ id: `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`, text, step: "" });

  /** Run a state change with an Undo offer, then save and redraw. */
  function change(label, fn) {
    const snapshot = JSON.stringify(s);
    fn();
    save();
    showUndo({ snapshot, label });
    render();
  }

  function showUndo(u) {
    undo = u;
    clearTimeout(undoTimer);
    undoEl.querySelector(".undo-label").textContent = u.label;
    undoEl.hidden = false;
    // One short timer while the Undo bar is visible (it disappears = a visible change).
    undoTimer = setTimeout(() => { undo = null; undoEl.hidden = true; }, UNDO_MS);
  }

  undoEl.querySelector("button").addEventListener("click", () => {
    if (!undo) return;
    Object.assign(s, JSON.parse(undo.snapshot));
    undo = null;
    clearTimeout(undoTimer);
    undoEl.hidden = true;
    save();
    render();
  });

  /** Overflow from Next goes back to the top of Later (never lost). */
  function trimNext() {
    while (s.next.length > NEXT_MAX) s.later.unshift(s.next.pop());
  }

  // ------------------------------------------------------------------ actions

  async function addToLater() {
    const text = await ctx.prompt("Add a task", "It goes to Later — no need to sort it now");
    if (!text) return;
    change(`Added “${short(text)}”`, () => {
      s.later.unshift(newItem(text));
      s.later.length = Math.min(s.later.length, LATER_MAX);
    });
  }

  async function addToNow() {
    const text = await ctx.prompt("What are you doing now?", "One thing");
    if (!text) return;
    change(`Now: “${short(text)}”`, () => {
      if (s.now) { s.next.unshift(s.now); trimNext(); }
      s.now = newItem(text);
    });
  }

  function doneNow() {
    change(`Done: “${short(s.now.text)}”`, () => {
      rollDay();
      s.doneCount++;
      s.now = s.next.shift() ?? null;
    });
  }

  function notNow() {
    change(`“${short(s.now.text)}” moved to Next`, () => {
      s.next.unshift(s.now);
      s.now = null;
      trimNext();
    });
  }

  async function tinyStep() {
    const item = s.now;
    const text = await ctx.prompt("Tiny first step?", "The smallest thing you could do in 2 minutes");
    if (!text || s.now !== item) return;
    change("First step set", () => { item.step = text; });
  }

  function clearStep() {
    change("First step cleared", () => { s.now.step = ""; });
  }

  function removeNow() {
    change(`Removed “${short(s.now.text)}”`, () => { s.now = null; });
  }

  /** Click on a Next item: it becomes Now; the current Now takes its place in Next. */
  function startNext(i) {
    change(`Now: “${short(s.next[i].text)}”`, () => {
      const item = s.next[i];
      if (s.now) s.next[i] = s.now; else s.next.splice(i, 1);
      s.now = item;
    });
  }

  function nextToLater(i) {
    change(`“${short(s.next[i].text)}” moved to Later`, () => { s.later.unshift(s.next.splice(i, 1)[0]); });
  }

  function removeNext(i) {
    change(`Removed “${short(s.next[i].text)}”`, () => { s.next.splice(i, 1); });
  }

  function laterToNext(i) {
    change(`“${short(s.later[i].text)}” moved to Next`, () => {
      const [item] = s.later.splice(i, 1);
      if (!s.now && s.next.length === 0) s.now = item; // nothing on the go: start it straight away
      else s.next.push(item);
    });
  }

  function removeLater(i) {
    change(`Removed “${short(s.later[i].text)}”`, () => { s.later.splice(i, 1); });
  }

  /** Reset "Done today" when the date changed since the last completion. */
  function rollDay() {
    if (s.doneDay !== today()) { s.doneDay = today(); s.doneCount = 0; }
  }

  // ------------------------------------------------------------------ rendering

  function el(tag, cls, text) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }

  function btn(label, title, onClick, cls = "") {
    const b = el("button", cls, label);
    if (title) b.title = title;
    b.addEventListener("click", (e) => { e.stopPropagation(); onClick(); });
    return b;
  }

  function render() {
    const doneToday = s.doneDay === today() ? s.doneCount : 0;
    doneEl.textContent = doneToday > 0 ? `Done today: ${doneToday}` : "";

    // Now
    nowEl.replaceChildren(el("div", "label", "Now"));
    if (s.now) {
      nowEl.append(el("div", "now-text", s.now.text));
      if (s.now.step) {
        const step = el("div", "step");
        step.append(el("span", "step-text", `→ ${s.now.step}`), btn("×", "Clear the first step", clearStep, "mini"));
        nowEl.append(step);
      }
      const row = el("div", "row");
      row.append(
        btn("Done", "Finished! Next up moves into Now", doneNow, "primary big"),
        btn("Not now", "Put it back at the top of Next — no problem", notNow),
        btn(s.now.step ? "Change step" : "Tiny step?", "Write down the smallest first step", tinyStep),
        btn("×", "Remove (you can undo)", removeNow, "mini"));
      nowEl.append(row);
    } else {
      const row = el("div", "row");
      if (s.next.length) row.append(btn(`Start “${short(s.next[0].text, 24)}”`, "Move the top of Next into Now", () => startNext(0), "primary"));
      row.append(btn("+ Set Now", "Type what you're doing now", addToNow));
      nowEl.append(el("div", "empty", "Nothing in Now."), row);
    }

    // Next
    nextEl.replaceChildren(el("div", "label", `Next${s.next.length ? ` · ${s.next.length}/${NEXT_MAX}` : ""}`));
    const ul = el("ul");
    s.next.forEach((item, i) => {
      const li = el("li", "item clickable");
      li.title = "Click to make this Now";
      li.addEventListener("click", () => startNext(i));
      li.append(el("span", "text", item.text),
        btn("▼", "Move to Later", () => nextToLater(i), "mini"),
        btn("×", "Remove (you can undo)", () => removeNext(i), "mini"));
      ul.append(li);
    });
    if (!s.next.length) ul.append(el("li", "empty", "Empty — ▲ a task from Later."));
    nextEl.append(ul);

    // Later (inbox)
    laterEl.replaceChildren();
    const toggle = btn(`Later · ${s.later.length} ${laterOpen ? "▾" : "▸"}`, laterOpen ? "Collapse" : "Show the inbox",
      () => { laterOpen = !laterOpen; render(); }, "later-toggle");
    laterEl.append(toggle);
    if (laterOpen) {
      const list = el("ul", "later-list");
      const full = s.next.length >= NEXT_MAX;
      s.later.forEach((item, i) => {
        const li = el("li", "item");
        const up = btn("▲", full ? `Next already holds ${NEXT_MAX} — finish or ▼ one first` : "Move to Next", () => laterToNext(i), "mini");
        up.disabled = full;
        li.append(el("span", "text", item.text), up, btn("×", "Remove (you can undo)", () => removeLater(i), "mini"));
        list.append(li);
      });
      if (!s.later.length) list.append(el("li", "empty", "Inbox empty. + adds here."));
      laterEl.append(list);
    }
  }

  // "Done today" resets at midnight: one timer to the next midnight, not a poll.
  function scheduleMidnight() {
    const now = new Date();
    const next = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1, 0, 0, 5);
    midnightTimer = setTimeout(() => { render(); scheduleMidnight(); }, next - now);
  }

  root.querySelector(".add").addEventListener("click", addToLater);
  render();
  scheduleMidnight();
  return {
    unmount() { clearTimeout(undoTimer); clearTimeout(midnightTimer); },
  };
}

function short(text, max = 30) {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}
