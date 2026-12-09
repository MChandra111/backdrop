// One folder tile (widgets folder-1 … folder-5 each mount this with their slot number). This folder
// has no manifest.json, so the catalog doesn't list it as a widget of its own.
//
// Icon: icon.svg in the tile's own widget folder (hardcoded per slot; swap the file to change it).
// The page only knows the slot number and name; the host keeps the path. The host sends every
// slot's state after requestFolders(), each time the desktop comes to the front and after Settings
// is saved. Nothing runs in between.

export function mountFolder(root, ctx, slot, defaultName = `Folder ${slot}`) {
  let item = { slot, name: "", set: false, available: false };
  root.classList.add("bare"); // no card: the icon is the tile

  const tile = document.createElement("button");
  tile.className = "tile";
  const icon = document.createElement("img");
  icon.className = "ico";
  icon.alt = "";
  icon.draggable = false;
  icon.src = new URL(`../folder-${slot}/icon.svg`, import.meta.url).href;
  const name = document.createElement("span");
  name.className = "name";
  tile.append(icon, name);
  root.append(tile);

  tile.addEventListener("click", () => {
    if (!item.set) return; // nothing assigned: Settings → Folders
    if (item.available) ctx.openFolder(slot);
    else ctx.requestFolders(); // unreachable: look again (the drive may be back)
  });

  function draw() {
    name.textContent = item.name || defaultName;
    tile.classList.toggle("unset", !item.set);
    tile.classList.toggle("missing", item.set && !item.available);
    tile.title = !item.set
      ? `${defaultName}: pick a folder in Settings → Folders`
      : item.available ? `Open ${item.name}` : `${item.name}: not reachable right now`;
  }

  ctx.onFolders((items) => {
    const mine = items.find((i) => i && i.slot === slot);
    item = { slot, name: String(mine?.name ?? ""), set: !!mine?.set, available: !!mine?.available };
    draw();
  });

  draw();
  ctx.requestFolders();
  return { unmount() {} };
}
