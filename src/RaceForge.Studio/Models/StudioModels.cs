using RaceForge.Studio.Data;

namespace RaceForge.Studio.Models;

public sealed class AppSettings
{
    /// <summary>Any WoW client to load models from (retail CASC, Classic, 3.3.5 MPQ, CoA, ChromieCraft).</summary>
    public string? WowClientPath { get; set; }

    /// <summary>3.3.5 client Data folder the race patch is copied into on Install.</summary>
    public string? WowExportClientPath { get; set; }

    public string? WowServerPath { get; set; }
    public string? ProjectsDirectory { get; set; }
    public string? AssetDirectory { get; set; }

    /// <summary>Hover explanations on buttons and fields. On unless the user turns them off.</summary>
    public bool ShowTooltips { get; set; } = true;

    /// <summary>Show "RaceForge Studio" on the user's Discord profile while the app runs. On unless turned off.</summary>
    public bool DiscordStatus { get; set; } = true;

    /// <summary>Interface language code (en, fr, ...). Empty follows Windows.</summary>
    public string? Language { get; set; }
}

public sealed class RaceProjectDocument
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int? ChrRacesId { get; set; }
    public string Notes { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ModifiedUtc { get; set; }
}

public sealed class AssetRecord
{
    public long Id { get; init; }
    public required string RelativePath { get; init; }
    public required string Kind { get; init; }
    public long ByteSize { get; init; }
}

public static class AssetStatus
{
    public const string OnDisk = "On disk";
    public const string Downloaded = "Downloaded";
    public const string Missing = "Missing";
    public const string Unsupported = "Unsupported";
}

public sealed class LocalAssetRecord
{
    public required string FullPath { get; init; }
    public required string RootPath { get; init; }
    public required string Extension { get; init; }
    public long ByteSize { get; init; }
    public required string Status { get; init; }

    public string NameFromFile => Path.GetFileNameWithoutExtension(FullPath);
}

public sealed class CdnBuild
{
    public required string Product { get; init; }
    public required string Region { get; init; }
    public required string BuildConfig { get; init; }
    public required string CdnConfig { get; init; }
    public required string BuildId { get; init; }
    public required string VersionName { get; init; }
    public required string CdnPath { get; init; }
    public required IReadOnlyList<string> Hosts { get; init; }

    public string Label => $"{Product}  {Region}  {VersionName}  build {BuildId}";
}

public sealed class CdnObjectRecord
{
    public required string EncodingKey { get; init; }
    public required string Product { get; init; }
    public required string Region { get; init; }
    public required string BuildId { get; init; }
    public required string VersionName { get; init; }
    public required string CachePath { get; init; }
    public long ByteSize { get; init; }
    public long? ContentLength { get; init; }
    public required string Bucket { get; init; }
    public required string SourceUrl { get; init; }
    public required string Status { get; init; }
}

public sealed record CascFileEntry(string Name, string Id);

public sealed record MpqListedFile(string Name, long FileSize, long CompressedSize);

public sealed record CascOpenResult(bool Opened, string Message, IReadOnlyList<CascFileEntry> Files);

public sealed record CascExtractResult(bool Ok, string Message, string? CachePath, long ByteSize);

public sealed class BrowserRow
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required string Status { get; init; }
    public required string Kind { get; init; }
    public LocalAssetRecord? Local { get; init; }
    public AssetRecord? Project { get; init; }
    public CdnObjectRecord? Remote { get; init; }
    public CascFileEntry? Casc { get; init; }
    public MpqListedFile? Mpq { get; init; }
}

public sealed class LogLine
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Level { get; init; }
    public required string Message { get; init; }

    public string Display => $"{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}  {Level,-5}  {Message}";
}

public sealed record OperationResult(bool Ok, string Message);

public sealed class ExplorerNode
{
    public required string Label { get; init; }
    public required string FullPath { get; init; }
    public bool IsDirectory { get; init; }
    public IReadOnlyList<ExplorerNode> Children { get; init; } = [];
}

public enum SelectionKind
{
    None,
    Project,
    Race,
    Path
}

public sealed record PropertyField(string Label, string Value);

public sealed class SelectionState
{
    public SelectionKind Kind { get; init; }
    public string Title { get; init; } = "Nothing selected";
    public IReadOnlyList<PropertyField> Fields { get; init; } = [];
    public string? FullPath { get; init; }
    public RaceCatalogEntry? Race { get; init; }
    public CustomRaceRecord? CustomRace { get; init; }
}
