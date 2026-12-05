using System.Globalization;
using System.Text;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

public sealed record ClientPackageResult(ProjectExportStatus Status, string Message, string? ReportPath, string? SqlPath, string? DbcPath)
{
    public bool IsOk => Status == ProjectExportStatus.Ok;
}

/// <summary>
/// Writes SQL for the race tables found on the current default branches, using only values already stored in race.json.
/// </summary>
public static class ClientPackage
{
    public static ClientPackageResult Build(string? projectDirectory, DateTimeOffset? stamp = null)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
            return new ClientPackageResult(ProjectExportStatus.Failed, "Client package was not written. Result: Failed. There is no open project.", null, null, null);

        var race = ProjectRace.Open(projectDirectory);
        if (!race.IsLoaded)
            return WriteReport(projectDirectory, stamp, ProjectExportStatus.Failed, "Metadata/race.json is missing or could not be read.", ["Metadata/race.json"], null, null);

        var missing = new List<string>();
        var create = ReadRow(race, PlayerCreate, missing);
        var stats = ReadRow(race, RaceStats, missing);
        var display = ReadRow(race, RaceDisplay, missing);
        var dbc = ChrRacesDbc.TryBuild(race, missing);
        var sqlReady = create is not null && stats is not null && display is not null;
        string? sql = null;
        if (sqlReady && create is not null && stats is not null && display is not null)
        {
            var builder = new StringBuilder();
            builder.Append("USE acore_world;\nSTART TRANSACTION;\n");
            builder.Append(Insert("playercreateinfo", create));
            builder.Append(Insert("player_race_stats", stats));
            builder.Append(Insert("custom_race_display", display));
            builder.Append("COMMIT;\n");
            sql = builder.ToString();
        }
        if (missing.Count > 0 || dbc is null || sql is null)
        {
            return WriteReport(
                projectDirectory,
                stamp,
                ProjectExportStatus.Failed,
                "A required value is not in Metadata/race.json.",
                missing,
                sql,
                dbc);
        }
        return WriteReport(projectDirectory, stamp, ProjectExportStatus.Ok, "Every required column was present in Metadata/race.json.", [], sql, dbc);
    }

    public static ClientPackageResult BuildServer(string? projectDirectory, DateTimeOffset? stamp = null)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
            return new ClientPackageResult(ProjectExportStatus.Failed, "Server SQL was not written. Result: Failed. There is no open project.", null, null, null);

        var race = ProjectRace.Open(projectDirectory);
        if (!race.IsLoaded)
            return WriteReport(projectDirectory, stamp, ProjectExportStatus.Failed, "Metadata/race.json is missing or could not be read.", ["Metadata/race.json"], null, null);

        var missing = new List<string>();
        var create = ReadRow(race, PlayerCreate, missing);
        var stats = ReadRow(race, RaceStats, missing);
        var display = ReadRow(race, RaceDisplay, missing);
        if (missing.Count > 0 || create is null || stats is null || display is null)
        {
            return WriteReport(
                projectDirectory,
                stamp,
                ProjectExportStatus.Failed,
                "A required SQL value is not in Metadata/race.json.",
                missing,
                null,
                null);
        }
        var builder = new StringBuilder();
        builder.Append("USE acore_world;\nSTART TRANSACTION;\n");
        builder.Append(Insert("playercreateinfo", create));
        builder.Append(Insert("player_race_stats", stats));
        builder.Append(Insert("custom_race_display", display));
        builder.Append("COMMIT;\n");
        return WriteReport(projectDirectory, stamp, ProjectExportStatus.Ok, "Every required SQL column was present in Metadata/race.json.", [], builder.ToString(), null);
    }

    private static readonly (string Table, string Column, string Key, bool Float)[] PlayerCreate =
    [
        ("playercreateinfo", "race", "raceId", false),
        ("playercreateinfo", "class", "class", false),
        ("playercreateinfo", "map", "map", false),
        ("playercreateinfo", "zone", "zone", false),
        ("playercreateinfo", "position_x", "position_x", true),
        ("playercreateinfo", "position_y", "position_y", true),
        ("playercreateinfo", "position_z", "position_z", true),
        ("playercreateinfo", "orientation", "orientation", true)
    ];

    private static readonly (string Table, string Column, string Key, bool Float)[] RaceStats =
    [
        ("player_race_stats", "Race", "raceId", false),
        ("player_race_stats", "Strength", "Strength", false),
        ("player_race_stats", "Agility", "Agility", false),
        ("player_race_stats", "Stamina", "Stamina", false),
        ("player_race_stats", "Intellect", "Intellect", false),
        ("player_race_stats", "Spirit", "Spirit", false)
    ];

    private static readonly (string Table, string Column, string Key, bool Float)[] RaceDisplay =
    [
        ("custom_race_display", "race", "raceId", false),
        ("custom_race_display", "gender", "gender", false),
        ("custom_race_display", "idx", "idx", false),
        ("custom_race_display", "displayId", "displayId", false)
    ];

    private static List<(string Column, string Value)>? ReadRow(
        ProjectRace race,
        (string Table, string Column, string Key, bool Float)[] columns,
        List<string> missing)
    {
        var row = new List<(string Column, string Value)>();
        foreach (var column in columns)
        {
            if (!TryNumber(race.Get(column.Key), column.Float, out var value))
            {
                missing.Add(column.Table + "." + column.Column);
                continue;
            }
            row.Add((column.Column, value));
        }
        return missing.Count == 0 ? row : null;
    }

    private static bool TryNumber(string stored, bool floating, out string value)
    {
        value = "";
        if (stored.Length == 0)
            return false;
        if (floating)
        {
            if (!double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return false;
            value = number.ToString("G17", CultureInfo.InvariantCulture);
            return true;
        }
        if (!long.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
            return false;
        value = integer.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private static string Insert(string table, List<(string Column, string Value)> row)
    {
        var columns = string.Join(", ", row.Select(item => "`" + item.Column + "`"));
        var values = string.Join(", ", row.Select(item => item.Value));
        return "INSERT INTO `" + table + "` (" + columns + ") VALUES (" + values + ");\n";
    }

    private static ClientPackageResult WriteReport(string projectDirectory, DateTimeOffset? stamp, ProjectExportStatus status, string reason, IReadOnlyList<string> missing, string? sql, byte[]? dbc)
    {
        var directory = UniqueDirectory(projectDirectory, stamp ?? DateTimeOffset.Now);
        Directory.CreateDirectory(directory);
        string? sqlPath = null;
        if (sql is not null)
        {
            sqlPath = Path.Combine(directory, "race.sql");
            File.WriteAllText(sqlPath, sql);
        }
        string? dbcPath = null;
        if (dbc is not null && status == ProjectExportStatus.Ok)
        {
            dbcPath = Path.Combine(directory, ChrRacesDbc.FileName);
            File.WriteAllBytes(dbcPath, dbc);
        }
        var report = new StringBuilder();
        report.Append("Result: ").Append(status == ProjectExportStatus.Ok ? "Ok" : "Failed").Append('\n');
        report.Append("Reason: ").Append(reason).Append("\n\n");
        report.Append("Missing required values:\n");
        if (missing.Count == 0)
            report.Append("none\n\n");
        else
        {
            foreach (var item in missing)
                report.Append(item).Append('\n');
            report.Append('\n');
        }
        report.Append("SQL file:\n").Append(sqlPath is null ? "none" : "race.sql").Append("\n\n");
        report.Append("DBC file:\n").Append(dbcPath is null ? "none" : ChrRacesDbc.FileName).Append('\n');
        var reportPath = Path.Combine(directory, "client-package.txt");
        File.WriteAllText(reportPath, report.ToString());
        var message = status == ProjectExportStatus.Ok
            ? (dbcPath is null ? "race.sql was written. " : "SQL and ChrRaces.dbc were written. ") + reportPath
            : "Result: Failed. " + reason + (sqlPath is null ? " No race.sql was written." : " race.sql was written.") + " No ChrRaces.dbc was written. " + reportPath;
        return new ClientPackageResult(status, message, reportPath, sqlPath, dbcPath);
    }

    private static string UniqueDirectory(string projectDirectory, DateTimeOffset when)
    {
        var folderName = when.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var directory = Path.Combine(projectDirectory, "Exports", folderName);
        var suffix = 2;
        while (Directory.Exists(directory))
        {
            directory = Path.Combine(projectDirectory, "Exports", folderName + "-" + suffix.ToString(CultureInfo.InvariantCulture));
            suffix++;
        }
        return directory;
    }
}
