using System.Diagnostics;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

/// <summary>
/// Puts an exported 3.3.5 patch MPQ into the WoW client's Data folder under a name the client loads after the base
/// archives (patch-Z, or the next free letter). Does not add a playable race on the character screen by itself.
/// </summary>
public static class ClientInstall
{
    public const string MarkerName = "RaceForge.install.txt";
    public const string StepsName = "RaceForge-install.txt";

    public static string? DataFolder(string? wowClientPath)
    {
        if (string.IsNullOrWhiteSpace(wowClientPath))
            return null;
        var data = Path.Combine(wowClientPath, "Data");
        return Directory.Exists(data) ? data : null;
    }

    /// <summary>True when a Wow.exe (3.3.5) process is running and would lock files in Data.</summary>
    public static bool WowIsRunning() =>
        Process.GetProcessesByName("Wow").Length > 0 || Process.GetProcessesByName("WowClassic").Length > 0;

    /// <summary>
    /// The archive to write: reuse the one RaceForge last installed, else the last-loading free patch-letter
    /// (Z down to A, then 9 down to 4). Never replaces patch, patch-2, or patch-3.
    /// </summary>
    public static string ChooseArchiveName(string dataFolder)
    {
        var marker = Path.Combine(dataFolder, MarkerName);
        if (File.Exists(marker))
        {
            var remembered = File.ReadAllText(marker).Trim();
            if (remembered.Length > 0 && !IsProtected(remembered))
                return Path.GetFileName(remembered);
        }
        foreach (var name in CandidateNames())
        {
            if (!File.Exists(Path.Combine(dataFolder, name)))
                return name;
        }
        return "patch-Z.MPQ";
    }

    public static OperationResult CopyPatch(string sourceMpq, string wowClientPath)
    {
        if (string.IsNullOrWhiteSpace(sourceMpq) || !File.Exists(sourceMpq))
            return new OperationResult(false, "The race was not packed into an MPQ yet. Use Export to WoW 3.3.5 first.");
        var data = DataFolder(wowClientPath);
        if (data is null)
            return new OperationResult(false, "Set your WoW client folder in Settings (the folder with Wow.exe and a Data folder of .MPQ files). Nothing was copied.");
        if (WowIsRunning())
            return new OperationResult(false, "World of Warcraft is still running. Close it, then install again so the files in Data are not locked.");
        var name = ChooseArchiveName(data);
        var dest = Path.Combine(data, name);
        try
        {
            File.Copy(sourceMpq, dest, overwrite: true);
            File.WriteAllText(Path.Combine(data, MarkerName), name);
            File.WriteAllText(Path.Combine(data, StepsName), Steps(wowClientPath, dest));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationResult(false, $"The files could not be written to {dest}. {ex.Message} Close WoW and try again.");
        }
        return new OperationResult(true,
            $"The race models are in {dest}. The 3.3.5 client loads that archive after the game's own patches. "
            + "This does not add a new race on the character screen by itself: that still needs the server SQL (Export server SQL) and the race's DBC rows. "
            + $"What to do next is written in {Path.Combine(data, StepsName)}.");
    }

    private static IEnumerable<string> CandidateNames()
    {
        for (var letter = 'Z'; letter >= 'A'; letter--)
            yield return $"patch-{letter}.MPQ";
        for (var digit = 9; digit >= 4; digit--)
            yield return $"patch-{digit}.MPQ";
    }

    private static bool IsProtected(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        return stem is "patch" or "patch-2" or "patch-3" or "common" or "common-2" or "expansion" or "lichking"
            || stem.StartsWith("locale-", StringComparison.Ordinal) || stem.StartsWith("speech-", StringComparison.Ordinal);
    }

    private static string Steps(string wowClientPath, string archive) =>
        "RaceForge installed a race into this World of Warcraft folder.\r\n\r\n"
        + "Client folder: " + wowClientPath + "\r\n"
        + "Archive: " + archive + "\r\n\r\n"
        + "1. World of Warcraft must be closed while these files are copied (already done if this file is here).\r\n"
        + "2. Start the client. The model files are loaded from that archive.\r\n"
        + "3. A new playable race on the character screen also needs the race on the server: in RaceForge use Export server SQL and run that file on the world database, and the race's ChrRaces / display rows (Export client package) when those columns are filled.\r\n"
        + "4. Installing again from RaceForge overwrites this same archive (the name is stored in " + MarkerName + ").\r\n";
}
