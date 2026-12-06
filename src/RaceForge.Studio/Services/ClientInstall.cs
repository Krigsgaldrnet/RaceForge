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

    /// <summary>
    /// The folder that actually holds Data\*.MPQ. A ChromieCraft-style wrapper (one nested install) is accepted.
    /// </summary>
    public static string? ResolveClientPath(string? wowClientPath)
    {
        if (CascLocalService.HasMpqData(wowClientPath))
            return wowClientPath;
        if (string.IsNullOrWhiteSpace(wowClientPath) || !Directory.Exists(wowClientPath))
            return wowClientPath;
        try
        {
            var hits = Directory.GetDirectories(wowClientPath).Where(CascLocalService.HasMpqData).Take(2).ToArray();
            return hits.Length == 1 ? hits[0] : wowClientPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return wowClientPath;
        }
    }

    /// <summary>
    /// The 3.3.5 client Install writes into. Separate from the model-source folder (retail or any client).
    /// When export is unset, an MPQ source folder is used so older Settings still install.
    /// </summary>
    public static string? ExportClientFolder(AppSettings settings)
    {
        var export = ResolveClientPath(settings.WowExportClientPath);
        if (CascLocalService.HasMpqData(export))
            return export;
        if (!string.IsNullOrWhiteSpace(settings.WowExportClientPath))
            return export;
        var source = ResolveClientPath(settings.WowClientPath);
        return CascLocalService.HasMpqData(source) ? source : export;
    }

    public static string? DataFolder(string? wowClientPath)
    {
        var resolved = ResolveClientPath(wowClientPath);
        if (string.IsNullOrWhiteSpace(resolved))
            return null;
        var data = Path.Combine(resolved, "Data");
        return Directory.Exists(data) ? data : null;
    }

    public static string ExplainMissingExport(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.WowExportClientPath)
            && CascLocalService.HasBuildInfo(settings.WowClientPath))
            return "Set Export races into this 3.3.5 client in Settings (Wow.exe and Data with .MPQ files). Models can still come from retail. Nothing was copied.";
        return ExplainMissingClient(ExportClientFolder(settings) ?? settings.WowExportClientPath ?? settings.WowClientPath);
    }

    /// <summary>Why Settings' client folder cannot receive a patch. Always names the path.</summary>
    public static string ExplainMissingClient(string? wowClientPath)
    {
        if (string.IsNullOrWhiteSpace(wowClientPath))
            return "Set the WoW client folder in Settings: the folder with Wow.exe (or Ascension.exe) and a Data folder of .MPQ files. Local asset folder and default project directory can stay empty. Nothing was copied.";
        if (!Directory.Exists(wowClientPath))
            return $"The client folder in Settings does not exist ({wowClientPath}). Nothing was copied.";
        string? nested = null;
        try
        {
            nested = Directory.GetDirectories(wowClientPath).FirstOrDefault(CascLocalService.HasMpqData);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{wowClientPath} could not be read: {ex.Message} Nothing was copied.";
        }
        if (nested is not null && !CascLocalService.HasMpqData(wowClientPath))
            return $"Settings points at {wowClientPath}, which has no Data\\*.MPQ. The install with Wow.exe is {nested}. Set that inner folder as the WoW client. Nothing was copied.";
        if (!Directory.Exists(Path.Combine(wowClientPath, "Data")))
            return $"{wowClientPath} has no Data folder. Pick the folder that contains Wow.exe and Data (for ChromieCraft that is often one folder deeper). Nothing was copied.";
        if (!CascLocalService.HasMpqData(wowClientPath))
            return $"{wowClientPath}\\Data has no .MPQ archives. Pick a 3.3.5 client Data folder. Nothing was copied.";
        return $"Set the WoW client folder in Settings ({wowClientPath}). Nothing was copied.";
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
            $"The race is in {dest} (models and character-screen DBC rows when the export found them). "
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
        + "3. This adds a new race. Human and Orc are not replaced.\r\n"
        + "4. " + PlayablePatch.Disclaimer + "\r\n"
        + "5. RaceForge also copies raceforge_race_<id>.sql next to worldserver (or data\\sql\\custom\\db_world) when the server folder is set in Settings. Import it if the core does not load that folder, then restart worldserver. Comment out custom_race_display if that table does not exist.\r\n"
        + "6. Installing again from RaceForge overwrites this same archive (the name is stored in " + MarkerName + ").\r\n";
}
