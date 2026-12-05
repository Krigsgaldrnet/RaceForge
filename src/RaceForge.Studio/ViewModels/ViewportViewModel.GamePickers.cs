using System.Collections.ObjectModel;
using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// The three lists of WoW client models with a 3D preview: armor pieces (tried on live as you click),
/// assets to attach, and spell effects for the Animation tab.
/// </summary>
public sealed partial class ViewportViewModel
{
    private GameModelPickerViewModel? _armorPicker, _assetPicker, _effectPicker;
    private string _effectSpot = EffectSpots[0];
    private RaceAsset? _selectedEffect;
    private IRelayCommand? _removeEffect;

    public static IReadOnlyList<GameFolder> ArmorFolders { get; } =
    [
        new("Helms", "item/objectcomponents/head/"),
        new("Shoulders", "item/objectcomponents/shoulder/"),
        new("Belts", "item/objectcomponents/waist/"),
        new("Capes", "item/objectcomponents/cape/"),
        new("Shields", "item/objectcomponents/shield/"),
        new("Weapons", "item/objectcomponents/weapon/"),
        new("Armor sets", "item/objectcomponents/collections/"),
        new("Chests (drawn armor)", "tex:chest"),
        new("Legs (drawn armor)", "tex:legs"),
        new("Boots (drawn armor)", "tex:feet"),
        new("Bracers (drawn armor)", "tex:wrist"),
        new("Gloves (drawn armor)", "tex:hands"),
        new("Belts (drawn armor)", "tex:waist"),
        new("Every item part", "item/objectcomponents/"),
    ];

    public static IReadOnlyList<GameFolder> AssetFolders { get; } =
    [
        new("Item parts", "item/objectcomponents/"),
        new("Creatures", "creature/"),
        new("Characters", "character/"),
        new("Spell effects", "spells/"),
        new("World objects", "world/"),
        new("Everything", ""),
    ];

    public static IReadOnlyList<GameFolder> EffectFolders { get; } =
    [
        new("Spell effects", "spells/"),
        new("Item parts", "item/objectcomponents/"),
        new("Creatures", "creature/"),
        new("Everything", ""),
    ];

    /// <summary>Where a new effect sits; each maps to an auto attach spot.</summary>
    public static IReadOnlyList<string> EffectSpots { get; } = ["Right hand", "Left hand", "Head", "Chest", "Back", "Waist", "Feet"];

    /// <summary>The client folder that holds 3D models for a slot.</summary>
    public static string GameFolderFor(string slot) => slot switch
    {
        "chest" or "shirt" or "tabard" => "tex:chest",
        "legs" => "tex:legs",
        "feet" => "tex:feet",
        "wrist" => "tex:wrist",
        "hands" => "tex:hands",
        "head" => "item/objectcomponents/head/",
        "shoulder" or "shoulder-right" => "item/objectcomponents/shoulder/",
        "waist" => "item/objectcomponents/waist/",
        "back" => "item/objectcomponents/cape/",
        "offhand" or "sheath-off" or "sheath-shield" => "item/objectcomponents/shield/",
        "mainhand" or "ranged" or "sheath-main" or "sheath-hip-left" or "sheath-hip-right" => "item/objectcomponents/weapon/",
        _ => "item/objectcomponents/collections/"
    };

    public GameModelPickerViewModel ArmorPicker => _armorPicker ??= new(_session, ArmorFolders, WearGamePiece, (_, name) => SlotStatus = $"{Path.GetFileName(name)} stays on {_selectedSlot.Label}. Fine-tune it with Placement below.",
        "Keep this piece", "Press Search to list the client's models for this piece, then click one: it goes straight onto the body so you can compare them.");

    public GameModelPickerViewModel AssetPicker => _assetPicker ??= new(_session, AssetFolders, null, (local, _) => AddAssetFile(local),
        "Add to this race", "Press Search to list the client's models, click one to see it, then add it and click the body where it goes.");

    public GameModelPickerViewModel EffectPicker => _effectPicker ??= new(_session, EffectFolders, null, AddEffect,
        "Add this effect", "Press Search to list the client's spell effects, click one to see it, then add it to the spot chosen above.");

    public string EffectSpot { get => _effectSpot; set => SetProperty(ref _effectSpot, value ?? EffectSpots[0]); }

    /// <summary>The attached assets that were added as effects.</summary>
    public ObservableCollection<RaceAsset> Effects { get; } = [];

    public RaceAsset? SelectedEffect
    {
        get => _selectedEffect;
        set
        {
            if (SetProperty(ref _selectedEffect, value) && value is not null)
                SelectedAsset = value;
        }
    }

    public IRelayCommand RemoveEffectCommand => _removeEffect ??= new RelayCommand(() =>
    {
        if (_selectedEffect is null)
        {
            AssetStatus = "Select an effect in the list first.";
            return;
        }
        SelectedAsset = _selectedEffect;
        RemoveAssetCommand.Execute(null);
    });

