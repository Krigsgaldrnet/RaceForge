# Client package

Read on December 2, 2026 (America/Toronto), from the current default branches:

- `ilusixn/azerothcore-wotlk-coa` branch `coa-custom-1.9.1`
- `ilusixn/CustomRacesCoa` branch `races-port`

`ChrRaces.dbc` is written only when `Metadata/race.json` already has every column `ChrRacesRec::Read` consumes. A missing column leaves that file unwritten.

## Paths checked

`azerothcore-wotlk-coa` at `coa-custom-1.9.1`:

- `data/sql/base/db_world/playercreateinfo.sql` creates `playercreateinfo` with `race`, `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation`. All eight are `NOT NULL`. The primary key is (`race`, `class`). This is a start-position table.
- `data/sql/base/db_world/player_race_stats.sql` creates `player_race_stats` with `Race`, `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit`. `Race` is `NOT NULL`. The five stats are `NOT NULL` with default `0`.
- A code search for `CREATE TABLE chr_races` on this branch returned no match.

`CustomRacesCoa` at `races-port`:

- `races-extras/sql/races.sql` does not create a race table. It copies `playercreateinfo`, `playercreateinfo_item`, `playercreateinfo_action`, `player_race_stats`, and `ascension_custom_class_race` from an existing race.
- `races-extras/sql/race_looks.sql` creates `custom_race_display` (`race`, `gender`, `idx`, `displayId`), all `NOT NULL`, primary key (`race`, `gender`, `idx`).
- `races-extras/sql/arakkoa.sql` uses the same copy pattern, including `creature_model_info` rows copied from another display id.
- `WoW/Source/DB/Rec/ChrRacesRec.h` declares 69 columns and a 276-byte row. The struct stores one `m_name`, one `m_nameFemale`, and one `m_nameMale`. `ChrRacesRec.cpp` `Read` expands each of those into 16 locale offsets plus a flag dword, which is what makes 69 columns. The header has no `Write`.
- `races-extras/tools/merge_dbc.py` is the client writer. It reads full row bytes from a Kyrian-Venthyr `dbc-rows.json`, remaps package race 60 to 107 and 61 to 101, copies the cinematic and class list from twin races 11 and 5, and writes `CreatureModelData.dbc`, `CreatureDisplayInfo.dbc`, `ChrRaces.dbc`, `CharSections.dbc`, `CharHairGeosets.dbc`, `CharacterFacialHairStyles.dbc`, `BarberShopStyle.dbc`, `NameGen.dbc`, and `CharBaseInfo.dbc`.
- `races-extras/tools/rows.py` prints those package rows. It does not build a row from a name, faction, or model path.
- `races-extras/README.md` says, at the top: "Not included: models, textures, DBC files, MPQs". A later section adds built patch archives under `assets/mpq`. Those archives are not a race row built from `race.json`.
- A code search for `ChrRacesRec::Write`, `DBCWriter`, and `WriteDBC` on this branch returned no match.
- The `races-extras/tools` directory was listed. `merge_dbc.py` is the DBC writer in that directory.

## ChrRaces.dbc

The row is the 69 columns `Read` loads, in that order, each 4 bytes. String columns are offsets into the WDBC string block. Integer columns are the stored number, including a stored `0`. A missing key is not replaced with `0`, and `name` is not copied into the other 15 `m_name` locales.

`m_id` uses `m_id` when that key is present, otherwise `raceId`. `m_name[0]` uses `m_name_0` when that key is present, otherwise `name`. Every other column uses its own key: `m_flags`, `m_factionID`, `m_explorationSoundID`, `m_maleDisplayID`, `m_femaleDisplayID`, `m_clientPrefix`, `m_baseLanguage`, `m_creatureType`, `m_resSicknessSpellID`, `m_splashSoundID`, `m_clientFileString`, `m_cinematicSequenceID`, `m_alliance`, `m_name_1` through `m_name_15`, `m_nameFlags`, `m_nameFemale_0` through `m_nameFemale_15`, `m_nameFemaleFlags`, `m_nameMale_0` through `m_nameMale_15`, `m_nameMaleFlags`, `m_facialHairCustomization_0`, `m_facialHairCustomization_1`, `m_hairCustomization`, and `m_requiredExpansion`.

If any of those values is absent, or an integer column is not an integer, the report lists `ChrRaces.<field>` and no `ChrRaces.dbc` is written. The writer does not copy another race's row. It does not write the other DBC files `merge_dbc.py` writes, and it does not write an MPQ or Lua.

## What is written instead

Project → Export client package reads the open project’s `Metadata/race.json` and writes SQL only when every required column below is already present. `raceId` supplies `race` and `Race`. The other keys must use the column name.

- `playercreateinfo`: `race`, `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation`
- `player_race_stats`: `Race`, `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit`
- `custom_race_display`: `race`, `gender`, `idx`, `displayId`

A missing value writes `Exports/<timestamp>/client-package.txt` with `Result: Failed` and the missing `table.column` names. No `race.sql` is written, and the default `0` from the SQL dump is not substituted.

When the SQL columns are present and any ChrRaces column is missing, the folder gets `race.sql` and `client-package.txt` with `Result: Failed` and `DBC file: none`. When the SQL columns and all 69 ChrRaces columns are present, the same folder gets `race.sql`, `ChrRaces.dbc`, and `Result: Ok`. The DBC is one WDBC record, 69 fields, 276-byte row.

`playercreateinfo_item`, `playercreateinfo_action`, and `ascension_custom_class_race` are not generated. On `races-port`, `races.sql` fills them by copying another race.
