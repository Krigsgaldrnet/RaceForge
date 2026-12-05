namespace RaceForge.Studio.Data;

public sealed class CustomRaceRecord
{
    public required string PackageKey { get; init; }
    public required string ArchiveName { get; init; }
    public int? RaceId { get; init; }
    public required string Name { get; init; }
    public required string Faction { get; init; }
    public required string MaleModel { get; init; }
    public required string FemaleModel { get; init; }
    public required string ModelReferences { get; init; }
    public required string Animations { get; init; }
    public required string Customization { get; init; }
    public required string Armor { get; init; }
    public required string ArmorFit { get; init; }
    public required string Voice { get; init; }
    public required string RacialAbilities { get; init; }
    public required string ClientDependencies { get; init; }
    public required string ServerDependencies { get; init; }
    public required string SourceFiles { get; init; }
    public required string Compatibility { get; init; }
    public required string Notes { get; init; }
    public string SnapshotJson { get; init; } = "";

    public string IdLabel => RaceId?.ToString() ?? "Unknown";

    public string Summary => $"{Name}  ·  id {IdLabel}  ·  {Faction}  ·  {ArchiveName}";
}
