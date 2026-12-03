using System.Globalization;

namespace Foretop.Core.Stats;

/// <summary>
/// The texts for a ship's tier and class, in one place: tier numerals, class names and class codes. They were written
/// out in several view models before, with different results for tier 11.
/// </summary>
public static class ShipLabels
{
    /// <summary>Roman numeral of a tier; tier 11 (superships) is "XI". Any other number is shown as it is.</summary>
    public static string Roman(int tier) => tier switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X",
        11 => "XI", _ => tier.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The tier as ship lists and team tables show it: the numeral, and ★ for tier 11 as in the game.</summary>
    public static string TierMark(int tier) => tier == 11 ? "★" : Roman(tier);

    /// <summary>"DD", "CA", "BB", "CV", "SS"; "?" for an unknown class.</summary>
    public static string ClassShort(ShipClass c) => c switch
    {
        ShipClass.Destroyer => "DD",
        ShipClass.Cruiser => "CA",
        ShipClass.Battleship => "BB",
        ShipClass.AirCarrier => "CV",
        ShipClass.Submarine => "SS",
        _ => "?",
    };

    /// <summary>
    /// One ship's class from the game's own name for it ("AirCarrier" → "Aircraft carrier"). The other names read well
    /// as they are, and so does one Foretop does not know (the game adds classes, such as "Auxiliary").
    /// </summary>
    public static string ClassName(string species) => species == "AirCarrier" ? "Aircraft carrier" : species;

    /// <summary>The class as a group of ships ("Destroyers"); null for an unknown class, which each list names itself.</summary>
    public static string? ClassPlural(ShipClass c) => c switch
    {
        ShipClass.Destroyer => "Destroyers",
        ShipClass.Cruiser => "Cruisers",
        ShipClass.Battleship => "Battleships",
        ShipClass.AirCarrier => "Aircraft carriers",
        ShipClass.Submarine => "Submarines",
        _ => null,
    };
}
