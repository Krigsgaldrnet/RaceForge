# Local CASC

The Assets page has a CASC mode. It reads the WoW client install path from Settings and opens that folder with WiseOwl.Casc 0.8.0, which is MIT licensed. The library reads `.build.info`, the local build config, and the local archive index. It does not contact a CDN. This pass does not download from the CDN, and it does not add a TACT key.

An encrypted BLTE chunk raises `CascEncryptedContentException`. The extract stops and the cache file is not written.

## When nothing is listed

If the WoW client path is blank, the status is `No WoW install path is set. Nothing is listed.`

If the folder is missing, or it has no `.build.info`, the status is `This path has no CASC data. Nothing is listed.`

If `.build.info` is present and the library cannot open it, the status says the path has no CASC data that could be opened, then the library's message. The list stays empty.

The list is only paths the library enumerated from a TVFS file tree, and only when that path also resolves to an encoding key in the same tree. A name or FileDataID is not filled in from anywhere else.

## What the library can read

WiseOwl.Casc lists files from the build config's `vfs-root` TVFS tree. Diablo IV uses that tree. An open that finds TVFS paths keeps every path that resolves to an encoding key. The status reports that count. The list draws at most 300 matching rows. Extract copies one enumerated path, or the encoding key stored for it, into `casc-cache` under the app data folder (`%LOCALAPPDATA%\RaceForgeStudio`, or `RACEFORGE_APPDATA` when that is set), including a path that is not one of the 300 rows on screen. The written file is kept only when its size equals the decoded byte count.

A number that is not one of those enumerated names is treated as a FileDataID. This reader does not parse the WoW root, so a FileDataID is not resolved and nothing is extracted.

## What it cannot open

When a build config has a classic root and no `vfs-root`, the storage can still open and the list stays empty. File names and FileDataIDs from that root are not invented. A build that does have `vfs-root` is listed from that tree only. The classic root is not parsed either way.

A 3.3.5 client is MPQ. It has no `.build.info`, so it is not opened as CASC. RaceForge opens it as MPQ instead (see `CascLocalService.Mpq.cs`). Spell and CharSections DBC tables are not read from those archives.

WoW-Tools CascLib was not used. That repository has no license file. TACT.Net is GPL-3.0, which is not a permissive license, and its local loader can fall through to the CDN. TACTSharp is MIT and can read a WoW root, but its current package targets .NET 10 and `LoadLocal` asks a version service for a product config.

## This machine

`--smoke` on December 2, 2026 (America/Toronto) found a WoW install. The first folder with `.build.info` was `C:\Program Files (x86)\World of Warcraft`. WiseOwl.Casc opened it. The version string in `.build.info` was `1.60.1.70938`. The TVFS walk enumerated 2,433,533 paths. The first path was `.root`. Extract wrote that file into the smoke app-data `casc-cache` and the file was 50,530,101 bytes, the same size as the decoded bytes.

`dotnet build RaceForge.Studio.sln` succeeded with 0 warnings and 0 errors. The empty-path case and a folder with no `.build.info` both listed nothing. No fake archive was created.

The classic WoW root is still not read. This install happened to expose a TVFS tree, which is what was listed. A FileDataID that is not itself one of those path strings is not resolved.
