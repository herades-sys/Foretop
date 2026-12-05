using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// The comparison of up to five players (Analytics, Player comparison): who is in it, the statistics side by side
/// with the best value of each line marked, the day charts, the ships in common, the ways into it from the other
/// pages, and the layout at both window sizes.
/// </summary>
[Collection("App")]
public class PlayerComparisonTests(AppFixture app)
{
    private static StatTotals Totals(int battles, int wins, long damagePerBattle = 40_000, int survived = 0) =>
        new(battles, wins, battles - wins, 0, battles * damagePerBattle, battles * 1_000L, battles, survived, 0);

    private static PlayerSummary Summary(string name, int battles, int wins, double? pr, long damage = 40_000, int survived = 0, string? clan = null) => new()
    {
        Name = name, Relation = 1, AccountId = 700_000_000 + Math.Abs(name.ToUpperInvariant().GetHashCode() % 1_000_000), State = LoadState.Ready, ClanTag = clan,
        Overall = Totals(battles, wins, damage, survived), Pr = pr,
    };

    /// <summary>A comparison that finds the given players (by name, whatever the case) instead of asking the API.</summary>
    private PlayerComparisonViewModel Comparison(params PlayerSummary[] known)
    {
        var vm = new PlayerComparisonViewModel(app.Host) { HasApplicationId = () => true };
        vm.Load = (name, region, _) => Task.FromResult(
            known.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? new PlayerSummary { Name = name, State = LoadState.NotFound, StatusText = $"Player not found on {Regions.Short(region)}" });
        vm.History = (_, _) => [];
        return vm;
    }

