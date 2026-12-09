// Folder tile 1 ("Photos"): its folder is slot 1 in Settings → Folders; its icon is icon.svg next to this file.
import { mountFolder } from "../folder-shared/tile.js";

export const mount = (root, ctx) => mountFolder(root, ctx, 1, "Photos");
