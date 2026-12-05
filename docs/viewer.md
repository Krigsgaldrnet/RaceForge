# Model viewer

Edit SD and Edit HD choose which body paths are stored. An OBJ or STL can be opened, given skeleton points, and written as a version 264 M2. That file has no animation and no texture file id.

The top of the window groups project, export, import, and settings. Each command button sits raised, and pressing it sinks the face. The viewer tools sit on their own shelf and scroll sideways when the window is narrow.

Hold the left mouse button on the 3D view and drag to turn the camera. Hold the right button to slide. Roll the wheel to zoom.

Front, Side, Back, and Above move the camera without changing the model. Reset camera frames the mesh again. Left-drag still orbits.

The Move tab lists submeshes read from the skin. Uncheck a row to hide that range of triangles. Show all parts turns them back on. The source skin is not rewritten. A record that does not fit the index list is skipped and every triangle stays drawn.

Show with texture draws the `.blp` beside the model when that file is palettized, DXT1, or DXT5. The box on the view lists each non-zero file id in the `TXID` chunk. When more than one file is stored, the list starts with Each part uses its own texture. That choice draws up to six stored files, each on the parts whose lowest material layer names it. Picking one file instead draws that file on the whole mesh. A part whose texture is filled in by the game from database rows, such as character skin and hair, is drawn shaded with no image. Opening a model from the WoW client also extracts the first non-zero file data id in the `TXID` chunk and stores it as that sibling `.blp`. On the human female model that file is 32 by 32, because the skin and hair slots store no file data id. Pixels whose alpha is below one half are not drawn. A DXT1 block that uses the three-color form keeps index 3 transparent. Show armor draws the paperdoll pieces. Unchecking either box hides that layer and does not delete it.

The Animations button lists the sequences stored in the open model. Each row includes the duration stored in that sequence record. Play sequence samples the bone tracks when the file is version 264, the sequence flag says the keys are in the M2, and those keys are step or linear. It plays once and leaves the last sampled pose on screen. A version other than 264, an external `.anim`, or a Hermite or Bezier curve stays stopped. The bind pose is not played in their place. Play frames, on the Frames tab, still blends the poses you made.

Show with texture keeps the image on the mesh. Wireframe draws lines on top of that image. Uncheck Show triangles, with wireframe off, to see the vertices without triangles. Show skeleton draws a line from each bone to its parent over the model.

Armor lists Head through Tabard. Draw on model stamps a patch where you drag. The patch gets smaller as you zoom in. Erase hides triangles under the brush. Preview armor draws the pieces. Place a starting box puts a cube on the slot. Head and Shoulder have Choose attach point, then Height, Angle, and Size. Load model uses an `.m2` you already have. The source model is not rewritten.

Frames are a custom animation. Previous and Next step through them. Copy frame inserts the copy after the frame you are on. Lift up and Lower move the whole model by 0.25 on Z. Turn left and Turn right add or remove 15 degrees around Z. The boxes still accept a typed value. The X, Y, and Z buttons add or remove 15 degrees on the selected bone. Move shifts that bone by 0.05. The boxes are labeled X, Y, and Z. The bone list starts with bones whose key-bone id is in the published table, such as Head, HandL, or WeaponR. Type a name to search. Type a number to select that bone. An id that is not in that table is shown by number. The source model is not rewritten. Export posed OBJ writes the vertices on screen, including a bone pose, lift, and turn, and it leaves out parts you hid. Export OBJ still writes the bind pose. The frames are stored in `Animations/custom-animation.json`. Version 264 and newer read the 88-byte bone records at `0x2C` when every parent index is in range and every pivot is finite. Older versions do not.

Racial copies rows you loaded. Retail reads `dbfilesclient/spellname.db2` from the local client. A name or id walks the decoded rows and lists up to 200 matches. An empty search still shows the first 40. Server searches lines in a `.sql` file you choose. Client DBC opens a `.dbc` or `.db2` you already have. The copy is stored in `Metadata/racial-spells.json`. The copied row, spell id, visual spell id, and notes can be edited and saved. Remove selected spell takes that row off the list. The client and server files are not changed.

The Guide tab in the viewer says the same thing next to the controls.

## Paint, assets, and borrowed skeletons

The Inspector has nine tabs: Model, Paint, Armor, Assets, Skeleton, Animation, Racial, Sound, and Guide.