    private void RefreshEffectList()
    {
        Effects.Clear();
        foreach (var asset in _assets.Where(asset => asset.Effect))
            Effects.Add(asset);
    }

    /// <summary>Puts an extracted game model on the selected armor piece at its attach spot, at game size.</summary>
    private void WearGamePiece(string local, string name)
    {
        _pieceTextures.Remove(local); // the preview may have just saved a better texture beside it
        if (name.StartsWith(GameModelPickerViewModel.TexturePrefix, StringComparison.Ordinal))
        {
            var rest = name[GameModelPickerViewModel.TexturePrefix.Length..];
            WearGameTexture(rest[..rest.IndexOf(':')], local);
            return;
        }
        WearModelOn(_selectedSlot, local, name);
    }

    /// <summary>Puts a model on a slot: at its attach spot when the slot is empty, else in place of the piece there.</summary>
    private void WearModelOn(ArmorSlot slot, string local, string name)
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project first. The piece is stored in the project.";
            return;
        }
        if (_mesh is null || _path is null)
        {
            SlotStatus = "Open the race body first, then try pieces on it.";
            return;
        }
        var state = _armor.Get(slot.Id);
        // A piece already worn keeps its spot, turn and size, so pieces can be compared one after another.
        var swapping = !string.IsNullOrWhiteSpace(state.ModelPath);
        AutoAttach.Spot? spot = null;
        if (!swapping && AutoAttach.Find(M2Extras.Attachments(_path), _mesh.Bones, _mesh.Positions).TryGetValue(slot.Id, out var found))
            spot = found;
        _armor.Commit(slot.Id, swapping ? state with { ModelPath = local } : state with { ModelPath = local, Position = spot?.Position ?? state.Position, Scale = Vector3.One });
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        if (slot.Id == "shoulder" && TwoShoulders)
            PairShoulder(replaceModel: true);
        RefreshSlotFields();
        SceneChanged?.Invoke();
        SlotStatus = swapping
            ? $"{slot.Label} now shows {Path.GetFileName(name)} with the same spot, turn and size as the piece before. Click another one to compare."
            : $"{slot.Label} now shows {Path.GetFileName(name)} at {(spot is null ? "its stored spot" : "the " + spot.Source)}, at game size. Click another one to compare; it keeps this spot and size.";
    }

    /// <summary>Adds a game model as an effect at the chosen spot, at game size, so it follows the body while animations play.</summary>
    private void AddEffect(string local, string name)
    {
        if (_mesh is null || _path is null)
        {
            AssetStatus = "Open the race body first, then add effects to it.";
            return;
        }
        var before = _assets.Count;
        AddAssetFile(local);
        if (_assets.Count == before || _selectedAsset is not { } added)
            return;
        added.Effect = true;
        added.Name = "Effect " + Path.GetFileNameWithoutExtension(name);
        added.Scale = 1f;
        var slot = _effectSpot switch
        {
            "Right hand" => "mainhand",
            "Left hand" => "offhand",
            "Head" => "head",
            "Chest" => "chest",
            "Back" => "back",
            "Waist" => "waist",
            _ => ""
        };
        var spots = AutoAttach.Find(M2Extras.Attachments(_path), _mesh.Bones, _mesh.Positions);
        var rest = spots.TryGetValue(slot, out var spot) ? spot.Position : FeetPoint(_mesh.Positions);
        PlaceAssetAt(DrawnPoint(rest), Vector3.UnitZ);
        RefreshEffectList();
        SelectedEffect = Effects.FirstOrDefault(item => item.Id == added.Id);
        AssetStatus = $"{added.Name} is on the {_effectSpot.ToLowerInvariant()} and follows it when an animation plays. Particles are not drawn here, so an effect made only of particles shows nothing. Size, turn, and lift it on the Assets tab.";
    }

    private readonly Dictionary<string, DecodedTexture?> _pieceTextures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The texture of a placed piece or asset: the .blp beside its model, else one named like it in the client's folder.
    /// Null for test shapes and for models with no texture found.
    /// </summary>
    private DecodedTexture? PieceTexture(string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath) || !Path.GetExtension(modelPath).Equals(".m2", StringComparison.OrdinalIgnoreCase))
            return null;
        if (_pieceTextures.TryGetValue(modelPath, out var known))
            return known;
        var sibling = Path.ChangeExtension(modelPath, ".blp");
        DecodedTexture? found = null;
        if (File.Exists(sibling))
            found = BlpImage.Decode(sibling).Image;
        // A tiny saved texture is an old guess (a 64x64 shine or visor map), so look again for the real one.
        if ((found is null || IsGuess(found)) && GameModelPickerViewModel.SaveTextureBeside(_session, modelPath))
            found = BlpImage.Decode(sibling).Image ?? found;
        // A miss (or a guess) is only final once the client's name list and item tables are read.
        if ((found is not null && !IsGuess(found)) || (GameTextures.IsReady && ItemTextures.IsReady))
            _pieceTextures[modelPath] = found;
        return found;
    }

    private static bool IsGuess(DecodedTexture image) => image.Width <= 64 && image.Height <= 64;

    /// <summary>Once the client's tables are read, pieces drawn grey or with a guess look for their texture again.</summary>
    private void RefreshPieceTextures()
    {
        foreach (var key in _pieceTextures.Where(pair => pair.Value is null || IsGuess(pair.Value)).Select(pair => pair.Key).ToList())
            _pieceTextures.Remove(key);
        OnPropertyChanged(nameof(PieceTextureChoices));
        SceneChanged?.Invoke();
    }

    // ---------- texture variations of the selected piece ----------

    private readonly Dictionary<string, string> _pieceTextureChoice = new(StringComparer.OrdinalIgnoreCase);

    private string? SelectedPieceModel => _armor?.Get(_selectedSlot.Id).ModelPath is { Length: > 0 } path && Path.GetExtension(path).Equals(".m2", StringComparison.OrdinalIgnoreCase) ? path : null;

    /// <summary>Every texture the game gives the selected piece (its colour variations), from the item tables and from files named like it.</summary>
    private List<ModelName> PieceTextureCandidates()
    {
        if (SelectedPieceModel is not { } model)
            return [];
        var list = ItemTextures.For(_session, model).ToList();
        if (GameTextures.GamePath(model) is { } game)
            list.AddRange(GameTextures.NamedLike(game));
        return list.Where(file => file.Id != 0).DistinctBy(file => file.Id).Take(40).ToList();
    }

    public IReadOnlyList<string> PieceTextureChoices => PieceTextureCandidates().Select(file => GameTextures.Label(file)).ToList();

    public bool HasPieceTextureChoices => PieceTextureChoices.Count > 1;

    /// <summary>The texture shown on the selected piece; picking another puts that variation on it.</summary>
    public string? SelectedPieceTexture
    {
        get => SelectedPieceModel is { } model ? _pieceTextureChoice.GetValueOrDefault(model) : null;
        set
        {
            if (value is null || SelectedPieceModel is not { } model || _pieceTextureChoice.GetValueOrDefault(model) == value)
                return;
            var matches = PieceTextureCandidates().Where(item => GameTextures.Label(item) == value).ToList();
            if (matches.Count == 0)
                return;
            var file = matches[0];
            var extracted = _session.Casc.ExtractFileData(file.Id, file.Path);
            if (!extracted.Ok || extracted.CachePath is null || BlpImage.Decode(extracted.CachePath).Image is null)
            {
                SlotStatus = $"The client does not hold {Path.GetFileName(file.Path)}. The texture was not changed.";
                OnPropertyChanged();
                return;
            }
            try
            {
                File.Copy(extracted.CachePath, Path.ChangeExtension(model, ".blp"), overwrite: true);
            }
            catch (IOException ex)
            {
                SlotStatus = ex.Message + " The texture was not changed.";
                return;
            }
            _pieceTextureChoice[model] = value;
            _pieceTextures.Remove(model);
            if (_selectedSlot.Id == "shoulder" && _armor?.Get("shoulder-right").ModelPath is { Length: > 0 } right && TryPairTexture(file, right))
                _pieceTextures.Remove(right);
            SlotStatus = $"{_selectedSlot.Label} now wears {value}.";
            OnPropertyChanged();
            SceneChanged?.Invoke();
        }
    }

    /// <summary>The right shoulder takes the same variation when its model is named like the left one's.</summary>
    private bool TryPairTexture(ModelName file, string rightModel)
    {
        var extracted = _session.Casc.ExtractFileData(file.Id, file.Path);
        if (!extracted.Ok || extracted.CachePath is null)
            return false;
        try
        {
            File.Copy(extracted.CachePath, Path.ChangeExtension(rightModel, ".blp"), overwrite: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Where a rest-pose point is in the pose on screen, using the nearest skin vertex.</summary>
    private Vector3 DrawnPoint(Vector3 rest)
    {
        if (_mesh is null || _drawPositions is null)
            return rest;
        var positions = _mesh.Positions;
        var nearest = 0;
        var best = float.MaxValue;
        for (var i = 0; i + 2 < positions.Length; i += 3)
        {
            var d = Vector3.DistanceSquared(rest, new Vector3(positions[i], positions[i + 1], positions[i + 2]));
            if (d < best)
            {
                best = d;
                nearest = i;
            }
        }
        var moved = new Vector3(_drawPositions[nearest] - positions[nearest], _drawPositions[nearest + 1] - positions[nearest + 1], _drawPositions[nearest + 2] - positions[nearest + 2]);
        return rest + moved;
    }

    /// <summary>The middle of the body's footprint at its lowest height.</summary>
    private static Vector3 FeetPoint(float[] positions)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i + 2 < positions.Length; i += 3)
        {
            var p = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return new Vector3((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, min.Z);
    }
}
