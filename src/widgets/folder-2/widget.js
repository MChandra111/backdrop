// Folder tile 2 ("Music"): its folder is slot 2 in Settings → Folders; its icon is icon.svg next to this file.
import { mountFolder } from "../folder-shared/tile.js";

export const mount = (root, ctx) => mountFolder(root, ctx, 2, "Music");
