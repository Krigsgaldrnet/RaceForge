using System.Text.RegularExpressions;

namespace RaceForge.Studio.Services;

/// <summary>
/// Finds the textures the game fills in from database rows (a race's skin and hair, a creature's skins)
/// by looking for .blp files in the model's own folder of the community listfile.
/// </summary>
public static class GameTextures
{
    private static readonly object Gate = new();
    private static Dictionary<string, List<ModelName>>? _byFolder;
    private static Task? _building;

    /// <summary>Raised once the folder index is built.</summary>
    public static event Action? Ready;

    public static bool IsReady
    {
        get
        {
            lock (Gate)
                return _byFolder is not null;
        }
    }

    /// <summary>Builds the index in the background once. Safe to call again.</summary>
    public static void Warm()
    {
        lock (Gate)
        {
            if (_byFolder is not null || _building is not null)
                return;
            _building = Task.Run(Build);
        }
    }

    /// <summary>Starts the index if needed and waits for it. Call from a worker thread.</summary>
    public static void WaitReady()
    {
        Warm();
        Task? building;
        lock (Gate)
            building = _building;
        building?.Wait();
    }

    private static void Build()
    {
        var index = new Dictionary<string, List<ModelName>>(StringComparer.OrdinalIgnoreCase);
        var listfile = WoWListfile.Find();
        if (listfile is not null)
        {
            try
            {
                foreach (var line in File.ReadLines(listfile))
                {
                    var split = line.IndexOf(';');
                    if (split <= 0 || !line.EndsWith(".blp", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var path = line[(split + 1)..].Trim().Replace('\\', '/');
                    if (!path.StartsWith("character/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("creature/", StringComparison.OrdinalIgnoreCase)
                        && !path.StartsWith("item/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("spells/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!uint.TryParse(line.AsSpan(0, split), out var id))
                        continue;
                    var folder = Folder(path);
                    if (!index.TryGetValue(folder, out var list))
                        index[folder] = list = [];
                    list.Add(new ModelName(id, path));
                }
            }
            catch (IOException)
            {
            }
        }
        lock (Gate)
        {
            _byFolder ??= index; // an MPQ client opened meanwhile keeps its own names
            _building = null;
        }
        Ready?.Invoke();
    }

    /// <summary>
    /// Uses an MPQ client's own .blp names (3.3.5a, Ascension, CoA) in place of the community listfile. They have no
    /// file data id (0): they are read by name.
    /// </summary>
    public static void UseClientNames(IEnumerable<string> blpPaths)
    {
        var index = new Dictionary<string, List<ModelName>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in blpPaths)
        {
            var path = name.Replace('\\', '/');
            var folder = Folder(path);
            if (!index.TryGetValue(folder, out var list))
                index[folder] = list = [];
            list.Add(new ModelName(0, path));
        }
        lock (Gate)
            _byFolder = index;
        Ready?.Invoke();
    }

    /// <summary>Drops the index, so the next Warm builds it from the community listfile again (after an MPQ client is closed).</summary>
    public static void Forget()
    {
        lock (Gate)
            _byFolder = null;
    }

    private static string Folder(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path[..slash];
    }

    /// <summary>The game path of a model extracted into the CASC cache, or null for a file from elsewhere.</summary>
    public static string? GamePath(string localPath)
    {
        var cache = Path.GetFullPath(AppPaths.CascCache);
        var full = Path.GetFullPath(localPath);
        if (full.StartsWith(cache + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Path.GetRelativePath(cache, full).Replace('\\', '/').ToLowerInvariant();
        // An MPQ client's cache keeps one folder per client: mpq-cache/<client>/creature/lion/lion.m2.
        var mpq = Path.GetFullPath(AppPaths.MpqCache);
        if (full.StartsWith(mpq + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            var inClient = Path.GetRelativePath(mpq, full).Replace('\\', '/');
            var slash = inClient.IndexOf('/');
            if (slash > 0)
                return inClient[(slash + 1)..].ToLowerInvariant();
        }
        return RaceBodyPath(Path.GetFileName(full));
    }

    /// <summary>
    /// A race body copied out of the game keeps its name, such as humanmale_hd.m2, so its game folder
    /// is character/human/male. Null when the name is not race plus male or female.
    /// </summary>
    public static string? RaceBodyPath(string fileName)
    {
        var name = fileName.ToLowerInvariant();
        var match = Regex.Match(Path.GetFileNameWithoutExtension(name), "^([a-z]+?)(female|male)(_hd|_sdr)*$");
        return match.Success ? $"character/{match.Groups[1].Value}/{match.Groups[2].Value}/{name}" : null;
    }

    /// <summary>
    /// Candidate files for one texture type of the model at <paramref name="gamePath"/>, best first.
    /// Type 1 is the body skin, 6 the hair, 11 to 13 a creature's skins. Other types return none.
    /// </summary>
    public static IReadOnlyList<ModelName> Choices(string gamePath, uint type)
    {
        List<ModelName>? files;
        lock (Gate)
        {
            if (_byFolder is null)
                return [];
            files = _byFolder.GetValueOrDefault(Folder(gamePath)) ?? [];
        }
        var picked = Pick(files, gamePath, type);
        // Classic hair colors sit one folder up, beside the gender folders: character/human/hair00_00.blp.
        if (type == 6 && picked.Count <= 1)
        {
            List<ModelName>? race;
            lock (Gate)
                race = _byFolder.GetValueOrDefault(Folder(Folder(gamePath)));
            var up = race is null ? [] : race.Where(file => Regex.IsMatch(Path.GetFileName(file.Path), @"^hair\d+_\d+\.blp$", RegexOptions.IgnoreCase))
                .OrderBy(file => file.Path.Length).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (up.Count > 1)
                return up;
        }
        return picked;
    }

    /// <summary>The choice rules alone, so they can be checked without a listfile.</summary>
    public static IReadOnlyList<ModelName> Pick(IReadOnlyList<ModelName> files, string gamePath, uint type)
    {
        var name = Path.GetFileNameWithoutExtension(gamePath).ToLowerInvariant();
        var hd = name.Contains("_hd");
        var stem = Regex.Replace(name, "(_hd|_sdr)+$", "");
        // Shorter names first inside each group, so color_2 comes before color_10; groups keep their order.
        IEnumerable<ModelName> Named(string pattern) =>
            files.Where(file => Regex.IsMatch(Path.GetFileName(file.Path), pattern, RegexOptions.IgnoreCase))
                .OrderBy(file => file.Path.Length).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase);
        IEnumerable<ModelName> found = type switch
        {
            1 => hd
                ? Named($@"^{Regex.Escape(stem)}_hd_skin_color_\d+\.blp$").Concat(Named($@"^{Regex.Escape(stem)}skin\d+_\d+_hd\.blp$"))
                : Named($@"^{Regex.Escape(stem)}skin\d+_\d+\.blp$"),
            6 => hd
                ? Named($@"^{Regex.Escape(stem)}_hd_hair_color_\d+\.blp$").Concat(Named(@"^hair\d+_\d+_hd\.blp$"))
                : Named(@"^hair\d+_\d+\.blp$"),
            // Reflection and environment maps share creature folders but are never a skin.
            11 or 12 or 13 => files.Where(file => !Regex.IsMatch(Path.GetFileName(file.Path), "reflect|envmap|_env|_spec|_glow|_emissive", RegexOptions.IgnoreCase)),
            _ => []
        };
        var list = found.Distinct().ToList();
        // A legacy body and an HD body share a folder: when one kind has no files, use the other.
        if (list.Count == 0 && type == 1)
            list = Named($@"^{Regex.Escape(stem)}(_hd_skin_color_\d+|skin\d+_\d+(_hd)?)\.blp$").ToList();
        if (list.Count == 0 && type == 6)
            list = Named(@"^hair\d+_\d+(_hd)?\.blp$").ToList();
        if (list.Count == 0 && type == 6)
            list = Named(@"hair").ToList();
        return type is 11 or 12 or 13
            ? list.OrderBy(file => Path.GetFileName(file.Path).StartsWith(stem, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(file => file.Path.Length).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToList()
            : list;
    }

    /// <summary>
    /// Textures that share the model's name in its folder, best first, for item and spell models whose texture is picked by an item table.
    /// helm_plate_d_01_hum.m2 finds helm_plate_d_01_*.blp. A creature or character folder belongs to one model, so its other textures follow.
    /// </summary>
    public static List<ModelName> NamedLike(string gamePath)
    {
        List<ModelName>? files;
        var game = gamePath.ToLowerInvariant();
        lock (Gate)
        {
            if (_byFolder is null || !_byFolder.TryGetValue(Folder(game), out files))
                return [];
        }
        var found = new List<ModelName>();
        var name = Path.GetFileNameWithoutExtension(game);
        // lshoulder_x.m2 and rshoulder_x.m2 share shoulder_x.blp.
        var stems = name.StartsWith("lshoulder", StringComparison.Ordinal) || name.StartsWith("rshoulder", StringComparison.Ordinal) ? new[] { name, name[1..] } : [name];
        foreach (var start in stems)
        {
            var stem = start;
            while (stem.Length > 0)
            {
                found.AddRange(files.Where(file => Path.GetFileName(file.Path).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(file => file.Path.Length));
                var cut = stem.LastIndexOf('_');
                // Keep at least two words, so helm_plate never falls back to any helm.
                if (cut <= 0 || stem.IndexOf('_') == cut)
                    break;
                stem = stem[..cut];
            }
        }
        if (game.StartsWith("creature/", StringComparison.Ordinal) || game.StartsWith("character/", StringComparison.Ordinal))
            found.AddRange(files.OrderBy(file => file.Path.Length));
        return found.Distinct().ToList();
    }

    /// <summary>Every indexed texture whose path starts with <paramref name="prefix"/>.</summary>
    public static List<ModelName> Under(string prefix)
    {
        lock (Gate)
            return _byFolder is null ? [] : _byFolder.Where(pair => pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).SelectMany(pair => pair.Value).ToList();
    }

    /// <summary>A short label for a texture choice.</summary>
    public static string Label(ModelName file) => Path.GetFileNameWithoutExtension(file.Path);
}
