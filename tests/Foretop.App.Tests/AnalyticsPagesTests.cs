using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Foretop.App.Charts;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// The Analytics page in tabs and parts: which part is on screen, what the page says in place of a part with nothing to
/// show, the tables a page at a time sorted by their headers, and the cards that turn pages where they do not fit.
/// </summary>
[Collection("App")]
public class AnalyticsPagesTests(AppFixture app)
{
    private const string Name = "PartsTester";
    private const long AccountId = 500000003;

    /// <summary>"Your account" for one test, its recorded battles kept apart from other tests' and removed afterwards.</summary>
    private sealed class OwnAccount : IDisposable
    {
        private readonly AppFixture _app;
        private readonly string? _name;

        public OwnAccount(AppFixture app)
        {
            _app = app;
            _name = app.Host.Settings.Current.PlayerName;
            app.Host.Settings.Current.PlayerName = Name;
            app.Host.Accounts.Put(Region.Eu, Name, AccountId, Name);
        }

        public void Dispose()
        {
            _app.Host.Settings.Current.PlayerName = _name;
            using var c = _app.Host.Database.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM battle_results WHERE account_id = $a";
            cmd.Parameters.AddWithValue("$a", AccountId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>A recorded Random battle <paramref name="n"/> hours ago, with everything the page would look up.</summary>
    private static BattleResult Battle(int n, bool win, long damage, int tier = 8, string ship = "Alpha", long shipId = 910001, string map = "Two Brothers")
    {
        var at = DateTimeOffset.UtcNow.AddHours(-n);
        var totals = new StatTotals(1, win ? 1 : 0, win ? 0 : 1, 0, damage, 1500, 1, win ? 1 : 0, 0);
        return new BattleResult("parts-test-" + n, Region.Eu, AccountId, ResultModes.Random, shipId, at, at.AddMinutes(15), ResultStatus.Ok,
            null, totals, at.AddMinutes(20),
            new PersonalExtras
            {
                Map = map, MatchGroup = "pvp", ShipName = ship, ShipTier = tier, ShipClass = "Battleship",
                Rating = 1500, RatingExpected = [50_000, 1.0, 50],
            });
    }

    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private async Task<PersonalAnalyticsViewModel> Recorded(params BattleResult[] battles)
    {
        app.Host.Results.Store.UpsertMany(battles);
        var vm = new PersonalAnalyticsViewModel(app.Host) { AccountLoader = (_, _) => Task.FromResult(new PlayerSummary { Name = Name, State = LoadState.Ready }) };
        vm.Filters.Source = AnalyticsSource.Recorded;
        await vm.ReloadCommand.ExecuteAsync(null);
        await Idle();
        return vm;
    }

    // ------------------------------------------------------------------ tabs and parts

    [Fact]
    public Task Each_tab_of_your_own_results_keeps_the_part_it_showed_last() => app.OnUi(() =>
    {
        var vm = new PersonalAnalyticsViewModel(app.Host);
        Assert.Equal(AnalyticsSection.Performance, vm.Section);
        Assert.Equal(AnalyticsPart.Summary, vm.Part);
        Assert.Equal(["Summary", "Last battle", "Trends", "Battles", "Compare periods"], vm.SectionParts.Select(p => p.Label));

        vm.Part = AnalyticsPart.Trends;
        vm.Section = AnalyticsSection.Ships;
        Assert.Equal(AnalyticsPart.BestShips, vm.Part);
        Assert.Equal(["Best and worst", "Damage and win rate", "Compare ships"], vm.SectionParts.Select(p => p.Label));

        vm.Part = AnalyticsPart.CompareShips;
        vm.Section = AnalyticsSection.Performance;
        Assert.Equal(AnalyticsPart.Trends, vm.Part);
        vm.Section = AnalyticsSection.Ships;
        Assert.Equal(AnalyticsPart.CompareShips, vm.Part);

        // A part of another tab leads to that tab; the list of a narrow window chooses the same way.
        vm.Part = AnalyticsPart.PrTrend;
        Assert.Equal(AnalyticsSection.Tiers, vm.Section);
        vm.PartChoice = vm.SectionParts.Single(p => p.Label == "Compare tiers");
        Assert.Equal(AnalyticsPart.CompareTiers, vm.Part);
        Assert.Equal("Compare tiers", vm.PartChoice!.Label);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_tab_line_leads_to_the_three_tabs_of_your_results_the_battle_overview_and_the_comparison() => app.OnUi(() =>
    {
        var personal = new PersonalAnalyticsViewModel(app.Host);
        var vm = new AnalyticsViewModel(personal, new StatisticsViewModel(app.Host), new PlayerComparisonViewModel(app.Host));
        Assert.Equal(AnalyticsArea.Performance, vm.Area);
        Assert.Same(personal, vm.Current);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Area = AnalyticsArea.Tiers;
        Assert.Equal(AnalyticsTab.Personal, vm.Tab);
        Assert.Equal(AnalyticsSection.Tiers, personal.Section);
        Assert.Same(personal, vm.Current);

        vm.Area = AnalyticsArea.Overview;
        Assert.Equal(AnalyticsTab.Recorded, vm.Tab);
        Assert.True(vm.ShowRecorded);
        Assert.Same(vm.Recorded, vm.Current);
        Assert.True(vm.CanReload);

        vm.Area = AnalyticsArea.Comparison;
        Assert.Same(vm.Comparison, vm.Current);
        Assert.False(vm.CanReload); // the comparison asks for each player itself
        Assert.False(vm.ReloadCommand.CanExecute(null));

        // A part chosen from elsewhere (the Dashboard, a switch) moves the tab line along.
        vm.Area = AnalyticsArea.Performance;
        raised.Clear();
        personal.Part = AnalyticsPart.CompareShips;
        Assert.Equal(AnalyticsArea.Ships, vm.Area);
        Assert.Contains(nameof(vm.Area), raised);
        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ in place of a part

    [Fact]
    public Task A_part_that_goes_battle_by_battle_offers_the_recorded_battles_while_the_whole_account_is_chosen() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded(Battle(1, true, 60_000), Battle(2, false, 30_000));
        vm.Part = AnalyticsPart.Battles;
        Assert.Null(vm.PageMessage);

        vm.Filters.Source = AnalyticsSource.Account;
        await Idle();
        Assert.Equal(PageMessageAction.ShowRecorded, vm.MessageAction);
        Assert.Contains("needs the battles Foretop recorded", vm.PageMessage);
        Assert.Equal("Show recorded battles", vm.MessageActionText);

        vm.MessageDoCommand.Execute(null);
        await Idle();
        Assert.Equal(AnalyticsSource.Recorded, vm.Filters.Source);
        Assert.Null(vm.PageMessage);
        Assert.Equal(PageMessageAction.None, vm.MessageAction);
        Assert.Equal(2, vm.History.Sorted.Count);
    });

    [Fact]
    public Task Filters_that_leave_no_battle_say_so_and_offer_to_clear_them() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded(Battle(1, true, 60_000, tier: 8), Battle(2, false, 30_000, tier: 8));
        vm.Filters.SetTiers([5]);
        await Idle();
        Assert.False(vm.HasBattles);
        Assert.Equal(PageMessageAction.ClearFilters, vm.MessageAction);
        Assert.Equal("Clear filters", vm.MessageActionText);

        vm.MessageDoCommand.Execute(null);
        await Idle();
        Assert.True(vm.HasBattles);
        Assert.Null(vm.PageMessage);
    });

    [Fact]
    public Task Without_recorded_results_the_page_says_so_and_offers_the_whole_account() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded();
        Assert.Equal(PageMessageAction.ShowAccount, vm.MessageAction);
        Assert.StartsWith("No results recorded yet.", vm.PageMessage);
        Assert.Equal("Show the whole account", vm.MessageActionText);
    });

