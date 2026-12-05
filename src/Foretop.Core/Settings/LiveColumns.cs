namespace Foretop.Core.Settings;

/// <summary>
/// The keys of <see cref="AppSettings.HiddenLiveColumns"/>: the headers of the statistics columns of Live Battle
/// ("BATTLES", "WR", "DMG", "XP", "PR", "KARMA", "7 DAYS") and the two lines of every cell.
/// </summary>
public static class LiveColumns
{
    /// <summary>The line "in this ship" is off.</summary>
    public const string ShipLine = "SHIP LINE";

    /// <summary>The line "whole account" is off.</summary>
    public const string AccountLine = "ACCOUNT LINE";

    /// <summary>Up to 1.13 the statistics in the ship of the battle were four columns of their own.</summary>
    private static readonly string[] ShipColumnsBefore114 = ["SHIP BTL", "SHIP WR", "SHIP DMG", "SHIP PR"];

    /// <summary>
    /// The hidden columns as this version understands them. Settings of 1.13 and earlier name the four ship columns:
    /// they are now the ship line of the other columns, so that line is off only where all four were off. A single
    /// hidden ship column has no counterpart any more and shows again.
    /// </summary>
    public static HashSet<string> Migrate(IEnumerable<string>? hidden)
    {
        var set = new HashSet<string>(hidden ?? [], StringComparer.OrdinalIgnoreCase);
        var allShipColumnsOff = ShipColumnsBefore114.All(set.Contains);
        foreach (var key in ShipColumnsBefore114) set.Remove(key);
        if (allShipColumnsOff) set.Add(ShipLine);
        return set;
    }
}
