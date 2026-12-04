using System.Net;
using System.Text;
using Foretop.Core.Api;
using Foretop.Core.Clans;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>
/// The Clan Battles league of a clan, read from Wargaming's clan site, and the colour of clan tags that follows from
/// it. The answers here have the form the site gave on 2026-12-04 (clanview.clan.color, clanview.wows_ladder).
/// </summary>
public class ClanLeagueTests
{
    private static Database NewDb() => new(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));

    /// <summary>A claninfo answer between two seasons: the ladder already shows the new season, the colour the league reached.</summary>
    private static string ClanInfo(string? colour, int ladderLeague = 4) =>
        "{\"clanview\":{\"clan\":{\"tag\":\"TAG\",\"name\":\"Clan\",\"color\":" + (colour is null ? "null" : "\"" + colour + "\"")
        + "},\"wows_ladder\":{\"league\":" + ladderLeague + ",\"division\":2,\"public_rating\":1100,\"season_number\":36,\"color\":13408614,\"battles_count\":0}},"
        + "\"_meta_\":{\"model\":\"clanview\"}}";

    /// <summary>Answers by clan ID and records each request.</summary>
    private sealed class FakeClanSite(Func<long, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (Requests) Requests.Add(url);
            var id = long.Parse(url.Split('/')[^3], System.Globalization.CultureInfo.InvariantCulture);
            return Task.FromResult(respond(id));
        }
    }

    private static HttpResponseMessage Ok(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // ------------------------------------------------------------------ colour → league

    [Theory]
    [InlineData("#cda4ff", ClanLeague.Hurricane)]
    [InlineData("#bee7bd", ClanLeague.Typhoon)]
    [InlineData("#e3d6a0", ClanLeague.Storm)]
    [InlineData("#cce4e4", ClanLeague.Gale)]
    [InlineData("#cc9966", ClanLeague.Squall)]
    [InlineData(" #CDA4FF ", ClanLeague.Hurricane)]
    public void The_tag_colours_of_the_game_are_the_five_leagues(string colour, ClanLeague league) =>
        Assert.Equal(league, ClanLeagues.FromColour(colour));

    [Theory]
    [InlineData("#b3b3b3")] // the grey of a clan that has not played Clan Battles
    [InlineData("#123456")]
    [InlineData("")]
    [InlineData(null)]
    public void Grey_or_a_colour_Foretop_does_not_know_is_no_league(string? colour) =>
        Assert.Null(ClanLeagues.FromColour(colour));

    [Fact]
    public void Leagues_are_named_as_in_the_game_and_numbered_as_by_Wargaming()
    {
        Assert.Equal("Hurricane League", ClanLeagues.Label(ClanLeague.Hurricane));
        Assert.Equal("Squall League", ClanLeagues.Label(ClanLeague.Squall));
        Assert.Equal([0, 1, 2, 3, 4], Enum.GetValues<ClanLeague>().Select(l => (int)l));
    }

    // ------------------------------------------------------------------ the clan site

    [Fact]
    public async Task One_request_per_clan_then_the_cache()
    {
        var site = new FakeClanSite(id => Ok(ClanInfo(id == 500000001 ? "#bee7bd" : "#b3b3b3")));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));

        var first = await client.GetAsync(Region.Eu, [500000001, 500000002, 500000001, 0], CancellationToken.None);

        Assert.Equal(
            ["https://clans.worldofwarships.eu/api/clanbase/500000001/claninfo/", "https://clans.worldofwarships.eu/api/clanbase/500000002/claninfo/"],
            site.Requests.Order());
        Assert.Equal(ClanLeague.Typhoon, first[500000001]);
        Assert.False(first.ContainsKey(500000002)); // no Clan Battles: no league, never a made-up one

        var second = await client.GetAsync(Region.Eu, [500000001, 500000002], CancellationToken.None);
        Assert.Equal(2, site.Requests.Count);       // both from the cache, the clan without a league too
        Assert.Equal(ClanLeague.Typhoon, second[500000001]);
        Assert.False(second.ContainsKey(500000002));
    }

    [Fact]
    public async Task The_league_is_the_one_the_colour_shows_not_the_ladder_of_the_season_to_come()
    {
        // Between two seasons the ladder says league 4 (Squall) for everybody; the game keeps the colour of last season.
        var site = new FakeClanSite(_ => Ok(ClanInfo("#cda4ff", ladderLeague: 4)));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));
        var result = await client.GetAsync(Region.Na, [1000000001], CancellationToken.None);
        Assert.Equal(ClanLeague.Hurricane, result[1000000001]);
    }

    [Fact]
    public async Task Region_picks_the_site()
    {
        var site = new FakeClanSite(_ => Ok(ClanInfo("#cc9966")));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));
        await client.GetAsync(Region.Na, [1000000001], CancellationToken.None);
        await client.GetAsync(Region.Asia, [2000000001], CancellationToken.None);
        Assert.Equal("https://clans.worldofwarships.com/api/clanbase/1000000001/claninfo/", site.Requests[0]);
        Assert.Equal("https://clans.worldofwarships.asia/api/clanbase/2000000001/claninfo/", site.Requests[1]);
    }

    [Fact]
    public async Task Site_down_gives_no_league_and_no_error_and_the_other_clans_are_not_asked()
    {
        var site = new FakeClanSite(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));

        var result = await client.GetAsync(Region.Eu, Enumerable.Range(1, 20).Select(i => 500000000L + i).ToList(), CancellationToken.None);

        Assert.Empty(result);
        Assert.InRange(site.Requests.Count, 1, 4); // at most the requests that were under way together
    }

    [Fact]
    public async Task Site_down_falls_back_to_the_league_saved_before()
    {
        var cache = new ApiCache(NewDb());
        var ok = new ClanLeagueClient(new HttpClient(new FakeClanSite(_ => Ok(ClanInfo("#e3d6a0")))), cache);
        await ok.GetAsync(Region.Eu, [500000001], CancellationToken.None);
        cache.Invalidate(); // everything due for a refetch, as if older than twelve hours

        var down = new ClanLeagueClient(new HttpClient(new FakeClanSite(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))), cache);
        var result = await down.GetAsync(Region.Eu, [500000001], CancellationToken.None);
        Assert.Equal(ClanLeague.Storm, result[500000001]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"clanview\":{}}")]
    [InlineData("{\"clanview\":{\"clan\":null}}")]
    [InlineData("\"maintenance\"")]
    [InlineData("<html>maintenance</html>")]
    public async Task An_answer_of_an_unexpected_form_gives_no_league_for_that_clan_only_and_is_not_remembered(string body)
    {
        var broken = true;
        var site = new FakeClanSite(id => Ok(id == 500000001 && broken ? body : ClanInfo("#cce4e4")));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));

        var result = await client.GetAsync(Region.Eu, [500000001, 500000002], CancellationToken.None);
        Assert.False(result.ContainsKey(500000001));
        Assert.Equal(ClanLeague.Gale, result[500000002]); // the other clan is still asked and answered

        broken = false;
        var later = await client.GetAsync(Region.Eu, [500000001, 500000002], CancellationToken.None);
        Assert.Equal(ClanLeague.Gale, later[500000001]);  // asked again at the next battle, not held back for twelve hours
        Assert.Equal(3, site.Requests.Count);
    }

    [Fact]
    public async Task A_clan_the_site_does_not_know_or_one_without_a_colour_has_no_league_and_is_remembered()
    {
        var site = new FakeClanSite(id => id == 500000001 ? new HttpResponseMessage(HttpStatusCode.NotFound) : Ok(ClanInfo(null)));
        var client = new ClanLeagueClient(new HttpClient(site), new ApiCache(NewDb()));

        Assert.Empty(await client.GetAsync(Region.Eu, [500000001, 500000002], CancellationToken.None));
        Assert.Empty(await client.GetAsync(Region.Eu, [500000001, 500000002], CancellationToken.None));
        Assert.Equal(2, site.Requests.Count);
    }

    [Fact]
    public async Task Cancelling_the_battle_cancels_the_lookup()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = new ClanLeagueClient(new HttpClient(new FakeClanSite(_ => Ok(ClanInfo("#cc9966")))), new ApiCache(NewDb()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Region.Eu, [500000001], cts.Token));
    }

    // ------------------------------------------------------------------ in the statistics of a battle

    private sealed class FakeApi(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (Requests) Requests.Add(url);
            return Task.FromResult(answer(url));
        }
    }

    /// <summary>Bob and Cleo are in the clan [TAG] (ID 7), Dan is in no clan. The clan site answers as given.</summary>
    private static (PlayerStatsService Service, FakeApi Api) NewService(Func<HttpResponseMessage> clanSite, AppSettings? settings = null)
    {
        var api = new FakeApi(url =>
        {
            if (url.Contains("clans.worldofwarships")) return clanSite();
            if (url.Contains("wows-numbers"))
                return Ok("""{"time":1,"data":{"100":{"average_damage_dealt":50000,"average_frags":1.0,"win_rate":50.0}}}""");
            if (url.Contains("/account/info/"))
                return Ok("{\"status\":\"ok\",\"data\":{" + string.Join(',', new[] { 42, 43, 44 }.Select(id =>
                    $"\"{id}\":{{\"account_id\":{id},\"nickname\":\"P{id}\",\"hidden_profile\":false,\"statistics\":{{\"battles\":300,"
                    + "\"pvp\":{\"battles\":300,\"wins\":165,\"losses\":135,\"damage_dealt\":15000000,\"xp\":400000,\"frags\":300,\"survived_battles\":100},"
                    + "\"pve\":{\"battles\":0}}}")) + "}}");
            if (url.Contains("/clans/accountinfo/"))
                return Ok("""
                    {"status":"ok","data":{"42":{"account_id":42,"clan_id":7,"clan":{"clan_id":7,"tag":"TAG","name":"Clan"}},
                     "43":{"account_id":43,"clan_id":7,"clan":{"clan_id":7,"tag":"TAG","name":"Clan"}},
                     "44":{"account_id":44,"clan_id":null,"clan":null}}}
                    """);
            if (url.Contains("/ships/stats/"))
            {
                var id = url.Contains("account_id=42") ? 42 : url.Contains("account_id=43") ? 43 : 44;
                return Ok($"{{\"status\":\"ok\",\"data\":{{\"{id}\":[{{\"ship_id\":100,\"battles\":300,\"pvp\":{{\"battles\":300,\"wins\":165,\"damage_dealt\":15000000,\"frags\":300,\"xp\":400000}},\"pve\":null}}]}}}}");
            }
            throw new InvalidOperationException("unexpected request " + url);
        });
        var http = new HttpClient(api);
        var db = NewDb();
        var accounts = new AccountStore(db);
        accounts.Put(Region.Eu, "Bob", 42, "Bob");
        accounts.Put(Region.Eu, "Cleo", 43, "Cleo");
        accounts.Put(Region.Eu, "Dan", 44, "Dan");
        var cache = new ApiCache(db);
        var current = settings ?? new AppSettings();
        var service = new PlayerStatsService(new WgApiClient(http, new RequestScheduler(new RateLimiter(100)), () => "test"), cache, accounts,
            new SnapshotStore(db), new ExpectedValuesProvider(http, new KvStore(db)), () => current)
        {
            ClanLeagueLookup = new ClanLeagueClient(http, cache).GetAsync,
        };
        return (service, api);
    }

    private static readonly PlayerRequest[] Battle =
    [
        new("Bob", 1, 100, false), new("Cleo", 2, 100, false), new("Dan", 2, 100, false),
    ];

    [Fact]
    public async Task Players_of_a_clan_get_its_league_with_one_request_for_the_clan()
    {
        var (service, api) = NewService(() => Ok(ClanInfo("#bee7bd")));

        var result = await service.LoadAsync("s", Region.Eu, Battle, RequestPriority.High, CancellationToken.None);

        Assert.All(result, p => Assert.Equal(LoadState.Ready, p.State));
        Assert.Equal(["TAG", "TAG", null], result.Select(p => p.ClanTag));
        Assert.Equal([ClanLeague.Typhoon, ClanLeague.Typhoon, null], result.Select(p => p.ClanLeague));
        Assert.Equal("https://clans.worldofwarships.eu/api/clanbase/7/claninfo/", Assert.Single(api.Requests, r => r.Contains("clans.worldofwarships")));
    }

    [Fact]
    public async Task With_the_league_colours_turned_off_the_clan_site_is_not_asked()
    {
        var (service, api) = NewService(() => Ok(ClanInfo("#bee7bd")), new AppSettings { ShowClanLeagues = false });

        var result = await service.LoadAsync("s", Region.Eu, Battle, RequestPriority.High, CancellationToken.None);

        Assert.Equal(["TAG", "TAG", null], result.Select(p => p.ClanTag)); // the tags come from the Wargaming API as before
        Assert.All(result, p => Assert.Null(p.ClanLeague));
        Assert.DoesNotContain(api.Requests, r => r.Contains("clans.worldofwarships"));
    }

    [Fact]
    public async Task The_clan_site_being_down_costs_the_colour_and_nothing_else()
    {
        var (service, _) = NewService(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var result = await service.LoadAsync("s", Region.Eu, Battle, RequestPriority.High, CancellationToken.None);

        Assert.All(result, p => Assert.Equal(LoadState.Ready, p.State));
        Assert.Equal(["TAG", "TAG", null], result.Select(p => p.ClanTag));
        Assert.All(result, p => Assert.Null(p.ClanLeague));
        Assert.All(result, p => Assert.NotNull(p.Pr));
    }

    [Fact]
    public async Task A_lookup_that_throws_does_not_fail_the_battle()
    {
        var (service, _) = NewService(() => Ok(ClanInfo("#bee7bd")));
        service.ClanLeagueLookup = (_, _, _) => throw new InvalidOperationException("broken");

        var result = await service.LoadAsync("s", Region.Eu, Battle, RequestPriority.High, CancellationToken.None);

        Assert.All(result, p => Assert.Equal(LoadState.Ready, p.State));
        Assert.Equal(["TAG", "TAG", null], result.Select(p => p.ClanTag));
        Assert.All(result, p => Assert.Null(p.ClanLeague));
    }

    // ------------------------------------------------------------------ kept with the battle, and the setting

    [Fact]
    public void A_recorded_battle_keeps_the_league_and_one_from_before_has_none()
    {
        var p = new PlayerSummary { Name = "Bob", Relation = 1, ShipId = 100, ClanTag = "TAG", ClanLeague = ClanLeague.Hurricane, State = LoadState.Ready };

        var json = BattleSummaryCodec.Serialize([p]);
        Assert.Contains("\"ClanLeague\":\"Hurricane\"", json); // by name: readable, and safe against a renumbering
        Assert.Equal(ClanLeague.Hurricane, Assert.Single(BattleSummaryCodec.Deserialize(json)).ClanLeague);

        var old = """[{"Name":"Bob","Relation":1,"ShipId":100,"ClanTag":"TAG","State":"Ready"}]""";
        Assert.Null(Assert.Single(BattleSummaryCodec.Deserialize(old)).ClanLeague);
    }

    [Fact]
    public void League_colours_are_on_unless_turned_off()
    {
        var dir = Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");

        Assert.True(new SettingsStore(file, new Plain()).Current.ShowClanLeagues); // a new installation

        File.WriteAllText(file, """{ "Region": "Eu", "CompactMode": true }""");  // written before the setting existed
        var store = new SettingsStore(file, new Plain());
        Assert.True(store.Current.ShowClanLeagues);

        var s = store.Clone();
        s.ShowClanLeagues = false;
        store.Save(s);
        Assert.False(new SettingsStore(file, new Plain()).Current.ShowClanLeagues);
    }

    private sealed class Plain : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string? Unprotect(string protectedValue) => protectedValue;
    }
}