    // ------------------------------------------------------------------ tables a page at a time

    [Fact]
    public Task The_battle_table_sorts_the_whole_list_by_its_headers_and_follows_the_search_and_the_result() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded(
            Battle(1, true, 40_000, ship: "Alpha", map: "Shards"),
            Battle(2, false, 90_000, ship: "Bravo", map: "Islands"),
            Battle(3, true, 10_000, ship: "Alpha", map: "Islands"),
            Battle(4, false, 70_000, ship: "Bravo", map: "Shards"),
            Battle(5, true, 50_000, ship: "Alpha", map: "Shards"));
        var table = vm.History;
        // Newest first until a header is clicked.
        Assert.Null(table.SortKey);
        Assert.Equal([40_000L, 90_000, 10_000, 70_000, 50_000], table.Sorted.Select(r => r.Damage));

        // Two rows a page; a click on DAMAGE sorts every page, the largest first, and goes back to the first page.
        table.Pages.PageSize = 2;
        table.NextCommand.Execute(null);
        Assert.Equal(1, table.Pages.PageIndex);
        Assert.True(table.SortBy("Damage"));
        Assert.True(table.SortDescending);
        Assert.Equal(0, table.Pages.PageIndex);
        Assert.Equal([90_000L, 70_000], table.Pages.Rows.Select(r => r.Damage));
        Assert.Equal("1–2 of 5", table.Pages.RangeText);
        Assert.True(table.SortBy("Damage")); // the second click turns the order round
        Assert.False(table.SortDescending);
        Assert.Equal([10_000L, 40_000], table.Pages.Rows.Select(r => r.Damage));

