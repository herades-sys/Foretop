namespace Foretop.Core.GameData;

// Compact ship data extracted from the game client once per build (see ShipExtractor). Plain records so it
// serialises to JSON. Every value is read from the game files unless the property says "calculated".
// A missing value is null, never 0 or an estimate.

public sealed record ShipDataSet
{
    public required string Build { get; init; }
    public required DateTimeOffset ExtractedAt { get; init; }
    public required List<ShipData> Ships { get; init; }
    public required Dictionary<string, UpgradeData> Upgrades { get; init; }
    /// <summary>Map names from the game texts, keyed by the space name in lower case (e.g. "28_naval_mission").</summary>
    public Dictionary<string, string> Maps { get; init; } = [];
    public int FormatVersion { get; init; } = ShipExtractor.FormatVersion;
}

public sealed record ShipData
{
    public required string Name { get; init; }          // GameParams key, e.g. PJSB018_Yamato_1944
    public required string Index { get; init; }         // short code, e.g. PJSB018
    public long Id { get; init; }                       // same number as the Wargaming API ship_id
    public required string DisplayName { get; init; }
    public string? Description { get; init; }
    public string? Year { get; init; }
    public required string Nation { get; init; }        // game key, e.g. Japan
    public required string NationName { get; init; }
    public required string Species { get; init; }       // Destroyer, Cruiser, Battleship, AirCarrier, Submarine
    public int Tier { get; init; }
    public required string Group { get; init; }         // raw GameParams group
    public required string Availability { get; init; }  // Tech tree, Premium, Special, Supership, …
    public bool Obtainable { get; init; }

    /// <summary>
    /// A ship the game marks as in testing (group demoWithoutStats / demoWithoutStatsPrem). Only its identity is
    /// extracted: no characteristics, damage, armour, modules or equipment, and no player statistics are shown for it.
    /// </summary>
    public bool IsTestShip { get; init; }
    public bool IsPaperShip { get; init; }
    public double? Length { get; init; }                // metres (hull size[0])
    public required List<ModuleData> Modules { get; init; }
    public required ShipConfig Stock { get; init; }
    public required ShipConfig Top { get; init; }
    public required List<ConsumableSlot> Consumables { get; init; }
    public required List<UpgradeSlot> UpgradeSlots { get; init; }
    public required List<ArmourPlate> Armour { get; init; }
    public string? HullModel { get; init; }             // .model path of the top hull, for the armour geometry
    public HullBox? Hull { get; init; }                 // the box around that model, for drawings from above
}

public sealed record ModuleData(string Name, string DisplayName, string Type, string? Prev, long? CostXP, long? CostCR, bool InStock, bool InTop);

/// <summary>One module configuration (stock or fully upgraded).</summary>
public sealed record ShipConfig
{
    public double? HitPoints { get; init; }
    public double? MaxSpeed { get; init; }              // knots
    public double? TurningRadius { get; init; }         // m
    public double? RudderTime { get; init; }            // s, as shown in port
    public double? DetectSea { get; init; }             // km
    public double? DetectAir { get; init; }
    public double? DetectFiringInSmoke { get; init; }
    public double? TorpedoProtection { get; init; }     // % damage reduction
    public double? EnginePower { get; init; }           // hp
    public double? ArmourMin { get; init; }             // mm, hull plates
    public double? ArmourMax { get; init; }
    public MainBattery? Main { get; init; }
    public Secondaries? Secondary { get; init; }
    public TorpedoArmament? Torpedoes { get; init; }
    public AntiAir? AntiAir { get; init; }
    public bool HasAircraft { get; init; }
    public List<string> ModuleNames { get; init; } = [];
}

public sealed record MainBattery
{
    public required string GunName { get; init; }
    public required List<TurretGroup> Turrets { get; init; } // e.g. 3 turrets × 3 barrels
    public int Guns { get; init; }
    public double Calibre { get; init; }                // mm
    public double Reload { get; init; }                 // s
    public double? Turn180 { get; init; }               // s
    public double Range { get; init; }                  // km
    public double? Dispersion { get; init; }            // m at max range
    public double? Sigma { get; init; }
    public required List<ShellData> Shells { get; init; }
    public required List<ArmourPlate> TurretArmour { get; init; }
    /// <summary>Every turret with its place and firing sector, in the game's order (HP_…_1, _2, …).</summary>
    public List<GunMount> Mounts { get; init; } = [];
}

public sealed record TurretGroup(int Count, int Barrels);