Paint draws on the body in the 3D view. The brush has a color picker, a hex box, swatches, Pick color (takes the texture color under the click), Size, Opacity, Hard edge, a matte, metallic, or glowing finish with Intensity, Mirror, and Paint through. Layers are skin, armor area, or customization. An armor area can be flagged as also having a 3D part. Detail (256, 512, 1024), Smooth, Soften layer, and Sharpen layer refine the result, and Preview with armor shows placed pieces over it. 3D line and Spike add raised shapes with pointy ends. Ctrl+Z and Ctrl+Y undo and redo, `[` and `]` change the brush size, Esc puts the tool away, and Alt-drag turns the camera while a tool is on. Save variation writes PNG and BLP copies of the painted textures, plus one see-through image per armor area and customization choice, to `Skins/<name>/` in the project. Paint lives in `Paint/<model>/`. The source model and its textures are not rewritten, and the customization choices are not written into the game's character creation tables.

Armor has Place on model: click the body and a test shape (helmet, shoulder pad, buckle, sword, shield, box) appears there. Use the model's attach point reads the attachment the M2 stores for the slot. Five sheath slots set where a put-away weapon rests.

Assets copies an `.m2`, `.obj`, or `.stl` into `Assets/Attached/` and places it where you click. A game path is extracted from the open WoW client. The pieces are drawn with the model and are not merged into its file.

Borrow a skeleton, on the Skeleton tab, writes `Models/Rigged/<body>_on_<donor>.m2` and its skin: the donor's MD20 with the body's vertices, each weighted like the nearest donor vertex. The eight original races are offered for both sexes, and any `.m2` can be chosen. A body that stands like the donor animates well. A very different shape stretches. The written file keeps the donor's materials, so it is drawn without the body's texture until one is chosen.

Animation lists 63 roles, with Assign every role this model has. Sound lists 21 events, and Check this model reports the sound cues an M2 stores.

Tips show on hover. Settings has a checkbox to turn them off.

Save is the gold button in the command row. File → Save project and Ctrl+S do the same. Closing the window while the project name, ChrRaces id, or notes are unsaved asks you to save, close without saving, or cancel. Paint, armor, assets, and the other files already stored in the project folder are written as you work, so that warning does not cover them. Buy me a coffee, beside Help, opens https://buymeacoffee.com/ilusixne.

`RaceForge.Studio.exe --project "<project folder>"` opens that project at start, and can be combined with a model path.

## Projects, races, armor, skeleton, and animation (December 4, 2026)

Opening a project puts the model it had open last back in the view (stored in `Metadata/last-model.txt`). A project with no saved model shows the race's male body, or the female body when there is no male one. Clicking a race in My custom races shows its male body, and Show male and Show female switch between them. Every Inspector tab then works on it like on any other model.

The Models search has a type list beside the folder list: Races, NPCs and creatures, Mounts, Armor, Weapons, and World objects. All resets the folder and the type.

Paint, 3D lines, and drawn armor land on one side only unless Mirror left and right (or Both sides for armor) is on. Saved paint from older projects keeps its paint on both sides. Holding Shift while dragging a 3D line pulls it off the body toward the pointer.

Draw armor on the Armor tab covers the body triangles you drag over with a raised plate that follows the body. Thickness and Smooth shape it, and Remove takes plate away. Each piece is saved in `Armor/Drawn/<model>/<slot>.json`. Try armor from the game searches the open WoW client's item models for the selected piece and puts the one you click at its attach point. Item textures that the game picks from database tables are not read, so a game piece can be drawn shaded. Auto attach every piece places each piece on the model's own attach point, then a key bone, then the body's shape.

Edit skeleton in the view (Skeleton tab) lets you click a joint or skeleton point and drag it. A moved bone is stored as that bone's translation in the project pose. Ctrl+C and Ctrl+V copy a point or joint into a new point in the same spot, and Delete removes a point. Ctrl+click, or Connect and then a click, makes the selected point hang from another point or bone. When a point and a joint share a spot, the point is picked.

Create auto animations (Animation tab) reads the skeleton and writes 29 starting animations to `Animations/Auto/<model>/`. Each one opens in Custom animation for editing, and Create keeps the ones already there. Frame playback follows the Loop checkbox under the view.

Help in the Inspector has a How it works page for every feature and a Keybinds page. Help → How every feature works and Help → Keybinds (F1) open them.

## Dec 4, 11:22 PM build

