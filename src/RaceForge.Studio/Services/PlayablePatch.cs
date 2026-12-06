using System.Text;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed record PlayablePatchResult(bool Ok, string Message, string? SqlPath, int RaceId, int MaleDisplayId, int FemaleDisplayId);

/// <summary>
/// Makes the exported body show on the character screen of any 3.3.5 client by pointing Human (Alliance) or Orc
/// (Horde) at new display rows. Stock servers need no SQL. Extra-race SQL is written commented for cores that
/// already allow ids above 11.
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
        var twin = TwinId(race.Get("faction"));
        var sqlPath = WriteSql(projectDirectory, race.RaceId is int extra and > 11 ? extra : 12, twin, 0, 0, name);

        if (string.IsNullOrWhiteSpace(wowClientPath) || !CascLocalService.HasMpqData(wowClientPath))
            return new PlayablePatchResult(true,
                $"{name} is packed as a model. Set Settings to a 3.3.5 client (Wow.exe and Data\\*.MPQ) so Install can make {FactionLabel(twin)} use that body on the character screen. No server SQL is required for that.",
                sqlPath, twin, 0, 0);

        var chrBytes = ReadClientFile(wowClientPath, @"DBFilesClient\ChrRaces.dbc");
        var modelBytes = ReadClientFile(wowClientPath, @"DBFilesClient\CreatureModelData.dbc");
        var displayBytes = ReadClientFile(wowClientPath, @"DBFilesClient\CreatureDisplayInfo.dbc");
        if (chrBytes is null || modelBytes is null || displayBytes is null)
            return new PlayablePatchResult(true,
                $"{name} is packed as a model. This client's Data folder has no ChrRaces/CreatureDisplayInfo tables to patch, so {FactionLabel(twin)} was not changed.",
                sqlPath, twin, 0, 0);

        var chr = WdbcFile.TryRead(chrBytes, out var chrErr);
        var models = WdbcFile.TryRead(modelBytes, out var modelErr);
        var displays = WdbcFile.TryRead(displayBytes, out var displayErr);
        if (chr is null || chr.FieldCount != ChrRacesDbc.ColumnCount || models is null || displays is null)
            return new PlayablePatchResult(false, "The client's race tables could not be read (" + (chrErr + modelErr + displayErr) + "). The models were still packed.", sqlPath, twin, 0, 0);

        if (!RetargetTwin(chr, models, displays, twin, modelMdx, out var maleDisplay, out var femaleDisplay, out var error))
            return new PlayablePatchResult(false, error, sqlPath, twin, 0, 0);

        WriteDbc(clientRoot, "ChrRaces.dbc", chr.Write());
        WriteDbc(clientRoot, "CreatureModelData.dbc", models.Write());
        WriteDbc(clientRoot, "CreatureDisplayInfo.dbc", displays.Write());
        return new PlayablePatchResult(true,
            $"{name} is installed as {FactionLabel(twin)} on this 3.3.5 client (any private server: the server is not changed). Log in as that race. Optional extra-race SQL (only if your core already allows more than 11 races) is {sqlPath}.",
            sqlPath, twin, maleDisplay, femaleDisplay);
    }

    /// <summary>
    /// Points Human or Orc character-create displays at new model rows with <paramref name="modelMdx"/>.
    /// Does not add a 12th race (stock cores reject that). NPC humans/orcs keep their other display ids.
    /// </summary>
    public static bool RetargetTwin(WdbcFile chr, WdbcFile models, WdbcFile displays, int twin, string modelMdx,
        out int maleDisplay, out int femaleDisplay, out string error)
    {
        maleDisplay = femaleDisplay = 0;
        error = "";
        var twinRow = chr.IndexOfId(twin);
        if (twinRow < 0)
        {
            error = $"The client has no race id {twin} (Human=1, Orc=2).";
            return false;
        }
        var twinMaleDisplay = chr.GetInt(twinRow, 4);
        var twinFemaleDisplay = chr.GetInt(twinRow, 5);
        maleDisplay = NextFree(displays, 900000 + twin * 2);
        femaleDisplay = NextFree(displays, maleDisplay + 1);
        var maleModel = NextFree(models, 40000 + twin * 2);
        var femaleModel = NextFree(models, maleModel + 1);
        AddModel(models, maleModel, twinMaleDisplay, displays, modelMdx);
        AddModel(models, femaleModel, twinFemaleDisplay, displays, modelMdx);
        AddDisplay(displays, maleDisplay, maleModel, twinMaleDisplay);
        AddDisplay(displays, femaleDisplay, femaleModel, twinFemaleDisplay);
        chr.SetInt(twinRow, 4, maleDisplay);
        chr.SetInt(twinRow, 5, femaleDisplay);
        return true;
    }

    public static OperationResult CopySql(string? sqlPath, string? serverPath, int raceId)
    {
        if (string.IsNullOrWhiteSpace(sqlPath) || !File.Exists(sqlPath))
            return new OperationResult(true, "No extra SQL file (appearance does not need the server).");
        if (string.IsNullOrWhiteSpace(serverPath) || !Directory.Exists(serverPath))
            return new OperationResult(true, $"Appearance does not need server SQL. An optional extra-race script (commented; only for cores that already allow more than 11 races) is at {sqlPath}.");
        var destDir = Directory.Exists(Path.Combine(serverPath, "data", "sql", "custom", "db_world"))
            ? Path.Combine(serverPath, "data", "sql", "custom", "db_world")
            : serverPath;
        var dest = Path.Combine(destDir, "raceforge-optional-extra-race.sql");
        try
        {
            File.Copy(sqlPath, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationResult(true, $"Could not copy the optional SQL to {dest} ({ex.Message}). It is still at {sqlPath}. Appearance in the client does not need it.");
        }
        return new OperationResult(true, $"Optional extra-race SQL (all commented) was copied to {dest}. Ignore it on stock AzerothCore, TrinityCore, and any server that only has races 1–11.");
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

    private static string FactionLabel(int twin) => twin == 2 ? "Orc" : "Human";

    private static void WriteDbc(string clientRoot, string name, byte[] bytes)
    {
        var path = Path.Combine(clientRoot, "DBFilesClient", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static string WriteSql(string projectDirectory, int extraRaceId, int twin, int maleDisplay, int femaleDisplay, string name)
    {
        var export = Path.Combine(projectDirectory, "Export");
        Directory.CreateDirectory(export);
        var path = Path.Combine(export, SqlFileName);
        var sql = new StringBuilder();
        sql.Append("-- RaceForge: ").Append(name).Append('\n');
        sql.Append("-- Appearance does NOT use this file. The client patch makes Human (Alliance) or Orc (Horde) use your body.\n");
        sql.Append("-- That works on any 3.3.5 private server (AzerothCore, TrinityCore, CoA, Ascension, custom) with no world DB change.\n");
        sql.Append("-- Uncomment below only if your emulator already allows extra playable race ids (not stock AC/TC).\n");
        sql.Append("-- There is no USE line: run against your world database (acore_world or world).\n\n");
        sql.Append("-- START TRANSACTION;\n");
        sql.Append("-- INSERT INTO `playercreateinfo` (`race`, `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation`)\n");
        sql.Append("-- SELECT ").Append(extraRaceId).Append(", `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation` FROM `playercreateinfo` WHERE `race` = ").Append(twin).Append(";\n");
        sql.Append("-- INSERT INTO `player_race_stats` (`Race`, `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit`)\n");
        sql.Append("-- SELECT ").Append(extraRaceId).Append(", `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit` FROM `player_race_stats` WHERE `Race` = ").Append(twin).Append(";\n");
        sql.Append("-- CoA-only table; skip on stock cores:\n");
        sql.Append("-- INSERT INTO `custom_race_display` (`race`, `gender`, `idx`, `displayId`) VALUES (")
            .Append(extraRaceId).Append(", 0, 0, ").Append(maleDisplay).Append("), (")
            .Append(extraRaceId).Append(", 1, 0, ").Append(femaleDisplay).Append(");\n");
        sql.Append("-- COMMIT;\n");
        File.WriteAllText(path, sql.ToString());
        return path;
    }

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
