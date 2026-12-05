namespace RaceForge.Studio.Data;

public sealed class RaceCatalogEntry
{
    public required string Key { get; init; }
    public int? ChrRacesId { get; init; }
    public required string Name { get; init; }
    public int? AllianceColumn { get; init; }
    public int? FactionId { get; init; }
    public string? ClientFileString { get; init; }
    public int? MaleDisplayId { get; init; }
    public int? FemaleDisplayId { get; init; }
    public string? RacesMdSide { get; init; }
    public required string Source { get; init; }
    public string? Notes { get; init; }

    public string IdLabel => ChrRacesId?.ToString() ?? "Unknown";

    public string Summary
    {
        get
        {
            var side = string.IsNullOrWhiteSpace(RacesMdSide) ? "RACES.md side unknown" : $"RACES.md {RacesMdSide}";
            var column = AllianceColumn is null ? "m_alliance unknown" : $"m_alliance {AllianceColumn}";
            return $"{Name}  ·  ChrRaces {IdLabel}  ·  {column}  ·  {side}";
        }
    }
}