- Floor grid is built once per model, so playing a run no longer makes the view bob.
- Brush size goes down to 0.1; [ and ] step by a quarter.
- Changing Inspector tab puts any paint, draw, or place tool away. While a tool is on, a left click that misses the body does nothing, right drag turns the view, middle drag slides it.
- The skeleton is drawn after drawn armor, placed pieces, and 3D lines, so plate no longer hides it.
- Ctrl+Z / Ctrl+Y undo and redo skeleton moves, pastes, deletes, and connections while Edit skeleton in the view is on.
- Race and creature skins: textures the game fills from tables (type 1 body, 6 hair, 11-13 creature) are found by name in the model's folder of the listfile (Services/GameTextures.cs) and extracted from the open client. Model tab has a Skin variation list. Race bodies outside the CASC cache are traced by file name (humanmale.m2 -> character/human/male).
- Game model picker (ViewModels/GameModelPickerViewModel.cs, Views/GameModelPickerView.axaml): search, folder filter, list, 3D preview. Used for armor pieces (clicking one tries it on the body), assets, and the new Animation tab Effects section.
- Placed pieces and assets draw with their texture; effects draw as additive glow. Particles are not drawn.
- Create playable race: Keep the open project, and Use the model in the 3D view with its changes.
- Smoke adds "Game skins and model list: Ok". Published to artifacts\win-x64; smoke passed there.

## Dec 5 build

- Every game model list shows all its matches and scrolls to the last one: the Models panel (CASC, CDN, MPQ) and the Armor, Assets, and Effects pickers. The page buttons are gone.
- Swapping game pieces on the Armor tab keeps the spot, turn, and size of the piece already worn.
- Textures for game models: the texture stored in the model comes first, then textures named like it, trying each until the local client holds one. BLP now also decodes DXT3, plain BGRA, and palettized images with 1, 4, or 8-bit alpha.
- Chest, legs, boots, bracers, gloves, and belts come from `item/texturecomponents`. A picked piece is painted onto that slot's drawn armor using the body's texture coordinates and the CharComponentTextureSections regions (layouts 1 and 2). An empty slot is covered with the skin triangles inside those regions. The textures are copied to `Armor/Drawn/<model>/textures/`, and `TextureFiles` in the slot's json lists them.
- Assets: click one in the 3D view to select it; red, green, and blue arrows move it along X, Y, and Z, and the rings (pink X, teal Y, violet Z) turn it about those axes. Handles are drawn see-through (uSeeThrough 0.6) except the one under the pointer or being dragged. Effects can be moved on the Animation tab.
- Armor tab: click a placed piece (helm, shoulders, belt, any slot model) near its slot spot to select that slot; the same arrows and rings move and turn it. One drag is one undo step (ArmorSlotHistory.Preview during the drag, Commit at the end).
- T-pose (VIEW group): arms out to the sides from AutoAnimations.FindRig as bone adjustments, shown only; off restores the stored pose. Posing a bone while it is on saves the arms with it.
- Creature skins (texture types 11-13) come from CreatureDisplayInfo's texture variations for the model's CreatureModelData row, not from every file in the folder. Parts that use their own texture slot no longer offer "Slot N on the whole mesh".
- A Discord button sits beside Buy me a coffee and opens https://discord.gg/CkV2EYxfMj. It grows on hover and shrinks on click.
- Limits: ItemDisplayInfo and CreatureDisplayInfo are encrypted in this client, so an item texture that has no name in the listfile is not found. Textured drawn armor is not written into exported models.

## Dec 5 build, export to 3.3.5

- Game armor textures on drawn armor have Size, Move sideways, Move up/down, Fit to drawn armor, and Game layout. They are stored per slot in the drawn armor json (FitScale, FitOffset, TexSize, TexShift, TexTurn); Rotate turns the texture about the middle of the drawn area. Creatures (no type 1 skin texture) are fitted when a piece is picked.
- The asset move arrows are 9% of the model's size (were 22%).
- Export to WoW 3.3.5 (`Formats/GameModelExport.cs`, `ViewModels/ViewportViewModel.GameExport.cs`) writes `Export/Client/Creature/<Project><Male|Female>/`: a version 264 MD20 (a retail MD21 is unwrapped; particles and ribbons are dropped), one skin with the body's submeshes plus one submesh, bone combo range, and batch per added part, `.anim` files (retail AFM2 payloads), and full-color BLP textures (encoding 3) with the paint baked in. Drawn armor vertices copy the bone weights of the body vertex under them; placed pieces and assets are held by one body vertex; 3D lines by the nearest one. Erased triangles stay out. Everything is packed into `Export/patch-<name>.MPQ`.
- Checked: the human male export read back with the app's parser, an offline structure check (array bounds, skin indices, bone combos, batch references), all 15,458 external animation tracks inside their .anim files, and the MPQ read back byte for byte. Not checked: loading it in the 3.3.5 client. Retail texture kinds above 13 wear the body skin. The model's own Position/Rotation/Scale edits are not applied to the export, and the CreatureDisplayInfo and CreatureModelData rows are not written.

## Helm, shoulder and creature textures; two shoulders (December 5, later)

