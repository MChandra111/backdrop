// Kanban board: To do / Doing / Done with a work-in-progress limit on Doing.
//
// Input is mouse only (the host forwards moves, the left button and the wheel to the wallpaper;
// never the keyboard), so text comes from the host prompt (ctx.prompt) and cards move either by
// dragging (mousedown → move → mouseup, like the dashboard's edit-layout drag) or with the ◀ ▶
// buttons that appear on hover. Done is a "today" list: it clears at local midnight, and the
// "done today" count survives deleting Done cards.
const COLS = [
  { id: "todo", name: "To do" },
  { id: "doing", name: "Doing" },
  { id: "done", name: "Done" },
];
const DRAG_THRESHOLD = 6; // px before a press on a card becomes a drag (smaller = a click)
const UNDO_MS = 8000;

export function mount(root, ctx) {
  const wipLimit = Math.max(1, Math.round(Number(ctx.settings.wipLimit) || 2));
  const s = load();
  const save = () => ctx.storage.set("board", s);

  root.innerHTML = `<div class="board"></div><div class="toast" hidden></div><div class="ghost" hidden></div>`;
  const board = root.querySelector(".board");
  const toast = root.querySelector(".toast");
  const ghost = root.querySelector(".ghost");
  let press = null;      // {id, x, y, card} while the left button is down on a card
  let undoTimer = 0, midnightTimer = 0, refuseTimer = 0;

  function load() {
    const v = ctx.storage.get("board", null);
    const cards = Array.isArray(v?.cards) ? v.cards.filter((c) => c && typeof c.text === "string"
      && COLS.some((col) => col.id === c.col)) : [];
    return {
      cards: cards.map((c) => ({ id: String(c.id), text: c.text.slice(0, 200), col: c.col })),
      day: typeof v?.day === "string" ? v.day : today(),
      doneCount: Number.isFinite(v?.doneCount) ? v.doneCount : 0,
      seq: Number.isFinite(v?.seq) ? v.seq : 0,
    };
  }

  function today() {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  }

  /** New local day: Done is yesterday's — clear it and the count. */
  function rollDay() {
    if (s.day === today()) return false;
    s.day = today();
    s.doneCount = 0;
    s.cards = s.cards.filter((c) => c.col !== "done");
    save();
    return true;
  }

  const inCol = (col) => s.cards.filter((c) => c.col === col);

  // ------------------------------------------------------------------ actions

  /** Move card `id` to `col`, before card `beforeId` (null = end). False if the WIP limit refuses. */
  function move(id, col, beforeId = null) {
    const card = s.cards.find((c) => c.id === id);
    if (!card) return false;
    if (col === "doing" && card.col !== "doing" && inCol("doing").length >= wipLimit) {
      refuse();
      return false;
    }
    const finished = card.col !== "done" && col === "done";
    if (finished) s.doneCount++;
    if (card.col === "done" && col !== "done") s.doneCount = Math.max(0, s.doneCount - 1);
    s.cards.splice(s.cards.indexOf(card), 1);
    card.col = col;
    const at = beforeId == null ? -1 : s.cards.findIndex((c) => c.id === beforeId);
    if (at < 0) s.cards.push(card); else s.cards.splice(at, 0, card);
    save();
    render();
    if (finished) {
      ctx.chime?.(); // sound isn't motion: plays at Still too (Settings → Look → Sounds)
      celebrate(id);
    }
    return true;
  }

  /** Crossed off: sparkles burst from the card and a ripple runs across the wallpaper. One-shot
   *  CSS animations (each sparkle removes itself); none at Still or under battery saver. */
  function celebrate(id) {
    if (ctx.motion === "still" || ctx.powerSaver) return;
    const el = root.querySelector(`.card[data-id="${CSS.escape(String(id))}"]`);
    if (!el) return;
    const r = el.getBoundingClientRect(), base = root.getBoundingClientRect();
    const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
    const n = ctx.motion === "lively" ? 16 : 10;
    for (let i = 0; i < n; i++) {
      const sp = document.createElement("i");
      sp.className = "sparkle";
      const angle = (i / n) * 2 * Math.PI + (i % 2) * 0.3, dist = 40 + (i % 3) * 22;
      sp.style.left = `${cx - base.left}px`;
      sp.style.top = `${cy - base.top}px`;
      sp.style.setProperty("--dx", `${(Math.cos(angle) * dist).toFixed(1)}px`);
      sp.style.setProperty("--dy", `${(Math.sin(angle) * dist * 0.7).toFixed(1)}px`);
      sp.style.animationDelay = `${(i % 4) * 0.04}s`;
      sp.addEventListener("animationend", () => sp.remove(), { once: true });
      root.append(sp);
    }
    ctx.ripple?.(cx, cy);
  }

  /** The WIP limit said no: shake the Doing column and say why for a moment. */
  function refuse() {
    const col = board.querySelector('.col[data-col="doing"]');
    col.classList.remove("refused");
    void col.offsetWidth; // restart the animation if it's already running
    col.classList.add("refused");
    clearTimeout(refuseTimer);
    refuseTimer = setTimeout(() => col.classList.remove("refused"), 2500);
  }

  async function add() {
    const text = await ctx.prompt("New card", "What needs doing?");
    if (!text) return;
    rollDay();
    s.cards.push({ id: `c${++s.seq}`, text, col: "todo" });
    save();
    render();
  }

  async function edit(id) {
    const card = s.cards.find((c) => c.id === id);
    if (!card) return;
    const text = await ctx.prompt("Edit card (type the new text)", card.text);
    if (!text || !s.cards.includes(card)) return;
    card.text = text;
    save();
    render();
  }

  function remove(id) {
    const index = s.cards.findIndex((c) => c.id === id);
    if (index < 0) return;
    const [card] = s.cards.splice(index, 1);
    save();
    render();
    showUndo(card, index);
  }

  function showUndo(card, index) {
    clearTimeout(undoTimer);
    toast.replaceChildren();
    const label = document.createElement("span");
    label.textContent = `Deleted “${card.text}”`;
    const undo = document.createElement("button");
    undo.textContent = "Undo";
    undo.addEventListener("click", () => {
      hideUndo();
      s.cards.splice(Math.min(index, s.cards.length), 0, card);
      save();
      render();
    });
    toast.append(label, undo);
    toast.hidden = false;
    // Only the toast is touched when it expires, so a click elsewhere is never swallowed.
    undoTimer = setTimeout(hideUndo, UNDO_MS);
  }

  function hideUndo() {
    clearTimeout(undoTimer);
    toast.hidden = true;
    toast.replaceChildren();
  }

  // ------------------------------------------------------------------ rendering

  function render() {
    rollDay();
    board.replaceChildren();
    COLS.forEach((col, i) => {
      const cards = inCol(col.id);
      const el = document.createElement("div");
      el.className = `col ${col.id}`;
      el.dataset.col = col.id;

      const head = document.createElement("div");
      head.className = "head";
      const name = document.createElement("span");
      name.className = "name";
      name.textContent = col.name;
      const meta = document.createElement("span");
      meta.className = "meta";
      if (col.id === "todo") {
        meta.textContent = cards.length ? String(cards.length) : "";
        const plus = document.createElement("button");
        plus.className = "add";
        plus.textContent = "+";
        plus.title = "Add a card";
        plus.addEventListener("click", add);
        head.append(name, meta, plus);
      } else if (col.id === "doing") {
        meta.textContent = `${cards.length}/${wipLimit}`;
        el.classList.toggle("full", cards.length >= wipLimit);
        head.append(name, meta);
      } else {
        meta.textContent = `✓ ${s.doneCount} today`;
        head.append(name, meta);
      }
      const hint = document.createElement("div");
      hint.className = "hint";
      hint.textContent = col.id === "doing" ? `Doing is full (${wipLimit}) — finish one first` : "";

      const list = document.createElement("div");
      list.className = "cards";
      for (const card of cards) list.append(cardEl(card, i));
      if (!cards.length) {
        const empty = document.createElement("div");
        empty.className = "empty";
        empty.textContent = col.id === "todo" ? "Nothing yet — + adds a card"
          : col.id === "doing" ? "Drag a card here" : "Finished cards land here";
        list.append(empty);
      }
      el.append(head, hint, list);
      board.append(el);
    });
  }

  function cardEl(card, colIndex) {
    const el = document.createElement("div");
    el.className = "card";
    el.dataset.id = card.id;
    const text = document.createElement("div");
    text.className = "text";
    text.textContent = card.text;
    const actions = document.createElement("div");
    actions.className = "actions";
    const act = (label, title, fn, cls = "") => {
      const b = document.createElement("button");
      b.textContent = label;
      b.title = title;
      b.className = cls;
      b.addEventListener("click", fn);
      actions.append(b);
    };
    if (colIndex > 0) act("◀", `Move to ${COLS[colIndex - 1].name}`, () => move(card.id, COLS[colIndex - 1].id));
    if (colIndex < COLS.length - 1) act("▶", `Move to ${COLS[colIndex + 1].name}`, () => move(card.id, COLS[colIndex + 1].id));
    act("✎", "Edit text", () => edit(card.id));
    act("×", "Delete", () => remove(card.id), "del");
    el.append(text, actions);
    return el;
  }

  // ------------------------------------------------------------------ dragging

  root.addEventListener("mousedown", (e) => {
    const card = e.target.closest?.(".card");
    if (e.button !== 0 || !card || e.target.closest("button")) return;
    e.preventDefault(); // no text selection while dragging
    press = { id: card.dataset.id, x: e.clientX, y: e.clientY, card, dragging: false };
  });

  function onMove(e) {
    if (!press) return;
    // Forwarded moves carry the button state; a release over a window we don't forward to
    // (e.g. a desktop icon) ends the drag without a drop.
    if ((e.buttons & 1) === 0) return endPress(null);
    if (!press.dragging) {
      if (Math.hypot(e.clientX - press.x, e.clientY - press.y) < DRAG_THRESHOLD) return;
      press.dragging = true;
      press.card.classList.add("lifted");
      ghost.textContent = press.card.querySelector(".text").textContent;
      ghost.style.width = `${press.card.offsetWidth}px`;
      ghost.hidden = false;
    }
    const box = root.getBoundingClientRect();
    ghost.style.left = `${e.clientX - box.left + 8}px`;
    ghost.style.top = `${e.clientY - box.top + 8}px`;
    const target = dropTarget(e);
    for (const col of board.querySelectorAll(".col")) col.classList.toggle("over", col.dataset.col === target?.col);
  }

  /** Column under the pointer and the card to insert before (by vertical midpoint). */
  function dropTarget(e) {
    for (const col of board.querySelectorAll(".col")) {
      const r = col.getBoundingClientRect();
      if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) continue;
      let beforeId = null;
      for (const c of col.querySelectorAll(".card")) {
        if (c.dataset.id === press.id) continue;
        const cr = c.getBoundingClientRect();
        if (e.clientY < cr.top + cr.height / 2) { beforeId = c.dataset.id; break; }
      }
      return { col: col.dataset.col, beforeId };
    }
    return null;
  }

  function endPress(e) {
    if (!press) return;
    const p = press;
    press = null;
    ghost.hidden = true;
    for (const col of board.querySelectorAll(".col")) col.classList.remove("over");
    p.card.classList.remove("lifted");
    if (!p.dragging || !e) return;
    press = p; // dropTarget skips the dragged card itself
    const target = dropTarget(e);
    press = null;
    if (target) move(p.id, target.col, target.beforeId);
  }

  const onUp = (e) => endPress(e);
  window.addEventListener("mousemove", onMove);
  window.addEventListener("mouseup", onUp);

  // Done clears at local midnight: one one-shot timer, re-armed each day.
  function armMidnight() {
    const next = new Date();
    next.setHours(24, 0, 2, 0);
    midnightTimer = setTimeout(() => { if (rollDay()) render(); armMidnight(); }, next - new Date());
  }

  render();
  armMidnight();
  return {
    unmount() {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
      clearTimeout(undoTimer);
      clearTimeout(midnightTimer);
      clearTimeout(refuseTimer);
    },
  };
}
