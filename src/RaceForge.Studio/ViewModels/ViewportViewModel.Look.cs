using System.Collections.ObjectModel;
using System.Text.Json;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>One geoset group of the body (hair style, facial hair, ears...) and the variant shown.</summary>
public sealed class GeosetGroupRow : ObservableObject
{
    private readonly Action<GeosetGroupRow> _changed;
    private int _selected;

    public GeosetGroupRow(int group, string label, IReadOnlyList<ushort> ids, int selected, Action<GeosetGroupRow> changed)
    {
        Group = group;
        Label = label;
        Ids = ids;
        Choices = ["None", .. ids.Select(id => $"{label} {id % 100}")];
        _selected = selected;
        _changed = changed;
    }

    public int Group { get; }
    public string Label { get; }
    public IReadOnlyList<ushort> Ids { get; }
    public IReadOnlyList<string> Choices { get; }

    /// <summary>0 is none; 1 and up pick <see cref="Ids"/>[index - 1].</summary>
    public int Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, Math.Clamp(value, 0, Ids.Count)))
                _changed(this);
        }
    }
}

/// <summary>A row of the game item search: an item or a whole item set.</summary>
public sealed record ItemRow(string Label, int ItemId, GameItems.ItemSet? Set, GameItems.NpcLook? Npc)
{
    public override string ToString() => Label;
}

/// <summary>
/// The character look, wow.export style: geoset group pickers and hair color (customization), item textures
/// composed into the body skin the way the game does, items and item sets worn from the client's tables, NPC looks
/// (a baked skin and its gear), and imports from a Wowhead dressing-room link or a WoW Model Viewer .chr file.
/// </summary>
public sealed partial class ViewportViewModel
{
    // Body region order when composing, lowest first, so a chest covers a shirt and a tabard covers a chest.
    private static readonly string[] SkinOrder = ["shirt", "legs", "feet", "chest", "wrist", "hands", "waist", "tabard"];

    private static readonly Dictionary<int, string> GroupNames = new()
    {
        [0] = "Hair", [1] = "Facial A", [2] = "Facial B", [3] = "Facial C", [4] = "Gloves", [5] = "Boots", [6] = "Tail", [7] = "Ears",
        [8] = "Sleeves", [9] = "Kneepads", [10] = "Chest", [11] = "Pants", [12] = "Tabard", [13] = "Trousers", [14] = "Loincloth",
        [15] = "Cloak", [16] = "Facial jewelry", [17] = "Eye glow", [18] = "Belt", [19] = "Bone/Tail", [20] = "Feet", [21] = "Skull",
        [22] = "Torso", [23] = "Hand attach", [24] = "Head attach", [25] = "Blindfold", [26] = "Shoulders", [27] = "Helm", [28] = "Upper arm",
        [32] = "Head swap", [33] = "Eyes", [34] = "Eyebrows", [35] = "Piercings", [36] = "Necklace", [37] = "Headdress", [38] = "Tails",
        [39] = "Accessory", [40] = "Feature", [41] = "Nose", [42] = "Hair decoration", [43] = "Horn decoration"
    };

    private readonly Dictionary<string, List<(int Section, DecodedTexture Image)>> _skinLayers = [];
    private DecodedTexture? _npcSkin;
    private DecodedTexture? _capeTexture;
    private readonly List<int> _wornItems = [];
    private readonly HashSet<string> _itemSlots = [];
    private int _wornNpc;
    private int _hairIndex;
    private IReadOnlyList<ModelName> _hairFiles = [];
    private GameItems.Data? _items;
    private string _itemQuery = "";
    private string _itemStatus = "Search the client's items by name, such as Lionheart or Transcendence. Sets are listed too.";
    private ItemRow? _selectedItemRow;
    private string _lookLink = "";
    private IRelayCommand? _searchItems;
    private IRelayCommand? _wearItem;
    private IRelayCommand? _takeOffItems;
    private IRelayCommand? _listNpcLooks;
    private IRelayCommand? _importLook;

    public ObservableCollection<GeosetGroupRow> GeosetGroups { get; } = [];
    public bool HasGeosetGroups => GeosetGroups.Count > 0;
    public IReadOnlyList<string> HairChoices { get; private set; } = [];
    public bool HasHairChoices => HairChoices.Count > 1;

