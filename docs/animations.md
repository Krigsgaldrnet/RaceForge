# Animation sequences

Sequence records are read from an MD20 whose version is 264 or newer, when the 64-byte records fit. Versions below 264 are not read. The field placement is the one published at https://wowdev.wiki/M2. External `.anim` files are not opened, and nothing in the source model is rewritten.

## Where the array sits

The header field at `0x1C` is `M2Array<M2Sequence> sequences`. An `M2Array` is a `uint32` count followed by a `uint32` offset, so the count is at file offset `0x1C` and the first record's offset is at file offset `0x20`. A count of zero means the file has no sequences. Idle, walk, and attack are not added to fill that list.

## One Wrath record

Version 264 is Wrath of the Lich King. On the wiki's expansion scale that is level 3, which is after the `max_expansionlevel=2` branch (Burning Crusade). The record therefore uses one duration, not a start timestamp and an end timestamp. Before build 6.0.1, blend time is one `uint32`.

| Offset | Field |
| --- | --- |
| `0x00` | `uint16` id, an AnimationData id |
| `0x02` | `uint16` variationIndex |
| `0x04` | `uint32` duration, milliseconds |
| `0x08` | `float` movespeed |
| `0x0C` | `uint32` flags |
| `0x10` | `int16` frequency |
| `0x12` | `uint16` padding |
| `0x14` | `M2Range` replay, `uint32` minimum then `uint32` maximum |
| `0x1C` | `uint32` blendTime |

`M2Bounds` follows blend time. The same page places a `CAaBox` at `0xA0` and the next float at `0xB8`, so a `CAaBox` is 24 bytes. `M2Bounds` is that box plus a float radius, 28 bytes, from `0x20` through `0x3B`. The wiki labels `variationNext` as `0x20` on the line after the unlabeled bounds, which does not include those 28 bytes. `variationNext` is the `int16` at `0x3C`, and `aliasNext` is the `uint16` at `0x3E`. The record is 64 bytes.

The cube fixture leaves the count at zero, so it reports no sequences. The second fixture is `fixtures/wotlk-one-sequence/one-sequence.m2`. `M2Fixture.WriteOneSequence` writes that file: the same cube geometry plus one record, animation id 1, variation 0, duration 1000. The WotLK animation-id table names id 1 `Death`. The file does not contain id 0, 4, or 16, and those names are not added to the sequence list.

A name is shown only when https://wowdev.wiki/M2/AnimationList has an official name for that id in the sections through WotLK. An id that table does not name is shown as the number alone.

## Character slots

Stand (id 0), Walk (id 4), and AttackUnarmed (id 16) are essential character slots. Assigning a sequence stores that sequence's animation id in the open project's `Metadata/animation-assignments.json`. Undo and redo walk that assignment for the session. The file keeps the current assignments only.

A slot with no assignment, or an assignment whose id is not in the open file, is reported as missing. The report does not insert a placeholder sequence. The source `.m2` and `.skin` are not modified.

## Playback

Play sequence samples bone tracks only when the M2 version is 264. Each bone's translation, rotation, and scale tracks are the 20-byte headers at `0x10`, `0x24`, and `0x38` inside the 88-byte bone. Timestamps and values are one array per sequence. A sequence flag of `0x20` means those keys are in the M2. Flag `0x40` follows `aliasNext`. Interpolation 0 holds the key. Interpolation 1 blends. Hermite and Bezier are not sampled. Versions other than 264 do not read these tracks. External `.anim` files are not opened. If the tracks cannot be sampled, playback stays stopped and the bind pose is not presented as the animation.
