# Race fields

Opening a race from My Custom Races copies that package key's stored original snapshot into the open project's `Metadata/race.json`. The copy is the snapshot text already kept in SQLite. Ids, names, model paths, spell text, and `Unknown` values stay as stored. This does not download the zip, open the MPQ, or rewrite the library snapshot row.

The file keeps format version 1, the package key, the original snapshot text, and a working copy. A file whose format is not version 1, or that cannot be read, is left unchanged. Opening a race again replaces `race.json` for the open project. `Project.json` is not part of this file and its format version is unchanged.

## What can be edited

The working copy accepts edits to:

- name
- description
- faction
- male SD model path (`maleModel`)
- female SD model path (`femaleModel`)
- male HD model path (`maleModelHd`), optional
- female HD model path (`femaleModelHd`), optional
- model detail (`sd` or `hd`)

Description is not a field in the stored snapshots. It starts empty, and the comparison stays empty until a description is typed. Notes stay on the imported `notes` field. They are not the description.

Race id is shown and stays locked. **Change race id** writes a new non-negative integer and is one undo step. Typing in the name, description, faction, or model boxes does not change the id. Undo and Redo walk the working copy for this session. The file keeps the current copy only, so a restart opens that copy with an empty undo stack.

Every other imported field stays as copied. That includes spells (`racialAbilities`), model references, animations, customization, armor, armor fit, voice, dependencies, source files, compatibility, and notes. There is no spell editor in this pass.

## Comparison

The comparison lists working-copy fields whose text differs from the original snapshot. A name change lists only Name. Change race id lists only Race id. Undo of that step removes the row. Equal fields, including every `Unknown` value that was stored, are not listed.

## SD and HD

Edit SD and Edit HD choose which pair Use as male body and Use as female body write. A race can store one pair, the other, or both. An empty HD path is optional and is not filled in. Export still requires the SD male and SD female files. A stored HD path is copied when the file exists, and a stored path that is missing is listed under missing optional models. It does not by itself fail the export.

## Imported mesh

An `.obj` or `.stl` can be opened in the view. Use as male body or Use as female body writes a version 264 `.m2` and a sibling `00.skin` for the detail you are editing. Skeleton points on that file become the bones. A point named with a key-bone name, such as Head or Root, stores that id. Any other name stores no key-bone id. Each vertex is weighted 255 to the nearest point. No animation, material, or texture file id is written, so the WoW client still needs those before it can show the model. FBX, glTF, and Blender files are not read. An existing `.m2` is copied as-is. Its skeleton points stay markers and are not written back into that file.

## Checklist

The Properties panel reads the open project and lists what is already stored. Refresh checklist reads it again. A missing name, model file, ChrRaces column, animation assignment, spell row, or sound stays missing. Drawn armor and the starting box are counted separately from model files, because export does not turn a drawing into a client item. The male model's sequences are compared only when that file is an `.m2` the parser can open.

## Not in this pass

No creation wizard, no sound editor, and no spell editor. No attachment bones, no `92-0.bin` parsing, and no rewrite of source model files. Open race package still does not open the archive.
