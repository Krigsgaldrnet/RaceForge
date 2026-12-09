using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

public sealed record GameFolder(string Label, string Prefix)
{
    public override string ToString() => Label;
}

/// <summary>
/// A searchable list of the WoW client's models with a 3D preview of the one selected.
/// Used for armor pieces, attached assets, and animation effects.
/// </summary>
public sealed class GameModelPickerViewModel : ObservableObject
{
    private readonly StudioSession _session;
    private readonly Action<string, string>? _onSelect;
    private readonly Action<string, string> _onUse;
    private GameFolder _folder;
    private string _query = "";
    private string? _selected;
    private string? _localPath;
    private string _status;
    private int _ticket;
    private IAsyncRelayCommand? _search;
    private IRelayCommand? _use;

    /// <param name="onSelect">Called with the extracted file and game name each time a model is clicked, for a live try-on.</param>
    /// <param name="onUse">Called when Use is pressed.</param>
    public GameModelPickerViewModel(StudioSession session, IReadOnlyList<GameFolder> folders, Action<string, string>? onSelect, Action<string, string> onUse, string useLabel, string status)
    {
        _session = session;
        Folders = folders;
        _folder = folders[0];
        _onSelect = onSelect;
        _onUse = onUse;
        UseLabel = useLabel;
        _status = status;
    }

    public IReadOnlyList<GameFolder> Folders { get; }
    private IReadOnlyList<string> _results = [];

    /// <summary>Every match; the list only draws the rows on screen, so scrolling reaches the last one.</summary>
    public IReadOnlyList<string> Results { get => _results; private set => SetProperty(ref _results, value); }
    public string UseLabel { get; }

    /// <summary>False when the caller shows the model in its own view (the swap donor), so the small preview and Use button are hidden.</summary>
    public bool ShowPreview { get; init; } = true;

    /// <summary>The model on show in the preview and its texture; null until one is clicked.</summary>
    public ModelMesh? PreviewMesh { get; private set; }
    public DecodedTexture? PreviewTexture { get; private set; }
    public event Action? PreviewChanged;

    public GameFolder SelectedFolder
    {
        get => _folder;
        set
        {
            if (value is not null && SetProperty(ref _folder, value))
                _ = SearchAsync();
        }
    }

