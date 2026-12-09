// Folder tile 5 ("Folder 5"): its folder is slot 5 in Settings → Folders; its icon is icon.svg next to this file.
import { mountFolder } from "../folder-shared/tile.js";

export const mount = (root, ctx) => mountFolder(root, ctx, 5, "Folder 5");
