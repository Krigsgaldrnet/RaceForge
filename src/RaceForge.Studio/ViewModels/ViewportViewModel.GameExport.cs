using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;
using War3Net.IO.Mpq;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Export to WoW (3.3.5): the body on screen becomes one model the client can load, with the paint baked into its
/// textures and the drawn armor, placed pieces, assets, effects, and 3D lines added as textured parts that move with
/// the bones under them. The files are written under Export/Client in the project and packed into a patch MPQ.
/// </summary>
public sealed partial class ViewportViewModel
{
    private IRelayCommand? _exportToGame;
    private IRelayCommand? _installToClient;
    private string _gameExportStatus = "";
    private string? _lastGameMpq;
    private string? _lastPlayableSql;
    private int _lastPlayableRaceId;

    public IRelayCommand ExportToGameCommand => _exportToGame ??= new AsyncRelayCommand(ExportToGameAsync);
    public IRelayCommand InstallToClientCommand => _installToClient ??= new RelayCommand(() => _ = InstallToClientAsync());

    public string GameExportStatus
    {
        get => _gameExportStatus;
        private set
        {
            SetProperty(ref _gameExportStatus, value);
            Detail = value;
        }
    }

    private async Task ExportToGameAsync()
    {
        if (!await AskInstallQuestions())
            return;
        ExportToGame();
        if (string.IsNullOrWhiteSpace(_lastGameMpq) && _session.Notify is not null)
            await _session.Notify("Export to WoW 3.3.5", string.IsNullOrWhiteSpace(GameExportStatus) ? "The export did not write an MPQ. Open a project and a race body first." : GameExportStatus);
    }

