using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class LocalAssetLibrary
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m2", ".mdx", ".obj", ".stl", ".skin", ".blp", ".anim", ".skel", ".bone", ".phys", ".wmo", ".mp3", ".ogg", ".wav"
    };

    private readonly LogService _log;
    private readonly DatabaseService _database;

    public LocalAssetLibrary(LogService log, DatabaseService database)
    {
        _log = log;
        _database = database;
    }

    public OperationResult Scan(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return new OperationResult(false, "The asset folder is not set. Choose it in Settings. This scan does not pick a WoW install on its own.");
        var root = Path.GetFullPath(directory.Trim());
        if (root.EndsWith(Path.DirectorySeparatorChar) && root.Length > Path.GetPathRoot(root)!.Length)
            root = root.TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(root))
            return new OperationResult(false, $"Asset folder not found: {root}");

        var files = new List<(string FullPath, string Extension, long ByteSize)>();
        var skipped = 0;
        var errors = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateFileSystemEntries(dir);
            }
            catch (Exception ex)
            {
                errors.Add($"{dir}: {ex.Message}");
                continue;
            }
            foreach (var entry in children)
            {
                if (Directory.Exists(entry))
                {
                    if (!new DirectoryInfo(entry).Attributes.HasFlag(FileAttributes.ReparsePoint))
                        pending.Push(entry);
                    continue;
                }
                if (!File.Exists(entry))
                    continue;
                var extension = Path.GetExtension(entry);
                if (!Extensions.Contains(extension))
                {
                    skipped++;
                    continue;
                }
                long size;
                try
                {
                    size = new FileInfo(entry).Length;
                }
                catch (Exception ex)
                {
                    errors.Add($"{entry}: {ex.Message}");
                    continue;
                }
                files.Add((Path.GetFullPath(entry), extension.TrimStart('.').ToLowerInvariant(), size));
            }
        }

        var applied = _database.ApplyLocalScan(root, files);
        var message = $"Indexed {applied.Indexed} file(s) in {root}. Skipped {skipped} unsupported file(s). {applied.Missing} previously indexed file(s) are missing.";
        if (errors.Count > 0)
            message += " " + string.Join(" ", errors.Take(3));
        _log.Info(message);
        return new OperationResult(true, message);
    }
}
