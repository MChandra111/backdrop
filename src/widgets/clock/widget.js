// Clock widget. One update per second (or per minute under battery saver / without seconds),
// scheduled just after the boundary; no animation frames, so the page is idle between ticks.
export function mount(root, ctx) {
  root.innerHTML = `<div class="time num"></div><div class="date"></div>`;
  const timeEl = root.querySelector(".time");
  const dateEl = root.querySelector(".date");
  dateEl.hidden = ctx.settings.showDate === false;

  const withSeconds = new Intl.DateTimeFormat(undefined, { hour: "2-digit", minute: "2-digit", second: "2-digit" });
  const withoutSeconds = new Intl.DateTimeFormat(undefined, { hour: "2-digit", minute: "2-digit" });
  const dateFmt = new Intl.DateTimeFormat(undefined, { weekday: "long", day: "numeric", month: "long", year: "numeric" });
  let timer = 0;

  function tick() {
    clearTimeout(timer);
    const now = new Date();
    const seconds = ctx.settings.showSeconds !== false && !ctx.powerSaver;
    timeEl.textContent = (seconds ? withSeconds : withoutSeconds).format(now);
    dateEl.textContent = dateFmt.format(now);
    const delay = seconds
      ? 1000 - now.getMilliseconds() + 5
      : 60000 - now.getSeconds() * 1000 - now.getMilliseconds() + 5;
    timer = setTimeout(tick, delay);
  }

  ctx.onPowerChange(tick);
  tick();
  return { unmount: () => clearTimeout(timer) };
}
