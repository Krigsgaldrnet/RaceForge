<p align="center">
  <img src="docs/media/raceforge-logo.png" alt="RaceForge" width="560">
</p>

<h3 align="center"><a href="https://github.com/ilusixn/RaceForge/raw/main/download/RaceForge-Setup.exe">⬇️ Download RaceForge Studio for Windows (installer)</a></h3>

<p align="center">
  <b>Make your own playable World of Warcraft race, from body to game files, in one desktop app.</b><br>
  Free to use &middot; Windows &middot; <a href="https://discord.gg/CkV2EYxfMj">RaceForge Discord</a> &middot; <a href="https://buymeacoffee.com/ilusixne">Buy me a coffee</a>
</p>

> [!NOTE]
> **RaceForge Studio is still in development.** Things change often, some parts are rough, and bugs are expected. Reports and pull requests are very welcome (see [Contributing](#contributing)).

RaceForge Studio reads the models of a World of Warcraft client you already have (retail, or your own client such as 3.3.5a, Ascension, or CoA), lets you shape a race on top of one (paint, armor, horns, skeleton, animations, sounds, racials) and writes it out as files the 3.3.5a client loads.

## See it in action

| Paint and image stamps (tattoos, marks, logos) | Painting on a creature |
|---|---|
| ![An ice troll with the RaceForge logo stamped on its back](docs/media/paint-image-stamp.png) | ![A lion with hand-painted marks](docs/media/paint-lion.png) |

| Trying gloves from the game ([video](docs/media/game-gloves.mp4)) | Any model, any animation ([video](docs/media/model-turn.mp4)) |
|---|---|
| [![Gloves from the game on a model](docs/media/game-gloves.gif)](docs/media/game-gloves.mp4) | [![A model turning while it animates](docs/media/model-turn.gif)](docs/media/model-turn.mp4) |

| Drawing armor on the body ([video](docs/media/draw-armor.mp4)) | Posing a custom animation ([video](docs/media/custom-animation.mp4)) |
|---|---|
| [![Drawing armor plates on an imp](docs/media/draw-armor.gif)](docs/media/draw-armor.mp4) | [![Posing a lion's bones frame by frame](docs/media/custom-animation.gif)](docs/media/custom-animation.mp4) |

Click a preview to open the full video.

## Features

### Find and view models
- Search every model in your WoW client by name: races, NPCs and creatures, mounts, armor, weapons, spell effects, world objects. Your own `.m2`, `.obj` and `.stl` files work too.
- Reads retail (CASC) and older (MPQ) clients, retail `MD21` and 3.3.5 `MD20` models, and BLP textures. Race and creature skins are found by name in the model's folder. Retail CASC also reads Spell, item, and similar DB2 tables. MPQ clients do not: search a Spell.dbc or a server .sql instead, and CharSections face overlays are not applied.
- Opens a retail-style (CASC) client even when its launcher removed `.build.info`, from the build configuration in `Data\config`, and reads the "classic" root of 9.x-era clients that have no TVFS file tree.
- Remembers your window layout (panel sizes, floating and closed panels, window size) between launches. Save named layouts under File > Layouts, close and reopen panels from View > Panels, find one with Ctrl+P, and float, dock or close the panel in front from the keyboard.
- Works with any client: for an MPQ client (3.3.5a, Ascension, CoA, other private-server clients) it reads every archive in the client's own order, patches included, and writes that client's own listfile of models and textures. The [community listfile](https://github.com/wowdev/wow-listfile) is downloaded with one click to name retail files and custom archives that have no list.
- 3D view with turn, slide, zoom, WASD flying, Front / Side / Back / Above views, wireframe, skeleton, and a T-pose button.
- Plays the model's animations, with loop and speed, including 3.3.5 sequences kept in `.anim` files.

### Swap parts
- **Swap tab:** replace any body part with another race's, retail models included. Pick the donor (a race, a creature, or any model from a retail or older client), and it shows in its own 3D view. Choose a preset (Full head with all its face choices, Head, Hair, Beard, Torso, left or right arm, hand, leg or foot) or brush the triangles by hand on its wireframe, then Replace on this body. The body's own part is taken off, the new part is placed at the same joint and sized to fit, and its edge is joined to the gap.
- **Mend the seam:** Close the gaps fills the void between a swapped part and the body with triangles in the body's skin. By hand, pick points along the gap and connect one onto another, add a triangle between three, or delete a triangle. Every step makes a new body, with undo.
- Take any parts of any model (hair, beard, ears, a head, arms, any customization geoset) and add them to another body: a gnome with night elf hair and ears, a dwarf head on a draenei. The taken parts keep their skinning, matched to the new body's skeleton, so they move with its head, jaw and arms in every animation. Size and position are fitted automatically and can be fine-tuned.
- Wear a texture taken from another model on the open one, then paint over it.
- Character look: hair, facial hair, ears and the other customization groups, skin and hair color, like the character creation screen.

### Paint
- Brush, eraser and color picker, painted straight on the model, with size, opacity, hard edge and matte, metallic or glowing finishes.
- Mirror left and right, paint through to the far side, layers (skin variations, armor areas, customization choices), soften and sharpen.
- **Image stamps:** place any PNG, JPG, WebP, BMP or BLP on the body as a tattoo, mark, rune or logo, with size and rotate.
- 3D lines and spikes for horns, fins and ridges that stand off the body.
- Right-drag left/right to resize the brush, and type an exact value next to any slider.
- Save the paint as skin variations (PNG and BLP).

### Armor
- **Draw armor** on the body: the area you cover becomes a raised plate that follows the body when it moves, with game armor textures on it.
- Wear items and sets from the game by name or id: helms, shoulders, belts and weapons on their spots, and chests, legs, boots, gloves and bracers painted into the skin the way the game does it.
- NPC looks for the body's race, Wowhead dressing-room links and WoW Model Viewer `.chr` files.
- **Fit the body to armor:** gloves, bracers, sleeves, boots and robes switch parts of the body to an armor shape, such as a flared glove cuff. See each shape on the body and give any of them the bare shape, so armor stops changing the body's outline. A fitted copy of the body is written.
- Place and move pieces in the view with arrows and rings, one or two shoulders, and auto attach to the model's attach points.

### Assets and effects
- Add horns, tusks, tails and other parts from the client or from your own files, and spell effects on the hands, head, chest, back, waist or feet.

### Skeleton and animation
- Move joints in the view; the skin follows, and your changes play on top of the model's animations.
- Borrow a race's skeleton and animations for your own body.
- **Auto animations:** 29 starting animations (stand, walk, run, jump, attacks, and more) made from the skeleton.
- **Custom animations** frame by frame: move bones by hand or by numbers, save each pose to a frame, then play, insert halfway, hold and reorder frames.
- Animation roles: assign which sequence the race uses for each action.

### Racials and sounds
- Find racial spells in the client, a server `.sql` or a `.dbc`/`.db2`, and keep your picks in the project.
- Give a sound to each voice event (attack, wound, laugh, roar, jump, and the rest).

### Export
- **Export to WoW 3.3.5:** a version 264 model with its skin and `.anim` files, your paint baked into its textures, drawn armor, pieces, assets, effects and 3D lines added as parts that bend with the bones, your skeleton edits written into every animation, and a `patch-*.MPQ` ready for the client's Data folder.
- Export GLB (with skeleton and animations), OBJ and posed OBJ.
- Create playable race: a guided path through the race name, bodies, death sound and export. Export client package and server SQL write the race's files once its data is complete.

### AI assistants (MCP)
- Any MCP-capable AI (Claude Desktop, Claude Code, Cursor and others) can build a race with you: create the project, search and open models, swap body parts (retail donors too) and mend the seam, fit the body to armor, play animations, borrow a skeleton, paint, take screenshots of the view, set the race's name, faction and start zone, check what is missing, export, and install. It works in the app you have open, so you see each change and can touch it up between its steps. Installing into your game still asks you first. See [MCP setup](#mcp-setup).

### App
- In 14 languages: English, French, German, Spanish, Italian, Brazilian Portuguese, Russian, Ukrainian, Swedish, Norwegian, Danish, Chinese, Japanese and Arabic. Pick one in the installer or with the language box at the top right.
- Projects that remember everything per model, undo and redo, keybinds (F1), and hover tips.
- **Update** button that installs the newest version from this repository, then restarts the app.
- Optional Discord status that shows RaceForge Studio on your profile (turn it off in Settings).

## MCP setup

Add RaceForge Studio as a stdio MCP server in your AI app. The command is the installed program with `--mcp`; it opens RaceForge Studio if it is not open yet.

```json
{
  "mcpServers": {
    "raceforge": {
      "command": "C:\Users\YOU\AppData\Local\Programs\RaceForge Studio\RaceForge.Studio.exe",
      "args": ["--mcp"]
    }
  }
}
```

Claude Desktop: Settings > Developer > Edit Config. Cursor: Settings > MCP > Add new server. Claude Code: `claude mcp add raceforge -- "<path to RaceForge.Studio.exe>" --mcp`. Replace the path with where you installed it. Every tool call is written to the Console panel.

## Install

[Download RaceForge-Setup.exe](https://github.com/ilusixn/RaceForge/raw/main/download/RaceForge-Setup.exe) (it is kept up to date in [`download/`](download)) and run it. It installs for your Windows user only, with no admin prompt. On the way it asks for your World of Warcraft folder (retail or your own client); press **Skip** if you want to set it later in Settings.

Windows may say "Windows protected your PC" because the installer is not code-signed yet: click **More info**, then **Run anyway**.

### Build from source

Requires the .NET 8 SDK.

```powershell
dotnet build RaceForge.Studio.sln
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj
```

A headless self-check:

```powershell
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj -- --smoke
```

Settings, the database and logs live in `%LOCALAPPDATA%\RaceForgeStudio`. Building a release and the installer is described in [docs/release.md](docs/release.md); more notes are in [docs](docs).

## Contributing

Pull requests are welcome: fixes, features, docs, or just a bug report as an issue. Talk ideas through on the [RaceForge Discord](https://discord.gg/CkV2EYxfMj). By sending a contribution you agree it can be used under the project's license (see [LICENSE](LICENSE)).

## Support the project

RaceForge Studio is **free**. If it helps you, a donation keeps it going: [Buy me a coffee](https://buymeacoffee.com/ilusixne). Thank you!

## License

Copyright (c) 2026 ilusixn. RaceForge Studio is free to use and **source-available, not open source**: republishing it (re-uploads, mirrors, repacks, forks distributed as builds) and monetizing it in any way need **written permission from [ilusixn](https://github.com/ilusixn)**. Get it only from this repository. Full terms in [LICENSE](LICENSE); third-party components in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

RaceForge Studio is not affiliated with or endorsed by Blizzard Entertainment. World of Warcraft and its assets belong to Blizzard Entertainment, Inc.; RaceForge does not include game files and reads only the client you already have.
