namespace Foretop.Core.Game;

public enum BattleType
{
    Unknown,
    Random,
    Ranked,
    Clan,
    Coop,
    Operation,
    Event,
    Brawl,
    Training,
}

public static class BattleTypes
{
    /// <summary>Maps tempArenaInfo "matchGroup" values. Unknown groups keep their raw name in the UI.</summary>
    public static BattleType FromMatchGroup(string? matchGroup) => matchGroup?.ToLowerInvariant() switch
    {
        "pvp" => BattleType.Random,
        "ranked" => BattleType.Ranked,
        "clan" => BattleType.Clan,
        "pve" => BattleType.Coop,
        "pve_premade" or "operation" => BattleType.Operation,
        "event" => BattleType.Event,
        "brawl" or "clan_brawl" => BattleType.Brawl,
        "training" => BattleType.Training,
        _ => BattleType.Unknown,
    };

    public static string Label(BattleType type, string? rawMatchGroup = null) => type switch
    {
        BattleType.Random => "Random Battle",
        BattleType.Ranked => "Ranked Battle",
        BattleType.Clan => "Clan Battle",
        BattleType.Coop => "Co-op Battle",
        BattleType.Operation => "Operation",
        BattleType.Event => "Event Battle",
        BattleType.Brawl => "Brawl",
        BattleType.Training => "Training Room",
        _ => string.IsNullOrEmpty(rawMatchGroup) ? "Unknown battle type" : $"Battle ({rawMatchGroup})",
    };

    /// <summary>
    /// The game mode from the "scenario" of the arena file ("domination_3point" → "Domination"). Null for a scenario
    /// Foretop does not know: a raw internal name would say nothing to the player.
    /// </summary>
    public static string? ScenarioLabel(string? scenario)
    {
        var s = scenario?.Trim().ToLowerInvariant() ?? "";
        if (s.StartsWith("domination", StringComparison.Ordinal)) return "Domination";
        if (s.StartsWith("epicenter", StringComparison.Ordinal)) return "Epicenter";
        if (s.StartsWith("arms_race", StringComparison.Ordinal) || s.StartsWith("armsrace", StringComparison.Ordinal)) return "Arms Race";
        return null;
    }

    /// <summary>Map names from the game texts (set once ship data is loaded); keys like "28_naval_mission".</summary>
    public static IReadOnlyDictionary<string, string>? MapNames { get; set; }

    public static string PrettyMapName(string? mapDisplayName) => PrettyMapName(mapDisplayName, MapNames);

    public static string PrettyMapName(string? mapDisplayName, IReadOnlyDictionary<string, string>? names)
    {
        if (string.IsNullOrWhiteSpace(mapDisplayName)) return "Unknown map";
        var s = mapDisplayName;
        var slash = s.LastIndexOf('/');
        if (slash >= 0) s = s[(slash + 1)..];
        if (names is not null &&(names.TryGetValue(s, out var name) || names.TryGetValue(s.ToLowerInvariant(), out name)))
            return name;
        var i = 0;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        if (i > 0 && i < s.Length && s[i] == '_') s = s[(i + 1)..];
        return s.Replace('_', ' ');
    }
}
