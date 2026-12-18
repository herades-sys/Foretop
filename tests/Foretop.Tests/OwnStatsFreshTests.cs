using System.Net;
using System.Web;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>
/// Statistics are reused from the cache for an hour. Your own change with every battle you play: taken from the cache
/// like everyone else's, your row in Live Battle showed the same figures battle after battle. The local player is
/// therefore asked for again where the caller says so (a battle running now), and only the local player.
/// </summary>
public class OwnStatsFreshTests
{
    /// <summary>Answers with whatever the test has set, and keeps what was asked.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public Func<string, HttpResponseMessage> Answer = _ => throw new InvalidOperationException("no answer set");
        public readonly List<string> Urls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (Urls) Urls.Add(url);
            return Task.FromResult(Answer(url));
        }

        /// <summary>Requests to the Wargaming API since the last call of this, by endpoint and account ("account/info 42,43").</summary>
        public List<string> Taken()
        {
            lock (Urls)
            {
                var taken = Urls.Where(u => !u.Contains("wows-numbers")).Select(u =>
                {
                    var uri = new Uri(u);
                    var endpoint = string.Join('/', uri.AbsolutePath.Trim('/').Split('/')[^2..]);
                    return endpoint + " " + HttpUtility.ParseQueryString(uri.Query)["account_id"];
                }).Order().ToList();
                Urls.Clear();
                return taken;
            }
        }
    }

    private const long Me = 42, Other = 43;

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static string Account(long id, int battles) =>
        "{\"account_id\":" + id + ",\"nickname\":\"P" + id + "\",\"hidden_profile\":false,\"statistics\":{\"battles\":" + battles
        + ",\"pvp\":{\"battles\":" + battles + ",\"wins\":" + battles / 2 + ",\"losses\":" + (battles - battles / 2)
        + ",\"damage_dealt\":" + battles * 50_000L + ",\"xp\":" + battles * 1_000L + ",\"frags\":" + battles
        + ",\"survived_battles\":100},\"pve\":{\"battles\":0}}}";

    private static string Ships(int battles) =>
        "[{\"ship_id\":100,\"battles\":" + battles + ",\"pvp\":{\"battles\":" + battles + ",\"wins\":" + battles / 2
        + ",\"damage_dealt\":" + battles * 50_000L + ",\"frags\":" + battles + ",\"xp\":" + battles * 1_000L + "},\"pve\":null}]";

    /// <summary>The API as it answers once another battle is counted: <paramref name="battles"/> for every account asked about.</summary>
    private static HttpResponseMessage Api(string url, int battles)
    {
        if (url.Contains("wows-numbers"))
            return Ok("""{"time":1,"data":{"100":{"average_damage_dealt":50000,"average_frags":1.0,"win_rate":50.0}}}""");
        var ids = HttpUtility.ParseQueryString(new Uri(url).Query)["account_id"]!.Split(',');
        if (url.Contains("/account/info/"))
            return Ok("{\"status\":\"ok\",\"data\":{" + string.Join(",", ids.Select(id => "\"" + id + "\":" + Account(long.Parse(id), battles))) + "}}");
        if (url.Contains("/ships/stats/"))
            return Ok("{\"status\":\"ok\",\"data\":{\"" + ids[0] + "\":" + Ships(battles) + "}}");
        if (url.Contains("/clans/accountinfo/"))
            return Ok("{\"status\":\"ok\",\"data\":{" + string.Join(",", ids.Select(id => "\"" + id + "\":null")) + "}}");
        throw new InvalidOperationException("unexpected request " + url);
    }

    private sealed record Rig(PlayerStatsService Service, FakeApi Api, IDisposable Http, IDisposable Scheduler) : IDisposable
    {
        public void Dispose()
        {
            Scheduler.Dispose();
            Http.Dispose();
        }
    }

    /// <summary>Both players are in the cache with 300 battles, fetched a moment ago; the API has 301 for both.</summary>
    private static Rig Cached()
    {
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var cache = new ApiCache(db);
        var accounts = new AccountStore(db);
        foreach (var id in new[] { Me, Other })
        {
            accounts.Put(Region.Eu, "P" + id, id, "P" + id);
            cache.Put(Region.Eu, "account_info", id.ToString(), Account(id, 300));
            cache.Put(Region.Eu, "ship_stats", id.ToString(), Ships(300));
            cache.Put(Region.Eu, "clan", id.ToString(), null);
        }
        var api = new FakeApi { Answer = url => Api(url, 301) };
        var http = new HttpClient(api);
        var scheduler = new RequestScheduler(new RateLimiter(100));
        var service = new PlayerStatsService(new WgApiClient(http, scheduler, () => "test"), cache, accounts, new SnapshotStore(db),
            new ExpectedValuesProvider(http, new KvStore(db)), () => new AppSettings());
        return new Rig(service, api, http, scheduler);
    }

    private static readonly PlayerRequest[] Battle = [new("P42", 0, 100, false), new("P43", 1, 100, false)];

    private static Task<IReadOnlyList<PlayerSummary>> Load(Rig rig, bool ownFresh, bool forceRefresh = false) =>
        rig.Service.LoadAsync("s", Region.Eu, Battle, RequestPriority.High, CancellationToken.None, forceRefresh, ownFresh: ownFresh);

    [Fact]
    public async Task Without_it_everyone_comes_from_the_cache_as_before()
    {
        using var rig = Cached();

        var result = await Load(rig, ownFresh: false);

        Assert.Empty(rig.Api.Taken());
        Assert.All(result, p => Assert.Equal(300, p.Overall!.Battles));
        Assert.All(result, p => Assert.Equal(300, p.CurrentShip!.Battles));
    }

    [Fact]
    public async Task The_local_player_is_asked_for_again_and_nobody_else()
    {
        using var rig = Cached();

        var result = await Load(rig, ownFresh: true);

        // Two requests, both for the local player: the account's totals and the ships'.
        Assert.Equal(["account/info 42", "ships/stats 42"], rig.Api.Taken());
        var me = result.Single(p => p.AccountId == Me);
        Assert.Equal(LoadState.Ready, me.State);
        Assert.Equal(301, me.Overall!.Battles);     // the battle played since is counted in the account line ...
        Assert.Equal(301, me.CurrentShip!.Battles); // ... and in the ship line
        Assert.False(me.StaleData);
        var other = result.Single(p => p.AccountId == Other);
        Assert.Equal(300, other.Overall!.Battles);  // the others: from the cache, as before
        Assert.Equal(300, other.CurrentShip!.Battles);

        // What was fetched is what the cache holds now: a load that does not ask (a profile, Player Search) shows it too.
        Assert.Equal(301, (await Load(rig, ownFresh: false)).Single(p => p.AccountId == Me).Overall!.Battles);
        Assert.Empty(rig.Api.Taken());
    }

    [Fact]
    public async Task A_refresh_still_asks_for_everyone()
    {
        using var rig = Cached();

        var result = await Load(rig, ownFresh: true, forceRefresh: true);

        var taken = rig.Api.Taken();
        Assert.Contains("account/info 42,43", taken);
        Assert.Contains("ships/stats 42", taken);
        Assert.Contains("ships/stats 43", taken);
        Assert.All(result, p => Assert.Equal(301, p.Overall!.Battles));
    }

    [Fact]
    public async Task While_the_api_cannot_be_reached_the_local_player_shows_the_cached_copy_marked_as_such()
    {
        using var rig = Cached();
        rig.Api.Answer = url => url.Contains("wows-numbers") ? Api(url, 301) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var result = await Load(rig, ownFresh: true);

        var me = result.Single(p => p.AccountId == Me);
        Assert.Equal(LoadState.Ready, me.State);
        Assert.Equal(300, me.Overall!.Battles);
        Assert.Equal(300, me.CurrentShip!.Battles);
        Assert.True(me.StaleData);
        Assert.Contains("unreachable", me.StatusText);
        var other = result.Single(p => p.AccountId == Other);
        Assert.Equal(LoadState.Ready, other.State);
        Assert.False(other.StaleData); // not asked for, so not affected
        Assert.Null(other.StatusText);
    }

    [Fact]
    public async Task A_battle_without_the_local_player_asks_for_nobody()
    {
        using var rig = Cached();

        // A roster as a replay of someone else's battle gives it: nobody has relation 0.
        var result = await rig.Service.LoadAsync("s", Region.Eu, [new("P42", 1, 100, false), new("P43", 2, 100, false)],
            RequestPriority.High, CancellationToken.None, ownFresh: true);

        Assert.Empty(rig.Api.Taken());
        Assert.All(result, p => Assert.Equal(300, p.Overall!.Battles));
    }
}
