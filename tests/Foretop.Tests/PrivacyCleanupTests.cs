using Foretop.Core.Api;
using Foretop.Core.Clans;
using Foretop.Core.Data;
using Foretop.Core.Stats;
using Xunit;

namespace Foretop.Tests;

/// <summary>Other players' data goes after 90 days (GDPR right to erasure); your own stays.</summary>
public class PrivacyCleanupTests
{
    private const long Me = 500100200;
    private const long Other = 600300400;

    private static Database NewDb() => new(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));

    /// <summary>"Now" for the cleanup: 100 days ahead, so rows written today are past the 90 days.</summary>
    private static readonly DateTimeOffset Later = DateTimeOffset.UtcNow.AddDays(100);

    private static void Sql(Database db, string sql, params (string Name, object Value)[] args)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        cmd.ExecuteNonQuery();
    }

    private static long Count(Database db, string sql)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>You have one own battle result, which is how the cleanup knows your account.</summary>
    private static void AddOwnResult(Database db) =>
        Sql(db, "INSERT INTO battle_results(battle_key, region, account_id, mode, ship_id, started_at, status) VALUES ('own', 'Eu', $a, 'pvp', 1, 0, 'Ok')",
            ("$a", Me));

    private const string Arena = """
        {"matchGroup":"pvp","mapDisplayName":"spaces/16_OC_bees_to_honey","playerName":"Me",
         "vehicles":[{"name":"Me","shipId":1,"relation":0,"id":10},{"name":"Friend","shipId":2,"relation":1,"id":11},
                     {"name":"Enemy","shipId":3,"relation":2,"id":12}]}
        """;

    private static string Summary() => BattleSummaryCodec.Serialize(
    [
        new PlayerSummary { Name = "Me", Relation = 0, ShipId = 1 },
        new PlayerSummary { Name = "Friend", Relation = 1, ShipId = 2 },
        new PlayerSummary { Name = "Enemy", Relation = 2, ShipId = 3 },
    ]);

    [Fact]
    public void A_clock_far_ahead_deletes_nothing_until_it_has_stayed_there()
    {
        var db = NewDb();
        var history = new BattleHistoryStore(db);
        var start = DateTimeOffset.UtcNow;
        history.Upsert("recent", Region.Eu, DateTime.Now.AddDays(-5), "pvp", "Map", "Me", Arena, Summary());

        // The usual daily runs: nothing is old enough, nothing waits.
        Assert.NotNull(PrivacyCleanup.RunIfClockPlausible(db, out var skipped, start));
        Assert.Null(skipped);
        Assert.Equal(0, PrivacyCleanup.RunIfClockPlausible(db, out skipped, start.AddDays(1))!.BattlesCleared);
        Assert.Null(skipped);

        // The clock shows a date 200 days ahead (wrong year, empty clock battery): the battle would count as old.
        var wrong = start.AddDays(200);
        Assert.Null(PrivacyCleanup.RunIfClockPlausible(db, out skipped, wrong));
        Assert.Contains("nothing is deleted", skipped);
        Assert.Null(PrivacyCleanup.RunIfClockPlausible(db, out skipped, wrong.AddHours(1))); // a restart right away changes nothing
        Assert.NotNull(skipped);
        Assert.False(history.GetByKey("recent")!.OthersRemoved);

        // Windows corrects the clock: the cleanup carries on as before and the battle is still complete.
        Assert.Equal(0, PrivacyCleanup.RunIfClockPlausible(db, out skipped, start.AddDays(2))!.BattlesCleared);
        Assert.Null(skipped);
        Assert.Contains("Enemy", history.GetByKey("recent")!.ArenaJson);
    }

    [Fact]
    public void After_a_long_break_the_cleanup_runs_once_the_date_is_confirmed()
    {
        var db = NewDb();
        var history = new BattleHistoryStore(db);
        var start = DateTimeOffset.UtcNow;
        history.Upsert("old", Region.Eu, DateTime.Now.AddDays(-5), "pvp", "Map", "Me", Arena, Summary());
        Assert.NotNull(PrivacyCleanup.RunIfClockPlausible(db, out _, start));

        // Foretop was not used for 200 days. The first run only notes the date ...
        var back = start.AddDays(200);
        Assert.Null(PrivacyCleanup.RunIfClockPlausible(db, out var skipped, back));
        Assert.NotNull(skipped);
        Assert.False(history.GetByKey("old")!.OthersRemoved);

        // ... and the next day's run (or the next start) removes what is past the 90 days.
        var r = PrivacyCleanup.RunIfClockPlausible(db, out skipped, back.AddDays(1));
        Assert.Null(skipped);
        Assert.Equal(1, r!.BattlesCleared);
        Assert.True(history.GetByKey("old")!.OthersRemoved);

        // From then on the daily runs are ordinary again.
        Assert.NotNull(PrivacyCleanup.RunIfClockPlausible(db, out skipped, back.AddDays(2)));
        Assert.Null(skipped);
    }

    [Fact]
    public void An_old_battle_keeps_only_your_own_entry_and_a_recent_one_is_untouched()
    {
        var db = NewDb();
        var history = new BattleHistoryStore(db);
        history.Upsert("old", Region.Eu, DateTime.Now.AddDays(-120), "pvp", "Map", "Me", Arena, Summary());
        history.Upsert("new", Region.Eu, DateTime.Now, "pvp", "Map", "Me", Arena, Summary());

        var r = PrivacyCleanup.Run(db, DateTimeOffset.UtcNow);

        Assert.Equal(1, r.BattlesCleared);
        var old = history.GetByKey("old")!;
        Assert.True(old.OthersRemoved);
        Assert.DoesNotContain("Enemy", old.ArenaJson);
        Assert.DoesNotContain("Friend", old.ArenaJson);
        Assert.Contains("\"Me\"", old.ArenaJson);
        Assert.Contains("bees_to_honey", old.ArenaJson);
        Assert.Equal(["Me"], BattleSummaryCodec.Deserialize(old.SummaryJson).Select(p => p.Name));
        Assert.Equal("Map", old.Map);
        Assert.True(Core.Game.ArenaInfoParser.TryParse(old.ArenaJson, out var info, out _));
        Assert.Equal("Me", Assert.Single(info!.Vehicles).Name);

        var recent = history.GetByKey("new")!;
        Assert.False(recent.OthersRemoved);
        Assert.Equal(3, BattleSummaryCodec.Deserialize(recent.SummaryJson).Count);

        // Running again finds nothing new; opening the replay of the old battle does not bring the others back.
        Assert.Equal(0, PrivacyCleanup.Run(db, DateTimeOffset.UtcNow).BattlesCleared);
        history.Upsert("old", Region.Eu, DateTime.Now.AddDays(-120), "pvp", "Map", "Me", Arena, Summary(), source: "file");
        Assert.Single(BattleSummaryCodec.Deserialize(history.GetByKey("old")!.SummaryJson));
    }

    [Fact]
    public void Old_snapshots_and_names_of_other_players_go_yours_stay()
    {
        var db = NewDb();
        AddOwnResult(db);
        var snaps = new SnapshotStore(db);
        snaps.AddIfChanged(Region.Eu, Me, new StatTotals(10, 5, 0, 0, 1000, 100, 1, 1, 0));
        snaps.AddIfChanged(Region.Eu, Other, new StatTotals(20, 9, 0, 0, 2000, 200, 2, 2, 0));
        var accounts = new AccountStore(db);
        accounts.Put(Region.Eu, "me", Me, "Me");
        accounts.Put(Region.Eu, "other", Other, "Other");
        accounts.Put(Region.Eu, "nobody", null, "nobody");

        var fresh = PrivacyCleanup.Run(db, DateTimeOffset.UtcNow);
        Assert.Equal(0, fresh.Total);

        var r = PrivacyCleanup.Run(db, Later);
        Assert.Equal(1, r.Snapshots);
        Assert.Equal(2, r.Accounts);
        Assert.Single(snaps.GetAll(Region.Eu, Me));
        Assert.Empty(snaps.GetAll(Region.Eu, Other));
        var left = accounts.Get(Region.Eu, ["me", "other", "nobody"]);
        Assert.Equal(["me"], left.Keys);
    }

    [Fact]
    public void Clan_departures_are_kept_for_90_days_and_untracked_clans_nobody_checked_go()
    {
        var db = NewDb();
        var clans = new ClanStore(db);
        var start = DateTimeOffset.UtcNow.AddDays(-200);
        clans.Record(Region.Eu, 1, "OLD", "Old clan", [new ClanMember(Other, "Other", "commander", null)], start);
        clans.Record(Region.Eu, 2, "TRK", "Tracked", [new ClanMember(Me, "Me", "private", null), new ClanMember(Other, "Other", "private", null)], start);
        clans.SetTracked(Region.Eu, 2, true);
        clans.Record(Region.Eu, 2, "TRK", "Tracked", [new ClanMember(Me, "Me", "private", null)], DateTimeOffset.UtcNow.AddDays(-100)); // Other left 100 days ago
        clans.Record(Region.Eu, 2, "TRK", "Tracked", [new ClanMember(Me, "Me", "private", null)], DateTimeOffset.UtcNow);
        clans.Record(Region.Eu, 3, "NEW", "New clan", [new ClanMember(Other, "Other", "private", null)], DateTimeOffset.UtcNow.AddDays(-10));
        clans.Record(Region.Eu, 3, "NEW", "New clan", [], DateTimeOffset.UtcNow); // Other left today

        var r = PrivacyCleanup.Run(db, DateTimeOffset.UtcNow);

        Assert.Equal(2, r.ClanMembers);  // the old clan's member and the departure from 100 days ago
        Assert.Equal(1, r.Clans);
        Assert.Null(clans.Get(Region.Eu, 1));
        Assert.Empty(clans.Left(Region.Eu, 2));
        Assert.NotNull(clans.Get(Region.Eu, 2));
        Assert.Single(clans.Left(Region.Eu, 3));
        Assert.Equal(2, Count(db, "SELECT COUNT(*) FROM clan_members"));
    }

    [Fact]
    public void Log_archives_older_than_90_days_go()
    {
        var dir = Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        var now = DateTimeOffset.UtcNow;
        var old = Path.Combine(dir, $"logs-{now.AddMonths(-5):yyyy-MM}.zip");
        var recent = Path.Combine(dir, $"logs-{now.AddMonths(-1):yyyy-MM}.zip");
        var other = Path.Combine(dir, "notes.zip");
        foreach (var f in new[] { old, recent, other }) File.WriteAllText(f, "x");

        var r = PrivacyCleanup.Run(NewDb(), now, dir);

        Assert.Equal(1, r.LogArchives);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void An_unreadable_roster_is_replaced_by_an_empty_one(string json) =>
        Assert.Equal("""{"vehicles":[]}""", PrivacyCleanup.OwnArena(json));
}
