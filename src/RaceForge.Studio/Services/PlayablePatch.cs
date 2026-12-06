using System.Text;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed record PlayablePatchResult(bool Ok, string Message, string? SqlPath, int RaceId, int MaleDisplayId, int FemaleDisplayId);

/// <summary>
/// Adds a playable race to copies of the 3.3.5 client DBCs (cloned from Human or Orc) and writes world SQL that
/// copies that twin's create-info on the server. Does not invent ChrRaces columns in race.json.
/// </summary>
public static class PlayablePatch
{
    public const string SqlFileName = "raceforge-world.sql";

    public static PlayablePatchResult Apply(string projectDirectory, string? wowClientPath, string clientRoot, string modelMdx)
    {
        var race = ProjectRace.Open(projectDirectory);
        if (!race.IsLoaded)
            return new PlayablePatchResult(false, "No race is stored on this project (name and faction in Create playable race). The models were still packed.", null, 0, 0, 0);
        var name = race.Get("name").Trim();
        if (name.Length == 0 || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return new PlayablePatchResult(false, "Type a race name first. The models were still packed.", null, 0, 0, 0);
        var faction = race.Get("faction");
        var twin = TwinId(faction);
        var alliance = twin == 2 ? 1 : 0;
        if (string.IsNullOrWhiteSpace(wowClientPath) || !CascLocalService.HasMpqData(wowClientPath))
            return WriteSqlOnly(projectDirectory, race, name, twin, 900000 + (race.RaceId ?? 50) * 2);

        var chrBytes = ReadClientFile(wowClientPath, @"DBFilesClient\ChrRaces.dbc");
        var modelBytes = ReadClientFile(wowClientPath, @"DBFilesClient\CreatureModelData.dbc");
        var displayBytes = ReadClientFile(wowClientPath, @"DBFilesClient\CreatureDisplayInfo.dbc");
        var sectionBytes = ReadClientFile(wowClientPath, @"DBFilesClient\CharSections.dbc");
        if (chrBytes is null || modelBytes is null || displayBytes is null)
            return WriteSqlOnly(projectDirectory, race, name, twin, 900000 + (race.RaceId ?? 50) * 2);

        var chr = WdbcFile.TryRead(chrBytes, out var chrErr);
        var models = WdbcFile.TryRead(modelBytes, out var modelErr);
        var displays = WdbcFile.TryRead(displayBytes, out var displayErr);
        if (chr is null || chr.FieldCount != ChrRacesDbc.ColumnCount || models is null || displays is null)
            return new PlayablePatchResult(false, "The client's race tables could not be read (" + (chrErr + modelErr + displayErr) + "). The models were still packed.", null, 0, 0, 0);

        var twinRow = chr.IndexOfId(twin);
        if (twinRow < 0)
            return new PlayablePatchResult(false, $"The client has no race id {twin} to copy (Human for Alliance, Orc for Horde). The models were still packed.", null, 0, 0, 0);

        var raceId = race.RaceId is int stored and > 11 ? stored : Math.Max(chr.MaxId() + 1, 12);
        if (race.RaceId != raceId)
            race.ChangeRaceId(raceId);

        var maleDisplay = NextFree(displays, 900000 + raceId * 2);
        var femaleDisplay = NextFree(displays, maleDisplay + 1);
        var maleModel = NextFree(models, 40000 + raceId * 2);
        var femaleModel = NextFree(models, maleModel + 1);

        var twinMaleDisplay = chr.GetInt(twinRow, 4);
        var twinFemaleDisplay = chr.GetInt(twinRow, 5);
        AddModel(models, maleModel, twinMaleDisplay, displays, modelMdx);
        AddModel(models, femaleModel, twinFemaleDisplay, displays, modelMdx);
        AddDisplay(displays, maleDisplay, maleModel, twinMaleDisplay);
        AddDisplay(displays, femaleDisplay, femaleModel, twinFemaleDisplay);

        var dest = chr.IndexOfId(raceId);
        if (dest < 0)
            dest = chr.AddClonedRow(twinRow);
        else
        {
            chr.Records[dest] = (byte[])chr.Records[twinRow].Clone();
        }
        chr.SetInt(dest, 0, raceId);
        chr.SetInt(dest, 4, maleDisplay);
        chr.SetInt(dest, 5, femaleDisplay);
        chr.SetInt(dest, 13, alliance);
        for (var locale = 0; locale < 16; locale++)
        {
            chr.SetString(dest, 14 + locale, name);
            chr.SetString(dest, 31 + locale, name);
            chr.SetString(dest, 48 + locale, name);
        }

        if (sectionBytes is not null && WdbcFile.TryRead(sectionBytes, out _) is { } sections && sections.FieldCount >= 2)
        {
            var next = sections.MaxId() + 1;
            var copies = new List<int>();
            for (var i = 0; i < sections.Records.Count; i++)
            {
                if (sections.GetInt(i, 1) == twin)
                    copies.Add(i);
            }
            foreach (var source in copies)
            {
                var row = sections.AddClonedRow(source);
                sections.SetInt(row, 0, next++);
                sections.SetInt(row, 1, raceId);
            }
            WriteDbc(clientRoot, "CharSections.dbc", sections.Write());
        }

        WriteDbc(clientRoot, "ChrRaces.dbc", chr.Write());
        WriteDbc(clientRoot, "CreatureModelData.dbc", models.Write());
        WriteDbc(clientRoot, "CreatureDisplayInfo.dbc", displays.Write());
        var sqlPath = WriteSql(projectDirectory, raceId, twin, maleDisplay, femaleDisplay, name);
        return new PlayablePatchResult(true,
            $"Playable race {name} (id {raceId}) uses {FactionLabel(twin)} create-info. Character-screen rows are in the patch. Server SQL is {sqlPath}.",
            sqlPath, raceId, maleDisplay, femaleDisplay);
    }

    public static OperationResult CopySql(string? sqlPath, string? serverPath, int raceId)
    {
        if (string.IsNullOrWhiteSpace(sqlPath) || !File.Exists(sqlPath))
            return new OperationResult(false, "No server SQL was written. Set a race name and faction, then install again.");
        if (string.IsNullOrWhiteSpace(serverPath) || !Directory.Exists(serverPath))
            return new OperationResult(false, $"Client files are in. Server SQL is still in the project: {sqlPath}. Set the WoW server folder in Settings (the folder with worldserver.exe) to copy it next to the server, then run it on acore_world and restart the worldserver.");
        var custom = Path.Combine(serverPath, "data", "sql", "custom", "db_world");
        var destDir = Directory.Exists(custom) ? custom : serverPath;
        var dest = Path.Combine(destDir, $"raceforge_race_{raceId}.sql");
        try
        {
            File.Copy(sqlPath, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationResult(false, $"The SQL could not be copied to {dest}. {ex.Message} The file is still at {sqlPath}.");
        }
        return new OperationResult(true, $"Server SQL was copied to {dest}. Import it into acore_world (or let the server load data/sql/custom on the next start) and restart worldserver.");
    }

    private static PlayablePatchResult WriteSqlOnly(string project, ProjectRace race, string name, int twin, int display)
    {
        var raceId = race.RaceId is int stored and > 11 ? stored : 50;
        if (race.RaceId != raceId)
            race.ChangeRaceId(raceId);
        var sqlPath = WriteSql(project, raceId, twin, display, display + 1, name);
        return new PlayablePatchResult(true,
            $"Server SQL for {name} (id {raceId}) is {sqlPath}. The client's DBC files were not found in an MPQ Data folder, so the character screen was not updated.",
            sqlPath, raceId, display, display + 1);
    }

    private static void AddModel(WdbcFile models, int newId, int twinDisplayId, WdbcFile displays, string mdx)
    {
        var displayRow = displays.IndexOfId(twinDisplayId);
        var twinModelId = displayRow >= 0 && displays.FieldCount > 1 ? displays.GetInt(displayRow, 1) : 0;
        var twinModelRow = twinModelId != 0 ? models.IndexOfId(twinModelId) : -1;
        int row;
        if (twinModelRow >= 0)
            row = models.AddClonedRow(twinModelRow);
        else
        {
            row = models.Records.Count;
            models.Records.Add(new byte[models.RecordSize]);
        }
        models.SetInt(row, 0, newId);
        if (models.FieldCount > 2)
            models.SetString(row, 2, mdx);
    }

    private static void AddDisplay(WdbcFile displays, int newId, int modelId, int twinDisplayId)
    {
        var twinRow = displays.IndexOfId(twinDisplayId);
        int row;
        if (twinRow >= 0)
            row = displays.AddClonedRow(twinRow);
        else
        {
            row = displays.Records.Count;
            displays.Records.Add(new byte[displays.RecordSize]);
        }
        displays.SetInt(row, 0, newId);
        if (displays.FieldCount > 1)
            displays.SetInt(row, 1, modelId);
    }

    private static int NextFree(WdbcFile table, int start)
    {
        var id = start;
        while (table.IndexOfId(id) >= 0)
            id++;
        return id;
    }

    private static int TwinId(string faction) =>
        faction.Contains("Horde", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

    private static string FactionLabel(int twin) => twin == 2 ? "Orc (Horde)" : "Human (Alliance)";

    private static void WriteDbc(string clientRoot, string name, byte[] bytes)
    {
        var path = Path.Combine(clientRoot, "DBFilesClient", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static string WriteSql(string projectDirectory, int raceId, int twin, int maleDisplay, int femaleDisplay, string name)
    {
        var export = Path.Combine(projectDirectory, "Export");
        Directory.CreateDirectory(export);
        var path = Path.Combine(export, SqlFileName);
        var sql = new StringBuilder();
        sql.Append("-- RaceForge playable race: ").Append(name).Append(" (id ").Append(raceId).Append("), copied from race ").Append(twin).Append(" (Human=1, Orc=2).\r\n");
        sql.Append("-- Run on acore_world, then restart worldserver. Close WoW first.\r\n");
        sql.Append("USE acore_world;\r\nSTART TRANSACTION;\r\n");
        sql.Append("DELETE FROM `playercreateinfo` WHERE `race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `playercreateinfo` (`race`, `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation`)\r\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation` FROM `playercreateinfo` WHERE `race` = ").Append(twin).Append(";\r\n");
        sql.Append("DELETE FROM `playercreateinfo_item` WHERE `race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `playercreateinfo_item` (`race`, `class`, `itemid`, `amount`)\r\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `itemid`, `amount` FROM `playercreateinfo_item` WHERE `race` = ").Append(twin).Append(";\r\n");
        sql.Append("DELETE FROM `playercreateinfo_action` WHERE `race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `playercreateinfo_action` (`race`, `class`, `button`, `action`, `type`)\r\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `button`, `action`, `type` FROM `playercreateinfo_action` WHERE `race` = ").Append(twin).Append(";\r\n");
        sql.Append("DELETE FROM `playercreateinfo_spell` WHERE `race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `playercreateinfo_spell` (`race`, `class`, `Spell`)\r\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `Spell` FROM `playercreateinfo_spell` WHERE `race` = ").Append(twin).Append(";\r\n");
        sql.Append("DELETE FROM `player_race_stats` WHERE `Race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `player_race_stats` (`Race`, `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit`)\r\n");
        sql.Append("SELECT ").Append(raceId).Append(", `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit` FROM `player_race_stats` WHERE `Race` = ").Append(twin).Append(";\r\n");
        sql.Append("DELETE FROM `custom_race_display` WHERE `race` = ").Append(raceId).Append(";\r\n");
        sql.Append("INSERT INTO `custom_race_display` (`race`, `gender`, `idx`, `displayId`) VALUES (")
            .Append(raceId).Append(", 0, 0, ").Append(maleDisplay).Append("), (")
            .Append(raceId).Append(", 1, 0, ").Append(femaleDisplay).Append(");\r\n");
        sql.Append("COMMIT;\r\n");
        sql.Append("-- If custom_race_display is missing (stock AzerothCore without CoA), comment those two lines out.\r\n");
        File.WriteAllText(path, sql.ToString());
        return path;
    }

    /// <summary>The newest archive's copy of a named client file, same override order as the 3.3.5 client.</summary>
    public static byte[]? ReadClientFile(string installPath, string clientPath)
    {
        var name = clientPath.Replace('/', '\\');
        var hashed = new WowMpq.NameHash(name);
        foreach (var archive in CascLocalService.ArchiveOrder(installPath).AsEnumerable().Reverse())
        {
            var mpq = WowMpq.Open(archive, out _);
            if (mpq is null)
                continue;
            using (mpq)
            {
                var presence = mpq.Find(hashed);
                if (presence == WowMpq.Presence.DeletedHere)
                    return null;
                if (presence == WowMpq.Presence.Present)
                    return mpq.Read(name);
            }
        }
        return null;
    }
}
