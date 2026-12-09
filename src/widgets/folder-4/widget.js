// Folder tile 4 ("Folder 4"): its folder is slot 4 in Settings → Folders; its icon is icon.svg next to this file.
import { mountFolder } from "../folder-shared/tile.js";

export const mount = (root, ctx) => mountFolder(root, ctx, 4, "Folder 4");