    public string Query { get => _query; set => SetProperty(ref _query, value ?? ""); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public string? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value) && value is not null)
                _ = PreviewAsync(value);
        }
    }

    public IAsyncRelayCommand SearchCommand => _search ??= new AsyncRelayCommand(SearchAsync);
    public IRelayCommand UseCommand => _use ??= new RelayCommand(Use);

    /// <summary>Points the list at another folder without searching, for example when the armor piece changes.</summary>
    public void SetFolder(string prefix)
    {
        var match = Folders.FirstOrDefault(folder => folder.Prefix == prefix);
        if (match is null || match == _folder)
            return;
        _folder = match;
        OnPropertyChanged(nameof(SelectedFolder));
        Results = [];
    }

    /// <summary>Names in <paramref name="names"/> under <paramref name="prefix"/> that hold every word, in list order.</summary>
    public static List<string> Match(IEnumerable<string> names, string prefix, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return names.Select(name => name.Replace('\\', '/'))
            .Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private async Task SearchAsync()
    {
        var ticket = ++_ticket;
        var folder = _folder;
        var query = _query;
        Status = $"Looking in the WoW client ({(folder.Prefix.Length == 0 ? "every folder" : folder.Prefix)}).";
        var (message, matches) = await Task.Run(() =>
        {
            if (IsTextureFolder(folder, out var slot))
            {
                var ready = ModelFiles.EnsureCasc(_session);
                if (!ready.Ok)
                    return (ready.Message, new List<string>());
                return ("", Match(ArmorTextures.Keys(ArmorTextures.All(_session), slot), "", query));
            }
            var list = ModelFiles.CascModelList(_session);
            return list.Ok ? ("", Match(list.Files.Select(file => file.Name), folder.Prefix, query)) : (list.Message, []);
        });
        if (ticket != _ticket)
            return;
        Results = matches;
        Status = message.Length > 0
            ? message
            : matches.Count == 0
                ? "Nothing matches. Try fewer words or another folder."
                : $"{matches.Count:N0} {(IsTextureFolder(folder, out _) ? "pieces" : "models")}. Scroll to see them all, or type words to narrow the list. Click one to see it.";
    }

    /// <summary>A folder of body armor textures, such as chests, whose prefix is "tex:" and the armor slot.</summary>
    public static bool IsTextureFolder(GameFolder folder, out string slot)
    {
        slot = folder.Prefix.StartsWith(TexturePrefix, StringComparison.Ordinal) ? folder.Prefix[TexturePrefix.Length..] : "";
        return slot.Length > 0;
    }

    public const string TexturePrefix = "tex:";

    private async Task PreviewTexturePieceAsync(string key, string slot, int ticket)
    {
        Status = $"Opening {key}.";
        var (message, sheet) = await Task.Run(() =>
        {
            var parts = new List<(int, DecodedTexture)>();
            foreach (var piece in ArmorTextures.Files(ArmorTextures.All(_session), key, 'm'))
            {
                if (ArmorTextures.Load(_session, piece).Image is { } image)
                    parts.Add((piece.Section, image));
            }
            return parts.Count == 0 ? ("The client did not give up any texture of this piece.", (DecodedTexture?)null) : ("", ArmorTextures.Sheet(parts));
        });
        if (ticket != _ticket)
            return;
        _localPath = sheet is null ? null : key;
        PreviewMesh = sheet is null ? null : Quad(sheet.Width / (float)sheet.Height);
        PreviewTexture = sheet;
        PreviewChanged?.Invoke();
        if (sheet is null)
        {
            Status = message;
            return;
        }
        Status = $"{key}: the textures as the game lays them on the body. Click another to compare.";
        _onSelect?.Invoke(key, TexturePrefix + slot + ":" + key);
    }

    /// <summary>A flat card facing the front view, for showing a texture.</summary>
    private static ModelMesh Quad(float aspect)
    {
        var w = aspect;
        const float h = 1f;
        return new ModelMesh
        {
            SourcePath = "",
            SkinPath = "",
            Name = "texture",
            Version = 0,
            Positions = [0, -w / 2, 0, 0, w / 2, 0, 0, w / 2, h, 0, -w / 2, h],
            Normals = [1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0],
            Indices = [0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2],
            BoundsMin = new System.Numerics.Vector3(0, -w / 2, 0),
            BoundsMax = new System.Numerics.Vector3(0, w / 2, h),
            Sequences = [],
            Bones = [],
            Uvs = [0, 1, 1, 1, 1, 0, 0, 0],
            BoneWeights = [],
            BoneIndices = [],
            Notes = []
        };
    }

    private async Task PreviewAsync(string name)
    {
        var ticket = ++_ticket;
        if (IsTextureFolder(_folder, out var textureSlot))
        {
            await PreviewTexturePieceAsync(name, textureSlot, ticket);
            return;
        }
        Status = $"Opening {name}.";
        var (message, local, mesh, texture) = await Task.Run(() =>
        {
            var ready = ModelFiles.EnsureCasc(_session);
            if (!ready.Ok)
                return (ready.Message, (string?)null, (ModelMesh?)null, (DecodedTexture?)null);
            var opened = ModelFiles.OpenCasc(_session.Casc, name);
            if (opened.ModelPath is null)
                return (opened.Message, null, null, null);
            var parsed = M2Parser.Parse(opened.ModelPath);
            return (parsed.Message, opened.ModelPath, parsed.Mesh, PreviewTextureFor(name, opened.ModelPath));
        });
        if (ticket != _ticket)
            return;
        _localPath = local;
        PreviewMesh = mesh;
        PreviewTexture = texture;
        PreviewChanged?.Invoke();
        if (local is null || mesh is null)
        {
            Status = local is null ? message : $"{Path.GetFileName(name)} has no triangles to show. It may be made only of particles, which this view does not draw.";
            return;
        }
        Status = $"{Path.GetFileName(name)}: {mesh.IndexCount / 3:N0} triangles. Drag the preview to turn it, roll the wheel to zoom.";
        _onSelect?.Invoke(local, name);
    }

    private DecodedTexture? PreviewTextureFor(string name, string local)
    {
        var sibling = Path.ChangeExtension(local, ".blp");
        // Look again each time, so the best texture replaces an older guess saved beside the model.
        if (SaveTextureBeside(_session, local, wait: true))
            return BlpImage.Decode(sibling).Image;
        var image = File.Exists(sibling) ? BlpImage.Decode(sibling).Image : null;
        return image ?? (SaveTextureBeside(_session, local, wait: true) ? BlpImage.Decode(sibling).Image : null);
    }

    /// <summary>
    /// Finds a texture for a model taken from the client and copies it beside the model as its .blp, so the body view
    /// and a copy into the project find it too: first a texture stored in the model, then ones named like it.
    /// A name is skipped when this client does not hold the file. False when none is found.
    /// </summary>
    public static bool SaveTextureBeside(StudioSession session, string local, bool wait = false)
    {
        if (!session.Casc.CanExtract)
            return false;
        if (wait)
            GameTextures.WaitReady();
        else
            GameTextures.Warm();
        var tries = (wait ? ItemTextures.ForNow(session, local) : ItemTextures.For(session, local)).Take(4).ToList();
        if (GameTextures.GamePath(local) is { } game)
            tries.AddRange(GameTextures.NamedLike(game).Take(16));
        // Textures stored in an item model are mostly shine and visor maps (armorreflect4, helmetvisorgradient), so they come last.
        // Until the name list is read, guessing from stored maps would save a wrong texture for good, so wait for it.
        if (GameTextures.IsReady)
            tries.AddRange(M2Parser.TextureFiles(local).Select(stored => new ModelName(stored.FileDataId, $"{Path.GetFileNameWithoutExtension(local)}.txid{stored.Slot}.blp")).Take(4));
        foreach (var file in tries)
        {
            var extracted = session.Casc.ExtractFileData(file.Id, file.Path);
            if (!extracted.Ok || extracted.CachePath is null || BlpImage.Decode(extracted.CachePath).Image is null)
                continue;
            try
            {
                File.Copy(extracted.CachePath, Path.ChangeExtension(local, ".blp"), overwrite: true);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }
        return false;
    }

    private void Use()
    {
        if (_localPath is null || _selected is null)
        {
            Status = "Click a model in the list first.";
            return;
        }
        _onUse(_localPath, _selected);
    }
}
