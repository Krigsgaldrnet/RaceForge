using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Game chest, leg, boot, bracer, glove and belt textures painted on drawn armor. The plate keeps the body's
/// texture coordinates, so each texture lands in the body region the game puts it in.
/// </summary>
public sealed partial class ViewportViewModel
{
    public const string TextureFolderName = "textures";
    private readonly Dictionary<string, (string Stamp, DecodedTexture? Image)> _armorComposites = new();
    private readonly List<SlotDraw> _texturedShells = [];

    private char BodyGender() =>
        _path is not null && Path.GetFileName(_path).Contains("female", StringComparison.OrdinalIgnoreCase) ? 'f' : 'm';

    /// <summary>An HD body's texture is twice as wide as tall; its body regions sit in the left half.</summary>
    private bool BodyTextureWide()
    {
        if (_mesh is not null)
        {
            foreach (var texture in _mesh.Textures)
            {
                if (texture.Type == 1 && _slotByTexture.TryGetValue(texture.Index, out var slot) && slot < _partTextures.Count)
                    return _partTextures[slot].Image.Width >= _partTextures[slot].Image.Height * 2;
            }
        }
        return _path is not null && Path.GetFileName(_path).Contains("_hd", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Puts a game body armor piece on the drawn armor of <paramref name="slotId"/>, covering its regions first if nothing is drawn there.</summary>
    private void WearGameTexture(string slotId, string key)
    {
        var project = _session.Projects.DirectoryPath;
        if (_mesh is null || _path is null || string.IsNullOrWhiteSpace(project))
        {
            SlotStatus = "Open a project and its race body first. Drawn armor is stored in the project.";
            return;
        }
        if (_selectedSlot.Id != slotId && ArmorSlot.All.FirstOrDefault(slot => slot.Id == slotId) is { } target)
            SelectedArmorSlot = target;
        var folder = Path.Combine(ArmorShell.FolderFor(project, _path), TextureFolderName);
        var files = new List<string>();
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var piece in ArmorTextures.Files(ArmorTextures.All(_session), key, BodyGender()))
            {
                var (cache, image) = ArmorTextures.Load(_session, piece);
                if (cache is null || image is null)
                    continue;
                var name = Path.GetFileName(piece.File.Path);
                File.Copy(cache, Path.Combine(folder, name), overwrite: true);
                files.Add($"{piece.Section}:{name}");
            }
        }
        catch (IOException ex)
        {
            SlotStatus = ex.Message + " The armor was not changed.";
            return;
        }
        if (files.Count == 0)
        {
            SlotStatus = $"The client did not give up any texture of {key}. The armor was not changed.";
            return;
        }
        RememberArmor();
        var armor = ArmorForSlot();
        var covered = "";
        if (armor.Triangles.Count == 0)
        {
            armor.Triangles = TrianglesInSections(files.Select(file => int.Parse(file[..file.IndexOf(':')])).ToHashSet());
            covered = $" Nothing was drawn for {_selectedSlot.Label}, so the body regions the game uses for it were covered ({armor.Triangles.Count} triangles). Draw armor adds or removes from that.";
        }
        armor.TextureFiles = files;
        armor.GamePiece = key;
        // A body not laid out like a playable race's (a creature) gets the texture stretched over what was drawn.
        if (!_mesh.Textures.Any(texture => texture.Type == 1) && ArmorTextures.Fit(armor, _mesh.Uvs, _mesh.Indices, ArmorArea(armor)))
            covered += " This body's texture is not laid out like a playable race's, so the armor was stretched over the drawn area. Size and Move below adjust it.";
        StoreArmor(armor);
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        _extraDirty = true;
        NotifyArmorFields();
        SceneChanged?.Invoke();
        PaintChanged?.Invoke();
        SlotStatus = $"{_selectedSlot.Label} drawn armor now wears {key} ({files.Count} {(files.Count == 1 ? "texture" : "textures")}).{covered} Click another to compare; Clear drawn armor takes it off.";
    }

