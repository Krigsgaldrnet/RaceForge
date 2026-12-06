# Project export

Export project files writes a new folder under the open project's `Exports/` directory. The folder name is the local time, `yyyyMMdd-HHmmss-fff`. The export copies only files that are already on disk. It does not download a race archive, open an MPQ, or rewrite the library snapshot.

## Files that are copied

When the file exists, the export copies:

- `Metadata/race.json`
- `Armor/slot-offsets.json`
- `Metadata/model-edits.json`

It also copies the male model, the female model, and each slot model whose path is stored in `slot-offsets.json`, but only when that path is a file on disk. A path is checked as written, then inside the project folder, then inside the configured WoW client folder. The copy keeps the file name under `Models/male`, `Models/female`, or `Models/slots/<slot>`.

A path that is not a file is not copied. The validation report lists it as missing. Source model files are not modified.

## validation.txt

Each export folder contains `validation.txt`.

- The first line is `Result: Ok` or `Result: Failed`.
- Copied files are listed with their path inside the export folder.
- Missing required models are the male and female paths from `race.json` that are not files on disk.
- Missing slot models are stored slot paths that are not files on disk. A missing slot model does not, by itself, make the result Failed.
- Missing textures are `.blp` paths stored on the race that are not files on disk. Texture files are not copied.
- Animations are the stored race value. In the library that value is `Unknown`, and the report says `Unknown`. It does not say the animations are present.
- Missing client dependencies and missing server dependencies are the stored dependency paths that are not files on disk. A stored value of `Unknown` is reported as `Unknown`.

## When the result is Failed

The result is Failed when the project has no `Metadata/race.json`, when that file cannot be read, or when the male or female model path is missing. A Failed export still writes `validation.txt` and still copies the files it does have. Its result line is `Result: Failed`. It does not say success.

The result is Ok only when `race.json` was read and neither required model path is missing.

## Not written

This pass does not write DBC, MPQ, SQL, or C++ files, and it does not modify the three GitHub source repositories.

## Install in my WoW client

Export to WoW 3.3.5 still writes `Export/patch-<name>.MPQ` in the project. Install in my WoW client runs that export, then copies the archive into the Settings **client** folder's `Data` directory as `patch-Z.MPQ` (or the next free letter from Z toward A, then 4–9), never replacing `patch.MPQ`, `patch-2.MPQ`, or `patch-3.MPQ`, **and** copies `raceforge_race_<id>.sql` next to `worldserver.exe` (or into `data/sql/custom/db_world` when that folder exists). Settings has a separate **Load models from** folder (retail CASC or any client) and **Export races into** a 3.3.5 client plus a worldserver. Local asset folder and default project directory can stay empty. The export client is the folder with Wow.exe (or Ascension.exe) and `Data\\*.MPQ` — a one-level nested ChromieCraft folder is accepted. The server path is the emulator folder with `worldserver.exe`, not the game client. If export client is unset and the model-source folder is already a 3.3.5 MPQ install, Install uses that. If either copy cannot run, a dialog names the reason and does not claim success. The archive name is stored in `Data/RaceForge.install.txt` so the next install overwrites the same file. Close World of Warcraft first. SQL is copied, not executed: import it if the core does not load that custom folder, then restart worldserver.

Export to WoW 3.3.5 and Install in my WoW client first ask Alliance or Horde, male or female, a starting zone (or custom map/zone/xyz), and a character-create icon. Export the other sex on the same race id to fill both character-create bodies; the previous sex's model is kept. The icon is packed as `Interface\Glues\CharacterCreate\<Race>.blp`. When the project has a race name and faction, and the client is a 3.3.5 MPQ install, the patch also contains merged `DBFilesClient` copies of ChrRaces, CreatureModelData, CreatureDisplayInfo, and CharSections. A **new** race id (12 or higher) is cloned from Human (Alliance) or Orc (Horde) for required fields only; vanilla rows are not replaced. The server must already allow race ids of 12 or higher, and a 64-bit custom-race client (for example CoA x64) is recommended. Stock 32-bit 3.3.5 and unmodified AzerothCore/TrinityCore stop at races 1–11. `Export/raceforge-world.sql` copies create-info from that twin onto the new id (no `USE` line). `custom_race_display` stays commented.

Export client package and Export server SQL are separate commands. They write `race.sql` from `Metadata/race.json` when the required columns are present, and the client export also writes `ChrRaces.dbc` when every ChrRaces column is present. They do not write the server's C++ for racials, and they do not patch a live client. Details: `docs/client-package.md` and `docs/release.md`.
