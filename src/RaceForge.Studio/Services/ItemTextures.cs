using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

/// <summary>
/// The textures the game gives an item model (helms, shoulders, weapons, capes), read from the client's ItemDisplayInfo:
/// ModelResourcesID[2] (field 10) and ModelMaterialResourcesID[2] (field 11), joined through ModelFileData and
/// TextureFileData; and the skins of creature models, from CreatureDisplayInfo (ModelID, field 1, and the texture
/// variation file ids, last field) joined through CreatureModelData (file id, field 2).
/// Encrypted table sections are decrypted with the TACT key list (TactKeys) when it has their key, else skipped.
/// </summary>
public static class ItemTextures
{
    private static readonly object Gate = new();
    private static readonly object BuildGate = new(); // held while the tables are read, so readers on the UI thread never wait on Gate for seconds
    private static Dictionary<string, List<ModelName>>? _byModel;

    private static Task? _building;
    private static Dictionary<string, List<ModelName[]>> _creatureSkins = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised once the tables are read, so models opened before can pick up their textures.</summary>
    public static event Action? Ready;

    /// <summary>
    /// The skins the game gives a creature model, one entry per distinct CreatureDisplayInfo variation: the files for
    /// texture types 11, 12 and 13 (an id of 0 is unused). Empty while the tables are being read, or when no row names this model.
    /// </summary>
    public static IReadOnlyList<ModelName[]> CreatureSkins(StudioSession session, string modelPath)
    {
        For(session, modelPath);
        lock (Gate)
            return _creatureSkins.TryGetValue(Path.GetFileName(modelPath), out var list) ? list : [];
    }

    public static bool IsReady
    {
        get
        {
            lock (Gate)
                return _byModel is not null;
        }
    }

    /// <summary>
    /// The texture files for a model file name such as helm_leather_d_01_bem.m2, most used first.
    /// Empty while the tables are still being read in the background (a few seconds, once per run).
    /// </summary>
    public static IReadOnlyList<ModelName> For(StudioSession session, string modelPath)
    {
        Dictionary<string, List<ModelName>>? map;
        lock (Gate)
        {
            map = _byModel;
            if (map is null && (_building is null || _building.IsCompleted))
                _building = Task.Run(() =>
                {
                    Build(session);
                    if (IsReady)
                        Ready?.Invoke();
                });
        }
        return map is not null && map.TryGetValue(Path.GetFileName(modelPath), out var list) ? list : [];
    }

    /// <summary>Reads the tables now if needed. Call from a worker thread.</summary>
    public static IReadOnlyList<ModelName> ForNow(StudioSession session, string modelPath) =>
        Build(session).TryGetValue(Path.GetFileName(modelPath), out var list) ? list : [];

