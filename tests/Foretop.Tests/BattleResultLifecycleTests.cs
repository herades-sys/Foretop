using System.Net;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Settings;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging.Abstractions;

namespace Foretop.Tests;

/// <summary>An own battle from its start to its result when the API is slow, down or silent.</summary>
public class BattleResultLifecycleTests
{
    /// <summary>The fake API: account totals as the test sets them; an answer that throws is a network failure.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        /// <summary>Called for account/info with the number of the call (1, 2, …); returns the response body.</summary>
        public Func<int, Task<string>> AccountInfo = _ => Task.FromResult(Totals(100));
        public int AccountInfoCalls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsolutePath;
            string body;
            if (url.Contains("/account/info/")) body = await AccountInfo(Interlocked.Increment(ref AccountInfoCalls));
            else if (url.Contains("/ships/stats/")) body = """{"status":"ok","data":{"42":null}}""";
            else throw new InvalidOperationException("unexpected request " + url);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    /// <summary>account/info with <paramref name="battles"/> Random battles, each worth 50 000 damage and 1 000 XP.</summary>
    private static string Totals(int battles) =>
        "{\"status\":\"ok\",\"data\":{\"42\":{\"account_id\":42,\"nickname\":\"Bob\",\"hidden_profile\":false,\"statistics\":{\"pvp\":" +
        $"{{\"battles\":{battles},\"wins\":{battles / 2},\"losses\":{battles - battles / 2},\"draws\":0,\"damage_dealt\":{battles * 50_000L}," +
        $"\"xp\":{battles * 1000},\"frags\":{battles},\"survived_battles\":40,\"planes_killed\":0}}}}}}}}}}";

    private static StatTotals Baseline(int battles) =>
        new(battles, battles / 2, battles - battles / 2, 0, battles * 50_000L, battles * 1000, battles, 40, 0);

    private static ArenaInfo Battle(string matchGroup = "pvp", string foe = "Foe") =>
        new(matchGroup, "42_Neighbors", null, null, 12, DateTime.Now, "Bob", null, null,
            [new ArenaVehicle("Bob", 7, 0, 1), new ArenaVehicle(foe, 9, 2, 2)], "{}");

    private static (BattleResultTracker Tracker, BattleResultStore Store, FakeApi Api) Setup()
    {
        var fake = new FakeApi();
        var api = new WgApiClient(new HttpClient(fake), new RequestScheduler(new RateLimiter(100)), () => "test");
        var db = new Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var accounts = new AccountStore(db);
        accounts.Put(Region.Eu, "Bob", 42, "Bob"); // the own account is known: no name lookup
        var store = new BattleResultStore(db);
        var tracker = new BattleResultTracker(api, accounts, store, new SnapshotStore(db), () => new AppSettings(),
            NullLogger<BattleResultTracker>.Instance)
        {
            StartRetryDelay = TimeSpan.FromMilliseconds(10),
            LateBaselineEvery = TimeSpan.FromMilliseconds(50),
        };
        return (tracker, store, fake);
    }

    private static async Task<BattleResult> WaitFor(BattleResultStore store, string key, Func<BattleResult, bool> until)
    {
        for (var i = 0; i < 400; i++)
        {
            if (store.Get(key) is { } r && until(r)) return r;
            await Task.Delay(50);
        }
        throw new TimeoutException($"battle {key} did not reach the expected state; it is {store.Get(key)}");
    }

    [Fact]
    public async Task A_battle_whose_totals_cannot_be_read_at_its_start_gets_them_when_the_api_answers_during_the_battle()
    {
        var (tracker, store, api) = Setup();
        var down = true;
        api.AccountInfo = _ => down ? throw new HttpRequestException("No such host is known.") : Task.FromResult(Totals(100));
        var info = Battle();

        var start = tracker.OnBattleStartedAsync(info);
        // The API is down: the battle is there as running, without totals, and not written off as "no result".
        var waiting = await WaitFor(store, info.BattleKey, _ => true);
        Assert.Equal(ResultStatus.Pending, waiting.Status);
        Assert.Null(waiting.Baseline);
        Assert.Null(waiting.EndedAt);

        down = false; // back while the battle still runs
        await start.WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Pending, row.Status);
        Assert.Equal(100, row.Baseline!.Battles);
        Assert.Equal("Neighbors", row.Extras!.Map);

