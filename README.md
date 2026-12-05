# WoW RaceForge Studio

> **License:** RaceForge Studio is free to use, and contributions (issues, pull requests) are welcome. It is **source-available, not open source**: republishing it (re-uploads, mirrors, repacks, forks distributed as builds) and monetizing it in any way (selling, paywalls, paid tiers, ads, bundling with paid services) are **not allowed without written permission from [ilusixn](https://github.com/ilusixn)**. Get it only from this repository's releases. Read the full terms in [LICENSE](LICENSE); third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Not affiliated with Blizzard Entertainment.


Phase 1 is a .NET 8 Avalonia desktop app for creating and indexing a race project. The Models list shows the `.m2` names in the local WoW client. Click a row to draw it in the center view, then export OBJ or use it as a race body. Sequence and bone records are read for M2 version 264 and newer when the records fit. Custom frames can lift, turn, and pose bones. The app does not play bone tracks from an `.anim` file, pack an MPQ, or invent missing race columns.

## Build and run

Requires the .NET 8 SDK.

```powershell
dotnet build RaceForge.Studio.sln
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj
```

The solution file is `RaceForge.Studio.sln`. A headless check of project create, save, reopen, the race index, a temp-folder asset scan, and the M2 fixture parser is:

```powershell
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj -- --smoke
```

A separate check loads the public NGDP build lists and downloads the current US `wow` build config. It needs the network:

```powershell
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj -- --cdn-smoke
```

Settings, `raceforge.db`, and `logs\raceforge.log` are stored under `%LOCALAPPDATA%\RaceForgeStudio`. Set `RACEFORGE_APPDATA` to point that folder somewhere else. No machine path is compiled into the app.

## What was verified in the three sources

Read only. Nothing in those repositories was modified.

- `ilusixn/CustomRacesCoa` (default branch): client source under `WoW/Source`, `CoA`, and `Engine`. `WoW/Source/DB/Rec/ChrRacesRec.h` says ChrRaces has 69 columns and a 276-byte row. `RACES.md` lists ChrRaces ids, including Gilgoblin as id 105, Horde, "New in V1.1". Snagtooth is not named in that file. A path search of the tree found no `Gilgoblin` or `Snagtooth` file name.
- `ilusixn/Custom-Race-3.3.5a` tag `races-1.9.9-v1.1`: the git tree splits `client/` (models, textures, DBC, glue Lua) from `server/` (`sql/`, `dbc/`, `core/` racial C++). Both `ChrRaces.dbc` files are WDBC with 111 records. Ids 94 and 105 are absent. The release assets `Gilgoblin-V1.1.zip` and `Snagtooth-V1.1.zip` were listed and opened. Gilgoblin's own ChrRaces row is id 105, client file string `Unshackled`, `m_alliance` 1. Snagtooth's row is id 94, client file string `Snagtooth`, `m_alliance` 0, display 999401 for both sexes. Each zip has `client/Data/patch-ZR*.MPQ`, `client/dbc-rows/`, `server/dbc-rows/`, `server/sql/`, and `server/core/`.
- `ilusixn/azerothcore-wotlk-coa`: `coa-custom-1.9.1` is commit `1b4f337` (2026-10-25). `modules/` has no custom-race module. `apps/coa-custom` is the installer notes. Code search on that default branch returned no `Gilgoblin`, `Snagtooth`, or `CoaCustomRacials`. The README says that branch carries custom races up to 128; that sentence was not re-checked against a ChrRaces file in that repo.

`RACES.md` side and the tag DBC `m_alliance` column disagree for some ids (Taunka 17, Northrend Skeleton 42, Leper Troll 45, Troglodyte 46, Orc id 52, Lost One 125). The app stores the numeric `m_alliance` column and does not rename it to a side.

## My Custom Races

The race library lists 99 rows from the 81 per-race `*-V1.1.zip` files on release `races-1.9.9-v1.1`. Each row keeps the ChrRaces id from that zip. Detail fields are name, race id, faction, male model, female model, model references, animations, customization, armor, armor fit, voice, racial abilities, client dependencies, server dependencies, source files, and compatibility. A missing value is the text `Unknown`. The original JSON for each package key is stored once in SQLite and shown read-only. Opening a race copies that stored snapshot into the open project's `Metadata/race.json`. What can be edited is in `docs/race-fields.md`.

Gilgoblin (`Gilgoblin-V1.1#105`) is id 105, faction id 2, `m_alliance` 1, male model `Character\Unshackled\Male\UnshackledMale.mdx`, female model `Character\Unshackled\Female\UnshackledFemale.mdx`. Racial spells 15001051–15001055 are named in `spell_dbc`. Animations and armor fit are Unknown. The zip's MPQ was not opened.

Snagtooth (`Snagtooth-V1.1#94`) is id 94, faction id 115, `m_alliance` 0. `README.txt` says Alliance and male only. Both display ids are 999401 and both model fields are `custom\snagtooth\snagtooth.mdx`. Armor fit is `client/Data/Retail/Assets/EquipmentFitting/92-0.bin`. Racial spells 15000941–15000945 are Springheel, Snaggletooth Roar, Twitchy, Scurry, and Burrow Hardened. Animations are Unknown.

Animations are Unknown on every row. Armor-fit paths exist for five rows only (Worgen 13, Mag'har Orc 49, Dracthyr 54 and 58, Snagtooth 94); the bins were not parsed. `HD*.dbc` files and every MPQ were not decoded. Release `RACES.md` names Skyborne ids 72 and 77, and those ids have no per-race zip. The full list is in `docs/custom-race-library.md`.

## Asset pipeline

The asset browser can scan a folder chosen in Settings, search that SQLite index offline, and look up a 32-character CDN encoding key for a build returned by `us.version.battle.net`. What that path can and cannot do is in `docs/asset-pipeline.md`.

## Viewport

The Models list searches the local WoW client and draws the model you click, including a retail `MD21` mesh and its sibling skin. Version 264 and newer also read sequence and bone records when the records fit. The Move tab can hide a submesh. Show with texture uses a sibling BLP or a file id stored in the model. Orbit, pan, zoom, a grid, one directional light, and a wireframe toggle are in the viewport. Show mesh, position, rotation, and scale are draw-time edits stored outside the file. Armor slots from Head through Ranged, with Tabard after Ranged, store offsets in the open project and can draw a second model parented to that mesh. Limits are in `docs/viewport.md`, `docs/see-export.md`, `docs/model-editor.md`, and `docs/armor-slots.md`. A generated cube is in `fixtures/wotlk-cube`.

## Export

Export project files writes `Exports/<timestamp>/` in the open project. It copies `Metadata/race.json`, `Armor/slot-offsets.json`, and `Metadata/model-edits.json` when those files exist, and it copies a male, female, or slot model only when that path is a file on disk. `validation.txt` lists the copies and everything missing. Animations stay `Unknown`. The result is Failed when `race.json` is absent or a male or female model path is missing. This pass does not write DBC, MPQ, SQL, or C++ files. Details are in `docs/export.md`.

## What this build does not do

Import model, import texture, armor placement, and skeleton posing work on files already on disk. The Models list reads unencrypted files from the local WoW client. There is no GitHub race-archive download, and no MPQ writer. Encrypted BLTE is reported and not decrypted. Export server writes `race.sql` only when the required columns are already in `race.json`. Copying a model into `Exports/` happens only when that model file is already on disk, as described in `docs/export.md`.

## License

Copyright (c) 2026 ilusixn. Free to use; republishing and monetization need written permission from ilusixn. See [LICENSE](LICENSE) for the full terms and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the components it uses.
