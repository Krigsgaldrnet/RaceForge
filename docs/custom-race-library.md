# Custom race library

The Race Library panel is titled My Custom Races. It lists rows from the SQLite `custom_race` table. Selecting a row opens the detail fields in that panel and in Properties. Show original snapshot loads the `custom_race_snapshot` row for that package key into a read-only text box. Startup inserts a snapshot only when that key is new, then leaves it in place.

The seed file is `src/RaceForge.Studio/Data/CustomRaceLibrary.json`. It was built by reading the per-race `*-V1.1.zip` assets on GitHub release `races-1.9.9-v1.1` (`All custom race V1.1`). The zip central directories and the small text and DBC files were read over HTTP range requests. The three git repositories were not modified.

81 zip packages produced 99 race rows. A package with two `ChrRaces.dbc` rows is stored as two rows. The package key keeps the archive name and the original id, for example `Gilgoblin-V1.1#105`. No race id was renumbered.

These release assets were not treated as race packages: `All-Races-1.9.9-1.zip` through `All-Races-1.9.9-7-Snagtooth.zip`, `Esteria-Client-Files.zip`, and `Spell-dbc.zip`. They were not unpacked.

## How a field was filled

Client `ChrRaces.dbc` rows use the 69-column, 276-byte layout checked against the tag file's Human row (id 1, faction id 1, male display 49, female display 50, enUS name Human). The faction field is `faction id` plus the raw `m_alliance` number. A README sentence is appended only when that sentence itself says Alliance or Horde. `m_alliance` is not translated into a side name.

Male and female models are `CreatureModelData.m_modelName` reached from `CreatureDisplayInfo` for that sex's display id. The string is whatever the DBC stores (`.mdx` or `.m2`). The MPQ was not opened, so the path is a reference, not a file that was extracted.

Customization comes from the ChrRaces hair and facial strings, `CharHairGeosets.dbc`, and texture names in client `CharSections.dbc`. Armor item ids come from client `CharStartOutfit.dbc` rows whose race byte matches. Voice comes from `VocalUISounds.dbc` for that race id and from `CreatureSoundData` rows pointed at by the display's sound id, with names taken from `SoundEntries.dbc` when that id is in the package file. Racial spell ids come from the matching `{race id, { ... }}` row in `CoaCustomRacials.h`. Names are the first quoted string on that spell's `spell_dbc` insert in the package SQL. `README-AI.md` was not used as evidence.

## Gilgoblin

Package `Gilgoblin-V1.1.zip`, key `Gilgoblin-V1.1#105`.

| Field | Stored value |
| --- | --- |
| Name | Gilgoblin |
| Race id | 105 |
| Faction | faction id 2; m_alliance 1 |
| Male model | `Character\Unshackled\Male\UnshackledMale.mdx` (display 990952, CreatureModelData 901425) |
| Female model | `Character\Unshackled\Female\UnshackledFemale.mdx` (display 990953, CreatureModelData 901426) |
| Animations | Unknown |
| Armor fit | Unknown |
| Racial abilities | 15001051 Current Rider, 15001052 Deepwater Mind, 15001053 Gillbreather, 15001054 Brine Mending, 15001055 Brineborn Cascade |
| Compatibility | README.txt says the race needs a client with extra race ids (CoA64 or the 64-race client). Id 105 is absent from the tag `server/dbc/ChrRaces.dbc` (111 rows). |

Client file string is `Unshackled`. Prefix is `Go`. The client and server ChrRaces rows match. `README.txt` says no DLL is shipped. The zip also contains `Gilgoblin/client/EsteriaAppearance.dll` (not executed). The release `RACES.md` names id 105 and does not give it a side in that table.

## Snagtooth

Package `Snagtooth-V1.1.zip`, key `Snagtooth-V1.1#94`.

