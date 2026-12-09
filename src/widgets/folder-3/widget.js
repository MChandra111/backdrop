// Folder tile 3 ("Work"): its folder is slot 3 in Settings → Folders; its icon is icon.svg next to this file.
import { mountFolder } from "../folder-shared/tile.js";

export const mount = (root, ctx) => mountFolder(root, ctx, 3, "Work");
