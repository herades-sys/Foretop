using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>
/// The first start of the version that counts ranked battles played in a division: a ranked battle still waiting for
/// its result has totals from the version before (solo battles only) and must not be measured against the new sum.
/// </summary>
public class RankedBaselineGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static (BattleResultStore Store, KvStore Flags) Setup()
    {
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        return (new BattleResultStore(db), new KvStore(db));
    }

    private static StatTotals Totals(int battles) => new(battles, battles / 2, battles - battles / 2, 0, battles * 40_000L, battles * 900, battles, 10, 0);

    private static BattleResult Row(string key, string mode, ResultStatus status, StatTotals? baseline, bool ended = true, PersonalExtras? extras = null) =>
        new(key, Region.Eu, 42, mode, 7, Now.AddMinutes(-30), ended ? Now.AddMinutes(-12) : null, status, baseline,
            status == ResultStatus.Ok ? Totals(1) : null, status == ResultStatus.Ok ? Now.AddMinutes(-10) : null, extras);

    [Fact]
    public void A_ranked_battle_waiting_with_totals_from_the_version_before_is_closed_without_a_result()
    {
        var (store, flags) = Setup();
        store.UpsertMany(
        [
            Row("ranked-waiting", ResultModes.Ranked, ResultStatus.Pending, Totals(14), extras: new PersonalExtras { Map = "Neighbors" }),
            Row("ranked-running", ResultModes.Ranked, ResultStatus.Pending, Totals(14), ended: false),
            Row("ranked-no-totals", ResultModes.Ranked, ResultStatus.Pending, null, ended: false),
            Row("random-waiting", ResultModes.Random, ResultStatus.Pending, Totals(144)),
            Row("coop-waiting", ResultModes.Coop, ResultStatus.Pending, Totals(9)),
            Row("ranked-counted", ResultModes.Ranked, ResultStatus.Ok, Totals(13)),
        ]);

        Assert.Equal(2, store.CloseRankedFromBeforeDivisions(flags, Now));

        var waiting = store.Get("ranked-waiting")!;
        Assert.Equal(ResultStatus.Unavailable, waiting.Status);
        Assert.Null(waiting.Result); // no made-up values
        Assert.Equal(Now, waiting.ResolvedAt);
        Assert.Equal(Now.AddMinutes(-12), waiting.EndedAt); // its own end time stays
        Assert.Equal(ResultMath.BeforeDivisionsNote, waiting.Extras!.ResultNote);
        Assert.Equal("Neighbors", waiting.Extras.Map); // what was known about the battle is kept

        var running = store.Get("ranked-running")!;
        Assert.Equal(ResultStatus.Unavailable, running.Status);
        Assert.Equal(Now, running.EndedAt);
        Assert.Equal(ResultMath.BeforeDivisionsNote, running.Extras!.ResultNote);

        // Left alone: no totals yet (this version reads them), other battle types, and results already counted.
        Assert.Equal(ResultStatus.Pending, store.Get("ranked-no-totals")!.Status);
        Assert.Null(store.Get("ranked-no-totals")!.Extras);
        Assert.Equal(ResultStatus.Pending, store.Get("random-waiting")!.Status);
        Assert.Equal(Totals(144), store.Get("random-waiting")!.Baseline);
        Assert.Equal(ResultStatus.Pending, store.Get("coop-waiting")!.Status);
        Assert.Equal(ResultStatus.Ok, store.Get("ranked-counted")!.Status);
        Assert.Equal(Totals(1), store.Get("ranked-counted")!.Result);
    }

    [Fact]
    public void It_happens_once_ranked_battles_that_wait_later_are_measured_as_usual()
    {
        var (store, flags) = Setup();
        Assert.Equal(0, store.CloseRankedFromBeforeDivisions(flags, Now)); // a new database: nothing to close
        Assert.NotNull(flags.Get(BattleResultStore.RankedDivisionsKey));

        // A ranked battle started with this version: its totals are the sum of solo and division battles.
        store.Upsert(Row("ranked-new", ResultModes.Ranked, ResultStatus.Pending, Totals(20)));

        Assert.Equal(0, store.CloseRankedFromBeforeDivisions(flags, Now.AddDays(1)));
        var later = store.Get("ranked-new")!;
        Assert.Equal(ResultStatus.Pending, later.Status);
        Assert.Equal(Totals(20), later.Baseline);
    }
}
