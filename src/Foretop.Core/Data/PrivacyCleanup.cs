using System.Globalization;
using System.Text.Json.Nodes;
using Foretop.Core.Api;
using Foretop.Core.Stats;

namespace Foretop.Core.Data;

/// <summary>What one <see cref="PrivacyCleanup.Run"/> removed.</summary>
public sealed record PrivacyCleanupResult(
    DateTimeOffset At, int BattlesCleared, int Snapshots, int Accounts, int ClanMembers, int Clans, int LogArchives)
{
    /// <summary>Copies of the database from before a format change (<see cref="Database.MigrationBackup"/>) and
    /// damaged databases that were set aside at a start (<see cref="DatabaseRecovery"/>).</summary>
    public int DatabaseCopies { get; init; }

    /// <summary>Recently viewed profiles and searches that left the lists of <see cref="PlayerListStore"/>.</summary>
    public int ListEntries { get; init; }

    public int Total => BattlesCleared + Snapshots + Accounts + ClanMembers + Clans + LogArchives + DatabaseCopies + ListEntries;
}

/// <summary>
/// Removes data about other players once it is older than <see cref="Retention"/> (GDPR right to erasure: a player who
/// deletes their Wargaming account must not stay in Foretop's database for good). Your own account's data stays:
/// battle results, your snapshots and your own entry in each recorded battle. So do your favourite players: you put
/// them on that list and can take them off (<see cref="PlayerListStore"/>). Cached API responses are pruned
/// separately after 30 days (<see cref="ApiCache.Prune"/>).
/// </summary>
public static class PrivacyCleanup
{
    public const int RetentionDays = 90;
    public static readonly TimeSpan Retention = TimeSpan.FromDays(RetentionDays);

    /// <summary>
    /// Accounts with at least one own battle result: these are you (on each server you play). So is the account the
    /// nickname in Settings stands for ($ownRegion, $ownName; both NULL when not given): results exist only for
    /// battles Foretop detected live, and without this somebody who uses Foretop for profiles and replays only lost
    /// their own snapshots after 90 days like anybody else's.
    /// </summary>
    private const string IsOwn =
        "(EXISTS (SELECT 1 FROM battle_results r WHERE r.region = {0}.region AND r.account_id = {0}.account_id)"
        + " OR EXISTS (SELECT 1 FROM accounts me WHERE me.region = $ownRegion AND me.name_key = $ownName"
        + " AND me.region = {0}.region AND me.account_id = {0}.account_id))";

    /// <summary>A step of the clock larger than this since the last cleanup is checked again before anything is deleted.</summary>
    public static readonly TimeSpan MaxClockStep = TimeSpan.FromDays(30);

    /// <summary>How long a large step of the clock must have lasted before the cleanup trusts it.</summary>
    public static readonly TimeSpan ClockConfirmation = TimeSpan.FromHours(12);

    private const string LastRunKey = "privacy.lastRun";
    private const string ClockStepKey = "privacy.clockStepSeen";