| Field | Stored value |
| --- | --- |
| Name | Snagtooth |
| Race id | 94 |
| Faction | faction id 115; m_alliance 0; README.txt: Alliance, starts like the Gnome in Dun Morogh. |
| Male model | `custom\snagtooth\snagtooth.mdx` |
| Female model | `custom\snagtooth\snagtooth.mdx` |
| Model references | Both sexes use display 999401 and CreatureModelData 999401 |
| Animations | Unknown |
| Armor fit | `Snagtooth/client/Data/Retail/Assets/EquipmentFitting/92-0.bin` (1,048,600 bytes). The bin was not parsed. |
| Racial abilities | 15000941 Springheel, 15000942 Snaggletooth Roar, 15000943 Twitchy, 15000944 Scurry, 15000945 Burrow Hardened |
| Compatibility | README.txt says it was built and tested on the CoA64 client and needs the Esteria appearance runtime. Id 94 is absent from the tag ChrRaces file. |

`README.txt` says the race is male only and that the one body is a retail virmen model. The DBC still points both display ids at the same model path, so both model fields store that path. The zip contains `Snagtooth/client/EsteriaAppearance.dll` (not executed). Snagtooth is not named in the release `RACES.md`.

## What stayed unknown

- Animations are Unknown on all 99 rows. No zip entry was an `.anim` file or an animation folder. Files inside each `patch-ZR*.MPQ` were not listed.
- Armor fit is Unknown on 94 rows. Five rows have an `EquipmentFitting` path and nothing else: Worgen 13 and Mag'har Orc 49 (`1068-1.bin`), Dracthyr 54 and 58 (`1068-1.bin`), Snagtooth 94 (`92-0.bin`). Those bin files were not decoded.
- Every `HD*.dbc` in a zip was left undecoded. Customization uses the non-HD `CharSections.dbc` when that file has rows for the race.
- `azerothcore-wotlk-coa` was not searched again for each package. Phase 1 already found no Gilgoblin, Snagtooth, or `CoaCustomRacials` on that default branch.
- Release `RACES.md` names Skyborne ids 72 and 77. Neither id has its own `*-V1.1.zip`, and no indexed package contains those ids. The multi-gigabyte `All-Races` zips were not opened, so this index does not say whether those ids are inside a bundle.

These mirror ids have ChrRaces rows and README racial names, and `CoaCustomRacials.h` in that zip has no spell row for the id: Forgotten 33, Fel Orc 34, Broken 36, Skeleton 37, Vrykul 38, Tuskarr 39, Forest Troll 40, Taunka 41, Ice Troll 43, Drakkari Troll 44.

Two server ChrRaces rows differ from the client row. The stored name and models are the client values. The notes keep the server values: Two-Headed Ogre 85 prefix client `Tw` / server `Or`; The Twins 96 name client `The Twins` / server `Thin Human`, prefix client `Be` / server `Hu`.

## Indexed rows