    [Fact]
    public Task Up_to_five_players_are_compared_and_each_keeps_its_colour() => app.OnUi(async () =>
    {
        var known = "Alfa Bravo Charlie Delta Echo Foxtrot".Split(' ').Select((n, i) => Summary(n, 1_000 + i, 500, 1_500)).ToArray();
        var vm = Comparison(known);
        Assert.Equal(("Player comparison", "Up to 5 players"), (vm.TabText, vm.CountText));
        Assert.False(vm.HasPlayers);
        Assert.False(vm.ClearCommand.CanExecute(null));

        // A typed name, as Wargaming writes it once it is found; the box is empty for the next one.
        vm.AddText = "  alfa ";
        await vm.AddCommand.ExecuteAsync(null);
        var alfa = Assert.Single(vm.Players);
        Assert.Equal(("Alfa", Region.Eu, false, ""), (alfa.Name, alfa.Region, alfa.IsLoading, vm.AddText));
        Assert.Equal(("Player comparison (1)", "1 of 5 players"), (vm.TabText, vm.CountText));

        // The same player again is refused, on another server it is another player.
        await vm.AddAsync("ALFA", Region.Eu);
        Assert.Single(vm.Players);
        Assert.Contains("already in the comparison", vm.Message);
        vm.DismissMessageCommand.Execute(null);
        Assert.Null(vm.Message);

        foreach (var name in new[] { "Bravo", "Charlie", "Delta", "Echo" }) await vm.AddAsync(name, Region.Eu);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, vm.Players.Select(p => p.Slot));
        Assert.Equal(5, vm.Players.Select(p => p.Colour).Distinct().Count());
        Assert.False(vm.CanAdd);
        Assert.False(vm.AddCommand.CanExecute(null));

        // A sixth has no place.
        await vm.AddAsync("Foxtrot", Region.Eu);
        Assert.Equal(5, vm.Players.Count);
        Assert.Contains("Up to 5 players", vm.Message);

        // One leaves: the others keep their colours, and the next one takes the free one.
        var bravo = vm.Players[1];
        vm.RemoveCommand.Execute(bravo);
        Assert.Null(vm.Message);
        Assert.Equal(new[] { "Alfa", "Charlie", "Delta", "Echo" }, vm.Players.Select(p => p.Name));
        await vm.AddAsync("Foxtrot", Region.Eu);
        Assert.Equal(("Foxtrot", 1), (vm.Players[^1].Name, vm.Players[^1].Slot));
        Assert.Same(bravo.Colour, vm.Players[^1].Colour);

        vm.ClearCommand.Execute(null);
        Assert.Empty(vm.Players);
        Assert.Empty(vm.Rows);
        Assert.Equal("Player comparison", vm.TabText);
    });

    [Fact]
    public Task A_player_that_cannot_be_loaded_is_not_kept() => app.OnUi(async () =>
    {
        var vm = Comparison(Summary("Alfa", 1_000, 500, 1_500));

        await vm.AddAsync("Nobody", Region.Na);
        Assert.Empty(vm.Players);
        Assert.Equal("Player not found on NA", vm.Message);

        // The API fails: said in words, nothing thrown.
        vm.Load = (_, _, _) => throw new WgApiException(WgErrorKind.Transient, "SOURCE_NOT_AVAILABLE");
        await vm.AddAsync("Alfa", Region.Eu);
        Assert.Empty(vm.Players);
        Assert.StartsWith("Could not load Alfa: ", vm.Message);

        // Without an application ID nothing is asked.
        var asked = 0;
        vm.Load = (_, _, _) => { asked++; return Task.FromResult(Summary("Alfa", 1, 1, null)); };
        vm.HasApplicationId = () => false;
        await vm.AddAsync("Alfa", Region.Eu);
        Assert.Equal(0, asked);
        Assert.Contains("application ID", vm.Message);
        vm.AddText = "   ";
        await vm.AddCommand.ExecuteAsync(null); // nothing typed: nothing happens
        Assert.Contains("application ID", vm.Message);

        // Taken out while its statistics are on their way: it does not come back.
        vm.HasApplicationId = () => true;
        var answer = new TaskCompletionSource<PlayerSummary>();
        vm.Load = (_, _, _) => answer.Task;
        var adding = vm.AddAsync("Alfa", Region.Eu);
        var loading = Assert.Single(vm.Players);
        Assert.True(loading.IsLoading);
        Assert.Equal("…", vm.Rows[0].Cells[0].Text);
        vm.RemoveCommand.Execute(loading);
        answer.SetResult(Summary("Alfa", 1_000, 500, 1_500));
        await adding;
        Assert.Empty(vm.Players);

        // The same account typed in two spellings at once: one of them stays.
        var first = new TaskCompletionSource<PlayerSummary>();
        var second = new TaskCompletionSource<PlayerSummary>();
        vm.Load = (name, _, _) => name == "alfa_" ? first.Task : second.Task;
        var one = vm.AddAsync("alfa_", Region.Eu);
        var two = vm.AddAsync("Alfa_x", Region.Eu);
        Assert.Equal(2, vm.Players.Count);
        first.SetResult(Summary("Alfa", 1_000, 500, 1_500));
        second.SetResult(Summary("Alfa", 1_000, 500, 1_500));
        await Task.WhenAll(one, two);
        Assert.Equal("Alfa", Assert.Single(vm.Players).Name);
        Assert.Contains("already in the comparison", vm.Message);
    });

    [Fact]
    public Task The_best_value_of_each_line_is_marked() => app.OnUi(async () =>
    {
        var c = CultureInfo.CurrentCulture;
        var strong = Summary("Strong", 2_000, 1_200, 2_100, damage: 80_000, survived: 900) with
        {
            Recent28 = new RecentStats(Totals(100, 62, 90_000), DateTimeOffset.UtcNow.AddDays(-28)),
        };
        var busy = Summary("Busy", 9_000, 4_500, 1_300, damage: 50_000, survived: 2_700) with
        {
            Recent28 = new RecentStats(Totals(300, 150, 50_000), DateTimeOffset.UtcNow.AddDays(-28)),
        };
        var fresh = Summary("Fresh", 6, 6, 3_000, damage: 80_000, survived: 6); // six battles: figures, but no rating colour
        var hidden = new PlayerSummary { Name = "Shy", Relation = 1, AccountId = 5, State = LoadState.Hidden, Hidden = true };
        var vm = Comparison(strong, busy, fresh, hidden);

        // One player: nothing to be the best of.
        await vm.AddAsync("Strong", Region.Eu);
        Assert.Equal(new[]
        {
            "Win rate", "Total battles", "Avg damage", "Personal Rating", "Avg experience", "Frags per battle", "Survival rate",
            "Battles (28 days)", "Win rate (28 days)", "Avg dmg (28 days)",
        }, vm.Rows.Select(r => r.Label));
        Assert.All(vm.Rows, r => Assert.False(Assert.Single(r.Cells).Best));

        foreach (var name in new[] { "Busy", "Fresh", "Shy" }) await vm.AddAsync(name, Region.Eu);
        PlayerCompareRow Row(string label) => vm.Rows.Single(r => r.Label == label);
        bool[] Best(string label) => Row(label).Cells.Select(cell => cell.Best).ToArray();

        Assert.Equal(new[] { 60.0.ToString("0.0", c) + "%", 50.0.ToString("0.0", c) + "%", 100.0.ToString("0.0", c) + "%", "—" }, Row("Win rate").Cells.Select(x => x.Text));
        Assert.Equal(new[] { false, false, true, false }, Best("Win rate"));
        Assert.Equal(new[] { false, true, false, false }, Best("Total battles"));
        Assert.Equal(9_000.ToString("N0", c), Row("Total battles").Cells[1].Text);
        Assert.Equal(new[] { true, false, true, false }, Best("Avg damage")); // equal best values are both marked
        Assert.Equal(new[] { false, false, true, false }, Best("Personal Rating"));
        Assert.Equal(new[] { "45%", "30%", "100%", "—" }, Row("Survival rate").Cells.Select(x => x.Text));
        Assert.Equal(new[] { false, true, false, false }, Best("Battles (28 days)"));
        Assert.Equal(new[] { true, false, false, false }, Best("Win rate (28 days)"));
        Assert.Equal(new[] { 62.0.ToString("0.0", c) + "%", 50.0.ToString("0.0", c) + "%", "—", "—" }, Row("Win rate (28 days)").Cells.Select(x => x.Text));

        // A rating colour needs enough battles; a hidden profile says why it has no figures.
        Assert.NotNull(Row("Win rate").Cells[0].Colour);
        Assert.Null(Row("Win rate").Cells[2].Colour);
        Assert.Null(Row("Personal Rating").Cells[2].Colour);
        Assert.Null(Row("Total battles").Cells[0].Colour);
        Assert.Equal("Hidden profile", Row("Win rate").Cells[3].Tip);
        Assert.Contains("hidden profile", vm.Players[3].Tip);

        // A short window shows the lines a page at a time.
        vm.RowPages.PageSize = 4;
        Assert.True(vm.HasMoreLines);
        Assert.Equal(new[] { "Win rate", "Total battles", "Avg damage", "Personal Rating" }, vm.RowPages.Rows.Select(r => r.Label));
        vm.RowPages.NextCommand.Execute(null);
        Assert.Equal("Avg experience", vm.RowPages.Rows[0].Label);
        vm.RemoveCommand.Execute(vm.Players[3]); // the page stays where it is when the figures change
        Assert.Equal("Avg experience", vm.RowPages.Rows[0].Label);
        Assert.Equal(3, vm.RowPages.Rows[0].Cells.Count);
        vm.RowPages.PageSize = 12;
        Assert.False(vm.HasMoreLines);
    });

    [Fact]
    public Task The_day_charts_draw_a_line_for_each_player_seen_on_two_days() => app.OnUi(async () =>
    {
        var vm = Comparison(Summary("Seen", 1_000, 560, 1_500), Summary("Once", 500, 250, 1_200), Summary("LongAgo", 800, 400, 1_300));
        var today = DateTime.Today;
        SeenDay Day(int daysAgo, int battles, int wins) => new(today.AddDays(-daysAgo), Totals(battles, wins), null, null);
        vm.History = (_, account) =>
            account == Summary("Seen", 0, 0, null).AccountId ? [Day(40, 900, 495), Day(9, 980, 545), Day(2, 1_000, 560)]
            : account == Summary("Once", 0, 0, null).AccountId ? [Day(3, 500, 250)]
            : [Day(60, 700, 350), Day(50, 760, 380)];

        foreach (var name in new[] { "Seen", "Once", "LongAgo" }) await vm.AddAsync(name, Region.Eu);

        // Only the days of the last four weeks count, and a line needs two of them.
        var line = Assert.Single(vm.WinRateSeries);
        Assert.Equal(("Seen", 2), (line.Name, line.Points.Count));
        Assert.Same(vm.Players[0].Colour, line.Stroke);
        Assert.Equal(new[] { ProfileHistory.Axis(today.AddDays(-9)), ProfileHistory.Axis(today.AddDays(-2)) }, line.Points.Select(p => p.X));
        Assert.Equal(56.0, line.Points[1].Y, 6);
        Assert.Equal(40_000, Assert.Single(vm.DamageSeries).Points[0].Y);
        Assert.Contains("Wargaming publishes no history", vm.HistoryEmpty);

        vm.RemoveCommand.Execute(vm.Players[0]);
        Assert.Empty(vm.WinRateSeries);
        Assert.Empty(vm.DamageSeries);
    });

    [Fact]
    public Task The_ships_in_common_are_those_at_least_two_players_have_played() => app.OnUi(async () =>
    {
        await TestShips.LoadAsync(app);
        var c = CultureInfo.CurrentCulture;
        ShipPerformance Played(long ship, int battles, int wins) => new(ship, Totals(battles, wins), 1_500, null);
        var one = Summary("One", 1_000, 500, 1_500) with
        {
            Ships = [Played(TestShips.Anvil, 200, 120), Played(TestShips.Birch, 50, 20), Played(TestShips.Cedar, 30, 15), Played(999_001, 80, 40)],
        };
        var two = Summary("Two", 1_000, 500, 1_500) with
        {
            Ships = [Played(TestShips.Anvil, 100, 55), Played(TestShips.Birch, 4, 4), Played(TestShips.Dune, 60, 30), Played(999_001, 70, 35)],
        };
        var three = Summary("Three", 1_000, 500, 1_500) with { Ships = [Played(TestShips.Anvil, 12, 9), Played(TestShips.Dune, 0, 0)] };
        var vm = Comparison(one, two, three);

        await vm.AddAsync("One", Region.Eu);
        Assert.Empty(vm.ShipPages.Items);
        Assert.Equal("Ships in common need two players with open statistics.", vm.ShipsEmpty);

        await vm.AddAsync("Two", Region.Eu);
        await vm.AddAsync("Three", Region.Eu);

        // The most played together first; a ship only one has played, or one the ship data does not know, is not listed.
        Assert.Equal(new[] { "Anvil", "Birch" }, vm.ShipPages.Items.Select(r => r.ShipName));
        Assert.Null(vm.ShipsEmpty);
        Assert.Equal("2 ships at least two of them have played", vm.ShipsText);
        var anvil = vm.ShipPages.Items[0];
        Assert.Equal((8, ShipClass.Battleship, 312), (anvil.Tier, anvil.ShipClass, anvil.Battles));
        Assert.Equal(PlayerComparisonViewModel.MaxPlayers, anvil.Cells.Count); // a place for every column of the table
        Assert.Equal(new[] { $"{60.0.ToString("0.0", c)}% · 200", $"{55.0.ToString("0.0", c)}% · 100", $"{75.0.ToString("0.0", c)}% · 12", "", "" }, anvil.Cells.Select(x => x.Text));
        Assert.Equal(new[] { false, false, true, false, false }, anvil.Cells.Select(x => x.Best));

        // Four battles are too few to be the best, or to have a colour; one rated player has nobody to be better than.
        var birch = vm.ShipPages.Items[1];
        Assert.Equal(new[] { $"{40.0.ToString("0.0", c)}% · 50", $"{100.0.ToString("0.0", c)}% · 4", "—", "", "" }, birch.Cells.Select(x => x.Text));
        Assert.DoesNotContain(birch.Cells, x => x.Best);
        Assert.NotNull(birch.Cells[0].Colour);
        Assert.Null(birch.Cells[1].Colour);
        Assert.Contains("average damage", birch.Cells[0].Tip);

        vm.RemoveCommand.Execute(vm.Players[1]);
        Assert.Equal("Anvil", Assert.Single(vm.ShipPages.Items).ShipName);
        vm.RemoveCommand.Execute(vm.Players[0]);
        Assert.Empty(vm.ShipPages.Items);

        // Two players with nothing in common.
        await vm.AddAsync("One", Region.Eu);
        vm.RemoveCommand.Execute(vm.Players.Single(p => p.Name == "Three"));
        vm.Load = (_, _, _) => Task.FromResult(Summary("Four", 100, 50, 1_000) with { Ships = [Played(TestShips.Dune, 10, 5)] });
        await vm.AddAsync("Four", Region.Eu);
        Assert.Equal("These players have no ship in common.", vm.ShipsEmpty);
    });

    [Fact]
    public Task The_other_pages_lead_into_the_comparison() => app.OnUi(async () =>
    {
        var shell = new ShellViewModel(app.Host);
        shell.Comparison.HasApplicationId = () => true;
        shell.Comparison.History = (_, _) => [];
        shell.Comparison.Load = (name, _, _) => Task.FromResult(Summary(name, 1_000, 500, 1_500));

        // Analytics has a third tab; the two before it are as they were.
        Assert.Equal(AnalyticsTab.Personal, shell.Analytics.Tab);
        Assert.Same(shell.Personal, shell.Analytics.Current);
        shell.Analytics.ShowRecorded = true;
        Assert.Equal(AnalyticsTab.Recorded, shell.Analytics.Tab);
        Assert.Same(shell.Statistics, shell.Analytics.Current);
        shell.Analytics.ShowRecorded = false;
        Assert.Equal(AnalyticsTab.Personal, shell.Analytics.Tab);

        // Compare on a profile.
        shell.Profiles.Show(Summary("Halvard", 1_000, 500, 1_500), Region.Na);
        shell.Profiles.CompareCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal((ViewModels.Page.Analytics, AnalyticsTab.Comparison), (shell.SelectedPage, shell.Analytics.Tab));
        Assert.Same(shell.Comparison, shell.Analytics.Current);
        Assert.False(shell.Analytics.ShowRecorded);
        Assert.Equal(("Halvard", Region.Na), (shell.Comparison.Players[0].Name, shell.Comparison.Players[0].Region));

        // Several at once, as from the ticks of Player Search.
        shell.SelectedPage = ViewModels.Page.PlayerSearch;
        shell.Compare([("Tidewright", Region.Eu), ("Halvard", Region.Na), ("Corvid", Region.Eu)]);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(ViewModels.Page.Analytics, shell.SelectedPage);
        Assert.Equal(new[] { "Halvard", "Tidewright", "Corvid" }, shell.Comparison.Players.Select(p => p.Name));
        Assert.Equal("Player comparison (3)", shell.Comparison.TabText);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task The_comparison_fits_the_page_without_scrolling() => app.OnUi(async () =>
    {
        await TestShips.LoadAsync(app);
        var players = "Alfa Bravo Charlie".Split(' ').Select((n, i) => Summary(n, 1_000 + 100 * i, 500 + 30 * i, 1_500 + 100 * i) with
        {
            Ships = new[] { TestShips.Anvil, TestShips.Birch, TestShips.Cedar, TestShips.Dune }.Select(id => new ShipPerformance(id, Totals(40 + 10 * i, 20 + 6 * i), 1_400, null)).ToList(),
        }).ToArray();
        var vm = Comparison(players);
        var today = DateTime.Today;
        vm.History = (_, _) => [new(today.AddDays(-9), Totals(980, 545), null, null), new(today.AddDays(-2), Totals(1_000, 560), null, null)];
        foreach (var p in players) await vm.AddAsync(p.Name, Region.Eu);

        async Task Part(ComparePart part, Size size, Action<PlayerComparisonView> check)
        {
            vm.Part = part;
            await Shown(new PlayerComparisonView { DataContext = vm }, size, view =>
            {
                Assert.All(Descendants(view).OfType<ScrollViewer>().Where(s => s.IsVisible), s => Assert.Equal((0, 0), (s.ScrollableHeight, s.ScrollableWidth)));
                check(view);
            });
        }
        static Visibility Choice(PlayerComparisonView view) => Assert.IsType<RadioButton>(view.FindName("StatisticsChoice")).Visibility;

        // The window Foretop opens with: the statistics beside the charts, every line on one page, the players as chips.
        var wide = new Size(1008, 550);
        await Part(ComparePart.Statistics, wide, view =>
        {
            Assert.Equal(2, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.Equal(Visibility.Collapsed, Choice(view)); // nothing to choose between the two
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("ToolLine")).Shown);
            Assert.Equal(2, Assert.IsType<EvenRows>(view.FindName("ChartRows")).ShownCount);
            Assert.False(vm.HasMoreLines);
            Assert.Equal(10, vm.RowPages.Rows.Count);
        });
        // The ships need the width for a column a player.
        await Part(ComparePart.Ships, wide, view =>
        {
            Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.Equal(Visibility.Visible, Choice(view));
            var grid = Assert.IsType<DataGrid>(view.FindName("ShipsGrid"));
            Assert.True(grid.IsVisible);
            Assert.Equal(new object[] { "SHIP", "ALFA", "BRAVO", "CHARLIE", "", "" }, grid.Columns.Select(col => col.Header));
            Assert.Equal(new[] { true, true, true, true, false, false }, grid.Columns.Select(col => col.Visibility == Visibility.Visible));
            Assert.Equal(4, grid.Items.Count);
        });

        // The smallest window at a text size of 150 %: one part at a time, the lines on pages, no chips.
        var small = new Size(480, 280);
        await Part(ComparePart.Statistics, small, view =>
        {
            Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.Equal(Visibility.Visible, Choice(view));
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("ToolLine")).Shown);
            Assert.True(vm.HasMoreLines);
            Assert.InRange(vm.RowPages.Rows.Count, 2, 6);
            Assert.True(Assert.IsType<ItemsControl>(view.FindName("StatLines")).IsVisible);
        });
        await Part(ComparePart.Charts, small, view =>
        {
            Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.True(Assert.IsType<EvenRows>(view.FindName("ChartRows")).IsVisible);
            Assert.False(Assert.IsType<ItemsControl>(view.FindName("StatLines")).IsVisible);
        });
        await Part(ComparePart.Ships, small, view => Assert.True(Assert.IsType<DataGrid>(view.FindName("ShipsGrid")).IsVisible));

        // Nobody in it: the page says how players get there.
        vm.ClearCommand.Execute(null);
        await Part(ComparePart.Statistics, small, view => Assert.False(Assert.IsType<FitRow>(view.FindName("Body")).IsVisible));
    });

    private static async Task Shown<T>(T view, Size size, Action<T> check) where T : FrameworkElement
    {
        (view.Width, view.Height) = (size.Width, size.Height);
        (view.HorizontalAlignment, view.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        var window = new Window
        {
            Content = new Grid { Children = { view } },
            Width = 1100, Height = 700, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            // The tables tell how many rows fit, the lists follow, and the columns are fitted: a few passes.
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
            for (var pass = 0; pass < 3; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
