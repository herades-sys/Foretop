using System.Globalization;
using System.Net.Http;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

[Collection("App")]
public class PersonalAnalyticsFilterTests(AppFixture app)
{
    private const string Name = "FilterTester";
    private const long AccountId = 500000002;
    private const long OnlyInAccount = 900101;
    private const long AlsoRecorded = 900201;
    private static readonly ExpectedValues Expected = new(50_000, 1.0, 50);

    /// <summary>
    /// "Your account" for one test: the name in the settings and its recorded battles, kept apart from the battles
    /// other tests record, and everything put back afterwards. The account totals come from the test (no network).
    /// </summary>
    private sealed class OwnAccount : IDisposable
    {
        private readonly AppFixture _app;
        private readonly string? _name, _key;

        public OwnAccount(AppFixture app)
        {
            _app = app;
            var s = app.Host.Settings.Current;
            (_name, _key) = (s.PlayerName, s.ProtectedApplicationId);
            s.PlayerName = Name;
            app.Host.Settings.SetApplicationId(s, "test-application-id"); // the page asks for one before it loads account totals
            app.Host.Accounts.Put(Region.Eu, Name, AccountId, Name);
            // Expected values as wows-numbers sends them, so that none are downloaded.
            app.Host.Kv.Set("pr_expected_json",
                """{"time":1764000000,"data":{"900101":{"average_damage_dealt":50000,"average_frags":1.0,"win_rate":50}}}""");
        }

        public void Dispose()
        {
            var s = _app.Host.Settings.Current;
            (s.PlayerName, s.ProtectedApplicationId) = (_name, _key);
            using var c = _app.Host.Database.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM battle_results WHERE account_id = $a";
            cmd.Parameters.AddWithValue("$a", AccountId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>A recorded Random battle, <paramref name="n"/> hours ago, with its rating as Foretop stores it.</summary>
    private static BattleResult Battle(int n, bool win, long damage, int kills, string mode = ResultModes.Random)
    {
        var at = DateTimeOffset.UtcNow.AddHours(-n);
        var totals = new StatTotals(1, win ? 1 : 0, win ? 0 : 1, 0, damage, 1500, kills, win ? 1 : 0, 0);
        var rating = PersonalRating.Compute([(AlsoRecorded, totals)], new Dictionary<long, ExpectedValues> { [AlsoRecorded] = Expected });
        return new BattleResult("filter-test-" + n, Region.Eu, AccountId, mode, AlsoRecorded, at, at.AddMinutes(15), ResultStatus.Ok,
            null, totals, at.AddMinutes(20),
            // Everything the page would otherwise look up (map, ship, expected values) is here: no network in tests.
            new PersonalExtras
            {
                Map = "Two Brothers", MatchGroup = mode, ShipName = "Recorded ship", ShipTier = 8, ShipClass = "Battleship",
                Rating = rating, RatingExpected = [Expected.AvgDamage, Expected.AvgFrags, Expected.WinRate],
            });
    }

    private static PlayerSummary Account(params (long Ship, int Battles, int Wins)[] ships) => new()
    {
        Name = Name, AccountId = AccountId, State = LoadState.Ready, StatsFetchedAt = DateTimeOffset.Now,
        Ships = ships.Select(s => new ShipPerformance(s.Ship, new StatTotals(s.Battles, s.Wins, s.Battles - s.Wins, 0, 60_000L * s.Battles, 1500L * s.Battles, s.Battles, s.Battles / 2, 0), null, null)).ToList(),
    };

    /// <summary>Lets the page do what it queued (a filter change rebuilds it a moment later).</summary>
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static string Card(PersonalAnalyticsViewModel vm, string label) => vm.Cards.Single(c => c.Label == label).Value;

    [Fact]
    public Task A_reload_that_fails_keeps_the_account_totals_shown_and_says_why() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var answer = Task.FromResult(Account((OnlyInAccount, 200, 110), (AlsoRecorded, 100, 40)));
        var vm = new PersonalAnalyticsViewModel(app.Host) { AccountLoader = (_, _) => answer };
        await vm.ReloadCommand.ExecuteAsync(null);
        await vm.LoadAccountAsync(Name, Region.Eu);
        Assert.Equal(300.ToString("N0"), Card(vm, "Battles"));
        Assert.StartsWith("Whole account: ", vm.AccountTierNote);

        // The API cannot be reached and nothing is cached: the service answers without ships. Before, the totals were
        // emptied when the reload began and stayed empty, and the note did not give the reason.
        answer = Task.FromResult(new PlayerSummary { Name = Name, State = LoadState.Error, StatusText = "Wargaming API unreachable and nothing cached for this player" });
        await vm.LoadAccountAsync(Name, Region.Eu);
        vm.Filters.SetTiers([]); // any filter change builds the page again from the totals it holds
        await Idle();
        Assert.Equal(300.ToString("N0"), Card(vm, "Battles"));
        Assert.True(vm.HasBattles);
        Assert.Contains("could not be loaded: Wargaming API unreachable", vm.AccountTierNote);
        Assert.Contains("still showing the totals fetched", vm.AccountTierNote);

        // The same when the request itself fails.
        answer = Task.FromException<PlayerSummary>(new HttpRequestException("No such host is known."));
        await vm.LoadAccountAsync(Name, Region.Eu);
        vm.Filters.SetTiers([]);
        await Idle();
        Assert.Equal(300.ToString("N0"), Card(vm, "Battles"));
        Assert.Contains("could not be loaded: The server could not be reached", vm.AccountTierNote);
        Assert.Contains("still showing the totals fetched", vm.AccountTierNote);

        // New totals replace the old ones when they have arrived.
        answer = Task.FromResult(Account((OnlyInAccount, 201, 111), (AlsoRecorded, 100, 40)));
        await vm.LoadAccountAsync(Name, Region.Eu);
        Assert.Equal(301.ToString("N0"), Card(vm, "Battles"));
        Assert.StartsWith("Whole account: ", vm.AccountTierNote);

        // A hidden profile is an answer, not a failure: there are no per-ship totals to show any more.
        answer = Task.FromResult(new PlayerSummary { Name = Name, State = LoadState.Hidden, Hidden = true });
        await vm.LoadAccountAsync(Name, Region.Eu);
        Assert.Empty(vm.Cards);
        Assert.False(vm.HasBattles);
        Assert.Contains("hidden", vm.AccountTierNote);
    });