    /// <summary>The visible skin triangles whose middle falls in one of the body texture regions.</summary>
    private List<int> TrianglesInSections(HashSet<int> sections)
    {
        var list = new List<int>();
        if (_mesh is null || _mesh.Uvs.Length < _mesh.VertexCount * 2)
            return list;
        var width = BodyTextureWide() ? 2048f : 1024f;
        var hidden = _geosets.Where(row => !row.Visible).Select(row => row.Index).ToHashSet();
        var skin = _mesh.Textures.Where(texture => texture.Type == 1).Select(texture => texture.Index).ToHashSet();
        foreach (var submesh in _mesh.Submeshes)
        {
            if (hidden.Contains(submesh.Index))
                continue;
            // Only parts that wear the body skin take armor textures; hair and eyes have their own.
            if (skin.Count > 0 && submesh.Index < _mesh.SubmeshMaterials.Count && !skin.Contains(_mesh.SubmeshMaterials[submesh.Index].TextureIndex))
                continue;
            for (var t = submesh.IndexStart / 3; t < (submesh.IndexStart + submesh.IndexCount) / 3 && t * 3 + 2 < _mesh.Indices.Length; t++)
            {
                float u = 0, v = 0;
                for (var corner = 0; corner < 3; corner++)
                {
                    var vertex = (int)_mesh.Indices[t * 3 + corner];
                    u += _mesh.Uvs[vertex * 2];
                    v += _mesh.Uvs[vertex * 2 + 1];
                }
                var x = u / 3f * width;
                var y = v / 3f * 1024f;
                foreach (var section in sections)
                {
                    var rect = ArmorTextures.Sections[section];
                    if (x >= rect.X && x < rect.X + rect.W && y >= rect.Y && y < rect.Y + rect.H)
                    {
                        list.Add(t);
                        break;
                    }
                }
            }
        }
        return list;
    }

    private static IEnumerable<int> ArmorSections(DrawnArmor armor) =>
        armor.TextureFiles.Select(entry => int.TryParse(entry.Split(':')[0], out var section) ? section : -1);

    /// <summary>Where the plate's game textures sit in its composed texture.</summary>
    private (float, float, float, float) ArmorArea(DrawnArmor armor) => ArmorTextures.Area(ArmorSections(armor), BodyTextureWide());

    public bool HasArmorTexture => CurrentArmor() is { TextureFiles.Count: > 0 };

    public double ArmorTexSize
    {
        get => Math.Round((CurrentArmor()?.TexSize ?? 1f) * 100);
        set => EditArmor(armor => armor.TexSize = (float)Math.Clamp(value, 10, 400) / 100f);
    }

    public double ArmorTexShiftX
    {
        get => Math.Round((CurrentArmor()?.TexShiftU ?? 0f) * 100);
        set => EditArmor(armor => armor.TexShiftU = (float)Math.Clamp(value, -100, 100) / 100f);
    }

    public double ArmorTexShiftY
    {
        get => Math.Round((CurrentArmor()?.TexShiftV ?? 0f) * 100);
        set => EditArmor(armor => armor.TexShiftV = (float)Math.Clamp(value, -100, 100) / 100f);
    }

    public double ArmorTexTurn
    {
        get => Math.Round(CurrentArmor()?.TexTurn ?? 0f);
        set => EditArmor(armor => armor.TexTurn = (float)Math.Clamp(value, -180, 180));
    }

    public string ArmorTexTurnLabel => $"{ArmorTexTurn:0}°";
    public string ArmorTexSizeLabel => $"{ArmorTexSize:0}%";
    public string ArmorTexShiftXLabel => $"{ArmorTexShiftX:0}%";
    public string ArmorTexShiftYLabel => $"{ArmorTexShiftY:0}%";

    private CommunityToolkit.Mvvm.Input.IRelayCommand? _fitArmorTexture, _resetArmorTexture;