| Id | Name | Archive | Male model file |
| --- | --- | --- | --- |
| 12 | Zandalari Troll | Zandalari-Troll-V1.1.zip | zandalaritrollmale.mdx |
| 13 | Worgen | Worgen-V1.1.zip | WorgenMale.mdx |
| 14 | High Elf | High-Elf-V1.1.zip | BloodElfMale.mdx |
| 15 | Tuskarr | Tuskarr-V1.1.zip | TuskarrMale.mdx |
| 16 | Kul Tiran | Kul-Tiran-V1.1.zip | kultiranmale.mdx |
| 17 | Taunka | Taunka-V1.1.zip | TaunkaMale.mdx |
| 18 | Vrykul | Vrykul-V1.1.zip | VrykulMale.mdx |
| 19 | Vulpera | Vulpera-19-V1.1.zip | vulperamale.mdx |
| 20 | Pandaren | Pandaren-V1.1.zip | PandaMale.mdx |
| 21 | Naga | Naga-Esteria-V1.1.zip | snaga_male.mdx |
| 22 | Broken | Broken-V1.1.zip | BrokenMale_HD.mdx |
| 23 | Fel Orc | Fel-Orc-V1.1.zip | FelOrcMalePlayer.mdx |
| 24 | Forest Troll | Forest-Troll-V1.1.zip | ForestTrollMale.mdx |
| 25 | Ice Troll | Ice-Troll-V1.1.zip | IceTrollMale.mdx |
| 26 | Skeleton | Skeleton-V1.1.zip | SkeletonMalePlayer.mdx |
| 27 | Earthen | Earthen-27-V1.1.zip | DwarfMale.mdx |
| 28 | Drakkari Troll | Drakkari-Troll-V1.1.zip | DrakkariTrollMale.mdx |
| 29 | Pandaren | Pandaren-V1.1.zip | PandaMale.mdx |
| 30 | Murloc | Murloc-V1.1.zip | WhimPlayer.mdx |
| 31 | Murloc | Murloc-V1.1.zip | WhimPlayer.mdx |
| 32 | Forgotten | Forgotten-V1.1.zip | thinhumanmale.m2 |
| 33 | Forgotten | Forgotten-V1.1.zip | thinhumanmale.m2 |
| 34 | Fel Orc | Fel-Orc-V1.1.zip | FelOrcMale.mdx |
| 35 | Naga | Naga-35-V1.1.zip | Naga_Male.mdx |
| 36 | Broken | Broken-V1.1.zip | BrokenMale.mdx |
| 37 | Skeleton | Skeleton-V1.1.zip | SkeletonMale.mdx |
| 38 | Vrykul | Vrykul-V1.1.zip | VrykulMale.mdx |
| 39 | Tuskarr | Tuskarr-V1.1.zip | TuskarrMale.mdx |
| 40 | Forest Troll | Forest-Troll-V1.1.zip | ForestTrollMale.mdx |
| 41 | Taunka | Taunka-V1.1.zip | TaunkaMale.mdx |
| 42 | Northrend Skeleton | Northrend-Skeleton-V1.1.zip | NorthrendSkeletonMale.mdx |
| 43 | Ice Troll | Ice-Troll-V1.1.zip | IceTrollMale.mdx |
| 44 | Drakkari Troll | Drakkari-Troll-V1.1.zip | DrakkariTrollMale.mdx |
| 45 | Leper Troll | Leper-Troll-V1.1.zip | Lepertrollmale.mdx |
| 46 | Troglodyte | Troglodyte-V1.1.zip | TroglodyteMale.mdx |
| 47 | Alpha Worgen | Alpha-Worgen-V1.1.zip | WorgenMale.mdx |
| 48 | Dark Iron Dwarf | Dark-Iron-Dwarf-V1.1.zip | darkirondwarfMale.mdx |
| 49 | Mag'har Orc | Maghar-Orc-V1.1.zip | OrcMale.mdx |
| 50 | Furbolg | Furbolg-V1.1.zip | FurbolgRace.mdx |
| 51 | Undead Gnome | Undead-Gnome-V1.1.zip | GnomeMale.mdx |
| 52 | Orc | Orc-V1.1.zip | OrcMale2.mdx |
| 53 | Ogre | Ogre-V1.1.zip | OgrePC.mdx |
| 54 | Dracthyr | Dracthyr-V1.1.zip | dracthyrmale.mdx |
| 55 | Eredar | Eredar-V1.1.zip | Race_EredarMale.mdx |
| 56 | Harpy | Harpy-V1.1.zip | HarpyFemale.mdx |
| 57 | Alpha Goblin | Alpha-Goblin-V1.1.zip | GoblinMale.mdx |
| 58 | Dracthyr | Dracthyr-V1.1.zip | dracthyrmale.mdx |
| 59 | Void Elf | Void-Elf-V1.1.zip | voidelfmale.mdx |
| 60 | Illidari Blood Elf | Illidari-Blood-Elf-V1.1.zip | BloodElfMale_DH.mdx |
| 61 | Illidari Night Elf | Illidari-Night-Elf-V1.1.zip | Nightelfmale_DH.mdx |
| 62 | Lightforged Draenei | Lightforged-Draenei-V1.1.zip | lightforgeddraeneimale.mdx |
| 63 | Nightborne | Nightborne-V1.1.zip | nightbornemale.mdx |
| 66 | Highmountain Tauren | Highmountain-Tauren-V1.1.zip | highmountaintaurenmale.m2 |
| 67 | Mechagnome | Mechagnome-V1.1.zip | mechagnomemale.m2 |
| 68 | Earthen | Earthen-Esteria-V1.1.zip | earthendwarfmale.m2 |
| 69 | Earthen | Earthen-Esteria-V1.1.zip | earthendwarfmale.m2 |
| 70 | Haranir | Haranir-V1.1.zip | harronirmale.m2 |
| 71 | Haranir | Haranir-V1.1.zip | harronirmale.m2 |
| 74 | Vulpera | Vulpera-Esteria-V1.1.zip | vulperamale.m2 |
| 75 | Centaur | Centaur-V1.1.zip | 4036647.m2 |
| 78 | Jinyu | Jinyu-V1.1.zip | JinyuMale.mdx |
| 79 | Arakkoa | Arakkoa-V1.1.zip | ArakkoaMale.mdx |
| 80 | Darkfallen | Darkfallen-V1.1.zip | DarkfallenMale.mdx |
| 81 | Darkfallen | Darkfallen-V1.1.zip | DarkfallenMale.mdx |
| 82 | Sethrak | Sethrak-V1.1.zip | sethrakmale.m2 |
| 83 | Gnoll | Gnoll-V1.1.zip | gnoll.m2 |
| 85 | Two-Headed Ogre | Two-Headed-Ogre-V1.1.zip | TwoHeadedOgre.mdx |
| 86 | Sureki | Sureki-V1.1.zip | SurekiPlayerMale.mdx |
| 87 | Faceless One | Faceless-One-V1.1.zip | FacelessPlayer.mdx |
| 88 | Qiraji | Qiraji-V1.1.zip | QirajiMale.mdx |
| 89 | Dreadlord | Dreadlord-V1.1.zip | DreadlordPlayerFemale.mdx |
| 90 | Banshee | Banshee-V1.1.zip | BansheePlayer.mdx |
| 91 | Titan | Titan-V1.1.zip | TitanPlayerMale.mdx |
| 92 | Wretched | Wretched-V1.1.zip | WretchedPlayerMale.mdx |
| 93 | Fungarian | Fungarian-V1.1.zip | FungarianPlayer.mdx |
| 94 | Snagtooth | Snagtooth-V1.1.zip | snagtooth.mdx |
| 96 | The Twins | The-Twins-V1.1.zip | thintwinsmale.mdx |
| 97 | Saberon | Saberon-V1.1.zip | saberon.m2 |
| 98 | Drakonid | Drakonid-V1.1.zip | drakonid.mdx |
| 99 | Drakkin | Drakkin-V1.1.zip | tarasek.mdx |
| 100 | Drakonid | Drakonid-V1.1.zip | drakonid.mdx |
| 101 | Venthyr | Venthyr-V1.1.zip | vampire_male.m2 |
| 102 | Centaur | Centaur-V1.1.zip | 4036647.m2 |
| 103 | Grummle | Grummle-V1.1.zip | grummle.m2 |
| 104 | Slime Giant | Slime-Giant-V1.1.zip | 3490792.m2 |
| 105 | Gilgoblin | Gilgoblin-V1.1.zip | UnshackledMale.mdx |
| 106 | Mantid | Mantid-V1.1.zip | mantid.m2 |
| 107 | Kyrian | Kyrian-V1.1.zip | kyrianmale.m2 |
| 109 | Ethereal | Ethereal-V1.1.zip | etherial.m2 |
| 110 | Sylvari | Sylvari-V1.1.zip | faunmale.m2 |
| 111 | Sporeling | Sporeling-V1.1.zip | SporelingPlayer.mdx |
| 112 | Hozen | Hozen-V1.1.zip | 536927.m2 |
| 114 | Stormforged | Stormforged-V1.1.zip | StormforgedPlayerMale.mdx |
| 118 | Elune's Chosen | Elunes-Chosen-V1.1.zip | nightbornemale.mdx |
| 119 | Mo'arg | Moarg-V1.1.zip | MoargPlayerMale.mdx |
| 120 | Nerubian | Nerubian-V1.1.zip | NerubianPlayerMale.mdx |
| 122 | Lich | Lich-V1.1.zip | LichPlayerMale.mdx |
| 123 | Mogu | Mogu-V1.1.zip | MoguPlayerMale.mdx |
| 125 | Lost One | Lost-One-V1.1.zip | LostOnePlayer.mdx |
