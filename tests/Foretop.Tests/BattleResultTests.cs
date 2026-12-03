using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Stats;

namespace Foretop.Tests;

public class BattleResultTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 15, 0, 0, 0, TimeSpan.Zero);

    private static StatTotals Totals(int battles, int wins = 0, long damage = 0, int survived = 0) =>
        new(battles, wins, battles - wins, 0, damage, battles * 1000L, battles, survived, 0);

    private static BattleResult Open(string key, StatTotals baseline, int minutes, bool ended = true) =>
        new(key, Region.Eu, 42, ResultModes.Random, 7, T0.AddMinutes(minutes), ended ? T0.AddMinutes(minutes + 15) : null,
            ResultStatus.Pending, baseline, null, null);

    [Fact]
    public void One_more_battle_is_that_battles_result()
    {
        var before = Totals(100, wins: 55, damage: 5_000_000, survived: 40);
        var after = before with { Battles = 101, Wins = 56, Damage = 5_087_310, Xp = before.Xp + 1_650, Frags = 102, Survived = 41 };

        var changed = ResultMath.Apply([Open("a", before, 0)], after, T0.AddMinutes(20));

        var r = Assert.Single(changed);
        Assert.Equal(ResultStatus.Ok, r.Status);
        Assert.Equal(1, r.Result!.Battles);
        Assert.Equal(1, r.Result.Wins);
        Assert.Equal(87_310, r.Result.Damage);
        Assert.Equal(1_650, r.Result.Xp);
        Assert.Equal(2, r.Result.Frags);
        Assert.Equal(1, r.Result.Survived);
    }

    [Fact]
    public void Nothing_counted_yet_changes_nothing()
    {
        var before = Totals(100);
        Assert.Empty(ResultMath.Apply([Open("a", before, 0)], before, T0));
    }

    [Fact]
    public void A_battle_still_running_is_not_resolved()
    {
        Assert.Empty(ResultMath.Apply([Open("a", Totals(100), 0, ended: false)], Totals(101), T0));
    }

    [Fact]
    public void Next_battle_rebases_while_the_previous_one_is_counted()
    {
        // You left battle a early and started b before a was counted: both have the same baseline.
        var b0 = Totals(100);
        var open = new[] { Open("a", b0, 0), Open("b", b0, 5, ended: false) };

        var changed = ResultMath.Apply(open, Totals(101, damage: 40_000), T0.AddMinutes(18));

        Assert.Equal(2, changed.Count);
        Assert.Equal(ResultStatus.Ok, changed[0].Status);
        Assert.Equal("b", changed[1].BattleKey);
        Assert.Equal(ResultStatus.Pending, changed[1].Status);
        Assert.Equal(101, changed[1].Baseline!.Battles); // b's own result is measured from here
    }

    /// <summary>You left a (ship 7) early, played b (ship 8) to the end, and b ended on the server before a did.</summary>
    private static BattleResult[] Overlap(StatTotals baseline, long shipB = 8) =>
        [Open("a", baseline, 0), Open("b", baseline, 5) with { ShipId = shipB }];

    [Fact]
    public void A_later_battle_counted_first_gets_its_own_result_when_the_ships_tell_them_apart()
    {
        var b0 = Totals(100);
        var open = Overlap(b0);
        var now = T0.AddMinutes(25);

        // Ship 8 has one battle more than at b's start, ship 7 none: the counted battle is b.
        var changed = ResultMath.Apply(open, Totals(101, wins: 1, damage: 90_000), now, r => r.ShipId == 8 ? 1 : 0);

        var b = changed.Single(r => r.BattleKey == "b");
        Assert.Equal(ResultStatus.Ok, b.Status);
        Assert.Equal((1, 1, 90_000L), (b.Result!.Battles, b.Result.Wins, b.Result.Damage));
        Assert.Null(b.Extras?.ResultNote);
        var a = changed.Single(r => r.BattleKey == "a");
        Assert.Equal(ResultStatus.Pending, a.Status);
        Assert.Equal(101, a.Baseline!.Battles); // a's own result is measured from here

        // Then a ends on the server: one battle more, and only a is left.
        var later = ResultMath.Apply([a], Totals(102, wins: 1, damage: 100_000), now.AddMinutes(10), r => 1);
        var done = Assert.Single(later);
        Assert.Equal(("a", ResultStatus.Ok, 10_000L, 0), (done.BattleKey, done.Status, done.Result!.Damage, done.Result.Wins));
    }

    [Fact]
    public void The_older_battle_counted_first_is_unchanged_behaviour_without_a_note()
    {
        var changed = ResultMath.Apply(Overlap(Totals(100)), Totals(101, damage: 40_000), T0.AddMinutes(25), r => r.ShipId == 7 ? 1 : 0);

        Assert.Equal(("a", ResultStatus.Ok), (changed[0].BattleKey, changed[0].Status));
        Assert.Null(changed[0].Extras?.ResultNote);
        Assert.Equal(("b", ResultStatus.Pending, 101), (changed[1].BattleKey, changed[1].Status, changed[1].Baseline!.Battles));
    }

    [Theory]
    [InlineData("same ship")]       // both battles in the same ship: its total cannot say which one was counted
    [InlineData("no ship totals")]  // the ship totals could not be fetched
    [InlineData("no ship gained")]  // the ship totals lag behind the account totals
    [InlineData("both gained")]     // contradicts one counted battle
    public void Overlapping_battles_that_cannot_be_told_apart_keep_the_old_rule_with_a_note(string why)
    {
        var open = Overlap(Totals(100), shipB: why == "same ship" ? 7 : 8);
        Func<BattleResult, int?>? gain = why switch
        {
            "no ship totals" => null,
            "no ship gained" => _ => 0,
            _ => _ => 1,
        };

        var changed = ResultMath.Apply(open, Totals(101, damage: 40_000), T0.AddMinutes(25), gain);

        Assert.Equal(("a", ResultStatus.Ok, 40_000L), (changed[0].BattleKey, changed[0].Status, changed[0].Result!.Damage));
        Assert.Equal(ResultMath.UndecidedNote, changed[0].Extras!.ResultNote);
        Assert.Equal(("b", ResultStatus.Pending, 101), (changed[1].BattleKey, changed[1].Status, changed[1].Baseline!.Battles));
        // Totals over both rows stay exact either way.
        Assert.Equal((1, 40_000L), (ResultTotals.Of(changed).Battles, ResultTotals.Of(changed).Damage));
    }

    [Fact]
    public void A_battle_still_running_is_never_the_counted_one()
    {
        // b is still being played: only a can be in the totals, whatever the ship totals say; no note either.
        var b0 = Totals(100);
        var open = new[] { Open("a", b0, 0), Open("b", b0, 5, ended: false) with { ShipId = 8 } };
        Assert.Null(ResultMath.Overlapping(open, Totals(101)));

        var changed = ResultMath.Apply(open, Totals(101), T0.AddMinutes(18), r => r.ShipId == 8 ? 1 : 0);

        Assert.Equal(("a", ResultStatus.Ok), (changed[0].BattleKey, changed[0].Status));
        Assert.Null(changed[0].Extras?.ResultNote);
    }

    [Fact]
    public void Two_battles_counted_at_once_are_combined_not_split()
    {
        var b0 = Totals(100);
        var open = new[] { Open("a", b0, 0), Open("b", b0, 5) };

        var changed = ResultMath.Apply(open, Totals(102, wins: 1, damage: 130_000), T0.AddMinutes(30));

        Assert.Equal(ResultStatus.Combined, changed[0].Status);
        Assert.Equal(2, changed[0].Result!.Battles);
        Assert.Equal(ResultStatus.Merged, changed[1].Status);
        Assert.Null(changed[1].Result);
        // Totals over both rows stay exact.
        var sum = ResultTotals.Of(changed);
        Assert.Equal(2, sum.Battles);
        Assert.Equal(130_000, sum.Damage);
    }

    [Fact]
    public void Session_ends_at_a_gap_of_more_than_an_hour()
    {
        BattleResult At(int minutes) => Open("k" + minutes, Totals(1), minutes);
        var newestFirst = new[] { At(300), At(270), At(230), At(100), At(80) };

        var session = ResultMath.Session(newestFirst, TimeSpan.FromHours(1));

        Assert.Equal(3, session.Count); // 230 → 100 is more than an hour apart
    }

    [Fact]
    public void Totals_skip_rows_without_values_and_count_pending()
    {
        var ok = Open("a", Totals(1), 0) with { Status = ResultStatus.Ok, Result = Totals(1, wins: 1, damage: 50_000, survived: 1) };
        var pending = Open("b", Totals(1), 20);
        var none = Open("c", Totals(1), 40) with { Status = ResultStatus.Unavailable, Baseline = null };

        var t = ResultTotals.Of([ok, pending, none]);

        Assert.Equal(1, t.Battles);
        Assert.Equal(100.0, t.WinRate);
        Assert.Equal(50_000, t.AvgDamage);
        Assert.Equal(1, t.Pending);
    }

    [Theory]
    [InlineData("pvp", "pvp")]
    [InlineData("ranked", "rank_solo")]
    [InlineData("pve", "pve")]
    [InlineData("clan", null)]
    [InlineData("pve_premade", null)]
    public void Modes_with_api_totals(string matchGroup, string? mode) =>
        Assert.Equal(mode, ResultModes.FromMatchGroup(matchGroup));

    [Fact]
    public void Several_results_are_written_together()
    {
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var a = Open("a", Totals(100), 0);
        var b = Open("b", Totals(100), 20);
        store.UpsertMany([a, b]);
        Assert.Equal(2, store.Open(Region.Eu, 42).Count);
        // A row that cannot be written (null key violates NOT NULL) rolls back the whole set: nothing half-applied.
        var bad = Open(null!, Totals(1), 40);
        Assert.ThrowsAny<Exception>(() => store.UpsertMany([a with { Status = ResultStatus.Ok, Result = Totals(1), ResolvedAt = T0 }, bad]));
        Assert.Equal(ResultStatus.Pending, store.Get("a")!.Status);
    }

    [Fact]
    public void Store_keeps_baseline_and_result()
    {
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var r = Open("a", Totals(100, wins: 50), 0);
        store.Upsert(r);
        Assert.Single(store.Open(Region.Eu, 42));

        store.Upsert(r with { Status = ResultStatus.Ok, Result = Totals(1, wins: 1, damage: 77_000), ResolvedAt = T0.AddMinutes(16) });

        var back = store.Get("a")!;
        Assert.Equal(ResultStatus.Ok, back.Status);
        Assert.Equal(100, back.Baseline!.Battles);
        Assert.Equal(77_000, back.Result!.Damage);
        Assert.Empty(store.Open(Region.Eu, 42));
        Assert.Single(store.Since(T0.AddHours(-1)));
    }

    [Fact]
    public void All_results_by_battle_key_carry_the_battle_rating()
    {
        // Battle History joins these to the recorded battles for the YOUR PR column.
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        store.Upsert(Open("a", Totals(100, wins: 50), 0) with
        {
            Status = ResultStatus.Ok, Result = Totals(1, wins: 1, damage: 77_000), ResolvedAt = T0.AddMinutes(16),
            Extras = new Foretop.Core.Personal.PersonalExtras { Rating = 1523.4 },
        });
        store.Upsert(Open("b", Totals(101, wins: 51), 20));

        var all = store.AllByKey();
        Assert.Equal(2, all.Count);
        Assert.Equal(1523.4, all["a"].Extras!.Rating);
        Assert.Equal(ResultStatus.Pending, all["b"].Status);
        Assert.Null(all["b"].Extras?.Rating);
        Assert.False(all.ContainsKey("c")); // a battle without a result (a replay): no entry, shown as "—"
    }
}
