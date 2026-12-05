namespace RaceForge.Studio.Services;

/// <summary>
/// Items, item sets, item displays and NPC looks from the client's tables, joined the way the game does:
/// Item and ItemSparse (name, inventory type) → ItemModifiedAppearance → ItemAppearance → ItemDisplayInfo
/// (models, model textures, geoset groups) and ItemDisplayInfoMaterialRes (body texture per region);
/// ModelFileData and TextureFileData turn resource ids into files, and ComponentModelFileData /
/// ComponentTextureFileData pick the one for a race and gender. NPC looks are CreatureDisplayInfoExtra rows
/// (a baked skin) with their NpcModelItemSlotDisplayInfo gear. The joins follow wow.export (MIT).
/// </summary>
public static class GameItems
{
    public sealed record Item(int Id, string Name, int InventoryType, int DisplayId);
    public sealed record ItemSet(int Id, string Name, int[] Items);
    public sealed record Display(int Id, int[] ModelResources, int[] MaterialResources, int[] GeosetGroups, List<(int Section, int Material)> Components);
    public sealed record NpcLook(int Id, int Race, int Sex, int BakeMaterial, List<(int Display, int Slot)> Gear);
    public sealed record ModelFile(uint File, int Gender, int Race, int Position);

    public sealed class Data
    {
        public Dictionary<int, Item> Items { get; } = [];
        public List<ItemSet> Sets { get; } = [];
        public Dictionary<int, Display> Displays { get; } = [];
        public Dictionary<int, List<ModelFile>> ModelFiles { get; } = [];
        public Dictionary<int, List<uint>> TextureFiles { get; } = [];
        public Dictionary<uint, (int Race, int Gender)> TextureOwners { get; } = [];
        public Dictionary<int, NpcLook> Npcs { get; } = [];
        public Dictionary<string, int> Races { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<uint, string> Names { get; set; } = [];
    }

    private static readonly object Gate = new();
    private static Data? _data;

    /// <summary>The joined tables, read once (a few seconds). Null when the client is not open. Call from a worker thread.</summary>
    public static Data? Load(StudioSession session)
    {
        lock (Gate)
        {
            if (_data is not null)
                return _data;
            var ready = ModelFiles_EnsureCasc(session);
            if (!ready)
                return null;
            var sparse = GameTables.Rows(session, "itemsparse");
            var items = GameTables.Rows(session, "item");
            var modified = GameTables.Rows(session, "itemmodifiedappearance");
            var appearances = GameTables.Rows(session, "itemappearance");
            var displays = GameTables.Rows(session, "itemdisplayinfo");
            var materials = GameTables.Rows(session, "itemdisplayinfomaterialres");
            var models = GameTables.Rows(session, "modelfiledata");
            var textures = GameTables.Rows(session, "texturefiledata");
            if (sparse is null || items is null || modified is null || appearances is null || displays is null || materials is null || models is null || textures is null)
                return null;
            var data = new Data();

            var names = new Dictionary<int, string>();
            foreach (var row in sparse)
                if (row.Length > 5 && int.TryParse(row[0], out var id) && row[5].Length > 0)
                    names[id] = row[5];
            var displayOfAppearance = new Dictionary<int, int>();
            foreach (var row in appearances)
                displayOfAppearance[GameTables.Int(row, 0)] = GameTables.Int(row, 2);
            var appearanceOfItem = new Dictionary<int, (int Order, int Appearance)>();
            foreach (var row in modified)
            {
                var item = GameTables.Int(row, 2);
                var order = GameTables.Int(row, 5);
                if (!appearanceOfItem.TryGetValue(item, out var known) || order < known.Order)
                    appearanceOfItem[item] = (order, GameTables.Int(row, 4));
            }
            foreach (var row in items)
            {
                var id = GameTables.Int(row, 0);
                // The Classic client holds only some names (the server sends the rest); an unnamed item is listed by id.
                var name = names.GetValueOrDefault(id) ?? $"Item {id}";
                if (name.EndsWith("DEPRECATED", StringComparison.Ordinal))
                    continue;
                var display = appearanceOfItem.TryGetValue(id, out var appearance) ? displayOfAppearance.GetValueOrDefault(appearance.Appearance) : 0;
                data.Items[id] = new Item(id, name, GameTables.Int(row, 4), display);
            }

            foreach (var row in displays)
            {
                var id = GameTables.Int(row, 0);
                data.Displays.TryAdd(id, new Display(id, GameTables.Ints(row, 11), GameTables.Ints(row, 12), GameTables.Ints(row, 14), []));
            }
            foreach (var row in materials)
                if (data.Displays.TryGetValue(GameTables.Int(row, 3), out var display))
                    display.Components.Add((GameTables.Int(row, 1), GameTables.Int(row, 2)));

            var owners = new Dictionary<uint, (int Gender, int Race, int Position)>();
            foreach (var row in GameTables.Rows(session, "componentmodelfiledata") ?? [])
                owners[(uint)GameTables.Int(row, 0)] = (GameTables.Int(row, 1), GameTables.Int(row, 3), GameTables.Int(row, 4));
            foreach (var row in models)
            {
                var file = (uint)GameTables.Int(row, 2);
                var resource = GameTables.Int(row, 5);
                if (resource == 0)
                    continue;
                var owner = owners.TryGetValue(file, out var found) ? found : (Gender: 2, Race: 0, Position: -1);
                if (!data.ModelFiles.TryGetValue(resource, out var list))
                    data.ModelFiles[resource] = list = [];
                list.Add(new ModelFile(file, owner.Gender, owner.Race, owner.Position));
            }
            foreach (var row in textures)
            {
                var material = GameTables.Int(row, 3);
                if (material == 0)
                    continue;
                if (!data.TextureFiles.TryGetValue(material, out var list))
                    data.TextureFiles[material] = list = [];
                list.Add((uint)GameTables.Int(row, 1));
            }
            foreach (var row in GameTables.Rows(session, "componenttexturefiledata") ?? [])
                data.TextureOwners[(uint)GameTables.Int(row, 0)] = (GameTables.Int(row, 1), GameTables.Int(row, 2));

            foreach (var row in GameTables.Rows(session, "itemset") ?? [])
            {
                var members = GameTables.Ints(row, 5).Where(item => item > 0 && data.Items.ContainsKey(item)).ToArray();
                if (members.Length == 0)
                    continue;
                data.Sets.Add(new ItemSet(GameTables.Int(row, 0), row[1], members));
                foreach (var member in members)
                    if (data.Items[member].Name.StartsWith("Item ", StringComparison.Ordinal))
                        data.Items[member] = data.Items[member] with { Name = $"{row[1]} (item {member})" };
            }

            foreach (var row in GameTables.Rows(session, "creaturedisplayinfoextra") ?? [])
            {
                var id = GameTables.Int(row, 0);
                data.Npcs[id] = new NpcLook(id, GameTables.Int(row, 2), GameTables.Int(row, 3), GameTables.Int(row, 6), []);
            }
            foreach (var row in GameTables.Rows(session, "npcmodelitemslotdisplayinfo") ?? [])
                if (data.Npcs.TryGetValue(GameTables.Int(row, 3), out var npc))
                    npc.Gear.Add((GameTables.Int(row, 1), GameTables.Int(row, 2)));

            foreach (var row in GameTables.Rows(session, "chrraces") ?? [])
                if (row.Length > 2 && row[2].Length > 0) // ClientFileString: the character/<race> folder name, such as Scourge
                    data.Races.TryAdd(row[2], GameTables.Int(row, 0));

            // Names for the files a display or a baked skin can use.
            var wanted = new HashSet<uint>();
            foreach (var display in data.Displays.Values)
            {
                foreach (var resource in display.ModelResources)
                    foreach (var file in data.ModelFiles.GetValueOrDefault(resource) ?? [])
                        wanted.Add(file.File);
                foreach (var material in display.MaterialResources.Concat(display.Components.Select(part => part.Material)))
                    foreach (var file in data.TextureFiles.GetValueOrDefault(material) ?? [])
                        wanted.Add(file);
            }
            foreach (var npc in data.Npcs.Values)
                foreach (var file in data.TextureFiles.GetValueOrDefault(npc.BakeMaterial) ?? [])
                    wanted.Add(file);
            data.Names = GameTables.Names(wanted);
            return _data = data;
        }
    }