/// <summary>
/// One mount. The sector is GameParams': degrees from the way the mount faces at rest, positive toward starboard
/// (clockwise seen from above); <see cref="SectorFrom"/> greater than <see cref="SectorTo"/> runs through 0 (210 to
/// 150 is 150 to either side), and both 0 is all round. A dead zone is a part of the sector the mount cannot fire
/// into. Where the mount stands and which way it faces at rest come from the hull model (<see cref="ModelNodes"/>):
/// metres from the model's origin toward the bow (<see cref="X"/>) and to starboard (<see cref="Z"/>), and degrees from
/// the bow, positive toward starboard (<see cref="Yaw"/>); all three are missing where the model could not be read.
/// A direction of fire over the ship is therefore <see cref="Yaw"/> plus an angle of the sector.
/// </summary>
public sealed record GunMount(string Id, int Barrels, double SectorFrom, double SectorTo, List<SectorRange> DeadZones)
{
    public double? X { get; init; }
    public double? Z { get; init; }
    public double? Yaw { get; init; }

    /// <summary>Degrees the mount can train through, dead zones included.</summary>
    public double Sweep => SectorRange.Width(SectorFrom, SectorTo);

    /// <summary>Degrees the mount can fire into: the sector without its dead zones.</summary>
    public double Arc => Math.Max(0, Sweep - DeadZones.Sum(z => Math.Min(Sweep, SectorRange.Width(z.From, z.To))));
}

public sealed record SectorRange(double From, double To)
{
    /// <summary>The width of a sector in degrees: 360 for 0 to 0, through 0 where From is the greater.</summary>
    public static double Width(double from, double to)
    {
        if (from == to) return 360;
        var w = to - from;
        while (w <= 0) w += 360;
        return Math.Min(w, 360);
    }
}

public sealed record ShellData
{
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Type { get; init; }          // AP, HE, CS (SAP)
    public double Damage { get; init; }
    public double Velocity { get; init; }               // m/s
    public double Mass { get; init; }                   // kg
    public double Diameter { get; init; }               // m
    public double Krupp { get; init; }
    public double AirDrag { get; init; }
    public double? FuseDelay { get; init; }             // s
    public double? FuseThreshold { get; init; }         // mm
    public double? RicochetAt { get; init; }            // degrees
    public double? AlwaysRicochetAt { get; init; }
    public double? Normalization { get; init; }
    public bool Capped { get; init; }
    public double? FireChance { get; init; }            // 0..1
    public double? HePenetration { get; init; }         // mm
    public double? SapPenetration { get; init; }        // mm
}

public sealed record Secondaries(string Summary, double Range, List<GunGroup> Groups)
{
    public double? Sigma { get; init; }
}

/// <summary>Mounts of one kind of secondary gun. Reload (s), the shell and the dispersion at maximum range (m) are null where the data has none.</summary>
public sealed record GunGroup(int Mounts, int Barrels, double Calibre, string GunName)
{
    public double? Reload { get; init; }
    public ShellData? Shell { get; init; }
    public double? Dispersion { get; init; }
}

public sealed record TorpedoArmament
{
    public required List<TurretGroup> Launchers { get; init; }
    public double Reload { get; init; }
    public required string TorpedoName { get; init; }
    public double Damage { get; init; }
    public double Speed { get; init; }                  // knots
    public double Range { get; init; }                  // km
    public double? Detectability { get; init; }         // km
    public double? FloodChance { get; init; }           // %
    public List<GunMount> Mounts { get; init; } = [];
}

public sealed record AntiAir(double ShortDps, double MediumDps, double LongDps, double MaxRange, int FlakClouds, double FlakDamage)
{
    /// <summary>The continuous-damage zones, the outermost first.</summary>
    public List<AaZone> Zones { get; init; } = [];
    /// <summary>The distances between which flak bursts appear, km.</summary>
    public double? FlakFrom { get; init; }
    public double? FlakTo { get; init; }
}

/// <summary>One zone of continuous anti-aircraft damage: "far", "medium" or "near", damage per second, hit chance 0..1, distances in km.</summary>
public sealed record AaZone(string Band, double Dps, double HitChance, double MinRange, double MaxRange);

public sealed record ConsumableSlot(int Slot, List<ConsumableOption> Options);

public sealed record ConsumableOption(string Name, string Variant, string DisplayName, string? Type, int? Charges, double? Reload, double? WorkTime);

public sealed record UpgradeSlot(int Slot, List<string> Options);

public sealed record UpgradeData(string Name, string DisplayName, int Slot, int Type, bool ShipSpecific, List<string> Effects, long? CostCR);

/// <summary>One armour plate: GameParams key = (layer &lt;&lt; 16) | material.</summary>
public sealed record ArmourPlate(int Key, int Layer, int Material, string MaterialName, string Title, double Thickness, string Zone);
