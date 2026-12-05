# Textures

The viewport samples one texture on the parsed mesh. The decoder reads palettized BLP2 color, DXT1, and DXT5. Only mip 0 is decoded. JPEG, DXT3, and uncompressed BGRA are refused. A PNG is not sampled directly. Import texture can convert a BMP or PNG into a palettized BLP.

## BLP2 fields that this pass uses

The layout is the BLP2 header at https://wowdev.wiki/BLP. The page says the header is 148 bytes and the palette that follows is 1024 bytes, so the indexed pixels start at `0x494`.

| Offset | Field | What this pass requires |
| --- | --- | --- |
| `0x00` | `char[4]` magic | `BLP2` |
| `0x04` | `uint32` version | 1 |
| `0x08` | `uint8` color encoding | 1, palettized, or 2, DXT |
| `0x09` | `uint8` alpha bit depth | 0 for the palettized fixture and for DXT1. DXT5 in this decoder is 8. |
| `0x0A` | `uint8` alpha type | Palettized fixture writes 2. DXT1 is 0. DXT5 is 7. |
| `0x0B` | `uint8` has mipmaps | 0, one mip |
| `0x0C` | `uint32` width | Greater than 0 |
| `0x10` | `uint32` height | Greater than 0 |
| `0x14` | `uint32[16]` mip offsets | Mip 0 only. The offset is at or after `0x494`. |
| `0x54` | `uint32[16]` mip sizes | Palettized: width times height. DXT1: `((width + 3) / 4) * ((height + 3) / 4) * 8`. DXT5 uses 16 bytes per block. |
| `0x94` | `uint32[256]` palette | BGRX for palettized images. Present and unused for DXT1. |

The palettized fixture is `fixtures/wotlk-textured/textured.blp`. It is 2 by 2. The four indexes are 0, 1, 2, 3. Those palette entries are red, green, blue, and yellow in BGRX order.

## DXT1

Color encoding 2 is DXT. The page selects the variant with the alpha type: 0 is DXT1 and the block is 8 bytes, 1 is DXT3 and the block is 16 bytes, 7 is DXT5 and the block is 16 bytes. This decoder reads alpha type 0 and alpha type 7. DXT5 also requires alpha depth 8. Alpha type 1 is refused.

A 4 by 4 image is one block. The page's size is `blocks * 8` with `blocks = ((width + 3) / 4) * ((height + 3) / 4)`, so the mip is 8 bytes. The eight bytes are the S3TC order the page points at for DXT: `c0_lo`, `c0_hi`, `c1_lo`, `c1_hi`, then four index bytes. `color0` and `color1` are `UNSIGNED_SHORT_5_6_5` (red in the high 5 bits, green in the next 6, blue in the low 5). When `color0 > color1`, index 0 is the first color and index 1 is the second. The 2-bit codes are taken from the 32-bit index word with `code(x,y)` in bits `2*(4*y+x)+1` down through `2*(4*y+x)`.

`fixtures/wotlk-dxt/dxt.blp` is that one block. `color0` is red (`0xF800`) and `color1` is blue (`0x001F`). The first pixel's code is 0, so it decodes to 255, 0, 0. The next pixel's code is 1, so it decodes to 0, 0, 255. `dxt.m2` is the same cube as the palettized fixture, with the same explicit UV set 0, and `dxt.blp` beside it. The viewport uses the existing sibling-BLP path. The cube, sequence, bone, and palettized model files are not rewritten.

When `color0` is not greater than `color1`, index 3 is transparent: its alpha is 0. DXT5 keeps the alpha stored in the block. The view drops a texel whose alpha is below one half. Palettized pixels stay opaque.

Opening a model from the local client also looks for a `TXID` chunk after the `MD21` chunk. The first non-zero file data id in that chunk is extracted and saved as the `.blp` beside the model. On `character/human/female/humanfemale.m2` that id is 1034536 and the file decodes to 32 by 32. The other texture slots on that model have file data id 0, so skin and hair are not in the file. `creature/humanmalepiratecrewman/humanmalepiratecrewman.m2` decodes its first stored file to 256 by 256. `creature/arcaneanomaly/arcaneanomaly.m2` has more than one stored file. The second, file data id 1342092, also decodes to 256 by 256. The Texture list on the Model tab lists each of those files. When more than one file is stored, the list starts with Each part uses its own texture. That choice draws up to six stored files, each on the parts whose lowest material layer names it. Picking one file instead draws that file on the whole mesh. A part whose texture is filled in by the game from database rows, such as character skin and hair, is drawn shaded with no image. Each extracted file is saved beside the model as `<model>.txid<index>.blp`. Extra material layers and shadow batches are not applied. A model with no non-zero id keeps whatever sibling `.blp` is already there.

## UVs

`M2Vertex` on https://wowdev.wiki/M2 is a `C3Vector` position, four bone weights, four bone indices, a `C3Vector` normal, then two `C2Vector` texture coordinate sets. A `C3Vector` is 12 bytes and a `C2Vector` is two floats, so UV set 0 starts at byte `0x20` of the vertex. The viewport samples that set. UV set 1 is not sampled.

`fixtures/wotlk-cube/cube.m2` is not rewritten. Its UV bytes stay the zeros already in that file, and no BLP is placed beside it, so that cube stays the untextured blue-gray. `fixtures/wotlk-textured/textured.m2` is a second cube. Each vertex stores UV `((x + 1) / 2, (y + 1) / 2)` in set 0. The sibling `textured.blp` is the image above. The source `.m2` and `.skin` files are not modified when the texture is decoded or drawn.
