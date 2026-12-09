using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Swap parts: take parts (hair, a beard, ears, a head, arms...) from one model and add them to another body, with
/// their bones matched to that body's skeleton so they move with it. Taken textures can also be worn by the body you
/// have open and painted over. The source models are never rewritten: the combined body is a new model in the project.
/// </summary>
public sealed partial class ViewportViewModel
{
    private string _swapStatus = "Show only the parts you want (Parts list), then Take the shown parts.";
    private double _swapScale = 1;
    private double _swapX;
    private double _swapY;
    private double _swapZ;
    private CombineState? _combine;
    private TakenTexture? _selectedTakenTexture;
    private TextureSlot? _selectedTextureSlot;
    private IRelayCommand? _takeParts;
    private IRelayCommand? _addTaken;
    private IRelayCommand? _applyFit;
    private IRelayCommand? _useTexture;
    private IRelayCommand? _restoreTexture;

    /// <summary>The body the taken parts were last added to, so a new size or offset rebuilds from it.</summary>
    /// <param name="KeepGeosets">The added parts keep their geoset ids (hair styles stay choices), as the region swap does.</param>
    /// <param name="Weld">The added part's open edge is snapped to the hole it fills.</param>
    private sealed record CombineState(string BasePath, ModelMesh Base, IReadOnlySet<TriangleKey> Erased,
        Dictionary<int, string> Names, Dictionary<int, uint> Kinds, string OutDirectory, string Stem,
        bool KeepGeosets = false, bool Weld = false, RigidPlacement? Rigid = null);

    /// <summary>One texture of the open model, as the Use texture list shows it.</summary>
    public sealed record TextureSlot(int Index, string Label)
    {
        public override string ToString() => Label;
    }

    public IRelayCommand TakePartsCommand => _takeParts ??= new RelayCommand(() => TakeParts());
    public IRelayCommand AddTakenPartsCommand => _addTaken ??= new RelayCommand(() => AddTakenParts(fresh: true));
    public IRelayCommand ApplySwapFitCommand => _applyFit ??= new RelayCommand(() => AddTakenParts(fresh: false));
    public IRelayCommand UseTakenTextureCommand => _useTexture ??= new RelayCommand(() => UseTakenTexture());
    public IRelayCommand RestoreTextureCommand => _restoreTexture ??= new RelayCommand(() => RestoreTexture());

    public string SwapStatus
    {
        get => _swapStatus;
        private set
        {
            SetProperty(ref _swapStatus, value);
            Detail = value;
        }
    }

    /// <summary>Size of the added parts on top of the automatic fit (1 keeps the fit).</summary>
    public double SwapScale { get => _swapScale; set => SetProperty(ref _swapScale, Math.Clamp(value, 0.1, 5)); }
    public double SwapOffsetX { get => _swapX; set => SetProperty(ref _swapX, value); }
    public double SwapOffsetY { get => _swapY; set => SetProperty(ref _swapY, value); }
    public double SwapOffsetZ { get => _swapZ; set => SetProperty(ref _swapZ, value); }

    public string TakenSummary => _session.TakenParts is { } taken
        ? $"Taken from {taken.Source}: {string.Join(", ", taken.Parts.Select(part => "part " + part.GeosetId))}, and {taken.Textures.Count} texture(s)."
        : "Nothing is taken yet.";

    public bool HasTaken => _session.TakenParts is { Parts.Count: > 0 };
    public bool CanRefit => _combine is not null && HasTaken;

    public IReadOnlyList<TakenTexture> TakenTextures => _session.TakenParts?.Textures ?? [];

    public TakenTexture? SelectedTakenTexture
    {
        get => _selectedTakenTexture;
        set => SetProperty(ref _selectedTakenTexture, value);
    }

    public IReadOnlyList<TextureSlot> TextureSlots => _mesh?.Textures.Select(texture => new TextureSlot(texture.Index, SlotLabel(texture))).ToList() ?? [];

    public TextureSlot? SelectedTextureSlot
    {
        get => _selectedTextureSlot;
        set => SetProperty(ref _selectedTextureSlot, value);
    }

    private static string SlotLabel(ModelTexture texture) => texture.Type switch
    {
        0 => $"{texture.Index}: texture file",
        1 => $"{texture.Index}: body skin",
        2 => $"{texture.Index}: cape",
        6 => $"{texture.Index}: hair",
        8 => $"{texture.Index}: fur",
        11 => $"{texture.Index}: creature skin 1",
        12 => $"{texture.Index}: creature skin 2",
        13 => $"{texture.Index}: creature skin 3",
        _ => $"{texture.Index}: kind {texture.Type}"
    };

