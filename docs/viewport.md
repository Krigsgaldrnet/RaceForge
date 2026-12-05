# Viewport

The center pane draws triangles taken from a parsed file. The grid under the mesh is separate geometry. Nothing in the renderer is a stand-in model.

## What you can open

Select a local `.m2` or `.mdx` in the asset browser. The viewport reads that path and either uploads the parsed triangles or shows the parser's error. Reload file reads the path again. Left drag orbits, right drag or middle drag pans, and the wheel zooms. Reset camera frames the vertex bounds. Wireframe draws the edges of those same triangles.

A sample written by this app is in `fixtures/wotlk-cube`: `cube.m2`, `cube00.skin`, `lookup-probe.m2`, and `lookup-probe00.skin`. Point the asset folder at that directory and scan it. The cube is eight vertices and twelve triangles. The probe's skin lookup is `{2, 0, 1}` and its only triangle is stored as local indices `{0, 1, 2}`, which the parser expands to global indices `{2, 0, 1}`.

`--smoke` writes those files in a temp folder, parses them, and checks the cube vertex count, the first corner, and the probe lookup. It also checks a missing `cube00.skin`, an `MD21` file, and an `MD20` file whose version is 256. That check does not open a window and does not take a screenshot.

Regenerate the sample with:

```powershell
dotnet run --project src\RaceForge.Studio\RaceForge.Studio.csproj -- --write-fixture fixtures\wotlk-cube
```

## Render path

The view is an Avalonia `OpenGlControlBase` from Avalonia 11.3.23. Draw calls go through Silk.NET.OpenGL 2.22.0, loaded with `GlInterface.GetProcAddress`. The context is whatever Avalonia creates on this machine. The shader is GLSL 330, or GLSL 300 es when the version string contains `OpenGL ES`.

One directional light uses the normals stored on each vertex. Lambert shading is `0.45 + 0.55 * max(dot(normal, light), 0)`. The light direction is `(0.35, 0.55, 0.76)`. Wireframe turns that lighting off and draws `GL_LINES` built from the parsed triangle indices. Solid mode culls back faces and then draws those same edges. OpenGL's front face stays the default counter-clockwise winding. `System.Numerics` matrices multiply row vectors, so the upload sets the transpose flag and the shader multiplies `uMvp * vec4`. A mesh edit multiplies that matrix by a position, rotation, and scale at draw time. The file is not changed. Limits are in [model-editor.md](model-editor.md).

The camera is Z-up. WoWDev says M2 positions are Z-up and gives a Y-up conversion of `(X, -Z, Y)`. This view does not apply that conversion. The projection is a 45-degree perspective. `docs/viewport-cube.png` is the window with `fixtures/wotlk-cube/cube.m2` loaded. `docs/viewport-cube-wire.png` is the same window after one click on Wireframe. The cube is on screen in both. `--smoke` still does not open a window.

## Layout that is read

These are the published fields this parser uses for version 264 and newer. Versions before 264 use the same vertex array and an embedded skin profile, described in `docs/see-export.md`. Sequence and bone records are read for version 264 and newer when the arrays fit and every parent index is in range. Versions below 264 do not read those arrays. The rendered wiki page leaves some `#if` version arguments blank, so this code does not invent a shifted header for the fields after the view array.

