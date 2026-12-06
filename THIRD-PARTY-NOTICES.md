# Third-party notices

RaceForge Studio is licensed under its own terms (see [LICENSE](LICENSE)). It uses the components below, which keep their own licenses. Nothing in RaceForge Studio's license limits what these licenses allow for these components on their own.

## wow-listfile (downloaded at run time)

When you press Get model names, RaceForge Studio downloads the community listfile (`community-listfile.csv`) from the latest release of wowdev/wow-listfile to name the files of a WoW client. It is not shipped with RaceForge Studio.

https://github.com/wowdev/wow-listfile

## wow.export

Parts of RaceForge Studio follow the approach and table joins of wow.export (BLTE and Salsa20 decoding, the TACT key list, the root file, the listfile, key bone names, and the item and creature texture joins).

https://github.com/Kruithne/wow.export

```
MIT License

Copyright (c) Kruithne <kruithne@gmail.com>
Copyright (c) Marlamin <marlamin@marlamin.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Libraries (NuGet packages)

Each package's full license text ships with the package and is linked from its NuGet page.

| Package | License |
|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter, Avalonia.Controls.ColorPicker | MIT |
| Dock.Avalonia, Dock.Avalonia.Themes.Fluent, Dock.Model.Mvvm | MIT |
| CommunityToolkit.Mvvm | MIT |
| Microsoft.Data.Sqlite (and SQLite, public domain) | MIT |
| Silk.NET.OpenGL | MIT |
| War3Net.IO.Mpq | MIT |
| WiseOwl.Casc | MIT |
| .NET runtime (included in self-contained builds) | MIT |

## Game data

RaceForge Studio does not include World of Warcraft files. It reads the files of a game client that you already have. World of Warcraft and its assets belong to Blizzard Entertainment, Inc.