- Helms, shoulders, weapons and creature models from the client now get the texture the game gives them. The app reads
  ItemDisplayInfo (ModelResourcesID and ModelMaterialResourcesID), ModelFileData, TextureFileData, CreatureDisplayInfo and
  CreatureModelData straight from the local CASC archives. Those tables have encrypted sections; `BlteChunks` decodes the
  blob with the encrypted chunks left as zeros, and WdcTable already skips encrypted sections, so every other row is read.
  The newest (encrypted) items still fall back to a texture named like the model.
- Armor tab, Shoulder: choose 1 or 2 shoulders. The second one is the new `shoulder-right` slot (attachment 5, ShoulderR),
  filled with the game's matching rshoulder/lshoulder model at the mirrored spot, or a mirror of the same model.
  It is stored, drawn, checked and exported like every other slot.

## Learned from wow.export (December 5, evening)

- Default geosets: a model opens showing only id 0, hair style 1, every x01 variant and group 32, and never 17xx (eye
  glow) or 35xx; the same rule as wow.export's M2RendererGL. Before this, every variant was drawn at once, which is what
  made bodies look like they wore robes, sleeves and several hair styles stacked on top of their skin.
- TACT keys: `TactKeys` keeps the community key list in `tactkeys.txt` (fetched once from github.com/wowdev/TACTKeys, the
  list wow.export uses). `BlteChunks` decrypts 'E' chunks with Salsa20 (IV XORed with the chunk index), and WdcTable
  reads an encrypted section whenever its records arrived non-zero. Without a key the section stays zeros and is skipped.
- Two shoulders: placing the left shoulder (Place on model or a game piece; Auto attach uses the body's own right attach point) puts the right one at once at the mirror spot across the body's middle Y; each can then be clicked in the view and moved on its own.

## wow.export features ported (December 5, night)

- `GameTables` reads and caches any client DB2 by name (record id first, relationship parent last; ItemSparse rows give
  their five leading strings, the name last). `GameItems` joins Item, ItemSparse, ItemModifiedAppearance, ItemAppearance,
  ItemDisplayInfo, ItemDisplayInfoMaterialRes, ModelFileData, TextureFileData, ComponentModelFileData,
  ComponentTextureFileData, ItemSet, CreatureDisplayInfoExtra, NpcModelItemSlotDisplayInfo and ChrRaces.
- Character look (Model tab): geoset group pickers named like wow.export's GeosetMapper, and hair color.
- Body compositing: worn item region textures are painted into the type-1 skin (`ArmorTextures.ComposeOnto`), in game
  order; an NPC look replaces the skin with its baked texture; a cape sets the type-2 texture.
- Items, sets, NPC looks and imports (Armor tab): wear by name, id or set; NPC looks for the body's race and gender;
  Wowhead dressing-room links (port of wowhead.js) and WMV .chr files. Saved in `Armor/worn-items.json`, restored when the
  body opens. Classic Era only names about 19,000 items in the client; unnamed set pieces are named after their set.
- `GlbWriter`: glTF 2.0 binary with PNG textures, joints at bone pivots (inverse bind = minus pivot), and stored
  sequences baked at 15 fps as joint TRS (local = pivot·world × inverse(parent's)). Checked by rebuilding a walk frame.
- Game body armor (chest, legs, boots, bracers, gloves) only shows on drawn armor; picking one never covers body regions by itself. On creatures the texture is refitted to the drawn plate after each stroke, keeping Size, Move and Rotate.
- Piece textures: the item tables first, then textures named like the model, and only then the model's own TXID files (mostly armorreflect/visor maps). The picker re-picks the texture each click, so an older wrong guess beside the model is replaced.
- Del in the view removes the selected asset (Assets/Animation tab) or takes the selected slot piece off (Armor tab).
- Slot pieces follow the body by default (ArmorSlotState.StaysStill false): RigidFollow takes three vertices held by the bone under the slot position and carries the piece from their rest frame to their drawn frame, so it works for poses, file sequences and made frames alike.
- Drawn armor pieces can be hidden one by one (DrawnArmor.Hidden, screen only). The drawn-armor composite keeps the armor texture's alpha inside its regions, so see-through parts of a game texture show the skin under the plate.
- CASC open and the item texture tables no longer hold their locks while they read, which froze the UI for seconds when a project or model was opened.
- WASD flies the camera (W/S forward and back level with the ground, A/D sideways, Q/E down and up, Shift faster); keys are tracked while held and move every frame by a share of the zoom distance.
- Piece textures: a saved texture of 64x64 or less is treated as an old guess (shine and visor maps) and picked again; pieces are re-textured when the name list or item tables finish loading; lshoulder/rshoulder models also match shoulder_*.blp. The Armor tab lists the selected piece's texture variations (item tables plus files named like it) to pick from; the left shoulder's pick is copied to the right one.
