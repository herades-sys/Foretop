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
}