    /// <summary>Called when a model opens, so the Swap parts lists name its textures.</summary>
    private void RefreshSwap()
    {
        OnPropertyChanged(nameof(TextureSlots));
        SelectedTextureSlot = TextureSlots.FirstOrDefault(slot => _mesh?.Textures[slot.Index].Type is 1 or 11)
            ?? TextureSlots.FirstOrDefault();
        OnPropertyChanged(nameof(CanRefit));
    }

    /// <summary>Takes the parts shown in the Parts list, with their textures (paint included) and the model's skeleton.</summary>
    /// <param name="triangles">Only these triangles (first index in Indices), from whichever parts hold them, shown or not.</param>
    public string TakeParts(IReadOnlyCollection<int>? submeshIndices = null, IReadOnlySet<int>? triangles = null)
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return SwapStatus = "Open the model to take parts from first.";
        if (_mesh.Bones.Count == 0)
            return SwapStatus = "This model has no bones, so its parts could not follow another skeleton. Nothing was taken.";
        var chosen = submeshIndices
            ?? (triangles is not null
                ? _mesh.Submeshes.Where(part => triangles.Any(t => t >= part.IndexStart && t < part.IndexStart + part.IndexCount)).Select(part => part.Index).ToList()
                : _geosets.Where(row => row.Visible).Select(row => row.Index).ToList());
        if (chosen.Count == 0)
            return SwapStatus = "No part is shown. Check the parts to take in the Parts list. Nothing was taken.";
        var images = new Dictionary<int, DecodedTexture>();
        var layers = _paint.Layers.Where(layer => layer.Visible && !layer.IsEmpty).ToList();
        var painted = layers.Count == 0 ? [] : _paint.PaintedCells(layers).ToHashSet();
        foreach (var (index, slot) in _slotByTexture)
        {
            if (slot >= _partTextures.Count)
                continue;
            var image = _partTextures[slot].Image;
            images[index] = painted.Contains(index + 1) ? _paint.Flatten(layers, index + 1, image) : image;
        }
        var name = Path.GetFileNameWithoutExtension(_path);
        var textures = images.OrderBy(pair => pair.Key)
            .Select(pair => new TakenTexture($"{name} {SlotLabel(_mesh.Textures[pair.Key])} ({pair.Value.Width}x{pair.Value.Height})", pair.Value))
            .ToList();
        var mesh = _mesh;
        _session.TakenParts = PartGraft.Take(mesh, chosen, submesh =>
        {
            var texture = submesh.Index < mesh.SubmeshMaterials.Count ? mesh.SubmeshMaterials[submesh.Index].TextureIndex : -1;
            return images.GetValueOrDefault(texture);
        }, textures, triangles);
        _combine = null;
        OnPropertyChanged(nameof(TakenSummary));
        OnPropertyChanged(nameof(HasTaken));
        OnPropertyChanged(nameof(CanRefit));
        OnPropertyChanged(nameof(TakenTextures));
        SelectedTakenTexture = textures.FirstOrDefault();
        var taken = _session.TakenParts;
        return SwapStatus = $"Took {taken.Parts.Count} part(s) from {taken.Source} ({taken.Parts.Sum(part => part.Indices.Length / 3)} triangles) and {textures.Count} texture(s). "
            + "Open the body to put them on, hide its own parts they replace, then Add to this body.";
    }

    /// <summary>
    /// Adds the taken parts to the body on screen. The result is a new model in the project (Models/Swapped), which opens
    /// in the view: the parts you hid are left out, and the body keeps its textures, skins and animations.
    /// </summary>
    public string AddTakenParts(bool fresh) => AddTakenParts(fresh, null);

    /// <param name="start">How to start a fresh combine (the region swap removes a region and keeps every geoset).</param>
    private string AddTakenParts(bool fresh, Func<CombineState?>? start)
    {
        var taken = _session.TakenParts;
        if (taken is null || taken.Parts.Count == 0)
            return SwapStatus = "Take parts from a model first.";
        if (fresh || _combine is null)
        {
            if (_mesh is null || string.IsNullOrWhiteSpace(_path))
                return SwapStatus = "Open the body to add the parts to.";
            if (_mesh.Bones.Count == 0)
                return SwapStatus = "This body has no bones, so the parts could not follow it. Borrow a skeleton first. Nothing was added.";
            var started = start is null ? StartCombine() : start();
            if (started is null)
                return SwapStatus;
            _combine = started;
        }
        var combine = _combine;
        try
        {
            var match = PartGraft.MapBones(taken.Bones, combine.Base.Bones);
            var scales = PartGraft.RegionScales(taken, combine.Base, match);
            var offset = new Vector3((float)_swapX, (float)_swapY, (float)_swapZ);
            var textureCount = combine.Base.Textures.Count;
            var images = new List<DecodedTexture?>();
            var parts = new List<ExportPart>();
            foreach (var part in taken.Parts)
            {
                var at = images.FindIndex(image => ReferenceEquals(image, part.Texture));
                if (at < 0)
                {
                    images.Add(part.Texture);
                    at = images.Count - 1;
                }
                var textureName = $"{combine.Stem}.txid{textureCount + at}.blp";
                parts.Add(combine.Rigid is { } rigid
                    ? PartGraft.FitRigid(part, rigid, combine.Base.Bones.Count, (float)_swapScale, offset, textureName, combine.KeepGeosets)
                    : PartGraft.Fit(part, taken, combine.Base, match, scales, (float)_swapScale, offset, textureName, combine.KeepGeosets));
            }
            var welded = 0;
            if (combine.Weld)
            {
                var reach = (combine.Base.BoundsMax.Z - combine.Base.BoundsMin.Z) * 0.08f;
                // Skin is cut; hair, beards and ears sit on top and keep their own edges.
                for (var i = 0; i < parts.Count; i++)
                {
                    if (!BodyRegions.IsHeadChoice(taken.Parts[i].GeosetId))
                        welded += BodyRegions.Weld(parts[i], combine.Base, combine.Erased, reach);
                }
            }
            var written = GameModelExport.Write(combine.BasePath, FileData, combine.Names, combine.Erased, parts,
                combine.OutDirectory, combine.Stem, combine.Kinds);
            if (!written.Ok)
                return SwapStatus = written.Message;
            for (var i = 0; i < images.Count; i++)
            {
                var image = images[i] ?? new DecodedTexture(8, 8, Enumerable.Repeat((byte)160, 8 * 8 * 4).ToArray());
                BlpImage.WriteBgra(Path.Combine(combine.OutDirectory, $"{combine.Stem}.txid{textureCount + i}.blp"), image.Width, image.Height, image.Rgba);
            }
            var model = Path.Combine(combine.OutDirectory, combine.Stem + ".m2");
            RememberAddedParts(model, parts.Count);
            if (string.Equals(model, _path, StringComparison.OrdinalIgnoreCase))
                _session.RequestReloadModel();
            else
                _session.Selection.Select(new SelectionState { Kind = SelectionKind.Path, Title = Path.GetFileName(model), FullPath = model });
            var mapped = (combine.Rigid?.Map ?? match.Map).Distinct().Count();
            _session.Log.Info($"Added {parts.Count} part(s) from {taken.Source} to {Path.GetFileName(combine.BasePath)}: {model}.");
            return SwapStatus = $"Added {parts.Count} part(s) from {taken.Source} to {Path.GetFileName(combine.BasePath)}. Their {taken.Bones.Count} bones follow {mapped} of this body's bones. "
                + (combine.Weld ? $"{welded} corners of the new part were joined to the body's edge. " : "")
                + $"The new body is {model}; the source models were not changed. Change Size or Move and press Apply to refit, or Use as male body to make it the race's body.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return SwapStatus = "The parts could not be added. " + ex.Message;
        }
    }

    /// <summary>Records the body before anything is added: its hidden parts and its textures, written beside the new model.</summary>
    /// <param name="dropHidden">Leave out the parts hidden in the Parts list (the old swap). The region swap keeps them, so every customization choice stays.</param>
    /// <param name="remove">Triangles of this body to leave out (a region being replaced), by first index in Indices.</param>
    private CombineState? StartCombine(bool dropHidden = true, IEnumerable<int>? remove = null, bool keepGeosets = false, bool weld = false, RigidPlacement? rigid = null)
    {
        var mesh = _mesh!;
        var path = _path!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var root = _session.Projects.DirectoryPath is { } project
            ? Path.Combine(project, "Models", "Swapped")
            : Path.Combine(AppPaths.Root, "swapped");
        var number = 1;
        while (Directory.Exists(Path.Combine(root, $"{stem}-{number:D2}")))
            number++;
        var outDirectory = Path.Combine(root, $"{stem}-{number:D2}");
        Directory.CreateDirectory(outDirectory);

        // The parts hidden in the Parts list, and the triangles erased by hand, are left out of the new body.
        var erased = new HashSet<TriangleKey>(_erased);
        foreach (var triangle in remove ?? [])
        {
            if (triangle + 2 < mesh.Indices.Length)
                erased.Add(TriangleKey.From(mesh.Indices[triangle], mesh.Indices[triangle + 1], mesh.Indices[triangle + 2]));
        }
        foreach (var row in dropHidden ? _geosets.Where(row => !row.Visible) : [])
        {
            if (mesh.Submeshes.FirstOrDefault(part => part.Index == row.Index) is not { } submesh)
                continue;
            for (var i = submesh.IndexStart; i + 2 < submesh.IndexStart + submesh.IndexCount && i + 2 < mesh.Indices.Length; i += 3)
                erased.Add(TriangleKey.From(mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2]));
        }

        // The body's textures: skins the game fills in stay that way (so a race body keeps its skin colors); the others
        // are written beside the new model as it shows them now, paint included.
        var names = new Dictionary<int, string>();
        var kinds = new Dictionary<int, uint>();
        var layers = _paint.Layers.Where(layer => layer.Visible && !layer.IsEmpty).ToList();
        var painted = layers.Count == 0 ? [] : _paint.PaintedCells(layers).ToHashSet();
        var raceBody = GameTextures.RaceBodyPath(stem + ".m2") is not null;
        foreach (var texture in mesh.Textures)
        {
            DecodedTexture? image = null;
            if (_slotByTexture.TryGetValue(texture.Index, out var slot) && slot < _partTextures.Count)
                image = painted.Contains(texture.Index + 1) ? _paint.Flatten(layers, texture.Index + 1, _partTextures[slot].Image) : _partTextures[slot].Image;
            var file = Path.Combine(outDirectory, $"{stem}.txid{texture.Index}.blp");
            if (texture.FileDataId == 0 && texture.Type != 0)
            {
                kinds[texture.Index] = texture.Type;
                // A creature's skin is not found by name once the model has moved, so the one on screen goes with it.
                if (!raceBody && image is not null)
                    BlpImage.WriteBgra(file, image.Width, image.Height, image.Rgba);
                continue;
            }
            if (image is not null)
                BlpImage.WriteBgra(file, image.Width, image.Height, image.Rgba);
            else if (texture.FileDataId != 0 && FileData(texture.FileDataId) is { } raw)
                File.WriteAllBytes(file, raw);
            else
                continue;
            names[texture.Index] = Path.GetFileName(file);
        }
        return new CombineState(path, mesh, erased, names, kinds, outDirectory, stem, keepGeosets, weld, rigid);
    }

    private byte[]? FileData(uint id)
    {
        if (!_session.Casc.CanExtract)
            return null;
        var extracted = _session.Casc.ExtractFileData(id, $"export/{id}.bin");
        return extracted.Ok && extracted.CachePath is not null ? File.ReadAllBytes(extracted.CachePath) : null;
    }

    /// <summary>
    /// The body on screen wears the chosen taken texture in the chosen slot (for example a troll's skin as this body's
    /// skin), saved beside the model so it stays; paint over it as usual. Restore puts the model's own texture back.
    /// </summary>
    public string UseTakenTexture(TakenTexture? texture = null, int? slotIndex = null)
    {
        texture ??= _selectedTakenTexture;
        var index = slotIndex ?? _selectedTextureSlot?.Index;
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return SwapStatus = "Open the body to put the texture on first.";
        if (texture is null)
            return SwapStatus = "Take a model's parts first: its textures are taken with them.";
        if (index is not int slot || slot < 0 || slot >= _mesh.Textures.Count)
            return SwapStatus = "Choose which texture of this model to replace.";
        var beside = BesideTexture(slot);
        try
        {
            BlpImage.WriteBgra(beside, texture.Image.Width, texture.Image.Height, texture.Image.Rgba);
            File.WriteAllText(beside + ".own", texture.Label);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SwapStatus = "The texture could not be saved beside the model. " + ex.Message;
        }
        _session.RequestReloadModel();
        return SwapStatus = $"{SlotLabel(_mesh.Textures[slot])} now wears {texture.Label}. Paint over it on the Paint tab; Restore puts the model's own texture back.";
    }

    public string RestoreTexture(int? slotIndex = null)
    {
        var index = slotIndex ?? _selectedTextureSlot?.Index;
        if (_mesh is null || string.IsNullOrWhiteSpace(_path) || index is not int slot)
            return SwapStatus = "Open a model and choose a texture first.";
        var beside = BesideTexture(slot);
        if (!File.Exists(beside + ".own"))
            return SwapStatus = "That texture is the model's own already.";
        File.Delete(beside);
        File.Delete(beside + ".own");
        _session.RequestReloadModel();
        return SwapStatus = "The model's own texture is back.";
    }
}
