using System.Net;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Foretop.Core.Stats;

namespace Foretop.Tests;

public class PlayerUpdateOrderTests
{
    private sealed class FakeApi(Func<HttpRequestMessage, Task<string>> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            new(HttpStatusCode.OK) { Content = new StringContent(await answer(request)) };
    }

    [Fact]
    public async Task The_last_update_a_subscriber_gets_for_a_player_is_the_newest_state()
    {
        // The clan tag and the ship statistics of one player arrive on two threads. The subscriber is slow with the
        // clan update; the ship statistics (the final state) are ready meanwhile. Announced by each thread on its own,
        // the final state overtook the clan update, which then arrived last and left the row on "Loading ship statistics…".
        var releaseShips = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new FakeApi(async req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("wows-numbers"))
                return """{"time":1,"data":{"100":{"average_damage_dealt":50000,"average_frags":1.0,"win_rate":50.0}}}""";
            if (url.Contains("/account/info/"))
                return """
                    {"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":false,"statistics":{"battles":300,
                     "pvp":{"battles":300,"wins":165,"losses":135,"damage_dealt":15000000,"xp":400000,"frags":300,"survived_battles":100},
                     "pve":{"battles":0}}}}}
                    """;
            if (url.Contains("/clans/accountinfo/"))
                return """{"status":"ok","data":{"42":{"account_id":42,"clan_id":7,"clan":{"clan_id":7,"tag":"TAG","name":"Clan"}}}}""";
            if (url.Contains("/ships/stats/"))
            {
                await releaseShips.Task;
                return """{"status":"ok","data":{"42":[{"ship_id":100,"battles":300,"pvp":{"battles":300,"wins":165,"damage_dealt":15000000,"frags":300,"xp":400000},"pve":null}]}}""";
            }
            throw new InvalidOperationException("unexpected request " + url);
        }));
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var accounts = new AccountStore(db);
        accounts.Put(Region.Eu, "Bob", 42, "Bob");
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var service = new PlayerStatsService(new WgApiClient(http, scheduler, () => "test"), new ApiCache(db), accounts, new SnapshotStore(db),
            new ExpectedValuesProvider(http, new KvStore(db)), () => new AppSettings());

        var seen = new List<PlayerSummary>();
        var clanArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var letClanThrough = new ManualResetEventSlim();
        var held = 0;
        service.PlayerUpdated += (_, s) =>
        {
            if (s.ClanTag is not null && s.State == LoadState.LoadingShips && Interlocked.Exchange(ref held, 1) == 0)
            {
                clanArrived.TrySetResult();
                letClanThrough.Wait(TimeSpan.FromSeconds(20)); // a subscriber that takes its time with this one
            }
            lock (seen) seen.Add(s);
            if (s.State == LoadState.Ready) readyArrived.TrySetResult();
        };

        var load = service.LoadAsync("s", Region.Eu, [new PlayerRequest("Bob", 1, 100, false)], RequestPriority.High, CancellationToken.None);
        await clanArrived.Task.WaitAsync(TimeSpan.FromSeconds(20));
        releaseShips.SetResult();
        // Give the final state every chance to overtake: until it has arrived, or a moment when it is held back as it should be.
        await Task.WhenAny(readyArrived.Task, Task.Delay(TimeSpan.FromSeconds(1)));
        letClanThrough.Set();
        var result = await load.WaitAsync(TimeSpan.FromSeconds(20));

        var final = Assert.Single(result);
        Assert.Equal(LoadState.Ready, final.State);
        Assert.Equal("TAG", final.ClanTag);
        lock (seen) Assert.Same(final, seen[^1]); // the last thing the subscriber heard is the final state
    }
}