    public CommunityToolkit.Mvvm.Input.IRelayCommand FitArmorTextureCommand => _fitArmorTexture ??= new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
    {
        if (CurrentArmor() is not { TextureFiles.Count: > 0 } armor || _mesh is null)
        {
            SlotStatus = $"{_selectedSlot.Label} has no game armor texture. Pick one from the game list first.";
            return;
        }
        RememberArmor();
        EditArmor(item => ArmorTextures.Fit(item, _mesh.Uvs, _mesh.Indices, ArmorArea(item)));
        SlotStatus = $"The {armor.GamePiece} textures now stretch over all of the {_selectedSlot.Label} drawn armor. Size and Move adjust it.";
    });

    public CommunityToolkit.Mvvm.Input.IRelayCommand ResetArmorTextureCommand => _resetArmorTexture ??= new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
    {
        if (CurrentArmor() is not { TextureFiles.Count: > 0 })
            return;
        RememberArmor();
        EditArmor(item =>
        {
            item.FitScaleU = item.FitScaleV = item.TexSize = 1f;
            item.FitOffsetU = item.FitOffsetV = item.TexShiftU = item.TexShiftV = item.TexTurn = 0f;
        });
        SlotStatus = "The armor textures are back where the game lays them on a playable race's body.";
    });

    /// <summary>The plate's texture: its game pieces over its own color. Null when none of its files can be read.</summary>
    private DecodedTexture? ArmorComposite(DrawnArmor armor)
    {
        var project = _session.Projects.DirectoryPath;
        if (armor.TextureFiles.Count == 0 || _path is null || string.IsNullOrWhiteSpace(project))
            return null;
        var wide = BodyTextureWide();
        var stamp = $"{string.Join("|", armor.TextureFiles)}#{armor.R},{armor.G},{armor.B}#{wide}";
        if (_armorComposites.TryGetValue(armor.Slot, out var known) && known.Stamp == stamp)
            return known.Image;
        var folder = Path.Combine(ArmorShell.FolderFor(project, _path), TextureFolderName);
        var parts = new List<(int, DecodedTexture)>();
        foreach (var entry in armor.TextureFiles)
        {
            var split = entry.IndexOf(':');
            if (split <= 0 || !int.TryParse(entry[..split], out var section) || section < 0 || section >= ArmorTextures.Sections.Length)
                continue;
            if (BlpImage.Decode(Path.Combine(folder, entry[(split + 1)..])).Image is { } image)
                parts.Add((section, image));
        }
        var composite = parts.Count == 0 ? null : ArmorTextures.Compose(parts, wide, armor.R, armor.G, armor.B);
        _armorComposites[armor.Slot] = (stamp, composite);
        return composite;
    }

    /// <summary>A textured plate as a mesh of its own, drawn like a placed piece with the body's texture coordinates.</summary>
    private bool AddTexturedShell(DrawnArmor armor, float[] positions, float[] normals)
    {
        if (_mesh is null || _mesh.Uvs.Length < _mesh.VertexCount * 2 || ArmorComposite(armor) is not { } image)
            return false;
        var vertices = new List<float>();
        var indices = new List<uint>();
        var uvs = new List<float>();
        ArmorShell.Build(armor, positions, normals, _mesh.Indices, _modelSize, vertices, indices, ArmorTextures.MapUvs(armor, _mesh.Uvs, ArmorArea(armor)), uvs);
        var count = vertices.Count / StrokeMesh.VertexFloats;
        if (count == 0)
            return true;
        var p = new float[count * 3];
        var n = new float[count * 3];
        var min = new System.Numerics.Vector3(float.MaxValue);
        var max = new System.Numerics.Vector3(float.MinValue);
        for (var i = 0; i < count; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                p[i * 3 + c] = vertices[i * StrokeMesh.VertexFloats + c];
                n[i * 3 + c] = vertices[i * StrokeMesh.VertexFloats + 3 + c];
            }
            var at = new System.Numerics.Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);
            min = System.Numerics.Vector3.Min(min, at);
            max = System.Numerics.Vector3.Max(max, at);
        }
        var mesh = new ModelMesh
        {
            SourcePath = "",
            SkinPath = "",
            Name = "drawn armor " + armor.Slot,
            Version = 0,
            Positions = p,
            Normals = n,
            Indices = indices.ToArray(),
            BoundsMin = min,
            BoundsMax = max,
            Sequences = [],
            Bones = [],
            Uvs = uvs.ToArray(),
            BoneWeights = [],
            BoneIndices = [],
            Notes = []
        };
        _texturedShells.Add(new SlotDraw("shell:" + armor.Slot, mesh, ModelMatrix, image));
        return true;
    }
}
