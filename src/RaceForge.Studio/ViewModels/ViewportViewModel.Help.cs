namespace RaceForge.Studio.ViewModels;

public sealed record GuideSection(string Title, string Body);

public sealed record KeybindRow(string Keys, string Action);

public sealed record KeybindGroup(string Title, IReadOnlyList<KeybindRow> Rows);

/// <summary>The Help tab: how every feature works, and every keybind.</summary>
public sealed partial class ViewportViewModel
{
    private int _inspectorTab;
    private int _helpPage;

    /// <summary>The Inspector tab on screen. The Help tab is the last one.</summary>
    public int InspectorTab
    {
        get => _inspectorTab;
        set
        {
            // Each brush belongs to its tab: leaving the tab puts it away so a click turns the view again.
            if (SetProperty(ref _inspectorTab, value))
            {
                StopTools();
                SceneChanged?.Invoke();
            }
        }
    }

    /// <summary>0 shows how every feature works, 1 shows the keybinds.</summary>
    public int HelpPage { get => _helpPage; set => SetProperty(ref _helpPage, value); }

    public const int HelpTabIndex = 8;

    public void ShowHelp(bool keybinds)
    {
        InspectorTab = HelpTabIndex;
        HelpPage = keybinds ? 1 : 0;
    }

    public IReadOnlyList<GuideSection> GuideSections { get; } =
    [
        new("Getting started", "File > New project, or pick a race in My custom races, opens a project. A project remembers the model you had open last and puts it back in the view when you open the project again. When nothing was open yet, the race's male body (or female body if that is the only one) is shown. The Inspector on the right holds a tab for each job: Model, Paint, Armor, Assets, Skeleton, Animation, Racial, Sound, and this Help tab."),
        new("Finding models", "The Models panel on the left lists models from your local folders, the open WoW client, and the online catalog. Type in the search box to filter by name. The type list next to the folder picks one kind of model: Races, NPCs and creatures, Mounts, Armor, Weapons, or World objects. The All button next to it shows every folder and every type again. Click a model to open it in the 3D view."),
        new("WoW clients and model names", "Settings names your WoW folder: retail, or your own client such as 3.3.5a, Ascension, or CoA. Open WoW client lists its models. A client that keeps its files in MPQ archives is read archive by archive, patches over the base ones, and RaceForge writes a listfile for that client (the model and texture names it holds) into its data folder, so the next open is quick; it is made again when a patch changes. Archives without a list of their own, and retail clients, are named by the community listfile from github.com/wowdev/wow-listfile: Get model names downloads it once (about 150 MB). Spell, item, and CharSections tables are read from retail CASC. They are not read from MPQ clients: search a Spell.dbc or a server .sql for racials, and face overlays that the game composites from CharSections stay off."),
        new("My custom races", "The My custom races list shows every race you made. Click one to open its male body in the 3D view, or use Show male and Show female. Once it is on screen every tab works on it the same as on any other model: paint it, draw armor on it, edit the skeleton, and create animations for it."),
        new("Camera", "Hold the left mouse button on empty space in the 3D view and drag to turn around the model. Hold the right button to slide. Roll the wheel to zoom. Front, Side, Back, and Above jump to that view. Reset frames the mesh again. While a paint, draw, or place tool is on, the left button belongs to the tool and a click that misses the body does nothing; hold Alt with the left button to turn the view (the right button also turns it for the place tools), and the middle button to slide it. With a brush or the image stamp on, hold the right button and drag left or right to make it smaller or larger. Switching to another Inspector tab puts the tool away."),
        new("Display", "Texture keeps the image on the mesh. Wireframe draws gold lines on top. Skeleton draws a line from each bone to its parent and a dot on each joint, and it follows the pose on screen. Mesh hides the body so you can see armor or bones alone. Armor hides every placed piece without deleting it."),
        new("Texture and parts", "The Model tab lists the textures and submeshes of the open model. Each part uses its own texture draws every stored texture on the parts that name it; picking one file draws that file on the whole mesh. Uncheck a part to hide its triangles. Only this hides the others. The source file is not rewritten."),
        new("Race skins and variations", "Races and many creatures get their skin from the model's folder in the open WoW client, not from a row written here: the body skin and hair of a race, and the skins of a creature. Hair and facial-hair parts use the hair color even when the model file names the body skin on every batch, which 3.3.5 bodies do. Face overlays the game composites from CharSections.dbc are not applied. Skin variation on the Model tab lists every body color the client has. A race body copied into a project keeps its game name, such as humanmale.m2, so its skins are found too."),
        new("Playing animations", "The bar under the 3D view lists the sequences stored in the model. Space plays and pauses. Loop repeats the sequence and also loops the frames of a custom or auto animation; with Loop off playback stops on the last pose. Speed plays it slower or faster. Stop returns to the pose you edit. Keys stored in an external .anim file, or Hermite and Bezier curves, are not played and the bar says why."),
        new("Painting on the model", "On the Paint tab pick Paint and drag on the body. Choose a color from the picker, type a hex code, click a swatch, or use Pick color and click the model. Size, Opacity, and Hard edge shape the brush; Size goes down to 0.1 for fine detail, the bracket keys [ and ] make it smaller and larger, and so does holding the right mouse button and dragging left or right in the view. Every slider's number can be clicked to type an exact value. Finish makes the paint matte, metallic, or glowing. Paint only lands on the side you paint. Turn on Mirror left and right to paint both sides at once. Paint through to the far side reaches the back of thin parts. Erase removes paint. Esc puts the tool away."),
        new("Tattoos, marks, and images", "On the Paint tab, under Image, press Choose an image (PNG, JPG, WebP, BMP, or BLP) and turn on Place image. Each click on the body stamps the image there, facing out of the surface, onto the selected layer. See-through parts of the image stay see-through. Size sets how big it is and Rotate turns it. Mirror left and right places a flipped copy on the other side. Ctrl+Z takes a stamp back."),
        new("Settings and updates", "Settings has Show RaceForge Studio on my Discord profile: while the app runs and the Discord desktop app is open, your Discord profile shows RaceForge Studio with Buy me a coffee and RaceForge Discord buttons (nothing about your projects is shared). Update, in the top bar (also Help > Check for updates), installs the latest RaceForge release from GitHub into the folder this copy is running from, including a folder on another drive: the app closes, the new files are copied in, and it opens again. A gold bell sits next to Update when a newer version is already on GitHub."),
        new("Layers and skin variations", "A skin layer becomes a skin variation. An armor area marks where a chest, bracers, gloves, and the other pieces sit. A customization layer is one choice, such as an eye or hair color. Save variation writes the visible paint onto copies of the model's textures as PNG and BLP into the project's Skins folder."),
        new("Preview and refine", "If paint looks blocky, raise Detail or turn Smooth on. If it looks blurry, raise Detail and use Sharpen layer. Soften layer blurs the selected layer. Preview with armor shows the placed armor over the paint."),
        new("3D drawing", "3D line lays a raised line along the surface where you drag. Hold Shift while you drag to pull the line off the body into the air, toward the pointer, for horns, fins, and spikes that stick out; let go of Shift to go back to following the skin. Spike stands a point up where you click. Pointy start and Pointy end taper the line, Point length sets how much of it narrows, Lift floats it off the skin, and Roundness sets how many sides it has. A line is drawn on one side only unless Mirror left and right is on. Shapes use the brush color and finish, follow the body when a pose plays, and Export OBJ saves them as a mesh."),
        new("Draw armor", "On the Armor tab pick the piece (Chest, Wrist, Hands, Waist, and the rest), turn on Draw armor, and drag over the body. The part you cover becomes a raised plate that follows the body when it moves. Thickness sets how far the plate stands off the skin and Smooth rounds its surface. Remove takes plate away under the brush. Hide skin hides body triangles that would poke through. Both sides mirrors what you draw. Use brush color and finish gives the plate the Paint tab's color, metal, and glow. Clear drawn armor removes the plate for that piece. Each piece is saved in the project for this model. Under Drawn pieces on screen, untick a piece to hide it while you work on what is under it (a shirt under a chest); it is still saved and exported. Where a game armor texture is see-through (gaps meant to show skin), the plate is see-through too, so the skin shows."),
        new("Piece models from the game", "On the Armor tab pick a piece such as Head or Shoulder and press Load a piece model, or use Piece models from the game directly. Pick a folder (helms, shoulders, belts, capes, shields, weapons, armor sets), type words such as plate, and press Search or Enter. Click a model: the preview below the list shows it alone (drag to turn it, wheel to zoom), and it goes straight onto the body at its attach point next to any armor you drew, so you can click through pieces and compare them. Clicking another one swaps the model and keeps the spot, turn, and size of the one before, so you can place one piece and then try many. Its texture is the one stored in the model, else one found by name in the client; some item textures are only named in tables the client keeps encrypted, and those pieces are shaded plain. Piece from a file uses an .m2 from disk instead. Every list shows all its matches: scroll to reach the last one."),
        new("Chest, legs, boots, bracers, gloves, and belts from the game", "In the game these pieces are not models: they are textures painted onto parts of the body. On the Armor tab pick Chest, Legs, Feet, Wrist, Hands, or Waist; the game list switches to that kind (Chests (drawn armor) and so on). Search, then click one: the preview shows its textures and the drawn armor for that piece wears them, each in the part of the body the game puts it (a chest brings its sleeves). The texture shows only where armor is drawn: nothing is covered for you, so turn on Draw armor and drag over the body where it goes (helms, shoulders, and belts are 3D models and go to their attach points instead). Clear drawn armor takes it off. The textures are copied into the project. Under the drawn armor controls, Size, Move sideways and up/down, and Rotate slide, scale, and turn the texture on the plate, Fit to drawn armor stretches it over all of the drawn plate (done for you on creatures, whose bodies are not laid out like a playable race's), and Game layout puts it back."),
        new("Export to WoW 3.3.5", "Export to WoW 3.3.5, in the File row over the 3D view, writes the body on screen as a model the 3.3.5a client loads: version 264 with one skin file and its .anim files, the visible paint baked into its own textures, and the drawn armor, placed pieces, assets, effects, and 3D lines added as textured parts that bend with the bones under them. Bones you moved or turned on the Skeleton tab are written into every animation, so the model plays in the game as it does in the view. A retail model is converted (its animations are taken out of their retail wrapper, and its particles are left out because retail particle records crash that client). Everything goes to Export/Client in the project and into Export/patch-<name>.MPQ: put it in the client's Data folder so it loads last, and point the race's CreatureModelData row at the path the status line names. The body skin and hair stay filled in by the client like the game's own races, so skin colors and worn chest, legs, gloves, and boots still show; paint on them is baked into one file per skin color, Character\\Race\\Gender\\RaceGenderSkin00_NN.blp, for CharSections rows to name (not written yet)."),
        new("Character look", "Model tab, Character look: pick the hair style, facial hair, ears and the other groups the body has, like the character creation screen; each choice shows one variant of that group. Hair color is under Texture, next to the skin color."),
        new("Game items and sets", "Armor tab, Game items, sets and NPC looks: search an item or set by name (or an item by id) and press Wear. Helms, shoulders, belts and weapons go on their spots with the model made for this race and gender; chest, shirt, legs, boots, gloves, bracers and tabards are painted into the skin the way the game composes them; robes, sleeves, kneepads and capes switch the body's parts. What you wear is saved with the project. Take all off removes it. This client only names some items (the server sends the rest), so unnamed set pieces show as the set name and item id."),
        new("NPC looks", "Armor tab, NPC looks for this body: lists the client's NPC looks made for this race and gender. Wear puts on the look's baked skin (body, face and armor in one texture) and its helm, shoulders and other gear."),
        new("Import a look", "Armor tab: paste a Wowhead dressing-room link and press Import link, or open a WoW Model Viewer .chr file. The items of that look are worn on this body; a look made for another race or gender is fitted to this one."),
        new("Export GLB", "Export GLB, in the File row over the 3D view, writes the body as it is shown (parts, worn textures and look) as a .glb file in the project's Export folder: textures embedded, the skeleton as joints with skin weights, and up to 60 animations stored in the model. Blender opens it with File > Import > glTF 2.0; Unity and Unreal read it too."),
        new("Two shoulders", "On the Armor tab, choose Shoulder, then 1 shoulder or 2 shoulders. With 2, the piece on Shoulder is copied to Shoulder: second (right) at the mirrored spot: the game's matching right model (rshoulder for lshoulder) when there is one, else a mirror of the same model. Whenever the left shoulder is placed (Place on model or a game piece), the right one is put at once at the mirror spot across the middle of the body. Click either shoulder in the view to move or turn it on its own, or pick Shoulder: second (right) to swap that side. 1 shoulder takes the right piece off."),
        new("Parts shown at first", "A model opens with the parts the game shows when nothing is worn or customized: the base body, the first hair style, and the first variant of each group (bare hands, plain legs, no robe), without the eye glows. That is how wow.export opens models too. Tick any part on the Model tab to show its other variants."),
        new("Helm and shoulder textures", "Helms, shoulders, weapons, and creature models from the client get the texture the game gives them, read from the client's item and creature display tables. The newest items, whose table rows are encrypted, still fall back to a texture named like the model, unless the community TACT key list (tactkeys.txt in the app data folder, fetched once from github.com/wowdev/TACTKeys the way wow.export does) has their key."),
        new("Placing armor and auto attach", "Pick a piece, turn on Place on model, and click the body where it belongs. A test shape appears; Try this shape swaps in a helmet, shoulder pad, belt buckle, sword, shield, or box, and Load a piece model uses a real item file. Use the model's attach point moves the piece to the point the model file stores. Auto attach every piece reads the skeleton and puts the head, shoulders, waist, hands, back, and weapons where they belong: it uses the file's attach points first, then the head, shoulder, and waist bones, and then the body's shape. Placement boxes fine-tune the spot afterwards."),
        new("Assets", "The Assets tab adds horns, tusks, tails, and other parts. Search the WoW client's item parts, creatures, characters, spell effects, or world objects, click one to see it in the 3D preview, and press Add to this race. Or choose an .m2, .obj, or .stl, or type a game path. The file is copied into the project, then you click the body where it goes. Size, Lift, and the turn sliders adjust it, Copy to other side places a second one across the body, and each piece follows the bone it sits on. To move one, click it in the 3D view: red, green, and blue arrows appear on it. Drag the red arrow to slide it along X, the green one along Y, and the blue one along Z, or drag a ring to turn it: the pink ring turns about X, the teal one about Y, and the violet one about Z. The handles are see-through until the pointer is on one. The asset's Undo puts it back. Effects can be moved the same way on the Animation tab."),
        new("Moving helms, shoulders, and belts in the view", "On the Armor tab, click a placed piece such as the helm, a shoulder, or the belt in the 3D view (near the spot it hangs from). It becomes the selected slot and gets the same arrows and rings as assets: drag an arrow to slide it along X, Y, or Z, or a ring to turn it. The whole drag is one Undo step, and the slot fields follow. Del takes the selected piece (or, on the Assets tab, the selected asset) off. When the game has more than one texture for the piece (colour variations), the Texture of this piece list lets you pick another. Follows the body when it moves (on by default) makes the piece ride on the bone under it, so a helm turns with the head during animations; untick it to keep the piece where it was placed."),
        new("T-pose", "T-pose in the VIEW group puts any skeleton's arms straight out to the sides, which makes placing and painting easier. It finds the arms the same way the made animations do. It is only on screen; turn it off to go back. If you pose a bone while it is on, the arms are saved with that pose."),
        new("Editing the skeleton in the view", "On the Skeleton tab turn on Edit skeleton in the view. Click a joint or a skeleton point to select it; hold the mouse and drag to move it, and the skin follows a moved bone. Ctrl+C copies the selected point or joint, and Ctrl+V pastes a new point in the same place so you can drag it out. Delete removes the selected point. Ctrl+Z undoes the last skeleton change (a move, paste, delete, or connection) and Ctrl+Y redoes it. To add a connection, select a point and Ctrl+click (or turn on Connect and click) the point or bone it should hang from. Reset bone puts a moved bone back. Drag empty space to turn the view."),
        new("Skeleton points and borrowing a skeleton", "Add skeleton point drops a marker. On an OBJ or STL, Parent to previous and a key-bone name become the bones of the written M2. Use this race writes a new model that keeps a donor race's bones and animations and carries your body; each vertex copies the bone weights of the nearest donor vertex."),
        new("Auto animations", "On the Animation tab press Create auto animations. It reads this skeleton, finds the spine, chest, head, arms, forearms, thighs, and shins, and writes 29 starting animations: stand, walk, run, jump, one- and two-handed attacks, a sweep, punch, kick, ready stances, two casts, parry, shield block, dodge, hit, death, roar, laugh, cheer, dance, wave, bow, point, kneel, sit, sheath, and swim. Click one to play it. It opens in Custom animation, so you can pick a frame and turn a bone to fit your skeleton; the change stays on that frame and is saved into that animation. Pressing Create again keeps the ones you edited. Back to my custom animation returns to your own clip."),
        new("Effects", "The Animation tab's Effects section puts spell effects and other client models on the body. Choose the spot (right hand, left hand, head, chest, back, waist, or feet), search the client's spells folder, click an effect to see it in the preview, and press Add this effect. It shows in the 3D view as glowing light and follows that spot while an animation plays. Particles are not drawn, so an effect made only of particles shows nothing. Size, turn, and lift it on the Assets tab; Remove effect takes it off."),
        new("Custom animation", "Each frame is one pose. Add frame copies the pose, then pose the bones and add the next one. Insert halfway puts the blend between two frames into a new frame. Swap with previous and Swap with next reorder frames. Lift up, Lower, Left, and Right move or turn the whole model. Play blends from one frame to the next."),
        new("Posing bones", "The bone list starts with named bones such as Head or HandR; uncheck Named bones only to list every bone. Type degrees or a move in a box and press Enter, or use the minus and plus buttons. Parent bone selects the parent. Copy bone to next frame writes this bone onto the next frame. Reset frame bones clears every bone on this frame."),
        new("Animation roles", "The Animation tab lists every action a race performs. Select a role, select a sequence, and press Assign, or fill every role this model can fill at once. Play role shows the assigned sequence. Only Stand, Walk, and AttackUnarmed are required."),
        new("Racial spells", "The Racial tab searches spell names in the open client, a server .sql file, or a .dbc/.db2 file. Copy stores your choice in the project, where the row, spell id, visual id, and notes can be edited."),
        new("Sounds", "Check this model reads the sound cues stored in the model. Voice sounds are never inside a model file, so the list below lets you give a wav or ogg to each event: attacking, taking damage, laughing, roaring, jumping, and the rest. The files are copied into the project."),
        new("Undo", "Ctrl+Z undoes the last paint stroke, 3D shape, drawn armor stroke, or refine step, and Ctrl+Y or Ctrl+Shift+Z redoes it. Armor placement, attached assets, animation roles, and sounds each keep their own Undo button beside their controls."),
        new("Create a playable race", "Create playable race walks through the project, the race name, the male body, a death sound, and the export. When a project is open, Keep the open project is chosen first, and the model step offers the model in the 3D view with the changes you made to it: its paint, drawn armor, placed pieces, assets, effects, pose, and animations stay with it, because they are stored in that project under that model."),
        new("Saving and exporting", "Ctrl+S saves the project. File > Export client package and Export server SQL write the race's files once race.json has every required column. The Properties panel names the next missing step. Hovering a control shows a short tip; Settings can turn the tips off."),
    ];

