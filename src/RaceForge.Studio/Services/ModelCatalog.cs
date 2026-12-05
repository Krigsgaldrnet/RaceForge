using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

/// <summary>
/// Picks .m2 paths out of a CASC file list and returns one page for the model browser.
/// </summary>
public static class ModelCatalog
{
    public const int PageSize = 300;

    public static int LastSkip(int matched, int pageSize)
    {
        if (matched <= pageSize || pageSize <= 0)
            return 0;
        return (matched - 1) / pageSize * pageSize;
    }

    public static bool IsModel(string name) =>
        name.EndsWith(".m2", StringComparison.OrdinalIgnoreCase);

    public static string Folder(string name)
    {
        var slash = name.IndexOfAny(['/', '\\']);
        return slash <= 0 ? "(top)" : name[..slash];
    }

    public static IReadOnlyList<string> Folders(IReadOnlyList<CascFileEntry> models)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in models)
            set.Add(Folder(file.Name));
        var list = new List<string>(set.Count + 1) { "All" };
        list.AddRange(set);
        return list;
    }

    public const string KindAll = "All models";

    /// <summary>The type filter beside the model search. Matching is by game path, the way the client stores them.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [KindAll, "Races", "NPCs and creatures", "Mounts", "Armor", "Weapons", "World objects"];

    public static bool MatchesKind(string name, string kind)
    {
        var path = name.Replace('\\', '/');
        bool Under(string prefix) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        bool Mount() => Under("creature/") && path.Contains("mount", StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            "Races" => Under("character/"),
            "NPCs and creatures" => Under("creature/") && !Mount(),
            "Mounts" => Mount(),
            "Armor" => Under("item/objectcomponents/") && !Under("item/objectcomponents/weapon/") && !Under("item/objectcomponents/ammo/"),
            "Weapons" => Under("item/objectcomponents/weapon/"),
            "World objects" => Under("world/"),
            _ => true
        };
    }

    public readonly record struct ModelPage(IReadOnlyList<CascFileEntry> Files, int Matched);

    public static ModelPage Page(IReadOnlyList<CascFileEntry> models, string folder, string query, int skip = 0, string kind = KindAll, int pageSize = PageSize)
    {
        var page = new List<CascFileEntry>();
        var matched = 0;
        var needle = query.Trim();
        var allFolders = folder.Length == 0 || folder == "All";
        var start = Math.Max(0, skip);
        foreach (var file in models)
        {
            if (!allFolders && !string.Equals(Folder(file.Name), folder, StringComparison.OrdinalIgnoreCase))
                continue;
            if (needle.Length > 0 && !file.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                continue;
            if (kind != KindAll && !MatchesKind(file.Name, kind))
                continue;
            matched++;
            if (matched > start && page.Count < pageSize)
                page.Add(file);
        }
        return new ModelPage(page, matched);
    }
}
