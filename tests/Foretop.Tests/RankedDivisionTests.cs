using System.Net;
using System.Text.Json;
using System.Web;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Tests;

/// <summary>
/// Ranked battles are counted in three blocks of the API: rank_solo and, when played in a division, rank_div2 or
/// rank_div3. The ranked totals are their sum. Block names as in the API reference; not checked against the live API here.
/// </summary>
public class RankedDivisionTests
{
    private static StatsBlockDto Block(int battles, int wins, long damage = 0, int frags = 0) =>
        new() { Battles = battles, Wins = wins, Losses = battles - wins, DamageDealt = damage, Frags = frags };

    [Fact]
    public void Ranked_totals_add_up_solo_and_both_division_sizes()
    {
        var account = new AccountStatisticsDto
        {
            Pvp = Block(100, 50, 5_000_000),
            RankSolo = Block(10, 6, 700_000, 9),
            RankDiv2 = Block(4, 3, 200_000, 5),
            RankDiv3 = Block(1, 0, 20_000, 0),
        };

        var t = GameModes.AccountTotals(account, GameMode.Ranked)!;
        Assert.Equal((15, 9, 6, 920_000L, 14), (t.Battles, t.Wins, t.Losses, t.Damage, t.Frags));
        Assert.True(t.CombatKnown); // unlike Operations, ranked blocks carry damage and kills
        Assert.Equal(60.0, t.WinRate);
        Assert.Equal(t, ResultModes.Pick(account, ResultModes.Ranked)); // own battle results measure from the same totals

        var ship = new ShipStatsDto { ShipId = 7, RankSolo = Block(2, 1, 90_000), RankDiv2 = Block(3, 2, 150_000) };
        Assert.Equal((5, 3, 240_000L), (GameModes.ShipTotals(ship, GameMode.Ranked)!.Battles, GameModes.ShipTotals(ship, GameMode.Ranked)!.Wins,
            GameModes.ShipTotals(ship, GameMode.Ranked)!.Damage));
    }

    [Fact]
    public void A_ranked_block_the_api_did_not_send_counts_as_zero_and_none_at_all_as_unknown()
    {
        var soloOnly = new AccountStatisticsDto { RankSolo = Block(10, 6, 700_000, 9) };
        Assert.Equal(StatTotals.From(soloOnly.RankSolo), GameModes.AccountTotals(soloOnly, GameMode.Ranked)); // as before

        var divisionOnly = new AccountStatisticsDto { RankDiv2 = Block(4, 3, 200_000) };
        Assert.Equal(4, ResultModes.Pick(divisionOnly, ResultModes.Ranked)!.Battles);

        Assert.Null(GameModes.AccountTotals(new AccountStatisticsDto(), GameMode.Ranked));
        Assert.Null(ResultModes.Pick(new AccountStatisticsDto { Pvp = Block(1, 1) }, ResultModes.Ranked));
        Assert.Null(GameModes.ShipTotals(new ShipStatsDto { ShipId = 7, Pvp = Block(1, 1) }, GameMode.Ranked));
    }

    [Fact]
    public void The_api_shape_is_read_with_a_null_division_block()
    {
        var s = JsonSerializer.Deserialize<AccountStatisticsDto>(
            """{"pvp":{"battles":100},"rank_solo":{"battles":8,"wins":5,"damage_dealt":400000},"rank_div2":{"battles":3,"wins":2,"damage_dealt":150000},"rank_div3":null}""",
            WgJson.Options)!;

        Assert.Equal(3, s.RankDiv2!.Battles);
        Assert.Null(s.RankDiv3);
        var t = GameModes.AccountTotals(s, GameMode.Ranked)!;
        Assert.Equal((11, 7, 550_000L), (t.Battles, t.Wins, t.Damage));
    }

    private sealed class Recording(Func<HttpRequestMessage, string> answer) : HttpMessageHandler
    {
        public readonly List<Uri> Requests = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request)) });
        }
    }

    [Fact]
    public async Task All_three_ranked_blocks_are_asked_for()
    {
        var handler = new Recording(_ => """{"status":"ok","data":{"42":null}}""");
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test");

        await api.GetShipStatsRawAsync(Region.Eu, 42, RequestPriority.High, CancellationToken.None);
        await api.GetAccountInfoRawAsync(Region.Eu, [42], RequestPriority.High, CancellationToken.None, extra: WgApiClient.ModeAccountExtra);

        var ships = HttpUtility.ParseQueryString(handler.Requests[0].Query);
        Assert.Equal("rank_solo,rank_div2,rank_div3,pve,oper_solo,oper_div,oper_div_hard", ships["extra"]);
        foreach (var block in new[] { "rank_solo", "rank_div2", "rank_div3" })
            foreach (var field in new[] { "battles", "wins", "losses", "draws", "damage_dealt", "xp", "frags", "survived_battles", "planes_killed" })
                Assert.Contains($"{block}.{field}", ships["fields"]!.Split(','));

        var account = HttpUtility.ParseQueryString(handler.Requests[1].Query)["extra"]!.Split(',');
        Assert.Contains("statistics.rank_solo", account);
        Assert.Contains("statistics.rank_div2", account);
        Assert.Contains("statistics.rank_div3", account);
        Assert.Contains("statistics.pve", account); // and nothing lost
        Assert.Contains("statistics.oper_div_hard", account);
    }

    [Fact]
    public async Task A_ranked_battle_played_in_a_division_is_counted()
    {
        // Ten ranked battles before: eight solo, two in a division. The battle was played in a division, so rank_solo
        // stays at eight; read from rank_solo alone the battle was never counted and its row waited until it expired.
        var handler = new Recording(req => req.RequestUri!.AbsolutePath.Contains("/account/info/")
            ? """
              {"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":false,"statistics":{
               "pvp":{"battles":100,"wins":50,"losses":50,"damage_dealt":5000000,"xp":100000,"frags":100,"survived_battles":40},
               "rank_solo":{"battles":8,"wins":5,"losses":3,"draws":0,"damage_dealt":400000,"xp":8000,"frags":7,"survived_battles":4,"planes_killed":0},
               "rank_div2":{"battles":3,"wins":2,"losses":1,"draws":0,"damage_dealt":181234,"xp":3900,"frags":4,"survived_battles":2,"planes_killed":0},
               "rank_div3":null}}}}
              """
            : throw new InvalidOperationException("unexpected request " + req.RequestUri));
        using var http = new HttpClient(handler);
        var api = new WgApiClient(http, new RequestScheduler(new RateLimiter(100)), () => "test");
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new BattleResultStore(db);
        var tracker = new BattleResultTracker(api, new AccountStore(db), store, new SnapshotStore(db), () => new AppSettings(),
            NullLogger<BattleResultTracker>.Instance);
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-30);
        store.Upsert(new BattleResult("r", Region.Eu, 42, ResultModes.Ranked, 7, t0, t0.AddMinutes(15), ResultStatus.Pending,
            new StatTotals(10, 6, 4, 0, 500_000, 10_600, 9, 5, 0), null, null));

        Assert.False(await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

        var row = store.Get("r")!;
        Assert.Equal(ResultStatus.Ok, row.Status);
        Assert.Equal((1, 1, 81_234L, 2), (row.Result!.Battles, row.Result.Wins, row.Result.Damage, row.Result.Frags));
        Assert.Equal(ResultModes.Ranked, row.Mode); // the stored battle type keeps its value
        var asked = HttpUtility.ParseQueryString(handler.Requests[0].Query)["extra"]!.Split(',');
        Assert.Contains("statistics.rank_div2", asked);
        Assert.Contains("statistics.rank_div3", asked);
    }
}