    /// <summary>
    /// <see cref="Run"/>, unless the clock cannot be trusted yet. The cleanup deletes for good by the PC's clock, and a
    /// clock that is wrong for a while (an empty clock battery, a wrong year until Windows has set the time) would
    /// remove data that is not old at all. So when the clock is more than <see cref="MaxClockStep"/> past the last
    /// cleanup, nothing is deleted the first time: the step is noted, and the cleanup runs once the clock still says
    /// so <see cref="ClockConfirmation"/> later (after a long break from Foretop that is the next day or the next
    /// start). Returns null with the reason in <paramref name="skipped"/> when it waited.
    /// </summary>
    /// <param name="ownAccount">See <see cref="Run"/>.</param>
    /// <param name="lists">See <see cref="Run"/>.</param>
    public static PrivacyCleanupResult? RunIfClockPlausible(Database db, out string? skipped, DateTimeOffset? now = null, string? logArchiveDir = null,
        (Region Region, string Nickname)? ownAccount = null, PlayerListStore? lists = null)
    {
        skipped = null;
        var at = now ?? DateTimeOffset.UtcNow;
        var t = at.ToUnixTimeSeconds();
        var kv = new KvStore(db);
        long? Read(string key) => kv.Get(key) is { } v && long.TryParse(v.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

        if (Read(LastRunKey) is long last && t - last > (long)MaxClockStep.TotalSeconds)
        {
            var seen = Read(ClockStepKey);
            var confirmed = seen is long s && t - s >= (long)ClockConfirmation.TotalSeconds && t - s <= (long)MaxClockStep.TotalSeconds;
            if (!confirmed)
            {
                // First sight of the step, or the clock moved again since: start the wait from here.
                if (seen is not long first || t < first || t - first > (long)MaxClockStep.TotalSeconds)
                    kv.Set(ClockStepKey, t.ToString(CultureInfo.InvariantCulture));
                skipped = $"the clock is {(t - last) / 86400} days past the last cleanup ({DateTimeOffset.FromUnixTimeSeconds(last):yyyy-MM-dd}); "
                          + $"nothing is deleted until the clock has said so for {ClockConfirmation.TotalHours:0} hours";
                return null;
            }
        }

        var result = Run(db, at, logArchiveDir, ownAccount, lists);
        kv.Set(LastRunKey, t.ToString(CultureInfo.InvariantCulture));
        kv.Set(ClockStepKey, "");
        return result;
    }

    /// <param name="logArchiveDir">Folder of the monthly log zips (logs-yyyy-MM.zip); they can hold player names.</param>
    /// <param name="ownAccount">Your own account as Settings has it (server and nickname): its data is kept like that
    /// of an account with battle results. Null when no nickname is set.</param>
    /// <param name="lists">The running app's lists of viewed players and searches, so it hears of the change; null: the
    /// lists are pruned in the database directly.</param>
    public static PrivacyCleanupResult Run(Database db, DateTimeOffset? now = null, string? logArchiveDir = null,
        (Region Region, string Nickname)? ownAccount = null, PlayerListStore? lists = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var cut = (at - Retention).ToUnixTimeSeconds();
        using var c = db.Open();

        var battles = ClearBattles(c, cut);

        int Delete(string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$cut", cut);
            if (sql.Contains("$ownName", StringComparison.Ordinal))
            {
                var name = ownAccount?.Nickname.Trim();
                var known = !string.IsNullOrEmpty(name);
                cmd.Parameters.AddWithValue("$ownRegion", known ? ownAccount!.Value.Region.ToString() : DBNull.Value);
                cmd.Parameters.AddWithValue("$ownName", known ? name!.ToLowerInvariant() : DBNull.Value); // the way AccountStore keys names
            }
            return cmd.ExecuteNonQuery();
        }

        var snapshots = Delete($"DELETE FROM player_snapshots WHERE taken_at < $cut AND NOT {string.Format(CultureInfo.InvariantCulture, IsOwn, "player_snapshots")}");
        var accounts = Delete($"DELETE FROM accounts WHERE resolved_at < $cut AND (account_id IS NULL OR NOT {string.Format(CultureInfo.InvariantCulture, IsOwn, "accounts")})");
        // Departed members 90 days after Foretop noticed it; current members of a clan not checked for 90 days.
        var members = Delete("DELETE FROM clan_members WHERE COALESCE(left_seen, last_seen) < $cut");
        // An untracked clan nobody looked at for 90 days has no members left in the table; it starts afresh if opened again.
        var clans = Delete("DELETE FROM clans WHERE tracked = 0 AND last_checked < $cut");

        var logs = logArchiveDir is null ? 0 : DeleteOldLogArchives(logArchiveDir, at - Retention);
        return new PrivacyCleanupResult(at, battles, snapshots, accounts, members, clans, logs)
        {
            DatabaseCopies = db.DeleteMigrationBackups(at - Retention) + db.DeleteSetAsideDatabases(at - Retention),
            ListEntries = (lists ?? new PlayerListStore(new KvStore(db))).Prune(at - Retention),
        };
    }

    /// <summary>
    /// Recorded battles older than the retention keep the battle itself (time, map, mode, your ship and your own
    /// statistics) but lose the other players: their names in the roster and their statistics in the summary.
    /// </summary>
    private static int ClearBattles(Microsoft.Data.Sqlite.SqliteConnection c, long cut)
    {
        var due = new List<(long Id, string Arena, string? Summary)>();
        using (var q = c.CreateCommand())
        {
            q.CommandText = """
                SELECT id, arena_json, summary_json, summary_z FROM battles
                WHERE others_removed = 0 AND COALESCE(started_at, detected_at) < $cut
                """;
            q.Parameters.AddWithValue("$cut", cut);
            using var rd = q.ExecuteReader();
            while (rd.Read())
                due.Add((rd.GetInt64(0), rd.GetString(1),
                    !rd.IsDBNull(3) ? Compression.Unpack((byte[])rd.GetValue(3)) : rd.IsDBNull(2) ? null : rd.GetString(2)));
        }
        if (due.Count == 0) return 0;

        using var tx = c.BeginTransaction();
        foreach (var (id, arena, summary) in due)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE battles SET arena_json=$a, summary_json=NULL, summary_z=$z, others_removed=1 WHERE id=$id";
            cmd.Parameters.AddWithValue("$a", OwnArena(arena));
            var own = summary is null ? null : BattleSummaryCodec.Serialize(BattleSummaryCodec.Deserialize(summary).Where(p => p.Relation == 0));
            cmd.Parameters.AddWithValue("$z", own is null ? DBNull.Value : Compression.Pack(own));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return due.Count;
    }

    /// <summary>The arena JSON with only your own vehicle (relation 0) left in "vehicles".</summary>
    internal static string OwnArena(string arenaJson)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(arenaJson); }
        catch (System.Text.Json.JsonException) { return """{"vehicles":[]}"""; }
        if (root is not JsonObject obj) return """{"vehicles":[]}""";
        if (obj["vehicles"] is JsonArray vehicles)
        {
            var keep = vehicles.Where(v => v is JsonObject o && o["relation"] is JsonValue r && r.TryGetValue<int>(out var rel) && rel == 0)
                .Select(v => v!.DeepClone()).ToArray();
            obj["vehicles"] = new JsonArray(keep);
        }
        return obj.ToJsonString();
    }

    /// <summary>Monthly log zips whose whole month lies before <paramref name="before"/>.</summary>
    private static int DeleteOldLogArchives(string dir, DateTimeOffset before)
    {
        if (!Directory.Exists(dir)) return 0;
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "logs-*.zip"))
        {
            var stamp = Path.GetFileNameWithoutExtension(file)["logs-".Length..];
            if (!DateTime.TryParseExact(stamp, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)) continue;
            if (month.AddMonths(1) > before.LocalDateTime) continue;
            try { File.Delete(file); removed++; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }
}