    private async Task<bool> AskInstallQuestions()
    {
        var project = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(project))
        {
            GameExportStatus = "Open a project first. Nothing was exported.";
            if (_session.Notify is not null)
                await _session.Notify("Export to WoW 3.3.5", GameExportStatus);
            return false;
        }
        if (_session.AskRaceInstall is null)
            return true;
        var ok = await _session.AskRaceInstall(project);
        if (!ok)
        {
            GameExportStatus = "Export cancelled. Choose Alliance or Horde, male or female, a starting zone, and an icon first.";
            if (_session.Notify is not null)
                await _session.Notify("Export to WoW 3.3.5", GameExportStatus);
        }
        return ok;
    }

    private void ExportToGame()
    {
        _lastGameMpq = null;
        _lastPlayableSql = null;
        var project = _session.Projects.DirectoryPath;
        if (_mesh is null || string.IsNullOrWhiteSpace(_path) || string.IsNullOrWhiteSpace(project))
        {
            GameExportStatus = "Open a project and its race body first.";
            return;
        }
        var stored = ProjectRace.Open(project);
        var race = SafeName((stored.IsLoaded ? stored.Get("name") : "") is { Length: > 0 } named
            ? named
            : Path.GetFileName(project.TrimEnd('\\', '/'))).Replace(" ", "");
        var gender = stored.IsLoaded && stored.Get("bodyGender").Equals("female", StringComparison.OrdinalIgnoreCase)
            ? "Female"
            : stored.IsLoaded && stored.Get("bodyGender").Equals("male", StringComparison.OrdinalIgnoreCase)
                ? "Male"
                : BodyGender() == 'f' ? "Female" : "Male";
        var stem = race + gender;
        var clientFolder = $"Creature\\{stem}";
        var clientRoot = Path.Combine(project, "Export", "Client");
        var outDirectory = Path.Combine(clientRoot, "Creature", stem);
        try
        {
            if (Directory.Exists(outDirectory))
                Directory.Delete(outDirectory, recursive: true);
            var colorFolder = Path.Combine(clientRoot, "Character", race, gender);
            if (Directory.Exists(colorFolder))
                Directory.Delete(colorFolder, recursive: true);
            Directory.CreateDirectory(outDirectory);
            string Disk(string clientPath) => Path.Combine(clientRoot, clientPath.Replace('\\', Path.DirectorySeparatorChar));
            byte[]? FileData(uint id)
            {
                if (!_session.Casc.CanExtract)
                    return null;
                var extracted = _session.Casc.ExtractFileData(id, $"export/{id}.bin");
                return extracted.Ok && extracted.CachePath is not null ? File.ReadAllBytes(extracted.CachePath) : null;
            }

            // ---- the body's textures, with the visible paint baked in
            var names = new Dictionary<int, string>();
            var layers = _paint.Layers.Where(layer => layer.Visible && !layer.IsEmpty).ToList();
            var painted = layers.Count == 0 ? [] : _paint.PaintedCells(layers).ToHashSet();
            var kinds = new Dictionary<int, uint>();
            var colorFiles = new List<string>();
            foreach (var texture in _mesh.Textures)
            {
                // The body skin (1) and hair (6) stay filled in by the client, which also paints worn gear into the skin.
                // Paint on them goes into one file per skin or hair color, for CharSections rows to name later.
                if (texture.FileDataId == 0 && texture.Type is 1 or 6)
                {
                    if (painted.Contains(texture.Index + 1))
                        colorFiles.AddRange(BakeColors(texture, layers, race, gender, Disk));
                    continue;
                }
                var name = $"{clientFolder}\\{stem}_tex{texture.Index}.blp";
                var image = _slotByTexture.TryGetValue(texture.Index, out var slot) && slot < _partTextures.Count ? _partTextures[slot].Image : null;
                if (image is not null && painted.Contains(texture.Index + 1))
                {
                    var flat = _paint.Flatten(layers, texture.Index + 1, image);
                    BlpImage.WriteBgra(Disk(name), flat.Width, flat.Height, flat.Rgba);
                }
                else if (texture.FileDataId != 0 && FileData(texture.FileDataId) is { } raw)
                    WriteBytes(Disk(name), raw);
                else if (texture.FileDataId == 0 && texture.Type != 0 && GameFilledFile(texture) is { } filled && File.Exists(filled))
                    WriteBytes(Disk(name), File.ReadAllBytes(filled));
                else if (image is not null)
                    BlpImage.WriteBgra(Disk(name), image.Width, image.Height, image.Rgba);
                else
                    continue;
                names[texture.Index] = name;
            }

            // Retail texture kinds above 13 (extra skins) are unknown to the 3.3.5 client: they wear the body skin instead.
            foreach (var texture in _mesh.Textures.Where(texture => texture.Type > 13 && !names.ContainsKey(texture.Index)))
                kinds[texture.Index] = 1;

            var parts = new List<ExportPart>();
            var rest = _mesh.Positions;
            var restNormals = _mesh.Normals;

            // ---- drawn armor
            foreach (var armor in _drawnArmor.Values.Where(item => item.Triangles.Count > 0))
            {
                var vertices = new List<float>();
                var indices = new List<uint>();
                var uvs = new List<float>();
                var source = new List<int>();
                var composite = ArmorComposite(armor);
                var bodyUvs = composite is null ? _mesh.Uvs : ArmorTextures.MapUvs(armor, _mesh.Uvs, ArmorArea(armor));
                ArmorShell.Build(armor, rest, restNormals, _mesh.Indices, _modelSize, vertices, indices, bodyUvs, uvs, source);
                if (indices.Count == 0)
                    continue;
                var name = $"{clientFolder}\\{stem}_armor_{SafeName(armor.Slot)}.blp";
                var image = composite ?? Solid(armor.R, armor.G, armor.B);
                BlpImage.WriteBgra(Disk(name), image.Width, image.Height, image.Rgba);
                var (p, n) = Split(vertices);
                parts.Add(new ExportPart { Positions = p, Normals = n, Uvs = uvs.ToArray(), Indices = indices.ToArray(), WeightFrom = source.ToArray(), Texture = name, Glow = armor.Glow > 0.5f });
            }

            // ---- 3D lines and spikes: one small strip of their colors
            if (_strokes.Count > 0)
            {
                var (vertices, indices) = StrokeMesh.Build(_strokes, null, null);
                if (indices.Length > 0)
                {
                    var count = vertices.Length / StrokeMesh.VertexFloats;
                    var colors = new List<(byte, byte, byte)>();
                    var uvs = new float[count * 2];
                    for (var v = 0; v < count; v++)
                    {
                        var o = v * StrokeMesh.VertexFloats;
                        var color = ((byte)(vertices[o + 6] * 255), (byte)(vertices[o + 7] * 255), (byte)(vertices[o + 8] * 255));
                        var at = colors.IndexOf(color);
                        if (at < 0 && colors.Count < 64)
                        {
                            colors.Add(color);
                            at = colors.Count - 1;
                        }
                        uvs[v * 2] = (Math.Max(0, at) + 0.5f) / 64f;
                        uvs[v * 2 + 1] = 0.5f;
                    }
                    var strip = new byte[64 * 4];
                    for (var i = 0; i < 64; i++)
                    {
                        var (r, g, b) = i < colors.Count ? colors[i] : ((byte)128, (byte)128, (byte)128);
                        strip[i * 4] = r;
                        strip[i * 4 + 1] = g;
                        strip[i * 4 + 2] = b;
                        strip[i * 4 + 3] = 255;
                    }
                    var name = $"{clientFolder}\\{stem}_lines.blp";
                    BlpImage.WriteBgra(Disk(name), 64, 1, strip);
                    var (p, n) = Split(vertices.ToList());
                    parts.Add(new ExportPart { Positions = p, Normals = n, Uvs = uvs, Indices = indices, WeightFrom = Nearest(rest, p), Texture = name });
                }
            }

            // ---- placed armor pieces, held rigidly by the body spot under their origin
            if (_armor is not null && _showArmor)
            {
                foreach (var slot in ArmorSlot.All)
                {
                    if (!_slotMeshes.TryGetValue(slot.Id, out var mesh))
                        continue;
                    var state = _armor.Get(slot.Id);
                    var world = ArmorSlotDraw.Matrix(MeshEdit.Identity, state);
                    var anchor = NearestVertex(rest, state.Position);
                    AddMeshPart(parts, mesh, world, anchor, $"{clientFolder}\\{stem}_{SafeName(slot.Id)}.blp", glow: false, Disk);
                }
            }

            // ---- attached assets and effects
            foreach (var asset in _assets)
            {
                if (!asset.Placed || !asset.Visible || !_assetMeshes.TryGetValue(asset.Id, out var mesh))
                    continue;
                var shape = _assetShape[asset.Id];
                var normal = new Vector3(asset.Normal[0], asset.Normal[1], asset.Normal[2]);
                normal = normal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(normal);
                var position = new Vector3(asset.Position[0], asset.Position[1], asset.Position[2]) + normal * asset.Lift;
                var align = Matrix4x4.Identity;
                if (asset.Align)
                {
                    var dot = Vector3.Dot(Vector3.UnitZ, normal);
                    if (dot < -0.9999f)
                        align = Matrix4x4.CreateRotationX(MathF.PI);
                    else if (dot < 0.9999f)
                        align = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, normal)), MathF.Acos(Math.Clamp(dot, -1f, 1f)));
                }
                const float rad = MathF.PI / 180f;
                var world = Matrix4x4.CreateTranslation(-shape.Origin) * Matrix4x4.CreateScale(asset.Scale)
                    * Matrix4x4.CreateRotationX(asset.TurnX * rad) * Matrix4x4.CreateRotationY(asset.TurnY * rad) * Matrix4x4.CreateRotationZ(asset.TurnZ * rad)
                    * align * Matrix4x4.CreateTranslation(position);
                var anchor = asset.Anchor >= 0 && asset.Anchor < rest.Length / 3 ? asset.Anchor : NearestVertex(rest, position);
                AddMeshPart(parts, mesh, world, anchor, $"{clientFolder}\\{stem}_asset{asset.Id}.blp", asset.Effect, Disk);
            }

            // The bone moves saved on the Skeleton tab go into every animation, as the view plays them.
            var boneEdits = SkeletonPose.Load(_session.Projects.DirectoryPath, _path);
            var result = GameModelExport.Write(_path, FileData, names, _erased, parts, outDirectory, stem, kinds, boneEdits);
            if (!result.Ok)
            {
                GameExportStatus = result.Message;
                return;
            }

            var mdx = $"{clientFolder}\\{stem}.mdx";
            var playable = PlayablePatch.Apply(project, _session.Settings.Current.WowClientPath, clientRoot, mdx);
            _lastPlayableSql = playable.SqlPath;
            _lastPlayableRaceId = playable.RaceId;
            _session.Log.Info(playable.Message);

            // ---- one patch MPQ with every file, named the way the client looks them up
            var mpq = Path.Combine(project, "Export", $"patch-{stem}.MPQ");
            var files = Directory.EnumerateFiles(clientRoot, "*", SearchOption.AllDirectories).ToList();
            if (File.Exists(mpq))
                File.Delete(mpq);
            var streams = files.Select(file => MpqFile.New(new MemoryStream(File.ReadAllBytes(file)), Path.GetRelativePath(clientRoot, file).Replace('/', '\\'))).ToList();
            using (MpqArchive.Create(mpq, streams, new MpqArchiveCreateOptions { BlockSize = 3, ListFileCreateMode = MpqFileCreateMode.Overwrite }))
            {
            }
            _lastGameMpq = mpq;
            GameExportStatus = $"{result.Message} Packed {files.Count} files into Export\\patch-{stem}.MPQ. "
                + playable.Message + " "
                + "Install in my WoW client copies the patch into Data and the SQL next to worldserver. If either copy cannot run, a dialog says why. "
                + "The body skin and hair are left to the client, like the game's own races, so skin colors and worn gear still show. "
                + (colorFiles.Count > 0
                    ? $"The paint on them was baked into {colorFiles.Count} color files ({string.Join(", ", colorFiles.Take(2))}{(colorFiles.Count > 2 ? ", ..." : "")}). "
                    : "Nothing was painted on them, so the twin race's skins show. ")
                + "Particles are not exported.";
            _session.Log.Info(GameExportStatus);
        }
        catch (Exception ex)
        {
            GameExportStatus = $"The export stopped: {ex.Message}";
        }
    }

    /// <summary>
    /// Writes the 3.3.5 patch, then copies it into Settings' WoW Data folder under a name the client loads last.
    /// </summary>
    private async Task InstallToClientAsync()
    {
        if (!await AskInstallQuestions())
            return;
        ExportToGame();
        if (string.IsNullOrWhiteSpace(_lastGameMpq) || !File.Exists(_lastGameMpq))
        {
            if (_session.Notify is not null)
                await _session.Notify("Install in my WoW client", string.IsNullOrWhiteSpace(GameExportStatus) ? "Export the race body first." : GameExportStatus);
            return;
        }
        var wow = _session.Settings.Current.WowClientPath;
        var data = ClientInstall.DataFolder(wow);
        var server = _session.Settings.Current.WowServerPath;
        if (data is null)
        {
            if (_session.Notify is not null)
                await _session.Notify("Install in my WoW client", "Set your WoW client folder in Settings (the folder with Wow.exe and a Data folder of .MPQ files). Nothing was copied to the client or the server.");
            return;
        }
        if (string.IsNullOrWhiteSpace(server) || !Directory.Exists(server))
        {
            if (_session.Notify is not null)
                await _session.Notify("Install in my WoW client", "Set your WoW server folder in Settings (the folder with worldserver.exe). Nothing was copied, so client and server stay in sync when you press Install once.");
            return;
        }
        var dest = Path.Combine(data, ClientInstall.ChooseArchiveName(data));
        var running = ClientInstall.WowIsRunning() ? " World of Warcraft is running: close it before you continue.\n\n" : "";
        if (_session.Confirm is not null)
        {
            var go = await _session.Confirm(
                "Install in my WoW client",
                running
                + $"Client patch:\n{dest}\n\n"
                + $"Server SQL goes next to worldserver (or data\\sql\\custom\\db_world):\n{server}\n\n"
                + "Human and Orc are not replaced.\n\n"
                + PlayablePatch.Disclaimer + "\n\n"
                + "Close World of Warcraft first. After copy, import the SQL if the core does not load that custom folder by itself, then restart worldserver.",
                "Install",
                "Cancel");
            if (!go)
            {
                GameExportStatus = "Install cancelled. The files are still in the project's Export folder.";
                if (_session.Notify is not null)
                    await _session.Notify("Install in my WoW client", GameExportStatus);
                return;
            }
        }
        var copied = ClientInstall.CopyPatch(_lastGameMpq, wow ?? "");
        var sql = PlayablePatch.CopySql(_lastPlayableSql, server, _lastPlayableRaceId);
        GameExportStatus = copied.Message + " " + sql.Message;
        _session.Log.Info(GameExportStatus);
        if (_session.Notify is not null)
            await _session.Notify(
                copied.Ok && sql.Ok
                    ? "Installed client patch and server SQL"
                    : "Install did not finish",
                GameExportStatus);
    }

    /// <summary>
    /// Bakes the visible paint into every color the client has for a skin (1) or hair (6) texture and writes each one where
    /// a CharSections row can name it: Character\Race\Gender\RaceGenderSkin00_NN.blp, or ...Hair00_NN.blp.
    /// Without the client's color files, the shown texture is baked once as color 00.
    /// </summary>
    private List<string> BakeColors(ModelTexture texture, IReadOnlyList<PaintLayer> layers, string race, string gender, Func<string, string> disk)
    {
        var written = new List<string>();
        var game = _path is null ? null : GameTextures.GamePath(_path);
        var choices = game is null ? [] : GameTextures.Choices(game, texture.Type);
        var bases = new List<DecodedTexture>();
        foreach (var choice in choices)
        {
            var extracted = _session.Casc.CanExtract ? _session.Casc.ExtractFileData(choice.Id, choice.Path) : null;
            if (extracted is { Ok: true, CachePath: not null } && BlpImage.Decode(extracted.CachePath).Image is { } decoded)
                bases.Add(decoded);
        }
        if (bases.Count == 0 && _slotByTexture.TryGetValue(texture.Index, out var slot) && slot < _partTextures.Count)
            bases.Add(_partTextures[slot].Image);
        var section = texture.Type == 6 ? "Hair" : "Skin";
        for (var color = 0; color < bases.Count; color++)
        {
            var flat = _paint.Flatten(layers, texture.Index + 1, bases[color]);
            var name = $"Character\\{race}\\{gender}\\{race}{gender}{section}00_{color:D2}.blp";
            BlpImage.WriteBgra(disk(name), flat.Width, flat.Height, flat.Rgba);
            written.Add(name);
        }
        return written;
    }

    /// <summary>Adds a placed model: moved into place, held by one body vertex, with its own texture or a plain gray.</summary>
    private void AddMeshPart(List<ExportPart> parts, ModelMesh mesh, Matrix4x4 world, int anchor, string name, bool glow, Func<string, string> disk)
    {
        if (mesh.Indices.Length == 0)
            return;
        var count = mesh.VertexCount;
        var p = new float[count * 3];
        var n = new float[count * 3];
        var normalMatrix = MeshEdit.NormalMatrix(world);
        for (var v = 0; v < count; v++)
        {
            var at = Vector3.Transform(new Vector3(mesh.Positions[v * 3], mesh.Positions[v * 3 + 1], mesh.Positions[v * 3 + 2]), world);
            var normal = Vector3.TransformNormal(new Vector3(mesh.Normals[v * 3], mesh.Normals[v * 3 + 1], mesh.Normals[v * 3 + 2]), normalMatrix);
            normal = normal.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(normal);
            (p[v * 3], p[v * 3 + 1], p[v * 3 + 2]) = (at.X, at.Y, at.Z);
            (n[v * 3], n[v * 3 + 1], n[v * 3 + 2]) = (normal.X, normal.Y, normal.Z);
        }
        var image = PieceTexture(mesh.SourcePath) ?? Solid(150, 150, 150);
        BlpImage.WriteBgra(disk(name), image.Width, image.Height, image.Rgba);
        parts.Add(new ExportPart
        {
            Positions = p,
            Normals = n,
            Uvs = mesh.Uvs.Length >= count * 2 ? mesh.Uvs : new float[count * 2],
            Indices = mesh.Indices,
            WeightFrom = Enumerable.Repeat(anchor, count).ToArray(),
            Texture = name,
            Glow = glow
        });
    }

    private static DecodedTexture Solid(byte r, byte g, byte b)
    {
        var rgba = new byte[8 * 8 * 4];
        for (var i = 0; i < 64; i++)
            (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = (r, g, b, 255);
        return new DecodedTexture(8, 8, rgba);
    }

    private static (float[] Positions, float[] Normals) Split(List<float> vertices)
    {
        var count = vertices.Count / StrokeMesh.VertexFloats;
        var p = new float[count * 3];
        var n = new float[count * 3];
        for (var v = 0; v < count; v++)
        {
            for (var c = 0; c < 3; c++)
            {
                p[v * 3 + c] = vertices[v * StrokeMesh.VertexFloats + c];
                n[v * 3 + c] = vertices[v * StrokeMesh.VertexFloats + 3 + c];
            }
        }
        return (p, n);
    }

    private static int[] Nearest(float[] body, float[] points)
    {
        var result = new int[points.Length / 3];
        for (var i = 0; i < result.Length; i++)
            result[i] = NearestVertex(body, new Vector3(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]));
        return result;
    }

    private static int NearestVertex(float[] body, Vector3 point)
    {
        var best = 0;
        var bestDistance = float.MaxValue;
        for (var v = 0; v * 3 + 2 < body.Length; v++)
        {
            var d = Vector3.DistanceSquared(point, new Vector3(body[v * 3], body[v * 3 + 1], body[v * 3 + 2]));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = v;
            }
        }
        return best;
    }

    private static void WriteBytes(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }
}
