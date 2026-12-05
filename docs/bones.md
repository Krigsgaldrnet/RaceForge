# Bones

Bone records are read from an MD20 whose version is 264 or newer, when the array at `0x2C` fits in the file, every parent index is in range, and every pivot is finite. Version 264 is Wrath of the Lich King. Newer files in this client use the same 88-byte record. A file that fails those checks keeps the mesh and names the error. Versions below 264 do not read the array. The field placement is the one published at https://wowdev.wiki/M2. The header note on that page says its offsets are for expansion level 3 and later. Each vertex's four bone weights and four bone indices are read. A pose rotates the selected bone around the pivot at byte `0x4C` and moves the vertices by those weights. The pose is stored in the project's `Animations/skeleton-pose.json`. The source `.m2` is not rewritten. A file with no bone records cannot be posed bone by bone. Raise and Turn still move the whole model.

## Where the array sits

The header field at `0x02C` is `M2Array<M2CompBone> bones`. An `M2Array` is a `uint32` count followed by a `uint32` offset, so the count is at file offset `0x02C` and the first record's offset is at file offset `0x030`.

That label lines up with the field before it. `sequenceIdxHashById` is the `M2Array` at `0x024`, and eight bytes later is `0x02C`. The playable-animation lookup that sits between those two fields is inside the `max_expansionlevel=2` branch, so it is not in this header. A count of zero means the file has no bones. No humanoid skeleton is added to fill that list.

## One Wrath record

`M2CompBone` is published without per-field offset comments. The parent field is fixed by the two fields in front of it, and the stride is the sum of the published pieces.

| Offset | Field | Size |
| --- | --- | --- |
| `0x00` | `int32` key_bone_id | 4 |
| `0x04` | `uint32` flags | 4 |
| `0x08` | `int16` parent_bone | 2 |
| `0x0A` | `uint16` submesh_id | 2 |
| `0x0C` | union of two `uint16` values or one `uint32` boneNameCRC | 4 |
| `0x10` | `M2Track` translation | `0x14` |
| `0x24` | `M2Track` rotation | `0x14` |
| `0x38` | `M2Track` scale | `0x14` |
| `0x4C` | `C3Vector` pivot | 12 |

`parent_bone` is the `int16` at `0x08`. The page says it is the parent bone id, or -1 when the bone has no parent.

The track size is the Wrath form of `M2Track`. `VersionRange` with `max_expansionlevel=3` and `max_exclusive=1` is everything before expansion level 3. Wrath is level 3, so the other branch applies: timestamps are an `M2Array` of `M2Array<uint32>` at `0x04`, values are an `M2Array` of `M2Array` at `0x0C`, and the struct ends at `0x14`. An `M2Array` is 8 bytes. The rotation track uses `M2CompQuat` rather than `C4Quaternion` because that switch is only `max_expansionlevel=1`. The track header is still `0x14` bytes either way, because the quaternion values are not stored inline.

`C3Vector` is three floats, `0x00`, `0x04`, and `0x08`, on https://wowdev.wiki/Common_Types, so the pivot is 12 bytes. Three tracks are `0x3C` bytes. The fields through the union are 16 bytes. The record is `16 + 0x3C + 12 = 0x58` bytes.

## What the tree shows

The cube fixture leaves the count at zero, so its tree is empty. The second fixture is `fixtures/wotlk-two-bones/two-bones.m2`. `M2Fixture.WriteTwoBones` writes the cube geometry plus two records. Bone 0 stores parent -1. Bone 1 stores parent 0. Both store key_bone_id -1, which the page defines as "not a key bone", so neither record is given a name from the key-bone table.

The tree shows the bone index and that parent index for each record actually in the file. Parent bone selects the parent stored on the current bone. The bone list starts with key-bone names. Uncheck Named bones only to list every bone in the tree. Previous named and Next named step through the key-bone names. FootL, FootR, ShoulderL, ShoulderR, Chest, Waist, HandL, HandR, Head, and Root jump to those key bones when the file has them. Frame bone points the camera at that bone's stored pivot. A pose can move the mesh off that point. A typed number still selects that bone index. Copy bone to next frame writes that bone's numbers onto the following frame and leaves the current frame on screen. A parent index of -1, or an index that does not point at another record, stays a root. The label still shows the stored parent index. The key-bone id at byte 0 is labeled when it is one of the published ids, such as 6 for Head or 26 for Root. An id of -1, and any id that is not in that table, stays unnamed. No Arm, Head, Hand, or other named bone is inserted when the file does not contain it.
