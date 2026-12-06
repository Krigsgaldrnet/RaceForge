using System.Globalization;
using System.Text;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed record PlayablePatchResult(bool Ok, string Message, string? SqlPath, int RaceId, int MaleDisplayId, int FemaleDisplayId);

/// <summary>
/// Adds a new playable race id (cloned from Human or Orc for the fields the game requires). Vanilla races are not
/// replaced. The emulator and a 64-bit custom-race client must already allow race ids 12 and above.
/// </summary>
public static class PlayablePatch
{
    public const string SqlFileName = "raceforge-world.sql";
    public const string Disclaimer =
        "This adds a new race. It does not replace Human or Orc. Your server must already allow race ids of 12 or higher, and you should use a 64-bit custom-race client (for example CoA x64). Stock 32-bit 3.3.5 and unmodified AzerothCore/TrinityCore stop at races 1–11.";

    public static PlayablePatchResult Apply(string projectDirectory, string? wowClientPath, string clientRoot, string modelMdx)
    {
        var race = ProjectRace.Open(projectDirectory);
        if (!race.IsLoaded)
            return new PlayablePatchResult(false, "No race is stored on this project (name and faction in Create playable race). The models were still packed.", null, 0, 0, 0);
        var name = race.Get("name").Trim();
        if (name.Length == 0 || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return new PlayablePatchResult(false, "Type a race name first. The models were still packed.", null, 0, 0, 0);
        var twin = TwinId(race.Get("faction"));
        var alliance = twin == 2 ? 1 : 0;

        var female = race.Get("bodyGender").Equals("female", StringComparison.OrdinalIgnoreCase);
        wowClientPath = ClientInstall.ResolveClientPath(wowClientPath);
        if (string.IsNullOrWhiteSpace(wowClientPath) || !CascLocalService.HasMpqData(wowClientPath))
            return WriteSqlOnly(projectDirectory, race, name, twin,
                "Settings has no 3.3.5 client with Data\\*.MPQ, so ChrRaces was not merged. Set the WoW client folder to the one with Wow.exe (ChromieCraft is often one folder deeper), then export again.");

        var chrBytes = ReadTable(clientRoot, wowClientPath, "ChrRaces.dbc");
        var modelBytes = ReadTable(clientRoot, wowClientPath, "CreatureModelData.dbc");
        var displayBytes = ReadTable(clientRoot, wowClientPath, "CreatureDisplayInfo.dbc");
        var sectionBytes = ReadTable(clientRoot, wowClientPath, "CharSections.dbc");
        if (chrBytes is null || modelBytes is null || displayBytes is null)
            return WriteSqlOnly(projectDirectory, race, name, twin,
                "ChrRaces.dbc, CreatureModelData.dbc, or CreatureDisplayInfo.dbc was not in the client's Data folder, so character-screen rows were not written. Open a 3.3.5 MPQ client in Settings.");

        var chr = WdbcFile.TryRead(chrBytes, out var chrErr);
        var models = WdbcFile.TryRead(modelBytes, out var modelErr);
        var displays = WdbcFile.TryRead(displayBytes, out var displayErr);
        if (chr is null || chr.FieldCount != ChrRacesDbc.ColumnCount || models is null || displays is null)
            return WriteSqlOnly(projectDirectory, race, name, twin,
                "The client's race tables could not be read (" + (chrErr + modelErr + displayErr) + "). Character-screen rows were not written.");

        var twinRow = chr.IndexOfId(twin);
        if (twinRow < 0)
            return WriteSqlOnly(projectDirectory, race, name, twin,
                $"The client has no race id {twin} to copy fields from (Human for Alliance, Orc for Horde). Character-screen rows were not written.");

        var raceId = race.RaceId is int stored and >= 12 ? stored : Math.Max(chr.MaxId() + 1, 12);
        if (race.RaceId != raceId)
            race.ChangeRaceId(raceId);

        var dest = chr.IndexOfId(raceId);
        var created = dest < 0;
        if (created)
            dest = chr.AddClonedRow(twinRow);
        chr.SetInt(dest, 0, raceId);
        chr.SetInt(dest, 13, alliance);
        for (var locale = 0; locale < 16; locale++)
        {
            chr.SetString(dest, 14 + locale, name);
            chr.SetString(dest, 31 + locale, name);
            chr.SetString(dest, 48 + locale, name);
        }

        var twinDisplay = chr.GetInt(twinRow, female ? 5 : 4);
        var displayId = NextFree(displays, 900000 + raceId * 2 + (female ? 1 : 0));
        var modelId = NextFree(models, 40000 + raceId * 2 + (female ? 1 : 0));
        AddModel(models, modelId, twinDisplay, displays, modelMdx);
        AddDisplay(displays, displayId, modelId, twinDisplay);
        chr.SetInt(dest, female ? 5 : 4, displayId);
        var maleDisplay = chr.GetInt(dest, 4);
        var femaleDisplay = chr.GetInt(dest, 5);

        if (sectionBytes is not null && WdbcFile.TryRead(sectionBytes, out _) is { } sections && sections.FieldCount >= 3)
        {
            var sex = female ? 1 : 0;
            var already = false;
            for (var i = 0; i < sections.Records.Count; i++)
            {
                if (sections.GetInt(i, 1) == raceId && sections.GetInt(i, 2) == sex)
                    already = true;
            }
            if (!already)
            {
                var next = sections.MaxId() + 1;
                for (var i = 0; i < sections.Records.Count; i++)
                {
                    if (sections.GetInt(i, 1) != twin || sections.GetInt(i, 2) != sex)
                        continue;
                    var row = sections.AddClonedRow(i);
                    sections.SetInt(row, 0, next++);
                    sections.SetInt(row, 1, raceId);
                }
            }
            WriteDbc(clientRoot, "CharSections.dbc", sections.Write());
        }

        WriteDbc(clientRoot, "ChrRaces.dbc", chr.Write());
        WriteDbc(clientRoot, "CreatureModelData.dbc", models.Write());
        WriteDbc(clientRoot, "CreatureDisplayInfo.dbc", displays.Write());
        var iconNote = PackIcon(clientRoot, race, name);
        var sqlPath = WriteSql(projectDirectory, race, raceId, twin, maleDisplay, femaleDisplay, name);
        var sexName = female ? "female" : "male";
        return new PlayablePatchResult(true,
            $"{(created ? "Added" : "Updated")} {name} as race id {raceId} ({sexName} body). Export the other sex on this same id for both. Human/Orc were not replaced. {iconNote}{Disclaimer} Server SQL: {sqlPath}.",
            sqlPath, raceId, maleDisplay, femaleDisplay);
    }

    public static bool LooksLikeWorldServer(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path)
        && (File.Exists(Path.Combine(path, "worldserver.exe"))
            || Directory.Exists(Path.Combine(path, "data", "sql", "custom", "db_world")));

    public static string? ResolveServerPath(string? serverPath)
    {
        if (LooksLikeWorldServer(serverPath))
            return serverPath;
        if (string.IsNullOrWhiteSpace(serverPath) || !Directory.Exists(serverPath))
            return serverPath;
        var core = Path.Combine(serverPath, "Core");
        return LooksLikeWorldServer(core) ? core : serverPath;
    }

    public static string ExplainMissingServer(string? serverPath)
    {
        if (string.IsNullOrWhiteSpace(serverPath))
            return "Set the WoW server folder in Settings: the folder that contains worldserver.exe. That is not the game client. Local asset folder and default project directory can stay empty. Nothing was copied.";
        if (!Directory.Exists(serverPath))
            return $"The server folder in Settings does not exist ({serverPath}). Nothing was copied.";
        var resolved = ResolveServerPath(serverPath);
        if (LooksLikeWorldServer(resolved))
            return "";
        var clientHint = File.Exists(Path.Combine(serverPath, "Ascension.exe"))
            || File.Exists(Path.Combine(serverPath, "Wow.exe"))
            || CascLocalService.HasMpqData(serverPath)
            ? $" {serverPath} is a game client (exe + Data). Put that path in WoW client folder if that is the client you play. "
            : " ";
        return $"No worldserver.exe in {serverPath}.{clientHint}The server folder is the emulator Core (worldserver.exe), not Ascension.exe. SQL was not copied.";
    }

    public static OperationResult CopySql(string? sqlPath, string? serverPath, int raceId)
    {
        if (string.IsNullOrWhiteSpace(sqlPath) || !File.Exists(sqlPath))
            return new OperationResult(false, "Server SQL was not written, so nothing was copied to the server. Export again after a race name, faction, start zone, and male/female are set.");
        var resolvedServer = ResolveServerPath(serverPath);
        if (resolvedServer is null || !LooksLikeWorldServer(resolvedServer))
            return new OperationResult(false, ExplainMissingServer(serverPath) + " It is still in the project: " + sqlPath);
        var destDir = Directory.Exists(Path.Combine(resolvedServer, "data", "sql", "custom", "db_world"))
            ? Path.Combine(resolvedServer, "data", "sql", "custom", "db_world")
            : resolvedServer;
        var dest = Path.Combine(destDir, $"raceforge_race_{raceId}.sql");
        try
        {
            File.Copy(sqlPath, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationResult(false, $"Server SQL could not be copied to {dest}: {ex.Message} Close worldserver if it has the file open. The SQL is still at {sqlPath}.");
        }
        return new OperationResult(true, $"Server SQL was copied to {dest}. Import that file into the world database if the server does not load data/sql/custom by itself, then restart worldserver.");
    }

    private static PlayablePatchResult WriteSqlOnly(string project, ProjectRace race, string name, int twin, string whyNoDbc)
    {
        var raceId = race.RaceId is int stored and >= 12 ? stored : 12;
        if (race.RaceId != raceId)
            race.ChangeRaceId(raceId);
        var sqlPath = WriteSql(project, race, raceId, twin, 0, 0, name);
        return new PlayablePatchResult(true,
            $"Server SQL for {name} (id {raceId}) is {sqlPath}. Character-screen DBC rows were not written: {whyNoDbc} {Disclaimer}",
            sqlPath, raceId, 0, 0);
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

    private static void WriteDbc(string clientRoot, string name, byte[] bytes)
    {
        var path = Path.Combine(clientRoot, "DBFilesClient", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static string PackIcon(string clientRoot, ProjectRace race, string name)
    {
        var source = race.Get("raceIcon");
        if (source.Length == 0)
            return "No character-create icon was chosen, so none was packed. ";
        if (!File.Exists(source))
            return $"The icon file was not found ({source}), so none was packed. ";
        byte[]? rgba = null;
        var width = 0;
        var height = 0;
        if (Path.GetExtension(source).Equals(".blp", StringComparison.OrdinalIgnoreCase))
        {
            var blp = BlpImage.Decode(source);
            if (blp.Image is { } decoded)
            {
                width = decoded.Width;
                height = decoded.Height;
                rgba = decoded.Rgba;
            }
            else
                return $"The icon BLP could not be read ({blp.Message}), so none was packed. ";
        }
        else
        {
            var image = ImageFile.Read(source);
            if (image.Ok && image.Rgba is not null)
            {
                width = image.Width;
                height = image.Height;
                rgba = image.Rgba;
            }
            else
                return $"The icon image could not be read ({image.Message}), so none was packed. ";
        }
        if (rgba is null || width <= 0 || height <= 0)
            return "The icon image had no pixels, so none was packed. ";
        var file = Sanitize(name) + ".blp";
        var relative = Path.Combine(clientRoot, "Interface", "Glues", "CharacterCreate", file);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(relative)!);
            BlpImage.WriteBgra(relative, width, height, rgba);
            var icons = Path.Combine(clientRoot, "Interface", "ICONS", "INV_Misc_Head_" + file);
            Directory.CreateDirectory(Path.GetDirectoryName(icons)!);
            File.Copy(relative, icons, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The icon could not be written: {ex.Message} ";
        }
        return $"Create-screen icon packed as Interface\\Glues\\CharacterCreate\\{file}. ";
    }

    private static string Sanitize(string name)
    {
        var chars = name.Where(char.IsLetterOrDigit).ToArray();
        return chars.Length == 0 ? "Race" : new string(chars);
    }

    private static string WriteSql(string projectDirectory, ProjectRace race, int raceId, int twin, int maleDisplay, int femaleDisplay, string name)
    {
        var export = Path.Combine(projectDirectory, "Export");
        Directory.CreateDirectory(export);
        var path = Path.Combine(export, SqlFileName);
        var map = NumberOr(race.Get("map"), "0");
        var zone = NumberOr(race.Get("zone"), "12");
        var x = NumberOr(race.Get("position_x"), "-8949.95");
        var y = NumberOr(race.Get("position_y"), "-132.493");
        var z = NumberOr(race.Get("position_z"), "83.5312");
        var facing = NumberOr(race.Get("orientation"), "0");
        var sql = new StringBuilder();
        sql.Append("-- ").Append(Disclaimer).Append("\n");
        sql.Append("-- Race: ").Append(name).Append(" id ").Append(raceId).Append(" (class list copied from race ").Append(twin).Append(": Human=1 Orc=2). Vanilla races are not updated.\n");
        sql.Append("-- Start: map ").Append(map).Append(" zone ").Append(zone).Append(" (").Append(x).Append(", ").Append(y).Append(", ").Append(z).Append(").\n");
        sql.Append("-- No USE line: run this on your world database (acore_world, world, or whatever your core names it).\n");
        sql.Append("START TRANSACTION;\n");
        sql.Append("DELETE FROM `playercreateinfo` WHERE `race` = ").Append(raceId).Append(";\n");
        sql.Append("INSERT INTO `playercreateinfo` (`race`, `class`, `map`, `zone`, `position_x`, `position_y`, `position_z`, `orientation`)\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, ").Append(map).Append(", ").Append(zone).Append(", ").Append(x).Append(", ").Append(y).Append(", ").Append(z).Append(", ").Append(facing).Append(" FROM `playercreateinfo` WHERE `race` = ").Append(twin).Append(";\n");
        sql.Append("DELETE FROM `playercreateinfo_item` WHERE `race` = ").Append(raceId).Append(";\n");
        sql.Append("INSERT INTO `playercreateinfo_item` (`race`, `class`, `itemid`, `amount`)\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `itemid`, `amount` FROM `playercreateinfo_item` WHERE `race` = ").Append(twin).Append(";\n");
        sql.Append("DELETE FROM `playercreateinfo_action` WHERE `race` = ").Append(raceId).Append(";\n");
        sql.Append("INSERT INTO `playercreateinfo_action` (`race`, `class`, `button`, `action`, `type`)\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `button`, `action`, `type` FROM `playercreateinfo_action` WHERE `race` = ").Append(twin).Append(";\n");
        sql.Append("DELETE FROM `playercreateinfo_spell` WHERE `race` = ").Append(raceId).Append(";\n");
        sql.Append("INSERT INTO `playercreateinfo_spell` (`race`, `class`, `Spell`)\n");
        sql.Append("SELECT ").Append(raceId).Append(", `class`, `Spell` FROM `playercreateinfo_spell` WHERE `race` = ").Append(twin).Append(";\n");
        sql.Append("DELETE FROM `player_race_stats` WHERE `Race` = ").Append(raceId).Append(";\n");
        sql.Append("INSERT INTO `player_race_stats` (`Race`, `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit`)\n");
        sql.Append("SELECT ").Append(raceId).Append(", `Strength`, `Agility`, `Stamina`, `Intellect`, `Spirit` FROM `player_race_stats` WHERE `Race` = ").Append(twin).Append(";\n");
        sql.Append("-- CoA (and similar) only; comment out if the table does not exist:\n");
        sql.Append("-- DELETE FROM `custom_race_display` WHERE `race` = ").Append(raceId).Append(";\n");
        sql.Append("-- INSERT INTO `custom_race_display` (`race`, `gender`, `idx`, `displayId`) VALUES (")
            .Append(raceId).Append(", 0, 0, ").Append(maleDisplay).Append("), (")
            .Append(raceId).Append(", 1, 0, ").Append(femaleDisplay).Append(");\n");
        sql.Append("COMMIT;\n");
        File.WriteAllText(path, sql.ToString());
        return path;
    }

    private static string NumberOr(string stored, string fallback) =>
        double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? stored : fallback;

    private static byte[]? ReadTable(string clientRoot, string? wowClientPath, string fileName)
    {
        var local = Path.Combine(clientRoot, "DBFilesClient", fileName);
        if (File.Exists(local))
            return File.ReadAllBytes(local);
        return string.IsNullOrWhiteSpace(wowClientPath) ? null : ReadClientFile(wowClientPath, @"DBFilesClient\" + fileName);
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
