namespace RaceForge.Studio.Services;

public sealed record RaceStartZone(string Name, string Side, int Map, int Zone, double X, double Y, double Z, double Facing);

/// <summary>3.3.5 starting places the player can pick before export. Custom lets them type map, zone, and coordinates.</summary>
public static class RaceStartZones
{
    public static IReadOnlyList<RaceStartZone> All { get; } =
    [
        new("Northshire Abbey (Human)", "Alliance", 0, 12, -8949.95, -132.493, 83.5312, 0),
        new("Coldridge Valley (Dwarf)", "Alliance", 0, 1, -6240.32, 331.033, 382.758, 6.17716),
        new("Shadowglen (Night Elf)", "Alliance", 1, 141, 10311.3, 831.463, 1326.41, 5.69632),
        new("Ammen Vale (Draenei)", "Alliance", 530, 3526, -3961.64, -13931.2, 100.615, 2.08364),
        new("Valley of Trials (Orc)", "Horde", 1, 14, -618.518, -4251.67, 38.718, 0),
        new("Red Cloud Mesa (Tauren)", "Horde", 1, 215, -2917.58, -257.98, 52.9968, 0),
        new("Deathknell (Undead)", "Horde", 0, 85, 1676.71, 1677.85, 121.67, 2.70526),
        new("Sunstrider Isle (Blood Elf)", "Horde", 530, 3431, 10349.6, -6357.29, 33.4048, 5.28844),
        new("Custom coordinates", "", 0, 0, 0, 0, 0, 0)
    ];

    public static IEnumerable<RaceStartZone> ForSide(string faction) =>
        All.Where(zone => zone.Side.Length == 0 || zone.Side.Equals(faction, StringComparison.OrdinalIgnoreCase));
}
