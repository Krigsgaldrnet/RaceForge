# Armor slots

This slice stores an offset for each equipment slot and can draw a second parsed model with that offset. It does not fit armor, swap geosets, or read attachment bones.

## Slots

The slots are the Wrath of the Lich King paperdoll order from Head through Ranged, with Tabard appended after Ranged. Existing slot ids are not renumbered.

Head, Neck, Shoulder, Shirt, Chest, Waist, Legs, Feet, Wrist, Hands, Finger 1, Finger 2, Trinket 1, Trinket 2, Back, Main hand, Off hand, Ranged, Tabard.

Shirt is the body slot. Tabard uses the id `tabard` and is the last entry in `Armor/slot-offsets.json`. These names are equipment slots. They are not M2 attachment ids, and no attachment bone is created or read.

## What is stored

An open project writes the current offsets to `Armor/slot-offsets.json`. Each slot has a position, a rotation in degrees, and a scale. Scale X, Y, and Z change that one axis by 0.1. Bigger and Smaller change all three. Reset placement returns to position 0, rotation 0, and scale 1. A slot can also remember the path of a local `.m2` or `.mdx` that was loaded onto it. That path is a reference. The file is not copied, and its bytes are not modified.

There is no sidecar beside the model. With no project open, the slot controls stay disabled and nothing is written.

Rotation and scale use the same order as the character mesh edit: scale, then rotation about X, then Y, then Z, about the slot model's own origin. The slot matrix is then multiplied by the character mesh transform, so the piece follows that mesh. Hiding the character mesh hides its slots. The grid is not parented.

Undo slot and Redo slot step through slot edits for this session. The file keeps only the current offsets. After a restart the undo stack is empty. A `slot-offsets.json` whose format version is not 1, or that names a slot outside this list, is left unchanged and is not applied.

## Limits

- No geoset swap. The character mesh is still every triangle from skin profile 0, and the slot model is drawn whole.
- No clipping detection, and no attempt to sink a piece into the body.
- No retail or Wrath attachment bones. The offset is not read from an item display record or from `92-0.bin`.
- `92-0.bin` and any other undocumented equipment-fitting binary are not parsed.
- Source `.m2` and `.skin` files are not rewritten.
- Bones, animations, textures, and materials are not edited.
- Nothing is exported.
