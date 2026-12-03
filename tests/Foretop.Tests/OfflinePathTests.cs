using System.Net;
using System.Web;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Settings;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>What happens while the Wargaming API or wows-numbers cannot be reached: it must be noticed once, not paid for by every request.</summary>
public class OfflinePathTests
{
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Answers with whatever the test has set; an answer that throws is a network failure.</summary>
    private sealed class Switchable(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer = answer;
        public int Calls;
        public readonly List<string> Urls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            lock (Urls) Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(Answer(request));
        }
    }

    private const string ExpectedTable = """{"time":1,"data":{"100":{"average_damage_dealt":50000,"average_frags":1.0,"win_rate":50.0}}}""";

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private static HttpResponseMessage NoNetwork(HttpRequestMessage _) => throw new HttpRequestException("No such host is known.");
    private static Database NewDb() => new(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));

    private static Task<WgResponse> Ask(WgApiClient api) =>
        api.GetAsync(Region.Eu, "encyclopedia/info", new() { ["fields"] = "game_version" }, RequestPriority.High, CancellationToken.None);

    /// <summary>Fails with the given answer once, then answers.</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage> OnceThenOk(Func<HttpRequestMessage, HttpResponseMessage> failure)
    {
        var failed = 0;
        return req => Interlocked.Exchange(ref failed, 1) == 0 ? failure(req) : Ok("""{"status":"ok","data":{"game_version":"15.0"}}""");
    }

    // ------------------------------------------------------------------ Wargaming API: single attempts while offline

    [Fact]
    public async Task After_one_request_has_used_up_its_retries_offline_the_next_ones_are_tried_once()
    {
        var handler = new Switchable(NoNetwork);
        var time = new ManualTime(DateTimeOffset.UtcNow);
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test-app-id", time: time);

        var first = await Assert.ThrowsAsync<WgApiException>(() => Ask(api));
        Assert.Equal(WgErrorKind.Transient, first.Kind);
        Assert.Equal(4, handler.Calls); // the first one finds out, with every retry

        await Assert.ThrowsAsync<WgApiException>(() => Ask(api));
        await Assert.ThrowsAsync<WgApiException>(() => Ask(api));
        Assert.Equal(6, handler.Calls); // the next ones: one attempt each

        // About a minute after the last failure the retries are back: one failure is then no reason to give up.
        time.Now += WgApiClient.SingleAttemptFor + TimeSpan.FromSeconds(1);
        handler.Answer = OnceThenOk(NoNetwork);
        await Ask(api);
        Assert.Equal(8, handler.Calls);
    }

    [Fact]
    public async Task The_first_answer_brings_the_retries_back()
    {
        var handler = new Switchable(NoNetwork);
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test-app-id", time: new ManualTime(DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<WgApiException>(() => Ask(api));
        Assert.Equal(4, handler.Calls);

        handler.Answer = _ => Ok("""{"status":"ok","data":{"game_version":"15.0"}}""");
        await Ask(api);                         // the API is back
        handler.Answer = OnceThenOk(NoNetwork);
        await Ask(api);                         // a single failure is retried again, though no time has passed
        Assert.Equal(7, handler.Calls);
        Assert.Equal(ApiHealth.Ok, api.Health);
    }

    [Fact]
    public async Task A_server_error_is_an_answer_and_does_not_stop_the_retries()
    {
        var handler = new Switchable(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test-app-id", time: new ManualTime(DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<WgApiException>(() => Ask(api));
        Assert.Equal(4, handler.Calls);

        handler.Answer = OnceThenOk(NoNetwork);
        await Ask(api); // retried: four server errors in a row did not make the next network failure final
        Assert.Equal(6, handler.Calls);
    }

    // ------------------------------------------------------------------ wows-numbers: a failed download is remembered

    [Fact]
    public async Task A_failed_download_of_the_expected_values_is_not_tried_again_for_a_while()
    {
        var handler = new Switchable(NoNetwork);
        var time = new ManualTime(DateTimeOffset.UtcNow);
        using var http = new HttpClient(handler);
        var provider = new ExpectedValuesProvider(http, new KvStore(NewDb()), time: time);

        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls); // the later loads did not wait for another download

        time.Now += ExpectedValuesProvider.RetryAfterFailure - TimeSpan.FromMinutes(1);
        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);

        time.Now += TimeSpan.FromMinutes(2);
        handler.Answer = _ => Ok(ExpectedTable);
        Assert.Single(await provider.GetAsync(CancellationToken.None)); // due again, and it works now
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task An_answer_that_cannot_be_read_is_remembered_like_a_failed_download()
    {
        var handler = new Switchable(_ => Ok("\"down for maintenance\""));
        using var http = new HttpClient(handler);
        var provider = new ExpectedValuesProvider(http, new KvStore(NewDb()), time: new ManualTime(DateTimeOffset.UtcNow));

        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Empty(await provider.GetAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task An_old_table_is_still_used_while_the_download_fails()
    {
        var kv = new KvStore(NewDb());
        kv.Set("pr_expected_json", ExpectedTable); // stored now ...
        var time = new ManualTime(DateTimeOffset.UtcNow.AddDays(2)); // ... and it is two days later: a new one is due
        var handler = new Switchable(NoNetwork);
        using var http = new HttpClient(handler);
        var provider = new ExpectedValuesProvider(http, kv, time: time);

        var first = await provider.GetAsync(CancellationToken.None);
        Assert.Equal(50_000, first[100].AvgDamage);
        Assert.Same(first, await provider.GetAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls); // one failed download, then the old table without waiting

        time.Now += ExpectedValuesProvider.RetryAfterFailure + TimeSpan.FromMinutes(1);
        handler.Answer = _ => Ok(ExpectedTable.Replace("50000", "60000"));
        Assert.Equal(60_000, (await provider.GetAsync(CancellationToken.None))[100].AvgDamage);
        Assert.Equal(2, handler.Calls);
    }

    // ------------------------------------------------------------------ roster lookup

    [Fact]
    public async Task One_name_the_api_rejects_does_not_fail_the_lookup_of_the_others()
    {
        // The batched call is rejected, so the names go one by one; one of them is rejected on its own too.
        var handler = new Switchable(req =>
        {
            var search = HttpUtility.ParseQueryString(req.RequestUri!.Query)["search"]!;
            if (search.Contains(',') || search == "Bad~Name")
                return Ok("""{"status":"error","error":{"field":"search","message":"INVALID_SEARCH","code":407,"value":"x"}}""");
            return Ok("{\"status\":\"ok\",\"data\":[{\"nickname\":\"" + search + "\",\"account_id\":" + (search == "Alpha" ? 1 : 2) + "}]}");
        });
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test-app-id");

        var found = await api.ResolveNicknamesAsync(Region.Eu, ["Alpha", "Bad~Name", "Bravo"], RequestPriority.High, CancellationToken.None);

        Assert.Equal(["Alpha", "Bravo"], found.Keys.Order());
        Assert.Equal(1, found["Alpha"].AccountId);
        Assert.Equal(4, handler.Calls); // the batch, then each name once
    }

    [Fact]
    public async Task A_player_whose_statistics_are_unavailable_is_not_asked_for_ship_statistics()
    {
        var db = NewDb();
        var cache = new ApiCache(db);
        var accounts = new AccountStore(db);
        accounts.Put(Region.Eu, "Cached_Player", 42, "Cached_Player");
        accounts.Put(Region.Eu, "Half_Known", 43, "Half_Known"); // the ID is known, statistics were never loaded
        cache.Put(Region.Eu, "account_info", "42", """
            {"account_id":42,"nickname":"Cached_Player","created_at":1500000000,"last_battle_time":1790000000,"hidden_profile":false,
             "leveling_tier":10,"statistics":{"battles":300,"pvp":{"battles":300,"wins":165,"losses":135,"damage_dealt":15000000,"xp":400000,
             "frags":300,"survived_battles":100,"planes_killed":20}}}
            """);
        cache.Put(Region.Eu, "ship_stats", "42", """
            [{"ship_id":100,"battles":300,"last_battle_time":1790000000,"pvp":{"battles":300,"wins":165,"damage_dealt":15000000,"frags":300,"xp":400000}}]
            """);
        cache.Invalidate();

        var handler = new Switchable(req => req.RequestUri!.Host.Contains("wows-numbers") ? Ok(ExpectedTable) : NoNetwork(req));
        using var http = new HttpClient(handler);
        using var scheduler = new RequestScheduler(new RateLimiter(100));
        var api = new WgApiClient(http, scheduler, () => "test-app-id");
        var service = new PlayerStatsService(api, cache, accounts, new SnapshotStore(db),
            new ExpectedValuesProvider(http, new KvStore(db)), () => new AppSettings());

        var result = await service.LoadAsync("s", Region.Eu,
            [new PlayerRequest("Cached_Player", 1, 100, false), new PlayerRequest("Half_Known", 2, 100, false)],
            RequestPriority.High, CancellationToken.None);

        Assert.Equal(LoadState.Ready, result.Single(p => p.Name == "Cached_Player").State);
        var unavailable = result.Single(p => p.Name == "Half_Known");
        Assert.Equal(LoadState.Error, unavailable.State);
        Assert.StartsWith("Statistics unavailable", unavailable.StatusText); // the explanation stays, no bare error text
        string[] shipRequests;
        lock (handler.Urls) shipRequests = handler.Urls.Where(u => u.Contains("/ships/stats/")).ToArray();
        Assert.Contains(shipRequests, u => u.Contains("account_id=42"));
        Assert.DoesNotContain(shipRequests, u => u.Contains("account_id=43"));
    }
}
