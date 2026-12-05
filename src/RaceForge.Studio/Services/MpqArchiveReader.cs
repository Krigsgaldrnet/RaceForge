using System.Security.Cryptography;
using RaceForge.Studio.Models;
using War3Net.IO.Mpq;

namespace RaceForge.Studio.Services;

public static class MpqArchiveReader
{
    public const int MaxStored = 8000;

    public static (bool Ok, string Message, IReadOnlyList<(string Label, string Value)> Rows) Read(string path)
    {
        var listed = List(path);
        var rows = listed.Entries
            .Select(entry => ((string Label, string Value))(entry.Name, $"file {entry.FileSize} bytes, compressed {entry.CompressedSize} bytes"))
            .ToList();
        return (listed.Ok, listed.Message, rows);
    }

    public static (bool Ok, string Message, IReadOnlyList<MpqListedFile> Entries) List(string path)
    {
        try
        {
            using var archive = MpqArchive.Open(path, loadListFile: true);
            var entries = new List<MpqListedFile>();
            var total = 0;
            var named = 0;
            foreach (var entry in archive)
            {
                total++;
                if (string.IsNullOrEmpty(entry.FileName))
                    continue;
                named++;
                if (entries.Count >= MaxStored)
                    continue;
                entries.Add(new MpqListedFile(entry.FileName, entry.FileSize, entry.CompressedSize));
            }
            var message = $"Opened {Path.GetFileName(path)}. {total} entries, {named} named in the listfile.";
            if (named > entries.Count)
                message += $" The first {entries.Count} named files are kept.";
            return (true, message, entries);
        }
        catch (Exception ex)
        {
            return (false, $"{path}: {ex.Message} Nothing was listed.", []);
        }
    }

    public static (bool Ok, string Message, string? CachePath) Materialize(string archivePath, string entryName)
    {
        if (!SafeRelative(entryName, out var relative))
            return (false, $"{entryName} is not a name from the listfile. Nothing was extracted.", null);
        try
        {
            using var archive = MpqArchive.Open(archivePath, loadListFile: true);
            using var input = archive.OpenFile(entryName);
            var root = Path.Combine(AppPaths.MpqCache, Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(archivePath))))[..16]);
            var dest = Path.GetFullPath(Path.Combine(root, relative));
            var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                return (false, $"{entryName} does not stay inside the MPQ cache. Nothing was extracted.", null);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var output = File.Create(dest);
            input.CopyTo(output);
            return (true, $"Extracted {entryName} to {dest}.", dest);
        }
        catch (Exception ex)
        {
            return (false, $"{archivePath}: {entryName}: {ex.Message} Nothing was extracted.", null);
        }
    }

    private static bool SafeRelative(string name, out string relative)
    {
        relative = "";
        if (string.IsNullOrWhiteSpace(name))
            return false;
        var normalized = name.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized))
            return false;
        var parts = normalized.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(part => part == ".."))
            return false;
        relative = string.Join(Path.DirectorySeparatorChar, parts);
        return true;
    }
}