    public int SelectedHair
    {
        get => _hairIndex;
        set
        {
            if (value < 0 || value >= _hairFiles.Count || !SetProperty(ref _hairIndex, value))
                return;
            ReloadLookTextures();
        }
    }

    public string? SelectedHairName
    {
        get => HairChoices.ElementAtOrDefault(_hairIndex);
        set
        {
            var index = value is null ? -1 : HairChoices.ToList().IndexOf(value);
            if (index >= 0)
                SelectedHair = index;
        }
    }

    public ObservableCollection<ItemRow> ItemResults { get; } = [];
    public string ItemQuery { get => _itemQuery; set => SetProperty(ref _itemQuery, value ?? ""); }
    public string ItemStatus { get => _itemStatus; private set => SetProperty(ref _itemStatus, value); }
    public ItemRow? SelectedItemRow { get => _selectedItemRow; set => SetProperty(ref _selectedItemRow, value); }
    public string LookLink { get => _lookLink; set => SetProperty(ref _lookLink, value ?? ""); }

    public IRelayCommand SearchItemsCommand => _searchItems ??= new AsyncRelayCommand(SearchItemsAsync);
    public IRelayCommand WearItemCommand => _wearItem ??= new AsyncRelayCommand(WearSelectedAsync);
    public IRelayCommand TakeOffItemsCommand => _takeOffItems ??= new RelayCommand(TakeOffItems);
    public IRelayCommand ListNpcLooksCommand => _listNpcLooks ??= new AsyncRelayCommand(ListNpcLooksAsync);
    public IRelayCommand ImportLookCommand => _importLook ??= new AsyncRelayCommand(() => ImportWowheadAsync(_lookLink));

    private void ResetLook()
    {
        _skinLayers.Clear();
        _npcSkin = null;
        _capeTexture = null;
        _wornItems.Clear();
        _itemSlots.Clear();
        _wornNpc = 0;
        _hairIndex = 0;
    }

    /// <summary>The image a body texture shows: an NPC's baked skin, a chosen cape, and worn item textures composed into the skin.</summary>
    private DecodedTexture? LookTexture(ModelTexture texture, DecodedTexture? image)
    {
        if (texture.FileDataId != 0)
            return image;
        if (texture.Type == 2 && _capeTexture is not null)
            return _capeTexture;
        if (texture.Type != 1)
            return image;
        image = _npcSkin ?? image;
        if (image is null || _skinLayers.Count == 0)
            return image;
        var parts = SkinOrder.Where(_skinLayers.ContainsKey).SelectMany(key => _skinLayers[key]).ToList();
        return ArmorTextures.ComposeOnto(image, parts);
    }

    private void ReloadLookTextures()
    {
        LoadPartTextures();
        OnPropertyChanged(nameof(PartTextures));
        SceneChanged?.Invoke();
    }

    // ---------- customization: geoset groups and hair color

    private void RefreshLookChoices()
    {
        GeosetGroups.Clear();
        if (_mesh is not null)
        {
            foreach (var group in _mesh.Submeshes.Select(part => part.Id).Where(id => id != 0).Distinct().GroupBy(id => id / 100).OrderBy(group => group.Key))
            {
                var ids = group.OrderBy(id => id).ToList();
                if (ids.Count < 2 && group.Key != 0)
                    continue;
                var shown = _geosets.FirstOrDefault(row => row.Visible && row.Id != 0 && row.Id / 100 == group.Key);
                var label = GroupNames.GetValueOrDefault(group.Key, $"Group {group.Key}");
                GeosetGroups.Add(new GeosetGroupRow(group.Key, label, ids, shown is null ? 0 : ids.IndexOf(shown.Id) + 1, row =>
                    ShowGeosetVariant(row.Group, row.Selected == 0 ? (ushort)0 : row.Ids[row.Selected - 1])));
            }
        }
        OnPropertyChanged(nameof(HasGeosetGroups));
        var hair = _mesh?.Textures.FirstOrDefault(texture => texture.FileDataId == 0 && texture.Type == 6);
        var game = _path is null ? null : GameTextures.GamePath(_path);
        _hairFiles = hair is null || game is null ? [] : GameTextures.Choices(game, 6);
        _hairIndex = 0;
        HairChoices = _hairFiles.Select(GameTextures.Label).ToList();
        OnPropertyChanged(nameof(HairChoices));
        OnPropertyChanged(nameof(HasHairChoices));
        OnPropertyChanged(nameof(SelectedHair));
        // After the box has its new items, or it keeps the empty selection it took while the list changed.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(SelectedHairName)));
    }

