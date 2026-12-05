# Asset pipeline

This slice indexes files on disk and can download one raw CDN object when you already know its encoding key. It does not convert files, open MPQs, or invent names.

## Local library

Settings has a local asset folder. Scan walks that folder and the directories under it. It does not choose a WoW install. Reparse points are not followed. A directory that cannot be read is reported and the rest of the scan continues.

A file is stored only when its extension is one of: `m2`, `mdx`, `skin`, `blp`, `anim`, `skel`, `bone`, `phys`, `wmo`, `mp3`, `ogg`, `wav`. Anything else is counted as skipped and is not inserted. Each stored row is the full path, the scan root, the extension, the size in bytes, and the time of the scan. The table is `local_assets` in `raceforge.db`.

After the scan, search and filter read that table. They do not touch the network. Search is a path match. The Models filter is `m2`, `mdx`, and `wmo`. Any other filter is one extension. Opening a row shows the name taken from the filename, the path, and whether the file is still on disk. Creature id, display id, NPC name, and FileDataID stay `Unknown`. There is no creature database behind this list.

A later scan of the same root marks a path `Missing` when the file is gone, then marks the files it still sees `On disk`. Loading the list checks the disk again, so a deleted file reads as `Missing` without another scan. Size and extension stay as they were at the last scan.

## CDN

The CDN page calls Blizzard's public NGDP text files. No login and no key are sent.

- `https://us.version.battle.net/{product}/versions`
- `https://us.version.battle.net/{product}/cdns`

Products requested, in order: `wow`, `wow_classic`, `wow_classic_era`, `wowt`, `wow_classic_wotlk`. A product that returns an error is a line in the build report. It does not become a build. A versions row whose region is missing from the cdns table is also a report line. The app does not fill in a host for it.

A build row keeps the region, build id, version name, build config, CDN config, CDN path, and the hosts from that cdns row. Lookup takes a 32-character hex encoding key. Any other text is `Unsupported` and no request is made. The app does not search by filename, FileDataID, or NPC name, and it does not make those up.

The object URL is `{scheme}://{host}/{cdn path}/{bucket}/{key 0:2}/{key 2:4}/{key}`. The host list is the cdns `Hosts` column. The `Servers` column is not used. The scheme order is https, then http. The bucket is `config` when the key is that build's build config or CDN config, and `data` otherwise. The other bucket is tried if the first one is not the object. A 404 is recorded and the next URL is tried. Any other failure is shown.

A successful body is cached under the app data folder at `cdn-cache\{key}`. The app data folder is `%LOCALAPPDATA%\RaceForgeStudio`, or `RACEFORGE_APPDATA` when that is set. The encoding key is the MD5 of the raw bytes. If the MD5 differs, the bytes are moved to `{key}.rejected` and are not indexed. If a finished cache file already has the right MD5, it is reused. If a finished file is at that path and the MD5 is wrong, it is left in place. When the response includes `Content-Length` (a full 200) or a `Content-Range` total (a 206), the file size must match. The object is not decoded. BLTE blocks stay BLTE blocks.

Resume happens only when `{key}.partial` and `{key}.partial.url` both exist. The second file is the exact URL of the partial download. The request then sends `Range` from the current length. A 200 instead of a 206 starts the file over. A 206 with no total size stops and leaves the partial. A partial with no URL file is not resumed.

The downloaded row is `Downloaded` while the cache file is present and `Missing` if that file is later gone. The row stores the product, region, build id, version name, size, content length when the server sent one, bucket, and source URL. FileDataID, NPC name, and decoded file type stay `Unknown`.

## What was checked on December 2, 2026

Times below are America/Toronto.

`dotnet build RaceForge.Studio.sln` succeeded with 0 warnings and 0 errors.

`--smoke` created its own temp folder. It did not read a WoW install. The folder held `Hero.M2` (3 bytes), `nested\voice.ogg` (4 bytes), `Creature.MDX` (2 bytes), and `note.txt`. The scan message was 3 indexed and 1 skipped. Search `hero` with the Models filter returned `Hero`, extension `m2`, 3 bytes, status `On disk`. `note.txt` was not in the index. After `Hero.M2` was deleted, the same search returned `Missing`.

The same run resumed a CDN object through a stand-in HTTP handler, not the network. Eight bytes were already on disk with a URL sidecar. The handler returned 206 for the rest. The finished file matched the payload length and was stored as `Downloaded`. A non-hex key returned `Unsupported`. A 32-hex key whose handler answered 404 returned that 404.

`--cdn-smoke` then called the live endpoints and downloaded the US `wow` build config. The report was:

- `wow`: 5 build rows. Regions `sg` and `xx` were in `versions` and absent from `cdns`.
- `wow_classic`: 5 build rows.
- `wow_classic_era`: 5 build rows.
- `wowt`: 5 build rows. Regions `sg` and `xx` had no matching cdns hosts.
- `wow_classic_wotlk`: `404 Not Found` from `https://us.version.battle.net/wow_classic_wotlk/versions`, with `No matched data for selector 'v2/products/wow_classic_wotlk/versions'`.

The US `wow` row was version `12.1.7.71263`, build id `71263`, build config `cd00783afc11e4bfebdd6d0734ebc159`. The cached object was 87637 bytes and its MD5 was that key. A separate range request, `bytes=0-15` to `https://level3.blizzard.com/tpr/wow/config/cd/00/cd00783afc11e4bfebdd6d0734ebc159`, returned `206` with `Content-Range: bytes 0-15/87637` and `ETag: "cd00783afc11e4bfebdd6d0734ebc159"`. The response `Date` was 8:08 PM. Those version names and keys are whatever NGDP published at that time. The app reads them again on the next load.

## What this path cannot do

- It cannot name a file. The public versions and cdns tables have no filename, FileDataID, or NPC list. A content key, which is the MD5 of a decoded payload, fails the encoding-key check.
- It cannot decode BLTE, so a downloaded model or texture is not a usable `.m2`, `.blp`, or sound.
- It cannot serve original 3.3.5a. That client is MPQ. `wow_classic_wotlk` is not a product on `us.version.battle.net` and returned 404.
- It does not download a race zip. Copy into project copies an `.m2`, `.blp`, `.bmp`, or `.png` that is already on disk into the open project. A `.bmp` or `.png` is converted to a palettized `.blp`.