    public IReadOnlyList<KeybindGroup> Keybinds { get; } =
    [
        new("Anywhere", [
            new("Ctrl+S", "Save the project"),
            new("F1", "Open this keybinds page"),
            new("Ctrl+Z", "Undo the last paint, 3D shape, or drawn armor stroke"),
            new("Ctrl+Y or Ctrl+Shift+Z", "Redo"),
            new("Space", "Play or pause the animation"),
        ]),
        new("Camera in the 3D view", [
            new("Left drag on empty space", "Turn around the model"),
            new("Right drag", "Slide the view"),
            new("Click an asset (Assets tab)", "Select it and show its move arrows"),
            new("Drag a red, green, or blue arrow", "Move the selected asset along X, Y, or Z"),
            new("Drag the pink, teal, or violet ring", "Turn the selected asset or armor piece about X, Y, or Z"),
            new("Click a helm, shoulder, or belt (Armor tab)", "Select that piece and show its arrows and rings"),
            new("Del (a piece or asset selected)", "Take the selected armor piece or asset off; Undo puts it back"),
            new("W, A, S, D (in the view)", "Fly the camera forward, left, back, right; Q and E go down and up; hold Shift to go faster"),
            new("Mouse wheel", "Zoom in and out"),
            new("Alt + left drag", "Turn the view while a paint, draw, or place tool is on (right drag also does it for place tools)"),
            new("Middle drag", "Slide the view while a tool is on"),
        ]),
        new("Paint, 3D drawing, and draw armor", [
            new("Left drag on the body", "Paint, erase, draw a 3D line, or draw armor plate"),
            new("Right drag left or right", "Make the brush (or the image being placed) smaller or larger"),
            new("Click a slider's number", "Type an exact value; Enter sets it, Esc puts it back"),
            new("Shift while drawing a 3D line", "Pull the line off the body toward the pointer"),
            new("[ and ]", "Make the brush smaller or larger (down to 0.1)"),
            new("Esc", "Put the current tool away"),
        ]),
        new("Skeleton editing (Edit skeleton in the view on)", [
            new("Click a joint or point", "Select it"),
            new("Hold and drag a joint or point", "Move it"),
            new("Ctrl+click another point or bone", "Connect the selected point to it"),
            new("Ctrl+C", "Copy the selected point or joint"),
            new("Ctrl+V", "Paste a new point in the same place"),
            new("Delete", "Remove the selected skeleton point"),
            new("Ctrl+Z", "Undo the last skeleton change"),
            new("Ctrl+Y or Ctrl+Shift+Z", "Redo the skeleton change"),
        ]),
        new("Text boxes", [
            new("Enter", "Apply the number typed in a bone, placement, or raise box"),
            new("Enter in a game model search box", "Search the WoW client"),
        ]),
    ];
}