    /// <summary>Shows one variant of a geoset group (0 hides the group) and hides its others, like the game does for a choice.</summary>
    private void ShowGeosetVariant(int group, ushort id)
    {
        foreach (var row in _geosets.Where(row => row.Id != 0 && row.Id / 100 == group))
            row.Visible = row.Id == id;
        var picker = GeosetGroups.FirstOrDefault(row => row.Group == group);
        if (picker is not null && picker.Selected != (id == 0 ? 0 : picker.Ids.ToList().IndexOf(id) + 1))
            picker.Selected = id == 0 ? 0 : picker.Ids.ToList().IndexOf(id) + 1;
    }

    // ---------- items and item sets

    private async Task<GameItems.Data?> ItemData()
    {
        if (_items is not null)
            return _items;
        ItemStatus = "Reading the client's item tables. The first time takes a few seconds.";
        _items = await Task.Run(() => GameItems.Load(_session));
        if (_items is null)
            ItemStatus = "The client's item tables could not be read. Set the WoW client in Settings and open it from the Models panel.";
        return _items;
    }

    private async Task SearchItemsAsync()
    {
        if (await ItemData() is not { } data)
            return;
        var query = _itemQuery.Trim();
        if (query.Length < 2)
        {
            ItemStatus = "Type at least two letters of an item or set name.";
            return;
        }
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sets = data.Sets.Where(set => words.All(word => set.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).Take(50).ToList();
        var items = GameItems.Search(data, query);
        ItemResults.Clear();
        foreach (var set in sets)
            ItemResults.Add(new ItemRow($"Set: {set.Name} ({set.Items.Length} pieces)", 0, set, null));
        foreach (var item in items)
            ItemResults.Add(new ItemRow($"{item.Name} · {SlotName(item.InventoryType)}", item.Id, null, null));
        SelectedItemRow = ItemResults.FirstOrDefault();
        ItemStatus = ItemResults.Count == 0 ? $"No item or set name holds \"{query}\"." : $"{sets.Count} sets and {items.Count} items. Pick one and press Wear.";
    }

    private async Task WearSelectedAsync()
    {
        if (_selectedItemRow is not { } row)
        {
            ItemStatus = "Pick an item, a set or an NPC look in the list first.";
            return;
        }
        if (row.Npc is { } npc)
            await WearNpcAsync(npc);
        else
            await WearItemsAsync(row.Set?.Items ?? [row.ItemId], row.Label);
    }

    private sealed class WearPlan
    {
        public List<(string Slot, string Local, string Name, string? Texture)> Models { get; } = [];
        public Dictionary<string, List<(int Section, DecodedTexture Image)>> Skin { get; } = [];
        public List<(int Group, int Value)> Geosets { get; } = [];
        public DecodedTexture? Cape { get; set; }
        public DecodedTexture? NpcSkin { get; set; }
        public List<string> Notes { get; } = [];
    }

    /// <summary>The app slot and body texture key for an item's inventory type, or null for rings, trinkets and the neck.</summary>
    private static (string? Model, string? Skin) SlotsFor(int inventoryType) => inventoryType switch
    {
        1 => ("head", null),
        3 => ("shoulder", null),
        4 => (null, "shirt"),
        5 or 20 => (null, "chest"),
        6 => ("waist", "waist"),
        7 => (null, "legs"),
        8 => (null, "feet"),
        9 => (null, "wrist"),
        10 => (null, "hands"),
        16 => (null, "back"),
        19 => (null, "tabard"),
        13 or 17 or 21 => ("mainhand", null),
        14 or 22 or 23 => ("offhand", null),
        15 or 25 or 26 => ("ranged", null),
        _ => (null, null)
    };

    private static string SlotName(int inventoryType) => inventoryType switch
    {
        1 => "head", 2 => "neck", 3 => "shoulder", 4 => "shirt", 5 or 20 => "chest", 6 => "waist", 7 => "legs", 8 => "feet",
        9 => "wrist", 10 => "hands", 11 => "finger", 12 => "trinket", 13 => "one-hand", 14 => "shield", 15 => "ranged",
        16 => "back", 17 => "two-hand", 19 => "tabard", 21 => "main hand", 22 or 23 => "off hand", 25 => "thrown", 26 => "ranged",
        _ => "other"
    };

    /// <summary>Which geoset group each of a display's GeosetGroup values drives, per body slot (wow.export DBItemGeosets).</summary>
    private static int[] GeosetTargets(string? skin, string? model) => (skin ?? model) switch
    {
        "shirt" => [8, 10],
        "chest" => [8, 10, 13],
        "tabard" => [12],
        "waist" => [18],
        "legs" => [11, 9, 13],
        "feet" => [5, 20],
        "hands" => [4],
        "back" => [15],
        _ => []
    };

    private (int Race, int Gender) BodyRaceGender(GameItems.Data data)
    {
        var gender = BodyGender() == 'f' ? 1 : 0;
        var game = _path is null ? null : GameTextures.GamePath(_path);
        var folder = game?.Split('/') is { Length: > 2 } parts && parts[0] == "character" ? parts[1] : null;
        return (folder is not null && data.Races.TryGetValue(folder, out var race) ? race : 1, gender);
    }

    /// <summary>Works out every file an item needs, on a worker thread: models with their texture, body textures, geosets.</summary>
    private void PlanItem(GameItems.Data data, GameItems.Display display, int inventoryType, int race, int gender, WearPlan plan, bool skinTextures)
    {
        var (model, skin) = SlotsFor(inventoryType);
        if (model is null && skin is null)
            return;
        var targets = GeosetTargets(skin, model);
        for (var i = 0; i < targets.Length && i < display.GeosetGroups.Length; i++)
            if (display.GeosetGroups[i] > 0)
                plan.Geosets.Add((targets[i], display.GeosetGroups[i]));
        if (skin == "back")
        {
            plan.Geosets.Add((15, Math.Max(0, display.GeosetGroups.FirstOrDefault())));
            if (display.MaterialResources.FirstOrDefault() is > 0 and var cape && ItemImage(data, cape, race, gender) is { } capeImage)
                plan.Cape = capeImage.Image;
        }
        else if (skin is not null && skinTextures && display.Components.Count > 0)
        {
            var layers = new List<(int Section, DecodedTexture Image)>();
            foreach (var (section, material) in display.Components)
                if (section is >= 0 and < 8 && ItemImage(data, material, race, gender) is { } part)
                    layers.Add((section, part.Image));
            if (layers.Count > 0)
                plan.Skin[skin] = layers;
        }
        if (model is null)
            return;
        void Add(string slot, int resource, int material, int position)
        {
            if (resource <= 0 || GameItems.PickModel(data, resource, race, gender, position) is not { } file || !data.Names.TryGetValue(file, out var path))
                return;
            var opened = ModelFiles.OpenCasc(_session.Casc, path);
            if (opened.ModelPath is null)
            {
                plan.Notes.Add($"{Path.GetFileName(path)} is not in the local archives.");
                return;
            }
            var texture = material > 0 && GameItems.PickTexture(data, material, race, gender) is { } tex
                ? _session.Casc.ExtractFileData(tex, data.Names.GetValueOrDefault(tex) ?? $"item/{tex}.blp").CachePath : null;
            plan.Models.Add((slot, opened.ModelPath, path, texture));
        }
        var resources = display.ModelResources;
        var materials = display.MaterialResources;
        if (model == "shoulder")
        {
            Add("shoulder", resources.ElementAtOrDefault(0), materials.ElementAtOrDefault(0), 0);
            var right = resources.ElementAtOrDefault(1) > 0 ? resources[1] : resources.ElementAtOrDefault(0);
            Add("shoulder-right", right, materials.ElementAtOrDefault(1) > 0 ? materials[1] : materials.ElementAtOrDefault(0), 1);
        }
        else
            Add(model, resources.ElementAtOrDefault(0), materials.ElementAtOrDefault(0), -1);
    }

    private (string Path, DecodedTexture Image)? ItemImage(GameItems.Data data, int material, int race, int gender)
    {
        if (GameItems.PickTexture(data, material, race, gender) is not { } file)
            return null;
        var extracted = _session.Casc.ExtractFileData(file, data.Names.GetValueOrDefault(file) ?? $"item/{file}.blp");
        return extracted.CachePath is not null && BlpImage.Decode(extracted.CachePath).Image is { } image ? (extracted.CachePath, image) : null;
    }

    private async Task WearItemsAsync(IReadOnlyList<int> itemIds, string label, bool remember = true)
    {
        if (_mesh is null || _path is null)
        {
            ItemStatus = "Open the race body first, then put items on it.";
            return;
        }
        if (await ItemData() is not { } data)
            return;
        var (race, gender) = BodyRaceGender(data);
        ItemStatus = $"Putting on {label}.";
        var wanted = itemIds.Where(data.Items.ContainsKey).Select(id => data.Items[id]).ToList();
        var plan = await Task.Run(() =>
        {
            var plan = new WearPlan();
            foreach (var item in wanted)
                if (data.Displays.TryGetValue(item.DisplayId, out var display))
                    PlanItem(data, display, item.InventoryType, race, gender, plan, skinTextures: true);
            return plan;
        });
        Apply(plan);
        if (remember)
        {
            _wornItems.RemoveAll(id => wanted.Any(item => SlotsFor(data.Items.GetValueOrDefault(id)?.InventoryType ?? 0) == SlotsFor(item.InventoryType)));
            _wornItems.AddRange(wanted.Select(item => item.Id));
            SaveWorn();
        }
        var missing = itemIds.Count - wanted.Count;
        ItemStatus = $"Wearing {label}: {plan.Models.Count} models, {plan.Skin.Count} body textures, {plan.Geosets.Count} geoset changes."
            + (missing > 0 ? $" {missing} items are not in this client's tables (or their rows are encrypted)." : "")
            + (plan.Notes.Count > 0 ? " " + string.Join(" ", plan.Notes.Distinct().Take(3)) : "");
    }

    /// <summary>Puts a plan on the body, on the UI thread.</summary>
    private void Apply(WearPlan plan)
    {
        foreach (var (group, value) in plan.Geosets)
        {
            var id = (ushort)(group * 100 + 1 + value);
            if (_geosets.Any(row => row.Id == id))
                ShowGeosetVariant(group, id);
        }
        foreach (var (slot, layers) in plan.Skin)
            _skinLayers[slot] = layers;
        if (plan.Cape is not null)
            _capeTexture = plan.Cape;
        if (plan.NpcSkin is not null)
            _npcSkin = plan.NpcSkin;
        foreach (var (slotId, local, name, texture) in plan.Models)
        {
            if (texture is not null)
            {
                try
                {
                    File.Copy(texture, Path.ChangeExtension(local, ".blp"), overwrite: true);
                }
                catch (IOException)
                {
                }
            }
            _pieceTextures.Remove(local);
            if (ArmorSlot.All.FirstOrDefault(slot => slot.Id == slotId) is { } target)
            {
                WearModelOn(target, local, name);
                _itemSlots.Add(slotId);
                if (slotId == "shoulder-right")
                {
                    _wantTwoShoulders = true;
                    OnPropertyChanged(nameof(TwoShoulders));
                    OnPropertyChanged(nameof(OneShoulder));
                }
            }
        }
        ReloadLookTextures();
    }

    private void TakeOffItems()
    {
        ClearWorn();
        SaveWorn();
        ReloadLookTextures();
        ItemStatus = "Took off the worn items and NPC look. The body shows its own parts and skin again.";
    }

    /// <summary>Back to the bare body: item models off their slots, default parts, own skin.</summary>
    private void ClearWorn()
    {
        if (_armor is not null && !_armor.Blocked)
            foreach (var slot in _itemSlots)
                _armor.Commit(slot, _armor.Get(slot) with { ModelPath = null });
        var hair = _hairIndex;
        ResetLook();
        _hairIndex = hair;
        RefreshGeosets();
        RefreshLookChoices();
        RefreshSlotFields();
    }

    // ---------- NPC looks

    private async Task ListNpcLooksAsync()
    {
        if (_mesh is null || _path is null)
        {
            ItemStatus = "Open the race body first; the NPC looks listed are the ones made for its race and gender.";
            return;
        }
        if (await ItemData() is not { } data)
            return;
        var (race, gender) = BodyRaceGender(data);
        var looks = data.Npcs.Values.Where(npc => npc.Race == race && npc.Sex == gender && npc.BakeMaterial > 0).OrderBy(npc => npc.Id).ToList();
        ItemResults.Clear();
        foreach (var npc in looks)
            ItemResults.Add(new ItemRow($"NPC look {npc.Id} · {npc.Gear.Count} pieces of gear", 0, null, npc));
        SelectedItemRow = ItemResults.FirstOrDefault();
        ItemStatus = looks.Count == 0 ? "This client has no NPC looks for this race and gender." : $"{looks.Count} NPC looks for this race and gender. Pick one and press Wear: its baked skin and gear go on the body.";
    }

    private async Task WearNpcAsync(GameItems.NpcLook npc, bool remember = true)
    {
        if (await ItemData() is not { } data)
            return;
        var (race, gender) = BodyRaceGender(data);
        ItemStatus = $"Putting on NPC look {npc.Id}.";
        var plan = await Task.Run(() =>
        {
            var plan = new WearPlan { NpcSkin = ItemImage(data, npc.BakeMaterial, race, gender)?.Image };
            foreach (var (displayId, slot) in npc.Gear)
            {
                // NpcModelItemSlotDisplayInfo slots: head, shoulder, shirt, chest, belt, legs, feet, wrist, hands, tabard, cape.
                var inventory = slot switch { 0 => 1, 1 => 3, 2 => 4, 3 => 5, 4 => 6, 5 => 7, 6 => 8, 7 => 9, 8 => 10, 9 => 19, 10 => 16, _ => 0 };
                if (inventory > 0 && data.Displays.TryGetValue(displayId, out var display))
                    PlanItem(data, display, inventory, race, gender, plan, skinTextures: false); // the baked skin already has them
            }
            return plan;
        });
        ClearWorn(); // an NPC look is a whole outfit: start from the bare body
        Apply(plan);
        if (remember)
        {
            _wornNpc = npc.Id;
            SaveWorn();
        }
        ItemStatus = plan.NpcSkin is null
            ? $"NPC look {npc.Id}: its baked skin is not in the local archives; its {plan.Models.Count} gear models are on."
            : $"NPC look {npc.Id}: the baked skin (body, face and armor in one texture) and {plan.Models.Count} gear models are on.";
    }

    // ---------- imports

    private async Task ImportWowheadAsync(string link)
    {
        if (WowheadLook.Parse(link) is not { } look)
        {
            ItemStatus = "That is not a Wowhead dressing-room link. It looks like https://www.wowhead.com/classic/dressing-room#...";
            return;
        }
        await ImportItems(look.Items, look.Race, look.Gender, "the Wowhead look");
    }

    /// <summary>Reads a WoW Model Viewer .chr file (versions 1.0 and 2.0) and wears its items.</summary>
    public async Task ImportChrAsync(string path)
    {
        try
        {
            var root = XDocument.Load(path).Root;
            if (root is null || root.Name.LocalName != "SavedCharacter")
                throw new InvalidDataException("The file has no SavedCharacter element.");
            var model = root.Element("model")?.Element("file")?.Attribute("name")?.Value ?? "";
            var items = root.Element("equipment")?.Elements("item")
                .Select(item => int.TryParse(item.Element("id")?.Attribute("value")?.Value, out var id) ? id : 0)
                .Where(id => id > 0).ToList() ?? [];
            var lower = model.Replace('\\', '/').ToLowerInvariant();
            var gender = lower.Contains("/female/", StringComparison.Ordinal) ? 1 : lower.Contains("/male/", StringComparison.Ordinal) ? 0 : -1;
            await ImportItems(items, 0, gender, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or InvalidDataException or UnauthorizedAccessException)
        {
            ItemStatus = $"{Path.GetFileName(path)} could not be read as a WoW Model Viewer .chr file. {ex.Message}";
        }
    }

    private async Task ImportItems(IReadOnlyList<int> items, int race, int gender, string label)
    {
        if (items.Count == 0)
        {
            ItemStatus = $"{label} wears no items.";
            return;
        }
        await WearItemsAsync(items, label);
        if (_items is not null)
        {
            var (bodyRace, bodyGender) = BodyRaceGender(_items);
            if ((race > 0 && race != bodyRace) || (gender >= 0 && gender != bodyGender))
                ItemStatus += " The look was made for another race or gender; the items were fitted to this body.";
        }
    }

    // ---------- saved with the project

    private sealed class WornFile
    {
        public List<int> Items { get; set; } = [];
        public int Npc { get; set; }
    }

    private string? WornPath => _session.Projects.DirectoryPath is { } project ? Path.Combine(project, "Armor", "worn-items.json") : null;

    private void SaveWorn()
    {
        if (WornPath is not { } path)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new WornFile { Items = [.. _wornItems], Npc = _wornNpc }));
        }
        catch (IOException)
        {
        }
    }

    private async Task RestoreWornAsync()
    {
        if (WornPath is not { } path || !File.Exists(path))
            return;
        WornFile? worn;
        try
        {
            worn = JsonSerializer.Deserialize<WornFile>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return;
        }
        if (worn is null || (worn.Items.Count == 0 && worn.Npc == 0) || await ItemData() is not { } data)
            return;
        if (worn.Npc != 0 && data.Npcs.TryGetValue(worn.Npc, out var npc))
        {
            await WearNpcAsync(npc, remember: false);
            _wornNpc = npc.Id;
        }
        if (worn.Items.Count > 0)
        {
            await WearItemsAsync(worn.Items, "the saved items", remember: false);
            _wornItems.AddRange(worn.Items);
        }
    }
}