| Field | Where | Source |
| --- | --- | --- |
| Magic `MD20`. An `MD21` file uses the `MD20` chunk inside it, and offsets are read from the start of that chunk. | Bytes 0–3, or the `MD21` chunk | [M2](https://wowdev.wiki/M2) header |
| Version `264` (1.8, Wrath of the Lich King) | Byte 4, uint32 | [M2](https://wowdev.wiki/M2) version table |
| `M2Array` is a uint32 count and a uint32 offset from the start of the file | 8 bytes | [M2](https://wowdev.wiki/M2) types |
| Name | `M2Array` at 0x08 | [M2](https://wowdev.wiki/M2) header |
| Vertices | `M2Array` at 0x3C | [M2](https://wowdev.wiki/M2) header. The annotated offsets on that page put this array at 0x3C on the branch where views are external. |
| Skin profile count | uint32 at 0x44 | [M2](https://wowdev.wiki/M2) header. The same branch stores a count here and says the views are in `.skin` files. |
| Header bounds | `CAaBox` at 0xA0, shown in the status text | [M2](https://wowdev.wiki/M2) header and [Common Types](https://wowdev.wiki/Common_Types) |
| `M2Vertex` | 48 bytes: `C3Vector` position, four bone weights, four bone indices, `C3Vector` normal, two `C2Vector` UV sets | [M2](https://wowdev.wiki/M2) vertices. `C3Vector` is three floats. `C2Vector` is two floats. Both are on [Common Types](https://wowdev.wiki/Common_Types). |
| Skin file name | `Modelname00.skin` beside the model, profile 0 of `Modelname0x.skin` | [M2/.skin](https://wowdev.wiki/M2/.skin) |
| Skin magic | `SKIN` | [M2/.skin](https://wowdev.wiki/M2/.skin) header |
| Vertex lookup | First `M2Array<uint16>` after the magic. Each value indexes the M2 vertex array. | [M2/.skin](https://wowdev.wiki/M2/.skin) vertices |
| Triangle indices | Second `M2Array<uint16>`. Groups of three, right-handed, indexing the local lookup. | [M2/.skin](https://wowdev.wiki/M2/.skin) indices |

The page says a left-handed draw call swaps the second and third index of each triangle. This OpenGL path keeps the stored order.

An `.mdx` file is accepted only when it starts with `MD20`. The M2 page says M2 files are also called MDX. A Warcraft III `MDLX` file is reported by its magic and is not parsed.

## What is not implemented

The status text repeats this when a mesh loads.

- Sequence records in a version 264 or newer file are read from the array at `0x1C` when the records fit. External `.anim` files are not read. The drawn positions stay the bind-pose vertex positions until you pose a frame or press Play on a sequence whose keys are stored in the file, which works on Wrath and retail models. Loop and speed sit on the bar under the 3D view, and Space toggles Play after you click the view. What is listed, and what is not invented, is in `docs/animations.md`.
- Bone weights and bone indices on each vertex are read. Posing a bone rotates around its stored pivot and skins the vertices by those weights. The source file is not rewritten. See `docs/bones.md`.
- UV set 0 is read and, when a palettized, DXT1, or DXT5 BLP sits beside the model, sampled in the viewport. UV set 1 is not sampled. JPEG, DXT3, and uncompressed BGRA are not decoded. See `docs/textures.md`.
- No BLP or other texture is invented when the sibling file is absent. Materials, particles, lights, cameras, attachments, and the collision triangle list are not read.
- Only skin profile 0 is opened. Further profiles are named and then ignored.
- Submeshes whose 48-byte records fit the index list can be hidden from the Move tab. Texture batches and shadow batches are not applied, so one chosen texture covers the whole mesh.
- Retail `MD21` is unwrapped to the `MD20` chunk and drawn when profile 0 can be read. See `docs/see-export.md`.
- A version 264 or later file with no sibling `00.skin`, or with a skin profile count of 0, is an error. Vertices may have been read, and they are not uploaded. A version before 264 with an empty embedded profile is the same kind of error.

## Parser result from this workspace

`dotnet build RaceForge.Studio.sln` succeeded with 0 warnings and 0 errors.

`--smoke` then parsed the generated cube as 8 vertices and 36 indices, with vertex 0 at `(-1, -1, -1)` and triangle 0 as indices `4, 5, 6`. The lookup probe expanded to indices `2, 0, 1`. Removing `cube00.skin` produced an error that names that file. An `MD21` file is unwrapped and drawn when its skin can be read. The smoke line was `SMOKE OK`.
