# Export to WoW 3.3.5: limits and how to lift them

Findings from December 5, 2026, comparing the export of the Classic client's `humanmale.m2` (v272) with the 3.3.5
client's own `Character\Human\Male\HumanMale.m2` (v264, from `C:\Ascension Local\Data\patch.MPQ`).

## 1. Skin colors, and equipped gear on the body (most important)

**Now:** the export turns texture kind 1 (body skin) and 6 (hair) into fixed files. That also stops the 3.3.5 client
from painting equipped chest, legs, gloves, boots and bracers onto the body, because it composes those item textures into
the kind 1 skin.

**Fix:** keep kinds 1 and 6 as the game fills them, and give the client the skins through `CharSections.dbc` instead:
- For every skin color the body has (the Skin variation list), bake the visible paint into that color's skin and write it as
  `Character\<Race>\<Gender>\<Race><Gender>Skin00_<NN>.blp`; the same for face, hair, and underwear sections when painted.
- Write the matching CharSections rows (race, sex, section, variation, color, texture paths) when the DBC export runs.
- The texture layout is the same: the Classic and 3.3.5 bodies share one UV layout, so a 512 or 1024 skin composes the same
  as the 256 one the old client ships.

Needs the DBC step (not written yet, by choice).

## 2. Race data rows

ChrRaces is exported; CreatureDisplayInfo and CreatureModelData are not. When it is time: merge rows by id into copies of
the client and server DBCs (the CoA pipeline's `tools/merge.py` approach), with the model path the export names, and the
scale from item 4.

## 3. Extra texture kinds (15 to 18) and body parts

No batch of the Classic human male uses kinds 15 to 18, so the remap to the body skin never shows. The geoset groups are
the same as the 3.3.5 HumanMale (0 to 5, 7 to 13, 15, 17, 18); the Classic model only adds cape and belt variants
(1507 to 1510, 1801, 1803, 1804) that the 3.3.5 client never selects. Low risk; confirm in game.

## 4. Model tab Position, Rotation, Scale

**Scale:** either set CreatureDisplayInfo.CreatureModelScale (no file change), or bake it: multiply vertex positions,
bone pivots, attachment and event positions, bounds, and every translation key (inline and in the .anim files).
**Position and rotation:** the game always stands a model at its origin facing +X, so these are viewing aids. Baking a
rotation would also mean rotating every bone's rotation and translation keys; not worth it unless a body is built lying down.

## 5. Particles and ribbons

They are dropped because retail records crash this client (the CoA pipeline found the same: unknown emitter types and track
offsets). Porting means rewriting each retail emitter into the 0x1DC-byte WotLK record: keep plane and sphere emitters,
drop multi-texture fields and newer emitter types, and re-point its tracks. Effects attached as assets are geometry and do
export; only particle-made effects are lost.

## 6. Other things to know

- Helmets: the client loads `<helm>_<RacePrefix><Gender>.m2`. A new race needs the prefix of an existing race (ChrRaces
  ClientPrefix) or its own helm copies.
- Classic bodies carry more vertices, bones, and sequences than 3.3.5 ones (16,924 / 218 / 416 against 5,265 / 138 / 156).
  Fine for the format; heavier in game. A body taken from the 3.3.5 client itself (MPQ source) avoids the conversion.
- Not tested in the client yet: start with a creature-folder race on a test realm, one change at a time.