/// <summary>
/// Reads a Wowhead dressing-room link: race, gender and the item in each slot. A port of wow.export's wowhead.js (MIT),
/// which decodes the hash after "dressing-room#" with Wowhead's base-58 alphabet.
/// </summary>
public static class WowheadLook
{
    private const string Charset = "0zMcmVokRsaqbdrfwihuGINALpTjnyxtgevElBCDFHJKOPQSUWXYZ123456";

    public sealed record Look(int Race, int Gender, List<int> Items);

    public static Look? Parse(string link)
    {
        var at = link.IndexOf("dressing-room#", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;
        var hash = link[(at + "dressing-room#".Length)..].Trim();
        if (hash.Length < 2)
            return null;
        var version = Charset.IndexOf(hash[0]);
        var segments = System.Text.RegularExpressions.Regex.Replace(hash[1..], "9(.)", match =>
        {
            var count = Charset.IndexOf(match.Groups[1].Value[0]);
            return count < 0 ? match.Value : string.Concat(Enumerable.Repeat("08", count));
        }).Split('8');
        var race = Decode(segments.ElementAtOrDefault(0) ?? "");
        var combined = segments.ElementAtOrDefault(1) ?? "";
        var gender = combined.Length > 0 ? Math.Max(0, Charset.IndexOf(combined[0])) : 0;
        var items = new List<int>();
        if (version >= 15)
        {
            var start = -1;
            for (var i = 6; i < segments.Length; i++)
                if (segments[i].StartsWith('7'))
                {
                    start = i;
                    break;
                }
            if (start > 0)
            {
                var index = start;
                var slot = 1;
                while (index < segments.Length && slot <= 13)
                {
                    var segment = segments[index];
                    if (segment.StartsWith('7') && segment.Length >= 2)
                    {
                        var marker = Charset.IndexOf(segment[1]);
                        if (marker is >= 0 and <= 12)
                            slot = marker + 1;
                        segment = segment[2..];
                    }
                    if (segment.Length == 0)
                    {
                        index++;
                        continue;
                    }
                    var item = Decode(segment);
                    if (item > 0)
                        items.Add(item);
                    index++;
                    if (index < segments.Length && !segments[index].StartsWith('7'))
                        index++;
                    if (slot >= 12 && index < segments.Length && !segments[index].StartsWith('7'))
                        index++;
                    slot++;
                }
            }
        }
        else
        {
            foreach (var index in new[] { 31, 33, 35, 37, 38, 40, 42, 44 })
            {
                var segment = segments.ElementAtOrDefault(index) ?? "";
                var item = Decode(segment[Math.Max(0, segment.Length - 4)..]);
                if (item > 0)
                    items.Add(item);
            }
        }
        return new Look(race, gender, items);
    }

    public static int Decode(string text)
    {
        if (text.Length == 0)
            return 0;
        if (text.Length == 1)
            return Math.Max(0, Charset.IndexOf(text[0]));
        long result = 0;
        long scale = 1;
        for (var i = text.Length - 1; i >= 0; i--, scale *= 58)
        {
            var value = Charset.IndexOf(text[i]);
            if (value < 0 || scale > int.MaxValue)
                return 0;
            result += value * scale;
        }
        return result > int.MaxValue ? 0 : (int)result;
    }
}