    [Fact]
    public Task A_failed_load_for_another_account_does_not_show_the_previous_account() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var answer = Task.FromResult(Account((OnlyInAccount, 200, 110)));
        var vm = new PersonalAnalyticsViewModel(app.Host) { AccountLoader = (_, _) => answer };
        await vm.ReloadCommand.ExecuteAsync(null);
        await vm.LoadAccountAsync(Name, Region.Eu);
        Assert.Equal(200.ToString("N0"), Card(vm, "Battles"));

        // The name in Settings changed (or the server): the totals on the page belong to someone else now.
        answer = Task.FromException<PlayerSummary>(new HttpRequestException("No such host is known."));
        await vm.LoadAccountAsync("SomeoneElse", Region.Eu);
        Assert.Empty(vm.Cards);
        Assert.False(vm.HasBattles);
        Assert.Equal("Your per-ship statistics could not be loaded: The server could not be reached. Check the internet connection.", vm.AccountTierNote);
    });

    [Fact]
    public Task A_ship_picked_for_the_whole_account_stays_picked_and_shown_after_the_switch_to_recorded_battles() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        app.Host.Results.Store.UpsertMany([Battle(1, true, 60_000, 1), Battle(2, false, 30_000, 0), Battle(3, true, 90_000, 2)]);
        var answer = Task.FromResult(Account((OnlyInAccount, 200, 110), (AlsoRecorded, 100, 40)));
        var vm = new PersonalAnalyticsViewModel(app.Host) { AccountLoader = (_, _) => answer };
        await vm.ReloadCommand.ExecuteAsync(null);
        await vm.LoadAccountAsync(Name, Region.Eu);

        // Whole account: pick a ship that was never played in a recorded battle.
        var pick = vm.Filters.ShipPicks.Single(p => p.Ship.Id == OnlyInAccount);
        pick.IsChecked = true;
        await Idle();
        Assert.Equal([pick.Label], vm.Filters.Active.Select(a => a.Text));
        Assert.Equal(200.ToString("N0"), Card(vm, "Battles"));

        // Recorded battles do not have that ship. Before, the pick was dropped without a word: the label still showed
        // the ship while every recorded battle was counted.
        vm.Filters.Source = AnalyticsSource.Recorded;
        await Idle();
        Assert.Equal([pick.Label], vm.Filters.Active.Select(a => a.Text));
        Assert.Equal([OnlyInAccount], vm.Global.Ships);
        var kept = vm.Filters.ShipPicks.Single(p => p.Ship.Id == OnlyInAccount);
        Assert.True(kept.IsChecked);
        Assert.Equal(0, kept.Battles);
        Assert.False(vm.HasBattles);
        Assert.StartsWith("0 of 3 battles match", vm.SelectionText);

        // Removing the label removes the filter, and the ship leaves the list it has no battles in.
        vm.Filters.Active.Single().Remove.Execute(null);
        await Idle();
        Assert.Empty(vm.Filters.Active);
        Assert.Empty(vm.Global.Ships);
        Assert.DoesNotContain(vm.Filters.ShipPicks, p => p.Ship.Id == OnlyInAccount);
        Assert.StartsWith("3 of 3 battles match", vm.SelectionText);
    });

    [Fact]
    public Task A_chosen_nation_that_the_new_data_does_not_have_stays_chosen_and_shown() => app.OnUi(() =>
    {
        var filters = new AnalyticsFilterViewModel();
        filters.SetNations(["usa", "japan"]);
        filters.Nation = filters.Nations.Single(n => n.Value == "japan");
        Assert.Equal(["Japan"], filters.Active.Select(a => a.Text));

        // The data changes (the switch to recorded battles, none of them in a Japanese ship). Before, the choice went
        // back to "All nations" while the label still said Japan.
        filters.SetNations(["usa"]);
        Assert.Equal("japan", filters.Nation.Value);
        Assert.Equal(["japan"], filters.Build().Nations);
        Assert.Equal(["Japan"], filters.Active.Select(a => a.Text));

        filters.Active.Single().Remove.Execute(null);
        filters.SetNations(["usa"]);
        Assert.Empty(filters.Active);
        Assert.Empty(filters.Build().Nations);
        Assert.Equal([null, "usa"], filters.Nations.Select(n => n.Value));
    });

    [Fact]
    public Task The_battle_rating_trend_over_several_battles_gives_the_value_of_the_PR_card_for_the_same_battles() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        // A strong victory and a weak defeat in turn: the mean of the two per-battle ratings is far from the PR of both.
        var battles = Enumerable.Range(1, 12).Select(n => n % 2 == 0 ? Battle(n, true, 120_000, 2) : Battle(n, false, 15_000, 0)).ToList();
        battles.Add(Battle(13, true, 40_000, 1, ResultModes.Coop)); // no rating outside Random battles
        app.Host.Results.Store.UpsertMany(battles);
        var vm = new PersonalAnalyticsViewModel(app.Host) { AccountLoader = (_, _) => Task.FromResult(Account()) };
        vm.Filters.Source = AnalyticsSource.Recorded;
        vm.Filters.Period = vm.Filters.Periods.Single(p => p.LastBattles == 10);
        vm.Metric = "Battle rating";
        vm.SeriesMode = SeriesMode.Rolling;
        await vm.ReloadCommand.ExecuteAsync(null);

        // Rolling 10 over the last 10 battles: the last point covers exactly the battles of the PR card.
        var card = Card(vm, "PR");
        var points = vm.Trend.Single().Points;
        Assert.Equal(10, points.Count);
        Assert.Equal(card, points[^1].Y.ToString("0", CultureInfo.CurrentCulture));
        var meanOfRatings = battles.Take(10).Average(b => b.Extras!.Rating!.Value);
        Assert.NotEqual(card, meanOfRatings.ToString("0", CultureInfo.CurrentCulture)); // else this test would not tell the two apart

        // "Overall average" over every recorded battle: again the card's value at the last point.
        vm.Filters.Period = vm.Filters.Periods[0];
        vm.SeriesMode = SeriesMode.Cumulative;
        await Idle();
        Assert.Equal(13.ToString("N0"), Card(vm, "Battles"));
        points = vm.Trend.Single().Points;
        Assert.Equal(12, points.Count);
        Assert.Equal(Card(vm, "PR"), points[^1].Y.ToString("0", CultureInfo.CurrentCulture));

        // Per battle it stays each battle's own rating.
        vm.SeriesMode = SeriesMode.PerBattle;
        Assert.Equal(battles.Take(12).Reverse<BattleResult>().Select(b => b.Extras!.Rating!.Value), vm.Trend.Single().Points.Select(p => p.Y));
    });
}