        // A text column starts from A.
        table.SortBy("Ship");
        Assert.False(table.SortDescending);
        Assert.Equal(["Alpha", "Alpha", "Alpha", "Bravo", "Bravo"], table.Sorted.Select(r => r.Ship));
        Assert.False(table.SortBy("No such column"));

        // The search and the result narrow the table; the sort stays.
        table.SortBy("Damage");
        vm.Search = "islands";
        await Idle();
        Assert.Equal([90_000L, 10_000], table.Sorted.Select(r => r.Damage));
        vm.Search = "";
        vm.TableResult = "Victory";
        await Idle();
        Assert.Equal([50_000L, 40_000, 10_000], table.Sorted.Select(r => r.Damage));
        Assert.Equal("Damage", table.SortKey);
    });

    [Fact]
    public Task The_tier_table_keeps_its_totals_row_at_the_bottom_whatever_the_order() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded(Battle(1, true, 60_000, tier: 8), Battle(2, false, 30_000, tier: 10, ship: "Bravo", shipId: 910002),
            Battle(3, true, 80_000, tier: 10, ship: "Bravo", shipId: 910002));
        var table = vm.TierOverview.Table;
        Assert.Equal(["Tier VIII", "Tier X", "All tiers"], table.Sorted.Select(r => r.Label));

        table.SortBy("Battles");
        Assert.Equal(["Tier X", "Tier VIII", "All tiers"], table.Sorted.Select(r => r.Label));
        table.SortBy("Battles");
        Assert.Equal(["Tier VIII", "Tier X", "All tiers"], table.Sorted.Select(r => r.Label));
        table.SortBy("AvgDamageSort");
        Assert.Equal(["Tier VIII", "Tier X", "All tiers"], table.Sorted.Select(r => r.Label)); // 60 000 against 55 000
        Assert.Equal(3, table.Sorted[^1].Battles);
    });

    [Fact]
    public Task The_damage_per_ship_table_has_the_rows_of_the_chart_and_follows_its_minimum() => app.OnUi(async () =>
    {
        using var own = new OwnAccount(app);
        var vm = await Recorded([.. Enumerable.Range(1, 5).Select(n => Battle(n, n % 2 == 0, 20_000 * n)), Battle(6, true, 90_000, ship: "Bravo", shipId: 910002)]);
        var panel = vm.DamagePerShip;
        Assert.False(panel.ShowTable);
        Assert.Equal(panel.Rows.Select(r => r.Label), panel.Table.Sorted.Select(r => r.Label));
        Assert.Equal(2, panel.Table.Sorted.Count);
        Assert.Equal(panel.Bars.Count, panel.BarPages.Pages.Count);

        panel.Min = panel.Mins.Single(m => m.Value == 5);
        await Idle();
        Assert.Equal(["Alpha"], panel.Table.Sorted.Select(r => r.Label).Select(l => l.Split(' ')[^1]));
    });

    [Fact]
    public Task The_players_met_sort_by_name_from_A_and_by_counts_from_the_most() => app.OnUi(() =>
    {
        var vm = new StatisticsViewModel(app.Host);
        var day = new DateTime(2026, 11, 1);
        vm.Players.Set([new("Bravo", 2, 2, 0, day, ""), new("Alpha", 5, 1, 4, day.AddDays(2), ""), new("Charlie", 3, 0, 3, day.AddDays(1), "")]);
        Assert.Equal(["Bravo", "Alpha", "Charlie"], vm.Players.Sorted.Select(p => p.Name));

        vm.Players.SortBy("Name");
        Assert.Equal(["Alpha", "Bravo", "Charlie"], vm.Players.Sorted.Select(p => p.Name));
        vm.Players.SortBy("Times");
        Assert.Equal([5, 3, 2], vm.Players.Sorted.Select(p => p.Times));
        vm.Players.SortBy("LastSeen");
        Assert.Equal(["Alpha", "Charlie", "Bravo"], vm.Players.Sorted.Select(p => p.Name));
        Assert.False(vm.Players.SortBy("LastStats")); // "THEN" is a text of figures, not sorted
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_sorted_table_puts_empty_values_last_and_keeps_pinned_rows_at_the_bottom() => app.OnUi(() =>
    {
        var table = new SortedTable<(string Name, int? Value)>(key => key == "Value" ? r => r.Value : null, pinnedLast: r => r.Name == "Total");
        table.Set([("Total", 99), ("a", 2), ("b", null), ("c", 5)]);
        Assert.Equal(["a", "b", "c", "Total"], table.Sorted.Select(r => r.Name));
        table.SortBy("Value");
        Assert.Equal(["c", "a", "b", "Total"], table.Sorted.Select(r => r.Name));
        table.SortBy("Value");
        Assert.Equal(["a", "c", "b", "Total"], table.Sorted.Select(r => r.Name));

        // New rows keep the sort; a page past the end of a shorter list shows the last page.
        table.Pages.PageSize = 1;
        table.Pages.PageIndex = 3;
        table.Set([("Total", 1), ("x", 7)], firstPage: false);
        Assert.Equal(["x", "Total"], table.Sorted.Select(r => r.Name));
        Assert.Equal(1, table.Pages.PageIndex);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Only_the_sorted_column_of_a_paged_table_carries_the_arrow() => app.OnUi(() =>
    {
        var table = new SortedTable<(string Name, int? Value)>(key => key == "Value" ? r => r.Value : null);
        table.Set([("a", 1), ("b", 2)]);
        var grid = new DataGrid();
        grid.Columns.Add(new DataGridTextColumn { Header = "VALUE", SortMemberPath = "Value" });
        grid.Columns.Add(new DataGridTextColumn { Header = "THEN" }); // a column that does not sort
        TableSorting.SetTable(grid, table);
        Assert.Equal(["VALUE", "THEN"], grid.Columns.Select(c => c.Header));

        table.SortBy("Value");
        Assert.Equal(["VALUE ↓", "THEN"], grid.Columns.Select(c => c.Header));
        table.SortBy("Value");
        Assert.Equal(["VALUE ↑", "THEN"], grid.Columns.Select(c => c.Header));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Every_page_of_a_bar_chart_is_drawn_on_the_scale_of_the_whole_list() => app.OnUi(() =>
    {
        var bars = new BarPages();
        bars.Set([new ChartBar("a", 10, "10"), new ChartBar("b", 40, "40"), new ChartBar("c", 25, "25")]);
        bars.Pages.PageSize = 2;
        bars.Pages.NextCommand.Execute(null);
        Assert.Equal(["c"], bars.Pages.Rows.Select(b => b.Label));
        Assert.Equal(40, bars.Max);
        bars.Set([]);
        Assert.True(double.IsNaN(bars.Max));
        Assert.False(bars.Pages.HasRows);
        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ cards that turn pages

    private static CardDeck Deck(bool leaveRoom, params int[] spans)
    {
        var deck = new CardDeck { MinItemWidth = 300, MinItemHeight = 180, Gap = 10, SpanLeavesRoom = leaveRoom };
        foreach (var span in spans)
        {
            var card = new Border();
            CardDeck.SetSpan(card, span);
            deck.Children.Add(card);
        }
        return deck;
    }

    private static void Lay(FrameworkElement e, double w, double h)
    {
        e.Measure(new Size(w, h));
        e.Arrange(new Rect(0, 0, w, h));
    }

    [Fact]
    public Task Cards_that_do_not_fit_go_on_further_pages_of_whole_cards() => app.OnUi(() =>
    {
        var deck = Deck(false, 1, 1, 1);
        Lay(deck, 1000, 400);
        Assert.Equal(3, deck.Columns);
        Assert.False(deck.HasPages);
        Assert.All(deck.Children.Cast<UIElement>(), c => Assert.Equal(Visibility.Visible, c.Visibility));

        // One card at a time in a small window: three pages, the arrows turn them.
        Lay(deck, 480, 200);
        Assert.Equal(1, deck.Columns);
        Assert.True(deck.HasPages);
        Assert.Equal("1 / 3", deck.PageText);
        Assert.False(deck.PreviousCommand.CanExecute(null));
        deck.NextCommand.Execute(null);
        Lay(deck, 480, 200);
        Assert.Equal("2 / 3", deck.PageText);
        Assert.Equal([Visibility.Hidden, Visibility.Visible, Visibility.Hidden], deck.Children.Cast<UIElement>().Select(c => c.Visibility));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_wide_card_can_leave_room_for_the_card_that_goes_with_it() => app.OnUi(() =>
    {
        // Two columns: a table of span 2 takes the row, its chart goes below...
        var deck = Deck(false, 2, 1);
        Lay(deck, 700, 400);
        Assert.Equal(2, deck.Columns);
        Assert.True(deck.Children[1].TranslatePoint(default, deck).Y > 100);

        // ...unless the deck keeps them side by side.
        deck = Deck(true, 2, 1);
        Lay(deck, 700, 400);
        Assert.Equal(0, deck.Children[1].TranslatePoint(default, deck).Y, 1);
        Assert.True(deck.Children[1].TranslatePoint(default, deck).X > 300);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tiles_fill_as_many_columns_and_rows_as_the_room_has_and_at_least_one() => app.OnUi(() =>
    {
        Assert.Equal((5, 2), GridFit.Tiles(900, 170, 176, 82));
        Assert.Equal((2, 1), GridFit.Tiles(352, 82, 176, 82)); // exactly two tiles wide
        Assert.Equal((1, 1), GridFit.Tiles(100, 40, 176, 82)); // too small: still one, never none
        return Task.CompletedTask;
    });
}
