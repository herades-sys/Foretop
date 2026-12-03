using System.Net;
using System.Text;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Personal;
using Foretop.Core.Settings;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Tests;

public class BattleResultTrackerTests
{
    private sealed class FakeApi(Func<HttpRequestMessage, Task<string>> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            new(HttpStatusCode.OK) { Content = new StringContent(await answer(request), Encoding.UTF8, "application/json") };
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 15, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_counted_battle_is_completed_without_holding_the_lock()
    {
        // The ship-statistics call (completing the counted battle) hangs until released; meanwhile the lock must be
        // free, so a battle starting then records its baseline at once.
        var shipCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseShip = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new HttpClient(new FakeApi(async req =>
        {
            var url = req.RequestUri!.AbsolutePath;
            if (url.Contains("/account/info/"))
                return """
                    {"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":false,"statistics":{"pvp":
                     {"battles":101,"wins":51,"losses":50,"draws":0,"damage_dealt":5087310,"xp":101000,"frags":101,"survived_battles":40,"planes_killed":0}}}}}
                    """;
            if (url.Contains("/ships/stats/"))
            {
                shipCalled.TrySetResult();
                await releaseShip.Task;
                return """{"status":"ok","data":{"42":[{"ship_id":7,"pvp":{"battles":11,"damage_scouting":500}}]}}""";
            }
            throw new InvalidOperationException("unexpected request " + url);
        }));
        var api = new WgApiClient(http, new RequestScheduler(new RateLimiter(100)), () => "test");
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var tracker = new BattleResultTracker(api, new AccountStore(db), store, new SnapshotStore(db), () => new AppSettings(),
            NullLogger<BattleResultTracker>.Instance);

        var baseline = new StatTotals(100, 50, 50, 0, 5_000_000, 100_000, 100, 40, 0);
        store.Upsert(new BattleResult("a", Region.Eu, 42, ResultModes.Random, 7, T0, T0.AddMinutes(15), ResultStatus.Pending,
            baseline, null, null, new PersonalExtras { ShipBaseline = new ShipCombatTotals(10, 400, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) }));

        var check = tracker.CheckOpenAsync(CancellationToken.None);
        await shipCalled.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(tracker.IsLocked);                          // the slow call runs outside the lock
        Assert.Equal(ResultStatus.Ok, store.Get("a")!.Status);   // and the battle is already counted
        Assert.Equal(87_310, store.Get("a")!.Result!.Damage);

        releaseShip.SetResult();
        Assert.False(await check.WaitAsync(TimeSpan.FromSeconds(10))); // nothing left to wait for

        var done = store.Get("a")!;
        Assert.Equal(ResultStatus.Ok, done.Status);
        Assert.Equal(1, done.Extras!.ShipDelta!.Battles);       // the completion was written onto the counted row
        Assert.Equal(100, done.Extras.ShipDelta.Spotting);
    }

    [Fact]
    public async Task Overlapping_battles_are_told_apart_by_the_ship_that_gained_a_battle()
    {
        // You left a (ship 7) early and finished b (ship 8) before a ended on the server. The account shows one battle
        // more: it is b's. The oldest-first rule alone gave it to a, and a's result later to b.
        var shipCalls = new List<string>();
        var http = new HttpClient(new FakeApi(req =>
        {
            var url = req.RequestUri!.AbsolutePath;
            if (url.Contains("/account/info/"))
                return Task.FromResult("""
                    {"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":false,"statistics":{"pvp":
                     {"battles":101,"wins":51,"losses":50,"draws":0,"damage_dealt":5090000,"xp":101000,"frags":102,"survived_battles":41,"planes_killed":0}}}}}
                    """);
            if (url.Contains("/ships/stats/"))
            {
                var query = req.RequestUri.Query;
                lock (shipCalls) shipCalls.Add(query);
                return Task.FromResult(query.Contains("ship_id=8")
                    ? """{"status":"ok","data":{"42":[{"ship_id":8,"pvp":{"battles":6,"damage_scouting":900}}]}}"""
                    : """{"status":"ok","data":{"42":[{"ship_id":7,"pvp":{"battles":10,"damage_scouting":400}}]}}""");
            }
            throw new InvalidOperationException("unexpected request " + url);
        }));
        var api = new WgApiClient(http, new RequestScheduler(new RateLimiter(100)), () => "test");
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var tracker = new BattleResultTracker(api, new AccountStore(db), store, new SnapshotStore(db), () => new AppSettings(),
            NullLogger<BattleResultTracker>.Instance);

        var baseline = new StatTotals(100, 50, 50, 0, 5_000_000, 100_000, 100, 40, 0);
        ShipCombatTotals Ship(int battles, long spotting) => new(battles, spotting, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        store.Upsert(new BattleResult("a", Region.Eu, 42, ResultModes.Random, 7, T0, T0.AddMinutes(4), ResultStatus.Pending,
            baseline, null, null, new PersonalExtras { ShipBaseline = Ship(10, 400) }));
        store.Upsert(new BattleResult("b", Region.Eu, 42, ResultModes.Random, 8, T0.AddMinutes(5), T0.AddMinutes(17), ResultStatus.Pending,
            baseline, null, null, new PersonalExtras { ShipBaseline = Ship(5, 300) }));

        var stillOpen = await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(stillOpen); // a still waits for its own result
        var b = store.Get("b")!;
        Assert.Equal(ResultStatus.Ok, b.Status);
        Assert.Equal((1, 1, 90_000L), (b.Result!.Battles, b.Result.Wins, b.Result.Damage));
        Assert.Equal(600, b.Extras!.ShipDelta!.Spotting); // completed with its own ship's difference
        Assert.Null(b.Extras.ResultNote);
        var a = store.Get("a")!;
        Assert.Equal(ResultStatus.Pending, a.Status);
        Assert.Null(a.Result);
        Assert.Equal(101, a.Baseline!.Battles);
        Assert.Contains(shipCalls, q => q.Contains("ship_id=7"));
        Assert.Contains(shipCalls, q => q.Contains("ship_id=8"));
    }

    [Fact]
    public async Task The_usual_single_battle_asks_for_no_extra_ship_totals_and_rates_only_random_battles()
    {
        var shipCalls = 0;
        var expectedCalls = 0;
        var http = new HttpClient(new FakeApi(req =>
        {
            var url = req.RequestUri!.AbsolutePath;
            if (url.Contains("/account/info/"))
                return Task.FromResult("""
                    {"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":false,"statistics":{
                     "pvp":{"battles":101,"wins":51,"losses":50,"draws":0,"damage_dealt":5090000,"xp":101000,"frags":102,"survived_battles":41,"planes_killed":0},
                     "pve":{"battles":21,"wins":21,"losses":0,"draws":0,"damage_dealt":1060000,"xp":21000,"frags":63,"survived_battles":21,"planes_killed":0}}}}}
                    """);
            if (url.Contains("/ships/stats/")) { Interlocked.Increment(ref shipCalls); return Task.FromResult("""{"status":"ok","data":{"42":null}}"""); }
            throw new InvalidOperationException("unexpected request " + url);
        }));
        var api = new WgApiClient(http, new RequestScheduler(new RateLimiter(100)), () => "test");
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var tracker = new BattleResultTracker(api, new AccountStore(db), store, new SnapshotStore(db), () => new AppSettings(),
            NullLogger<BattleResultTracker>.Instance)
        {
            Expected = _ =>
            {
                Interlocked.Increment(ref expectedCalls);
                return Task.FromResult<IReadOnlyDictionary<long, ExpectedValues>>(new Dictionary<long, ExpectedValues> { [7] = new(50_000, 0.8, 50) });
            },
        };

        store.Upsert(new BattleResult("random", Region.Eu, 42, ResultModes.Random, 7, T0, T0.AddMinutes(15), ResultStatus.Pending,
            new StatTotals(100, 50, 50, 0, 5_000_000, 100_000, 100, 40, 0), null, null));
        store.Upsert(new BattleResult("coop", Region.Eu, 42, ResultModes.Coop, 7, T0.AddMinutes(20), T0.AddMinutes(30), ResultStatus.Pending,
            new StatTotals(20, 20, 0, 0, 1_000_000, 20_000, 60, 20, 0), null, null));

        Assert.False(await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

        var random = store.Get("random")!;
        Assert.Equal(ResultStatus.Ok, random.Status);
        Assert.NotNull(random.Extras!.Rating);
        Assert.Equal([50_000, 0.8, 50], random.Extras.RatingExpected!);
        var coop = store.Get("coop")!;
        Assert.Equal(ResultStatus.Ok, coop.Status);
        Assert.Equal(60_000, coop.Result!.Damage);
        Assert.Null(coop.Extras?.Rating);         // measured against Random averages it would say nothing
        Assert.Null(coop.Extras?.RatingExpected);
        Assert.Equal(0, shipCalls);               // no overlap, no ship baselines: nothing to ask
        Assert.Equal(1, expectedCalls);
    }
}
