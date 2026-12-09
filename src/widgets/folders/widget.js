// Folders: one tile per folder in this monitor's list (Settings → Folders). A click asks the host
// to open it in File Explorer; the page only ever knows ids and names, never paths.
//
// The host sends the list (with whether each folder is reachable) after requestFolders(), each
// time the desktop comes to the front and after Settings is saved. Nothing runs in between.

export function mount(root, ctx) {
  let items = [];

  function draw() {
    root.replaceChildren(el("div", "title", "Folders"));
    if (items.length === 0) {
      root.append(el("div", "empty", "Add folders in Settings → Folders."));
      return;
    }

    const list = el("div", "tiles");
    for (const item of items) {
      const tile = el("button", item.available ? "tile" : "tile missing");
      tile.title = item.available ? `Open ${item.name}` : `${item.name}: not reachable right now`;
      tile.append(el("span", "ico"), el("span", "name", item.name));
      // Unreachable: a click only asks the host to look again (the drive may be back).
      tile.addEventListener("click", () => (item.available ? ctx.openFolder(item.id) : ctx.requestFolders()));
      list.append(tile);
    }
    root.append(list);
  }

  ctx.onFolders((next) => {
    items = next.filter((i) => i && typeof i.id === "string").map((i) => ({ id: i.id, name: String(i.name ?? ""), available: !!i.available }));
    draw();
  });

  draw();
  ctx.requestFolders();
  return { unmount() {} };
}

function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}
