# Model editor

The viewport can hide a parsed mesh and change its position, rotation, and scale. Those edits are applied when the frame is drawn. The `.m2` and the `.skin` are only read.

## What is editable

An external skin lists its submeshes on the Move tab. Uncheck a row to hide that index range. The part box filters the list by the row text, the part index, or the part id. Only this leaves that part on and hides the rest. Show all parts and Hide all parts change every part, including ones the filter is not listing. The cube fixture's skin lists no submeshes, so that file stays one mesh. Show mesh, position, rotation, and scale still apply to the whole file. Undo and Redo step through those transform changes for the current session. Hiding a part is not an undo step and does not rewrite the skin.

Position is in the file's units. Rotation is degrees about the file origin `(0, 0, 0)`, applied around X, then Y, then Z. The view stays Z-up. Scale is three axes about that same origin. The matrix order is scale, then rotation, then translation. The grid is not part of the mesh and does not move. Reset camera still frames the untransformed vertex bounds, so a large translation can leave the starting view; orbit and zoom still reach it.

A number is committed when its box loses focus. Show mesh commits immediately. Each committed change is one undo step. Typing an invalid value leaves the previous transform in place.

## Where the edit is stored

An open race project stores the current edit in `Metadata/model-edits.json`. A model inside the project folder is keyed by its path relative to that folder. A model outside the project, including `fixtures/wotlk-cube/cube.m2` while a project is open, is keyed by its full path in that same file. `Project.json` is not rewritten for an edit.

With no project open, the current edit is a sidecar next to the model: `cube.m2.raceforge-edit.json`. Opening a project does not read that sidecar. Later edits go to the project file.

The file stores the current edit only. Undo and redo are memory for this session. After a restart, the saved edit is loaded and the undo stack is empty. A `model-edits.json` or sidecar whose format version is not 1 is left untouched and is not applied.

## Limits

- Source `.m2` and `.skin` bytes are not modified, renamed, or replaced.
- Bones, skin submeshes, vertex positions inside the file, UVs, bone weights, materials, textures, and animations are not edited.
- Armor fitting and animation retargeting are not started.
- Nothing is exported. There is no client or server package from an edit.
- Negative scale flips faces. Back-face culling can then hide a side. A scale of 0 flattens that axis, and lighting falls back when the matrix cannot be inverted.
- Hiding the mesh leaves the grid. It does not delete geometry.
- Move, rotate, and scale apply to a mesh the viewport already parsed, including a retail `MD21` mesh. Bone posing uses bone records, which are read for version 264 and newer when the records fit. A Warcraft III `MDLX` file does not draw.
- Armor slot offsets are a separate edit, stored in the project. See [armor-slots.md](armor-slots.md).
