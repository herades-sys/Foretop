namespace Foretop.Core.Replays;

/// <summary>One ship in the battle. Relation: 0 = the recording player, 1 = ally, 2 = enemy (as in the arena info).</summary>
public sealed record ReplayPlayer(string Name, long ShipId, int Relation, int VehicleId, long AccountId, string? ClanTag)
{
    /// <summary>The id chat lines name as sender; 0 when the replay has no chat to find it from.</summary>
    public long AvatarId { get; init; }
    public bool IsSelf => Relation == 0;
    public bool IsEnemy => Relation == 2;
}

/// <summary>Position in world units (X east, Z north) and heading in radians.</summary>
public readonly record struct TrackPoint(float T, float X, float Z, float Yaw);

public readonly record struct ValuePoint(float T, float Value);

/// <summary>A span in which the recording client saw the ship (it is sent only while spotted or near).</summary>
public readonly record struct Visibility(float From, float To);

public sealed record ReplayDeath(float T, int Victim, int Killer, int Reason);

/// <summary>
/// A chat line the recording client received. Channel is the game's namespace ("battle_common" = all,
/// "battle_team" = team); Sender is null when the id matches no player (system lines).
/// </summary>
public sealed record ReplayChat(float T, long SenderId, ReplayPlayer? Sender, string Channel, string Text)
{
    public bool IsTeam => Channel.Contains("team", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A capture point; Label is the in-game letter from its control-point index ("" for other zone kinds).</summary>
public sealed record ReplayZone(int EntityId, float X, float Z, float Radius, string Label, IReadOnlyList<(float T, int Team)> Owners, float From, float To)
{
    /// <summary>The point's capture state as it changed, oldest first; empty when the replay did not carry it.</summary>
    public IReadOnlyList<CaptureState> Capture { get; init; } = [];

    public int OwnerAt(float t)
    {
        var team = -1;
        foreach (var (ot, tm) in Owners) { if (ot <= t) team = tm; else break; }
        return team;
    }

    /// <summary>The capture state at <paramref name="t"/>; null before the first one or without any.</summary>
    public CaptureState? CaptureAt(float t)
    {
        CaptureState? state = null;
        foreach (var c in Capture) { if (c.T <= t) state = c; else break; }
        return state;
    }
}

/// <summary>
/// A capture point's state from the game's capture logic: Progress (0…1) is how far <see cref="InvaderTeam"/> (a team
/// id, -1 for none) has taken the point; BothInside means both teams are in it, which stops the capture.
/// </summary>
public readonly record struct CaptureState(float T, float Progress, int InvaderTeam, bool HasInvaders, bool BothInside);

/// <summary>A team's score (team id as in <see cref="ReplayData.SelfTeam"/>) from replay time T on.</summary>
public readonly record struct TeamScore(float T, int Team, int Score);

public sealed record ReplaySmoke(int EntityId, float From, float To, float Radius, IReadOnlyList<(float X, float Z)> Points);

public sealed class ReplayData
{
    public required string MapSpace { get; init; }          // "spaces/28_naval_mission"
    public required string MapDisplayName { get; init; }    // "28_naval_mission"
    public required string PlayerName { get; init; }
    public required string PlayerVehicle { get; init; }
    public required string MatchGroup { get; init; }
    public required string Scenario { get; init; }
    public DateTime? StartedAt { get; init; }
    public string? ClientVersion { get; init; }
    public float Duration { get; init; }

    public required IReadOnlyList<ReplayPlayer> Players { get; init; }

    /// <summary>Team id of the recording player (capture point owners use team ids); -1 when unknown.</summary>
    public int SelfTeam { get; init; } = -1;
    public required IReadOnlyDictionary<int, List<TrackPoint>> Tracks { get; init; }
    public required IReadOnlyDictionary<int, List<Visibility>> Seen { get; init; }
    public required IReadOnlyDictionary<int, List<ValuePoint>> Health { get; init; }
    public required IReadOnlyDictionary<int, float> MaxHealth { get; init; }
    public required IReadOnlyList<ReplayDeath> Deaths { get; init; }
    public required IReadOnlyList<ReplayZone> Zones { get; init; }
    public required IReadOnlyList<ReplaySmoke> Smokes { get; init; }
    public IReadOnlyList<ReplayChat> Chat { get; init; } = [];

    /// <summary>The game's battle-result data (packet 0x22), written at the end of the recording; null if the replay has none.</summary>
    public string? ResultsJson { get; init; }

    /// <summary>The recording player's account id (header block 2), when present.</summary>
    public long? SelfAccountId { get; init; }

    /// <summary>In-game clock (seconds left) by replay time; empty when the replay did not carry it.</summary>
    public required IReadOnlyList<ValuePoint> TimeLeft { get; init; }

    /// <summary>
    /// The teams' scores as they changed (the battle's missions state), oldest first; empty when the battle type keeps
    /// no score or the replay did not carry it.
    /// </summary>
    public IReadOnlyList<TeamScore> Scores { get; init; } = [];

    /// <summary>The score that wins the battle (1,000 in a Random battle); null when the replay names none.</summary>
    public int? WinScore { get; init; }

    /// <summary>The team id the game named the winner at the end; null when the recording stops before the result.</summary>
    public int? WinnerTeam { get; init; }

    /// <summary>When the game named the winner (replay time); null without a result.</summary>
    public float? ResultAt { get; init; }

    /// <summary>A team's score at <paramref name="t"/>; null before its first score or when the replay carries none.</summary>
    public int? ScoreAt(int team, float t)
    {
        int? score = null;
        foreach (var s in Scores) { if (s.T > t) break; if (s.Team == team) score = s.Score; }
        return score;
    }

    /// <summary>Things the decoder could not read; the rest of the replay is still shown.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    public ReplayPlayer? Self => Players.FirstOrDefault(p => p.IsSelf);
    public ReplayPlayer? ByVehicle(int id) => Players.FirstOrDefault(p => p.VehicleId == id);
}