        // And from there it is a battle like any other: over, counted, one battle's result.
        await tracker.OnBattleEndedAsync();
        api.AccountInfo = _ => Task.FromResult(Totals(101));
        Assert.False(await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));
        var done = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Ok, done.Status);
        Assert.Equal((1, 50_000L), (done.Result!.Battles, done.Result.Damage));
    }

    [Fact]
    public async Task A_battle_that_is_over_before_its_totals_could_be_read_has_no_result()
    {
        var (tracker, store, api) = Setup();
        var down = true;
        api.AccountInfo = _ => down ? throw new HttpRequestException("No such host is known.") : Task.FromResult(Totals(101));
        var info = Battle();

        var start = tracker.OnBattleStartedAsync(info);
        await WaitFor(store, info.BattleKey, r => r is { Status: ResultStatus.Pending, Baseline: null });
        await tracker.OnBattleEndedAsync();

        // Totals read from now on may already count the battle: they are no baseline, and nothing is made up.
        var ended = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Unavailable, ended.Status);
        Assert.NotNull(ended.EndedAt);
        Assert.Equal(ResultMath.NoStartTotalsNote, ended.Extras!.ResultNote);

        down = false;
        await start.WaitAsync(TimeSpan.FromSeconds(20)); // the reading stops by itself
        Assert.False(await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));
        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Unavailable, row.Status);
        Assert.Null(row.Baseline);
        Assert.Null(row.Result);
    }

    [Fact]
    public async Task At_start_up_a_battle_left_without_totals_has_no_result_and_nothing_waits_for_it()
    {
        // Foretop was closed during a battle whose totals had not been read yet (the API was down).
        var (tracker, store, api) = Setup();
        var t0 = DateTimeOffset.UtcNow.AddHours(-1);
        store.Upsert(new BattleResult("cut", Region.Eu, 42, ResultModes.Random, 7, t0, null, ResultStatus.Pending, null, null, null));

        await tracker.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get("cut")!;
        Assert.Equal(ResultStatus.Unavailable, row.Status);
        Assert.Equal(ResultMath.NoStartTotalsNote, row.Extras!.ResultNote);
        Assert.NotNull(row.EndedAt);
        Assert.Empty(store.AllOpen());
        Assert.Equal(0, api.AccountInfoCalls);
    }

    [Fact]
    public async Task A_hidden_profile_is_no_result_at_once_and_is_not_asked_again()
    {
        var (tracker, store, api) = Setup();
        api.AccountInfo = _ => Task.FromResult("""{"status":"ok","data":{"42":{"account_id":42,"nickname":"Bob","hidden_profile":true,"statistics":null}}}""");
        var info = Battle();

        await tracker.OnBattleStartedAsync(info).WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Unavailable, row.Status);
        // The row says why: a hidden profile is not "the API keeps no totals for this battle type".
        Assert.Equal(ResultMath.HiddenProfileNote, row.Extras!.ResultNote);
        Assert.Equal(1, api.AccountInfoCalls);
    }

    [Fact]
    public async Task A_battle_whose_totals_stay_unreadable_says_so_and_not_that_the_profile_is_hidden()
    {
        var (tracker, store, api) = Setup();
        api.AccountInfo = _ => throw new HttpRequestException("No such host is known.");
        // The roster carries a start time long past: it is too late to ask again, so the row is closed at once.
        var info = Battle() with { StartedAt = DateTime.Now.AddHours(-1) };

        await tracker.OnBattleStartedAsync(info).WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Unavailable, row.Status);
        Assert.Equal(ResultMath.NoStartTotalsNote, row.Extras!.ResultNote);
    }

    [Fact]
    public async Task A_battle_type_without_api_totals_is_stored_as_before_without_asking_the_api()
    {
        var (tracker, store, api) = Setup();
        var info = Battle("clan");

        await tracker.OnBattleStartedAsync(info).WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get(info.BattleKey)!;
        Assert.Equal((ResultStatus.Unavailable, "clan"), (row.Status, row.Mode));
        Assert.Null(row.Baseline);
        Assert.Null(row.Extras);
        Assert.Equal(0, api.AccountInfoCalls);
    }

    [Fact]
    public async Task The_lock_is_free_while_the_totals_at_the_start_of_a_battle_are_read()
    {
        var (tracker, store, api) = Setup();
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.AccountInfo = async _ =>
        {
            called.TrySetResult();
            await release.Task; // a slow API
            return Totals(100);
        };
        var info = Battle();

        var start = tracker.OnBattleStartedAsync(info);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(tracker.IsLocked); // the end of the battle and the checks of earlier battles do not wait for this call

        release.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(20));
        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Pending, row.Status);
        Assert.Equal(100, row.Baseline!.Battles);
    }

    [Fact]
    public async Task Totals_overtaken_by_a_check_while_they_were_read_are_read_again()
    {
        // An earlier battle is waiting for its result. The next battle starts and reads the totals (100, answer held back).
        // Meanwhile a check reads 101 and counts the earlier battle. The held-back 100 must not become the new battle's
        // baseline: the earlier battle would then be counted a second time, as part of the new one.
        var (tracker, store, api) = Setup();
        var firstCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.AccountInfo = async call =>
        {
            if (call != 1) return Totals(101);
            firstCalled.TrySetResult();
            await releaseFirst.Task;
            return Totals(100);
        };
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-20);
        store.Upsert(new BattleResult("earlier", Region.Eu, 42, ResultModes.Random, 7, t0, t0.AddMinutes(15), ResultStatus.Pending,
            Baseline(100), null, null));
        var info = Battle();

        var start = tracker.OnBattleStartedAsync(info);
        await firstCalled.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(await tracker.CheckOpenAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(ResultStatus.Ok, store.Get("earlier")!.Status);
        releaseFirst.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(20));

        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Pending, row.Status);
        Assert.Equal(101, row.Baseline!.Battles);
        Assert.Equal(1, store.Get("earlier")!.Result!.Battles);
    }

    [Fact]
    public async Task A_battle_not_counted_within_a_day_is_given_up_when_results_are_checked_not_only_at_start_up()
    {
        // Foretop has been running since the day before yesterday. The old battle was never counted; the totals now
        // show one battle more, which is a later battle (played without Foretop seeing it), not this one.
        var (tracker, store, api) = Setup();
        api.AccountInfo = _ => Task.FromResult(Totals(101));
        var t0 = DateTimeOffset.UtcNow.AddDays(-2);
        store.Upsert(new BattleResult("old", Region.Eu, 42, ResultModes.Random, 7, t0, t0.AddMinutes(15), ResultStatus.Pending,
            Baseline(100), null, null));
        var changed = 0;
        tracker.Changed += () => Interlocked.Increment(ref changed);

        Assert.False(await tracker.PollOnceAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

        var row = store.Get("old")!;
        Assert.Equal(ResultStatus.Expired, row.Status);
        Assert.Null(row.Result);
        Assert.Equal(1, changed); // the views are told
    }

    [Fact]
    public async Task A_battle_not_counted_within_a_day_is_given_up_when_the_next_battle_starts()
    {
        var (tracker, store, _) = Setup();
        var t0 = DateTimeOffset.UtcNow.AddDays(-2);
        store.Upsert(new BattleResult("old", Region.Eu, 42, ResultModes.Random, 7, t0, t0.AddMinutes(15), ResultStatus.Pending,
            Baseline(100), null, null));
        var info = Battle();

        await tracker.OnBattleStartedAsync(info).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(ResultStatus.Expired, store.Get("old")!.Status);
        var row = store.Get(info.BattleKey)!;
        Assert.Equal(ResultStatus.Pending, row.Status); // and the new battle is on its own
        Assert.Equal(100, row.Baseline!.Battles);
    }
}