    private static bool ModelFiles_EnsureCasc(StudioSession session) => RaceForge.Studio.Services.ModelFiles.EnsureCasc(session).Ok;

    /// <summary>Items whose name holds every word of <paramref name="query"/>, with a display; at most <paramref name="limit"/>.</summary>
    public static List<Item> Search(Data data, string query, int limit = 400)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return data.Items.Values
            .Where(item => item.DisplayId != 0 && (words.All(word => item.Name.Contains(word, StringComparison.OrdinalIgnoreCase)) || query.Trim() == item.Id.ToString()))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// The model file of a resource for a race and gender (0 male, 1 female) at a position (shoulders: 0 left, 1 right):
    /// an exact match first, then any race of that gender, then any file.
    /// </summary>
    public static uint? PickModel(Data data, int resource, int race, int gender, int position = -1)
    {
        if (!data.ModelFiles.TryGetValue(resource, out var files) || files.Count == 0)
            return null;
        var placed = position < 0 ? files : files.Where(file => file.Position == position || file.Position < 0).DefaultIfEmpty(files[0]).ToList();
        return (placed.FirstOrDefault(file => file.Race == race && file.Gender == gender)
            ?? placed.FirstOrDefault(file => file.Race == race && file.Gender is 2 or 3)
            ?? placed.FirstOrDefault(file => file.Gender == gender && file.Race == 0)
            ?? placed.FirstOrDefault(file => file.Gender == gender)
            ?? placed[0]).File;
    }

    /// <summary>The texture file of a material for a gender (0 male, 1 female): one made for it, else a unisex one, else any.</summary>
    public static uint? PickTexture(Data data, int material, int race, int gender)
    {
        if (!data.TextureFiles.TryGetValue(material, out var files) || files.Count == 0)
            return null;
        int Rank(uint file)
        {
            // Body region textures say their gender in the name: _m, _f or _u (both).
            if (data.Names.TryGetValue(file, out var name))
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                if (stem.EndsWith(gender == 1 ? "_f" : "_m", StringComparison.OrdinalIgnoreCase))
                    return 0;
                if (stem.EndsWith("_u", StringComparison.OrdinalIgnoreCase))
                    return 1;
                if (stem.EndsWith(gender == 1 ? "_m" : "_f", StringComparison.OrdinalIgnoreCase))
                    return 4;
            }
            if (!data.TextureOwners.TryGetValue(file, out var owner))
                return 2;
            if (owner.Gender == gender && (owner.Race == race || owner.Race == 0))
                return 0;
            return owner.Gender > 1 ? 1 : 3;
        }
        return files.OrderBy(Rank).First();
    }
}