    private static Dictionary<string, List<ModelName>> Build(StudioSession session)
    {
        lock (BuildGate)
        {
            lock (Gate)
                if (_byModel is not null)
                    return _byModel;
            var map = new Dictionary<string, List<ModelName>>(StringComparer.OrdinalIgnoreCase);
            var listfile = WoWListfile.Find();
            if (listfile is null || !session.Casc.CanExtract)
                return map; // not kept, so a later call can try again once the client is open
            var display = Table(session, listfile, "itemdisplayinfo");
            var models = Table(session, listfile, "modelfiledata");
            var textures = Table(session, listfile, "texturefiledata");
            if (display is null || models is null || textures is null)
            {
                lock (Gate)
                    return _byModel = map;
            }

            var modelFiles = new Dictionary<uint, List<uint>>(); // ModelResourcesID -> model file ids
            foreach (var row in models)
                if (row.Length > 4 && uint.TryParse(row[1], out var file) && uint.TryParse(row[4], out var resource))
                    Add(modelFiles, resource, file);
            var textureFiles = new Dictionary<uint, List<uint>>(); // MaterialResourcesID -> texture file ids
            foreach (var row in textures)
                if (row.Length > 2 && uint.TryParse(row[0], out var file) && uint.TryParse(row[2], out var material))
                    Add(textureFiles, material, file);

            var uses = new Dictionary<uint, Dictionary<uint, int>>(); // model file id -> texture file id -> rows
            foreach (var row in display)
            {
                if (row.Length < 12)
                    continue;
                var resources = row[10].Split(',');
                var materials = row[11].Split(',');
                for (var i = 0; i < resources.Length && i < materials.Length; i++)
                {
                    if (!uint.TryParse(resources[i], out var resource) || resource == 0 || !modelFiles.TryGetValue(resource, out var files))
                        continue;
                    uint.TryParse(materials[i], out var material);
                    if (material == 0 && i > 0)
                        uint.TryParse(materials[0], out material);
                    if (!textureFiles.TryGetValue(material, out var texFiles))
                        continue;
                    foreach (var file in files)
                    {
                        if (!uses.TryGetValue(file, out var counts))
                            uses[file] = counts = [];
                        foreach (var tex in texFiles)
                            counts[tex] = counts.GetValueOrDefault(tex) + 1;
                    }
                }
            }

            var variations = new Dictionary<uint, List<uint[]>>();
            var creatures = Table(session, listfile, "creaturedisplayinfo");
            var creatureModels = Table(session, listfile, "creaturemodeldata", labels: true);
            if (creatures is not null && creatureModels is not null)
            {
                var modelFile = new Dictionary<uint, uint>();
                foreach (var row in creatureModels)
                    if (row.Length > 3 && uint.TryParse(row[0], out var id) && uint.TryParse(row[3], out var file))
                        modelFile[id] = file;
                foreach (var row in creatures)
                {
                    if (row.Length < 3 || !uint.TryParse(row[1], out var model) || !modelFile.TryGetValue(model, out var file))
                        continue;
                    if (!uses.TryGetValue(file, out var counts))
                        uses[file] = counts = [];
                    var variation = row[^1].Split(',').Select(part => uint.TryParse(part, out var tex) ? tex : 0).ToArray();
                    foreach (var tex in variation.Where(tex => tex != 0))
                        counts[tex] = counts.GetValueOrDefault(tex) + 1;
                    if (variation.Any(tex => tex != 0))
                    {
                        if (!variations.TryGetValue(file, out var list))
                            variations[file] = list = [];
                        if (!list.Any(known => known.SequenceEqual(variation)))
                            list.Add(variation);
                    }
                }
            }

            var wanted = uses.Keys.Concat(uses.Values.SelectMany(counts => counts.Keys)).ToHashSet();
            var names = new Dictionary<uint, string>();
            foreach (var line in File.ReadLines(listfile))
            {
                var split = line.IndexOf(';');
                if (split > 0 && uint.TryParse(line.AsSpan(0, split), out var id) && wanted.Contains(id))
                    names[id] = line[(split + 1)..];
            }
            foreach (var (model, counts) in uses)
            {
                var key = names.TryGetValue(model, out var path) ? Path.GetFileName(path) : null;
                if (key is null || map.ContainsKey(key))
                    continue;
                if (counts.Count == 0)
                    continue;
                map[key] = counts.OrderByDescending(pair => pair.Value)
                    .Select(pair => new ModelName(pair.Key, names.TryGetValue(pair.Key, out var tex) ? tex : $"item/{pair.Key}.blp"))
                    .ToList();
            }
            var skins = new Dictionary<string, List<ModelName[]>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (model, list) in variations)
            {
                if (!names.TryGetValue(model, out var modelPath))
                    continue;
                skins[Path.GetFileName(modelPath)] = list
                    .Select(variation => variation.Select(tex => new ModelName(tex, tex == 0 ? "" : names.GetValueOrDefault(tex) ?? $"creature/{tex}.blp")).ToArray())
                    .ToList();
            }
            lock (Gate)
            {
                _creatureSkins = skins;
                return _byModel = map;
            }
        }
    }

    private static void Add(Dictionary<uint, List<uint>> map, uint key, uint value)
    {
        if (!map.TryGetValue(key, out var list))
            map[key] = list = [];
        list.Add(value);
    }

    /// <summary>Rows as field values; with <paramref name="labels"/> the record id comes first.</summary>
    private static List<string[]>? Table(StudioSession session, string listfile, string name, bool labels = false) =>
        GameTables.Rows(session, name)?.Select(row => labels ? row : row[1..]).ToList();
}
