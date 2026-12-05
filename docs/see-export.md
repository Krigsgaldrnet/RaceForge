# See a model and export OBJ

Drag a file onto the window. An `.m2` opens in the viewport. A `.blp` is decoded into the properties list. A `.dbc` shows WDBC rows there. A `.mpq` lists the names stored in its listfile. Other DBC magics, including `WDC5`, are named and their rows are not decoded.

Viewport → Export OBJ writes `{model}.obj` beside the model. Positions stay Z-up. Draw-time position, rotation, and scale are not written into the OBJ.

## Retail M2

The Models list is the first view. It reads `.m2` names from `listfile.txt` (RaceForge's own copy, or the wow.export listfile when that file is already on disk) and keeps the names whose file data ids are in this client's root and local archives. Each row shows the file name, with the full path under it. Search and the folder list narrow the list. The list shows 300 matches at a time. Previous models and Next models move through the rest, and the status line says which rows are on screen. Click a row and that model is extracted and drawn before Export OBJ writes a file. The 3D view fills the center. Move, armor, skeleton, and sound sit in the side tabs. Content-key paths are not shown as model names.

An `MD21` file is the chunk wrapper. The `MD21` chunk is an `MD20` file, and offsets are read from the start of that chunk. Vertices are the 48-byte `M2Vertex` at `0x3C`. For version 264 and later, profile 0 is the sibling `Modelname00.skin`. Versions before 264 draw embedded profile 0, described below. Version 264 and newer read sequence and bone records when those arrays fit and every parent index is in range. Versions below 264 do not. When that sibling name is not in the archives, the first file data id in the model's `SFID` chunk is looked up in the root and extracted under the sibling skin name.

## DXT5

BLP2 encoding 2, alpha depth 8, alpha type 7 is DXT5. Only mip 0 is decoded. DXT3, JPEG, and uncompressed BGRA are not decoded.

## Local install

Models is selected when the window opens. It reads the WoW install (the path in Settings, or `World of Warcraft` under Program Files). Search, pick a folder, and click a row. Export OBJ is on that same panel and on the 3D view. The model and its sibling `00.skin` are extracted into the local cache. Encrypted BLTE is reported and not decrypted. Names that are not in the listfile are not invented.

## Battle.net CDN

Assets → CDN → load the builds, select one, then List .m2 files. That downloads the build config and `vfs-root`, BLTE-decodes them, and lists `.m2` paths. A build with no `vfs-root` lists nothing. Open in viewport and Export OBJ download that path and its sibling skin when the path exists. Encrypted content is not decrypted.

## DB2 rows

WDC1, WDC2, WDC3, WDC4, and WDC5 rows are shown, up to 40 records. A spell search with a name or id walks those decoded rows and stops at 200 matches. An empty search still shows the first 40. Fixed records use the field structure and field storage in the file: plain integers, bitpacked values, common-data defaults, and pallet indexes. A 4-byte value that lands on a printable string in that section's string block is shown as text. WDC3, WDC4, and WDC5 offset-map records are shown from the absolute offset and size in the map, with the id from the offset-map id list. A section whose tact key is not zero is named and not decrypted. WDC1 and WDC2 offset-map records are not decoded. WDB2, WDB3, WDB4, WDB5, and WDB6 rows are not decoded. A relationship map is not added as a column.

## Older M2 skins

Versions before 264 keep profile 0 inside the M2. The view array is the `M2Array` at `0x3C` plus eight bytes, and that profile is 44 bytes with no `SKIN` magic. Its lookup and index offsets are from the start of the M2. Sequence and bone records are read for version 264 and newer when the arrays fit. Further embedded profiles are not opened.

## MPQ files

Assets → MPQ lists the names in the listfile after a drop. Open extracts the selected file into the local MPQ cache. An `.m2` also extracts `Modelname00.skin` when that name is in the archive, then the viewport parses the extracted model. Export OBJ writes the OBJ next to that extracted model. The archive itself is not modified.

## What is still not done

No MPQ patch builder, and no installer. `ChrRaces.dbc` is written from the open project only when every column the races-port reader loads is already in `race.json`; that limit is in `docs/client-package.md`. Encrypted DB2 sections and encrypted BLTE are not decrypted. WDB2 through WDB6 rows are not decoded. Sequence and bone records are read for M2 version 264 and newer when the arrays fit. External `.anim` files are not read.
