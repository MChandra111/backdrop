// Screen time widget: today's foreground time per app, from the host's usage tracker.
// No timers: the host pushes fresh numbers every time the desktop comes to the front — the only
// time this widget can be seen — and once on request after mount.
export function mount(root, ctx) {
  const topN = Math.min(20, Math.max(1, Number(ctx.settings.topN) || 6));

  root.innerHTML = `
    <div class="header"><div class="title">Screen time today</div><div class="total num"></div></div>
    <div class="paused" hidden>Blocking paused</div>
    <ul></ul>`;
  const total = root.querySelector(".total");
  const list = root.querySelector("ul");
  const paused = root.querySelector(".paused");

  function fmt(seconds) {
    const m = Math.round(seconds / 60);
    if (m < 1) return "<1m";
    const h = Math.floor(m / 60);
    return h > 0 ? `${h}h ${String(m % 60).padStart(2, "0")}m` : `${m}m`;
  }

  function render(usage) {
    total.textContent = fmt(usage.totalSeconds ?? 0);
    paused.hidden = !usage.paused;
    const apps = (usage.apps ?? []).slice(0, topN);
    const max = Math.max(1, ...apps.map((a) => a.limitSeconds ?? a.seconds));
    list.replaceChildren(...apps.map((a) => {
      const li = document.createElement("li");
      const over = a.blocked || (a.limitSeconds != null && a.seconds >= a.limitSeconds);
      li.className = over ? "over" : a.limitSeconds != null ? "limited" : "";

      const row = document.createElement("div");
      row.className = "row";
      const name = document.createElement("span");
      name.className = "name";
      name.textContent = a.name;
      name.title = a.exe;
      const time = document.createElement("span");
      time.className = "time num";
      time.textContent = a.limitSeconds != null ? `${fmt(a.seconds)} / ${fmt(a.limitSeconds)}` : fmt(a.seconds);
      row.append(name, time);

      // Bar relative to the largest app (or limit); a limit marker shows where the budget ends.
      const bar = document.createElement("div");
      bar.className = "bar";
      const fill = document.createElement("div");
      fill.className = "fill";
      fill.style.width = `${Math.min(100, (a.seconds / max) * 100)}%`;
      bar.append(fill);
      if (a.limitSeconds != null) {
        const mark = document.createElement("div");
        mark.className = "limit";
        mark.style.left = `${Math.min(100, (a.limitSeconds / max) * 100)}%`;
        bar.append(mark);
      }

      li.append(row, bar);
      return li;
    }));

    if (apps.length === 0) {
      const li = document.createElement("li");
      li.className = "empty";
      li.textContent = "Nothing tracked yet today.";
      list.append(li);
    }
  }

  ctx.onUsage(render);
  ctx.requestUsage();
  return { unmount() {} };
}
