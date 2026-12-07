// Habit tracker: daily checkboxes and counters. The item list comes from settings
// ("Water:count:8; Exercise:check"); today's values are stored per date, so a new day starts empty.
export function mount(root, ctx) {
  const items = parseItems(String(ctx.settings.items ?? ""));
  root.innerHTML = `<div class="header"><div class="title">Today</div><div class="summary"></div></div><ul></ul>`;
  const list = root.querySelector("ul");
  const summary = root.querySelector(".summary");
  let midnightTimer = 0;

  const dayKey = () => {
    const d = new Date();
    return `day:${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  };
  const load = () => ctx.storage.get(dayKey(), {});
  const store = (values) => ctx.storage.set(dayKey(), values);
  const isDone = (item, v) => (item.kind === "check" ? v === true : (v ?? 0) >= item.target);

  function render() {
    const values = load();
    list.replaceChildren();
    for (const item of items) {
      const li = document.createElement("li");
      const v = values[item.name];
      li.classList.toggle("done", isDone(item, v));
      const name = document.createElement("span");
      name.className = "name";
      name.textContent = item.name;

      if (item.kind === "check") {
        const box = document.createElement("button");
        box.className = "check";
        box.textContent = v === true ? "✓" : "";
        box.title = "Toggle";
        box.addEventListener("click", () => update(item.name, !(load()[item.name] === true)));
        li.append(box, name);
      } else {
        const count = document.createElement("span");
        count.className = "count";
        const minus = document.createElement("button");
        minus.textContent = "−";
        minus.addEventListener("click", () => update(item.name, Math.max(0, (load()[item.name] ?? 0) - 1)));
        const value = document.createElement("span");
        value.className = "value num";
        value.textContent = `${v ?? 0}/${item.target}`;
        const plus = document.createElement("button");
        plus.textContent = "+";
        plus.addEventListener("click", () => update(item.name, (load()[item.name] ?? 0) + 1));
        count.append(minus, value, plus);
        li.append(name, count);
      }
      list.append(li);
    }

    const done = items.filter((i) => isDone(i, values[i.name])).length;
    summary.textContent = items.length ? `${done}/${items.length} done` : "Add items in Settings";
  }

  function update(name, value) {
    const values = load();
    values[name] = value;
    store(values);
    render();
  }

  // Re-render just after midnight so the list resets for the new day (one timer, not polling).
  function scheduleMidnight() {
    const now = new Date();
    const next = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1, 0, 0, 5);
    midnightTimer = setTimeout(() => { render(); scheduleMidnight(); }, next - now);
  }

  render();
  scheduleMidnight();
  return { unmount: () => clearTimeout(midnightTimer) };
}

/** "Water:count:8; Exercise:check" → [{name, kind, target}]. Malformed parts become checkboxes. */
function parseItems(text) {
  return text.split(";").map((part) => part.trim()).filter(Boolean).map((part) => {
    const [name, kind, target] = part.split(":").map((x) => x.trim());
    const n = Number(target);
    return kind === "count" && n > 0
      ? { name, kind: "count", target: Math.floor(n) }
      : { name, kind: "check", target: 1 };
  });
}
