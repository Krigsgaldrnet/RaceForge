# Phase 1 development notes

Phase 1 is the project shell: docked UI, project folders, local settings, logging, and a SQLite index. The viewport is an empty host. It does not draw a mesh.

## Layout

`RaceForge.Studio.sln` targets `net8.0` with Avalonia 11.3.23 and Dock.Avalonia 11.3.12.1. The window is graphite and charcoal with gold and bronze borders. Left tools are Project Explorer, Race Library, and Assets. The center document is the viewport host. The right tool is Properties. The bottom tools are Console and Logs.

A race project writes `Project.json` plus:

`Metadata`, `Models/Male`, `Models/Female`, `Models/Shared`, `Skeletons`, `Animations`, `Textures`, `Materials`, `Armor`, `Sounds`, `Customization`, `RacialAbilities`, `Client`, `Server`, `Dependencies`, `Exports`, `Logs`.

`ChrRacesId` is null when the user leaves it blank.

Settings keys are `WowClientPath`, `WowServerPath`, and `ProjectsDirectory`. They are saved as JSON under the local app data folder. "Check paths" only reports whether the folder exists and whether a few well-known executable names are in it.

SQLite tables are `projects`, `race_index`, and `assets`. The race index is reseeded from `Data/RaceCatalog.cs` on startup. That file was generated from the tag `server/dbc/ChrRaces.dbc` (111 rows) plus the two release-zip rows for ids 94 and 105.

## Source facts used for the index

Gilgoblin, from `Gilgoblin-V1.1.zip` on tag `races-1.9.9-v1.1`:

- ChrRaces id 105, flags 12, faction id 2, male display 990952, female display 990953, prefix `Go`, client file string `Unshackled`, `m_alliance` 1, enUS name Gilgoblin.
- The same field values are in the client and server one-row DBC files. The files are not the same length (3108 and 3097 bytes) because string offsets differ.
- `server/core/CoaCustomRacials.h` grants 15001051 through 15001055. `gilgoblin_racials.cpp` scripts Current Rider, Brine Mending, and Brineborn Cascade.
- Creation Lua registers both `Unshackled` and `Gilgoblin` to id 105 and sets the background key `UNSHACKLED` to `ORC`.
- `CustomRacesCoa` `RACES.md` also lists 105 as Horde. The full ChrRaces file in the git tag does not contain id 105.

Snagtooth, from `Snagtooth-V1.1.zip` on the same tag:

- ChrRaces id 94, flags 12, faction id 115, display 999401 for both sexes, prefix `Or`, client file string `Snagtooth`, `m_alliance` 0, enUS name Snagtooth.
- Not present in the tag's 111-row ChrRaces file and not named in `CustomRacesCoa` `RACES.md`.
- README.txt says Alliance, male only, Esteria pack race 92, and that `Snagtooth.sql` copies the race 7 class 1 start position. Race 7 in the tag DBC is Gnome. The SQL names those columns.
- `CoaCustomRacials.h` grants 15000941 through 15000945. `snagtooth_racials.cpp` scripts Snaggletooth Roar (15000942). The README says Springheel is client code in CoA64, not data in the zip.

Package shape at the tag, from `README.md` in the git tree: `client/models`, `client/textures`, `client/*.dbc`, `client/Interface`, `server/sql`, `server/dbc`, `server/core`, `tools`. The per-race V1.1 zips use a different shape: one MPQ, row-only DBC files, one SQL file, and racial C++. Both shapes are real. Phase 1 does not import either one.

`azerothcore-wotlk-coa` at `1b4f337` (`coa-custom-1.9.1`, 2026-10-25) did not contain those two race names in GitHub code search. Custom race data for this phase was taken from the race repository and the release zips, not from that core tree.

## Checked on this machine

`dotnet build RaceForge.Studio.sln` succeeded with 0 warnings. `dotnet run -- --smoke` printed `SMOKE OK`. The app was launched, the window title was `WoW RaceForge Studio`, and `raceforge.log` recorded startup through "Main window created" with no error line. The process was then closed.

## Left for a later phase

Rendering, cameras, M2/BLP import, MPQ listing, DBC merge, SQL export, and downloading the race archives from the app. Those buttons say they are not in this pass.

The My Custom Races index built after this shell is described in `docs/custom-race-library.md`.
