using System.Text.Json;
using Microsoft.Data.Sqlite;
using RaceForge.Studio.Data;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class DatabaseService
{
    private readonly LogService _log;

    public DatabaseService(LogService log)
    {
        _log = log;
    }

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = AppPaths.DatabaseFile,
        Mode = SqliteOpenMode.ReadWriteCreate
    }.ToString();

    public void Initialize()
    {
        Directory.CreateDirectory(AppPaths.Root);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS projects (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                directory_path TEXT NOT NULL UNIQUE,
                chr_races_id INTEGER NULL,
                created_utc TEXT NOT NULL,
                modified_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS race_index (
                catalog_key TEXT PRIMARY KEY,
                chr_races_id INTEGER NULL,
                name TEXT NOT NULL,
                alliance_column INTEGER NULL,
                races_md_side TEXT NULL,
                faction_id INTEGER NULL,
                client_file_string TEXT NULL,
                male_display_id INTEGER NULL,
                female_display_id INTEGER NULL,
                source TEXT NOT NULL,
                notes TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS custom_race (
                package_key TEXT PRIMARY KEY,
                archive_name TEXT NOT NULL,
                race_id INTEGER NULL,
                name TEXT NOT NULL,
                faction TEXT NOT NULL,
                male_model TEXT NOT NULL,
                female_model TEXT NOT NULL,
                model_references TEXT NOT NULL,
                animations TEXT NOT NULL,
                customization TEXT NOT NULL,
                armor TEXT NOT NULL,
                armor_fit TEXT NOT NULL,
                voice TEXT NOT NULL,
                racial_abilities TEXT NOT NULL,
                client_dependencies TEXT NOT NULL,
                server_dependencies TEXT NOT NULL,
                source_files TEXT NOT NULL,
                compatibility TEXT NOT NULL,
                notes TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS custom_race_snapshot (
                package_key TEXT PRIMARY KEY,
                snapshot_json TEXT NOT NULL,
                captured_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS local_assets (
                full_path TEXT PRIMARY KEY,
                root_path TEXT NOT NULL,
                extension TEXT NOT NULL,
                byte_size INTEGER NOT NULL,
                status TEXT NOT NULL,
                indexed_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS cdn_objects (
                encoding_key TEXT PRIMARY KEY,
                product TEXT NOT NULL,
                region TEXT NOT NULL,
                build_id TEXT NOT NULL,
                version_name TEXT NOT NULL,
                cache_path TEXT NOT NULL,
                byte_size INTEGER NOT NULL,
                content_length INTEGER NULL,
                bucket TEXT NOT NULL,
                source_url TEXT NOT NULL,
                indexed_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS assets (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                project_id TEXT NOT NULL,
                relative_path TEXT NOT NULL,
                kind TEXT NOT NULL,
                byte_size INTEGER NOT NULL,
                indexed_utc TEXT NOT NULL,
                UNIQUE(project_id, relative_path)
            );
            """;
        command.ExecuteNonQuery();
        SeedRaceIndex(connection);
        SeedCustomRaces(connection);
        _log.Info($"SQLite database ready at {AppPaths.DatabaseFile}.");
    }

    public void UpsertProject(RaceProjectDocument project, string directory)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO projects (id, name, directory_path, chr_races_id, created_utc, modified_utc)
            VALUES ($id, $name, $path, $race, $created, $modified)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                directory_path = excluded.directory_path,
                chr_races_id = excluded.chr_races_id,
                modified_utc = excluded.modified_utc;
            """;
        command.Parameters.AddWithValue("$id", project.Id);
        command.Parameters.AddWithValue("$name", project.Name);
        command.Parameters.AddWithValue("$path", directory);
        command.Parameters.AddWithValue("$race", (object?)project.ChrRacesId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", project.CreatedUtc.ToString("O"));
        command.Parameters.AddWithValue("$modified", project.ModifiedUtc.ToString("O"));
        command.ExecuteNonQuery();
    }

    public void DeleteProject(string id)
    {
        using var connection = Open();
        using var assets = connection.CreateCommand();
        assets.CommandText = "DELETE FROM assets WHERE project_id = $id;";
        assets.Parameters.AddWithValue("$id", id);
        assets.ExecuteNonQuery();
        using var projects = connection.CreateCommand();
        projects.CommandText = "DELETE FROM projects WHERE id = $id;";
        projects.Parameters.AddWithValue("$id", id);
        projects.ExecuteNonQuery();
    }

    public IReadOnlyList<RaceCatalogEntry> LoadRaces()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT catalog_key, chr_races_id, name, alliance_column, races_md_side, faction_id,
                   client_file_string, male_display_id, female_display_id, source, notes
            FROM race_index
            ORDER BY chr_races_id IS NULL, chr_races_id, name;
            """;
        using var reader = command.ExecuteReader();
        var list = new List<RaceCatalogEntry>();
        while (reader.Read())
        {
            list.Add(new RaceCatalogEntry
            {
                Key = reader.GetString(0),
                ChrRacesId = reader.IsDBNull(1) ? null : reader.GetInt32(1),
                Name = reader.GetString(2),
                AllianceColumn = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                RacesMdSide = reader.IsDBNull(4) ? null : reader.GetString(4),
                FactionId = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                ClientFileString = reader.IsDBNull(6) ? null : reader.GetString(6),
                MaleDisplayId = reader.IsDBNull(7) ? null : reader.GetInt32(7),
                FemaleDisplayId = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                Source = reader.GetString(9),
                Notes = reader.IsDBNull(10) ? null : reader.GetString(10)
            });
        }
        return list;
    }

    public void ReplaceAssets(string projectId, IReadOnlyList<AssetRecord> assets)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM assets WHERE project_id = $id;";
            delete.Parameters.AddWithValue("$id", projectId);
            delete.ExecuteNonQuery();
        }
        foreach (var asset in assets)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText =
                """
                INSERT INTO assets (project_id, relative_path, kind, byte_size, indexed_utc)
                VALUES ($project, $path, $kind, $size, $utc);
                """;
            insert.Parameters.AddWithValue("$project", projectId);
            insert.Parameters.AddWithValue("$path", asset.RelativePath);
            insert.Parameters.AddWithValue("$kind", asset.Kind);
            insert.Parameters.AddWithValue("$size", asset.ByteSize);
            insert.Parameters.AddWithValue("$utc", DateTimeOffset.UtcNow.ToString("O"));
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<AssetRecord> LoadAssets(string projectId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, relative_path, kind, byte_size
            FROM assets
            WHERE project_id = $id
            ORDER BY relative_path;
            """;
        command.Parameters.AddWithValue("$id", projectId);
        using var reader = command.ExecuteReader();
        var list = new List<AssetRecord>();
        while (reader.Read())
        {
            list.Add(new AssetRecord
            {
                Id = reader.GetInt64(0),
                RelativePath = reader.GetString(1),
                Kind = reader.GetString(2),
                ByteSize = reader.GetInt64(3)
            });
        }
        return list;
    }

    public IReadOnlyList<CustomRaceRecord> LoadCustomRaces()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT package_key, archive_name, race_id, name, faction, male_model, female_model,
                   model_references, animations, customization, armor, armor_fit, voice,
                   racial_abilities, client_dependencies, server_dependencies, source_files,
                   compatibility, notes
            FROM custom_race
            ORDER BY race_id IS NULL, race_id, name, archive_name;
            """;
        using var reader = command.ExecuteReader();
        var list = new List<CustomRaceRecord>();
        while (reader.Read())
        {
            list.Add(ReadCustomRace(reader));
        }
        return list;
    }

    public string? LoadCustomRaceSnapshot(string packageKey)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT snapshot_json FROM custom_race_snapshot WHERE package_key = $key;";
        command.Parameters.AddWithValue("$key", packageKey);
        var value = command.ExecuteScalar();
        return value is string text && text.Length > 0 ? text : null;
    }

    private void SeedCustomRaces(SqliteConnection connection)
    {
        using var stream = typeof(DatabaseService).Assembly.GetManifestResourceStream("RaceForge.Studio.CustomRaceLibrary.json")
            ?? throw new InvalidOperationException("The custom race library resource is missing from the build.");
        using var document = JsonDocument.Parse(stream);
        var races = document.RootElement.GetProperty("races");
        var captured = DateTimeOffset.UtcNow.ToString("O");
        using var tx = connection.BeginTransaction();
        var count = 0;
        foreach (var race in races.EnumerateArray())
        {
            count++;
            var key = Required(race, "packageKey");
            using (var command = connection.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText =
                    """
                    INSERT INTO custom_race (
                        package_key, archive_name, race_id, name, faction, male_model, female_model,
                        model_references, animations, customization, armor, armor_fit, voice,
                        racial_abilities, client_dependencies, server_dependencies, source_files,
                        compatibility, notes)
                    VALUES (
                        $key, $archive, $id, $name, $faction, $male, $female, $refs, $animations,
                        $custom, $armor, $fit, $voice, $racial, $client, $server, $files, $compat, $notes)
                    ON CONFLICT(package_key) DO UPDATE SET
                        archive_name = excluded.archive_name,
                        race_id = excluded.race_id,
                        name = excluded.name,
                        faction = excluded.faction,
                        male_model = excluded.male_model,
                        female_model = excluded.female_model,
                        model_references = excluded.model_references,
                        animations = excluded.animations,
                        customization = excluded.customization,
                        armor = excluded.armor,
                        armor_fit = excluded.armor_fit,
                        voice = excluded.voice,
                        racial_abilities = excluded.racial_abilities,
                        client_dependencies = excluded.client_dependencies,
                        server_dependencies = excluded.server_dependencies,
                        source_files = excluded.source_files,
                        compatibility = excluded.compatibility,
                        notes = excluded.notes;
                    """;
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$archive", Required(race, "archiveName"));
                command.Parameters.AddWithValue("$id", race.TryGetProperty("raceId", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : DBNull.Value);
                command.Parameters.AddWithValue("$name", Required(race, "name"));
                command.Parameters.AddWithValue("$faction", Required(race, "faction"));
                command.Parameters.AddWithValue("$male", Required(race, "maleModel"));
                command.Parameters.AddWithValue("$female", Required(race, "femaleModel"));
                command.Parameters.AddWithValue("$refs", Required(race, "modelReferences"));
                command.Parameters.AddWithValue("$animations", Required(race, "animations"));
                command.Parameters.AddWithValue("$custom", Required(race, "customization"));
                command.Parameters.AddWithValue("$armor", Required(race, "armor"));
                command.Parameters.AddWithValue("$fit", Required(race, "armorFit"));
                command.Parameters.AddWithValue("$voice", Required(race, "voice"));
                command.Parameters.AddWithValue("$racial", Required(race, "racialAbilities"));
                command.Parameters.AddWithValue("$client", Required(race, "clientDependencies"));
                command.Parameters.AddWithValue("$server", Required(race, "serverDependencies"));
                command.Parameters.AddWithValue("$files", Required(race, "sourceFiles"));
                command.Parameters.AddWithValue("$compat", Required(race, "compatibility"));
                command.Parameters.AddWithValue("$notes", Required(race, "notes"));
                command.ExecuteNonQuery();
            }
            using var snapshot = connection.CreateCommand();
            snapshot.Transaction = tx;
            snapshot.CommandText =
                """
                INSERT INTO custom_race_snapshot (package_key, snapshot_json, captured_utc)
                VALUES ($key, $json, $utc)
                ON CONFLICT(package_key) DO NOTHING;
                """;
            snapshot.Parameters.AddWithValue("$key", key);
            snapshot.Parameters.AddWithValue("$json", race.GetRawText());
            snapshot.Parameters.AddWithValue("$utc", captured);
            snapshot.ExecuteNonQuery();
        }
        tx.Commit();
        _log.Info($"Custom race library seeded with {count} package rows. Original snapshots are inserted once and then left unchanged.");
    }

    private static CustomRaceRecord ReadCustomRace(SqliteDataReader reader) => new()
    {
        PackageKey = reader.GetString(0),
        ArchiveName = reader.GetString(1),
        RaceId = reader.IsDBNull(2) ? null : reader.GetInt32(2),
        Name = reader.GetString(3),
        Faction = reader.GetString(4),
        MaleModel = reader.GetString(5),
        FemaleModel = reader.GetString(6),
        ModelReferences = reader.GetString(7),
        Animations = reader.GetString(8),
        Customization = reader.GetString(9),
        Armor = reader.GetString(10),
        ArmorFit = reader.GetString(11),
        Voice = reader.GetString(12),
        RacialAbilities = reader.GetString(13),
        ClientDependencies = reader.GetString(14),
        ServerDependencies = reader.GetString(15),
        SourceFiles = reader.GetString(16),
        Compatibility = reader.GetString(17),
        Notes = reader.GetString(18)
    };

    private static string Required(JsonElement race, string name)
    {
        if (!race.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"Custom race library row is missing {name}.");
        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? "Unknown" : text;
    }

    private void SeedRaceIndex(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        foreach (var entry in RaceCatalog.Entries)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText =
                """
                INSERT INTO race_index (
                    catalog_key, chr_races_id, name, alliance_column, races_md_side, faction_id,
                    client_file_string, male_display_id, female_display_id, source, notes)
                VALUES ($key, $id, $name, $alliance, $side, $faction, $file, $male, $female, $source, $notes)
                ON CONFLICT(catalog_key) DO UPDATE SET
                    chr_races_id = excluded.chr_races_id,
                    name = excluded.name,
                    alliance_column = excluded.alliance_column,
                    races_md_side = excluded.races_md_side,
                    faction_id = excluded.faction_id,
                    client_file_string = excluded.client_file_string,
                    male_display_id = excluded.male_display_id,
                    female_display_id = excluded.female_display_id,
                    source = excluded.source,
                    notes = excluded.notes;
                """;
            command.Parameters.AddWithValue("$key", entry.Key);
            command.Parameters.AddWithValue("$id", (object?)entry.ChrRacesId ?? DBNull.Value);
            command.Parameters.AddWithValue("$name", entry.Name);
            command.Parameters.AddWithValue("$alliance", (object?)entry.AllianceColumn ?? DBNull.Value);
            command.Parameters.AddWithValue("$side", (object?)entry.RacesMdSide ?? DBNull.Value);
            command.Parameters.AddWithValue("$faction", (object?)entry.FactionId ?? DBNull.Value);
            command.Parameters.AddWithValue("$file", (object?)entry.ClientFileString ?? DBNull.Value);
            command.Parameters.AddWithValue("$male", (object?)entry.MaleDisplayId ?? DBNull.Value);
            command.Parameters.AddWithValue("$female", (object?)entry.FemaleDisplayId ?? DBNull.Value);
            command.Parameters.AddWithValue("$source", entry.Source);
            command.Parameters.AddWithValue("$notes", (object?)entry.Notes ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
        tx.Commit();
        _log.Info($"Race index seeded with {RaceCatalog.Entries.Count} verified rows.");
    }

    public (int Indexed, int Missing) ApplyLocalScan(string root, IReadOnlyList<(string FullPath, string Extension, long ByteSize)> files)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using (var mark = connection.CreateCommand())
        {
            mark.Transaction = tx;
            mark.CommandText = "UPDATE local_assets SET status = $missing WHERE root_path = $root;";
            mark.Parameters.AddWithValue("$missing", AssetStatus.Missing);
            mark.Parameters.AddWithValue("$root", root);
            mark.ExecuteNonQuery();
        }
        foreach (var file in files)
        {
            using var upsert = connection.CreateCommand();
            upsert.Transaction = tx;
            upsert.CommandText =
                """
                INSERT INTO local_assets (full_path, root_path, extension, byte_size, status, indexed_utc)
                VALUES ($path, $root, $ext, $size, $status, $utc)
                ON CONFLICT(full_path) DO UPDATE SET
                    root_path = excluded.root_path,
                    extension = excluded.extension,
                    byte_size = excluded.byte_size,
                    status = excluded.status,
                    indexed_utc = excluded.indexed_utc;
                """;
            upsert.Parameters.AddWithValue("$path", file.FullPath);
            upsert.Parameters.AddWithValue("$root", root);
            upsert.Parameters.AddWithValue("$ext", file.Extension);
            upsert.Parameters.AddWithValue("$size", file.ByteSize);
            upsert.Parameters.AddWithValue("$status", AssetStatus.OnDisk);
            upsert.Parameters.AddWithValue("$utc", now);
            upsert.ExecuteNonQuery();
        }
        using var count = connection.CreateCommand();
        count.Transaction = tx;
        count.CommandText = "SELECT COUNT(*) FROM local_assets WHERE root_path = $root AND status = $missing;";
        count.Parameters.AddWithValue("$root", root);
        count.Parameters.AddWithValue("$missing", AssetStatus.Missing);
        var missing = Convert.ToInt32(count.ExecuteScalar());
        tx.Commit();
        return (files.Count, missing);
    }

    public IReadOnlyList<LocalAssetRecord> LoadLocalAssets(string? search, string? extensionFilter)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        var filter = extensionFilter?.Trim().ToLowerInvariant() ?? "";
        var modelOnly = filter == "models";
        command.CommandText =
            """
            SELECT full_path, root_path, extension, byte_size, status
            FROM local_assets
            WHERE ($allExt = 1 OR ($models = 1 AND extension IN ('m2', 'mdx', 'wmo')) OR extension = $ext)
              AND ($allText = 1 OR full_path LIKE $like ESCAPE '\')
            ORDER BY full_path;
            """;
        command.Parameters.AddWithValue("$allExt", filter.Length == 0 || filter == "all" ? 1 : 0);
        command.Parameters.AddWithValue("$models", modelOnly ? 1 : 0);
        command.Parameters.AddWithValue("$ext", modelOnly ? "" : filter);
        var text = search?.Trim() ?? "";
        command.Parameters.AddWithValue("$allText", text.Length == 0 ? 1 : 0);
        command.Parameters.AddWithValue("$like", "%" + EscapeLike(text) + "%");
        using var reader = command.ExecuteReader();
        var list = new List<LocalAssetRecord>();
        while (reader.Read())
        {
            var path = reader.GetString(0);
            var status = File.Exists(path) ? AssetStatus.OnDisk : AssetStatus.Missing;
            list.Add(new LocalAssetRecord
            {
                FullPath = path,
                RootPath = reader.GetString(1),
                Extension = reader.GetString(2),
                ByteSize = reader.GetInt64(3),
                Status = status
            });
        }
        return list;
    }

    public void UpsertCdnObject(CdnObjectRecord row)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO cdn_objects (
                encoding_key, product, region, build_id, version_name, cache_path, byte_size,
                content_length, bucket, source_url, indexed_utc)
            VALUES ($key, $product, $region, $build, $version, $path, $size, $length, $bucket, $url, $utc)
            ON CONFLICT(encoding_key) DO UPDATE SET
                product = excluded.product,
                region = excluded.region,
                build_id = excluded.build_id,
                version_name = excluded.version_name,
                cache_path = excluded.cache_path,
                byte_size = excluded.byte_size,
                content_length = excluded.content_length,
                bucket = excluded.bucket,
                source_url = excluded.source_url,
                indexed_utc = excluded.indexed_utc;
            """;
        command.Parameters.AddWithValue("$key", row.EncodingKey);
        command.Parameters.AddWithValue("$product", row.Product);
        command.Parameters.AddWithValue("$region", row.Region);
        command.Parameters.AddWithValue("$build", row.BuildId);
        command.Parameters.AddWithValue("$version", row.VersionName);
        command.Parameters.AddWithValue("$path", row.CachePath);
        command.Parameters.AddWithValue("$size", row.ByteSize);
        command.Parameters.AddWithValue("$length", (object?)row.ContentLength ?? DBNull.Value);
        command.Parameters.AddWithValue("$bucket", row.Bucket);
        command.Parameters.AddWithValue("$url", row.SourceUrl);
        command.Parameters.AddWithValue("$utc", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<CdnObjectRecord> LoadCdnObjects()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT encoding_key, product, region, build_id, version_name, cache_path, byte_size,
                   content_length, bucket, source_url
            FROM cdn_objects
            ORDER BY indexed_utc DESC;
            """;
        using var reader = command.ExecuteReader();
        var list = new List<CdnObjectRecord>();
        while (reader.Read())
        {
            var path = reader.GetString(5);
            list.Add(new CdnObjectRecord
            {
                EncodingKey = reader.GetString(0),
                Product = reader.GetString(1),
                Region = reader.GetString(2),
                BuildId = reader.GetString(3),
                VersionName = reader.GetString(4),
                CachePath = path,
                ByteSize = reader.GetInt64(6),
                ContentLength = reader.IsDBNull(7) ? null : reader.GetInt64(7),
                Bucket = reader.GetString(8),
                SourceUrl = reader.GetString(9),
                Status = File.Exists(path) ? AssetStatus.Downloaded : AssetStatus.Missing
            });
        }
        return list;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }
}
