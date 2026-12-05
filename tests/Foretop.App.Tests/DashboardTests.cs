using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using Page = Foretop.App.ViewModels.Page;

namespace Foretop.App.Tests;

/// <summary>
/// The Dashboard: status tiles, the card of the running battle, the last battle and the lists, on a page that does not
/// scroll (blocks step out whole, tables hold whole rows).
/// </summary>
[Collection("App")]
public class DashboardTests(AppFixture app)
{
    private static ArenaInfo Arena(string time, string map = "19_OC_prey")
    {
        var json = $$"""
            {"matchGroup":"pvp","scenario":"domination_3point","mapDisplayName":"{{map}}","dateTime":"{{time}}","playersPerTeam":1,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":2,"id":2,"name":"Eve"}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        return info!;
    }

    private void Record(string time)
    {
        var info = Arena(time);
        app.Host.History.Upsert(info.BattleKey, Region.Eu, info.StartedAt, info.MatchGroup, info.MapName, "Me", info.RawJson, null, "live");
    }

    private static BattleResult Result(int n)
    {
        var at = DateTimeOffset.Now.AddMinutes(-10 * n);
        return new BattleResult("dashboard-test-" + n, Region.Eu, 1, ResultModes.Random, 1, at, at.AddMinutes(8), ResultStatus.Ok,
            null, new StatTotals(1, n % 2, 1 - n % 2, 0, 50_000 + n, 1200, 1, 1, 0), at.AddMinutes(9));
    }

    private DashboardViewModel Dashboard(LiveBattleViewModel? live = null)
    {
        var vm = new DashboardViewModel(app.Host, live);
        vm.SetShown(false); // no status timer left running after the test
        return vm;
    }

    [Fact]
    public void The_status_of_the_running_battle_is_said_in_a_few_words()
    {
        Assert.Equal(("Statistics ready", "Ok"), DashboardViewModel.LiveState(onScreen: true, hasId: true, loading: false, "", failed: false));
        Assert.Equal(("Loading · 12 of 24 players", "Unknown"), DashboardViewModel.LiveState(true, true, loading: true, "12 of 24 players", false));
        Assert.Equal(("Loading statistics", "Unknown"), DashboardViewModel.LiveState(true, true, loading: true, "", false));
        Assert.Equal(("Loading failed", "Problem"), DashboardViewModel.LiveState(true, true, false, "", failed: true));
        // Without an application ID there is nothing to load, whatever else is true.
        Assert.Equal(("No application ID", "Problem"), DashboardViewModel.LiveState(true, hasId: false, true, "1 of 2 players", true));
        // Live Battle shows a file or a recorded battle: its figures are not this battle's.
        Assert.Equal(("Not on screen", "Unknown"), DashboardViewModel.LiveState(onScreen: false, true, false, "", false));
    }

    [Fact]
    public Task The_card_of_the_running_battle_follows_the_Live_Battle_page() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        var vm = Dashboard(live);
        Assert.Same(live, vm.Live);
        Assert.False(vm.HasLiveBattle);

        live.OnBattleStarted(Arena("05.12.2026 20:41:00"));
        Assert.True(vm.HasLiveBattle);
        Assert.True(vm.LiveOnScreen);
        Assert.Equal(live.MapName, vm.LiveMap);
        Assert.Equal("Random Battle", vm.LiveType);
        // The game mode follows where the files name one; the tiers once the ships are known (here they are not).
        Assert.Equal(string.Join(" · ", new[] { "Random Battle", live.ScenarioText }.Where(x => x is not null)), vm.LiveLine);
        Assert.Equal("2 of 2", vm.LivePlayers);
        Assert.StartsWith(new DateTime(2026, 12, 5, 20, 41, 0).ToString("t") + " · ", vm.LiveStarted);
        Assert.Equal(DashboardViewModel.LiveState(true, app.Host.Api.HasApplicationId, live.IsLoadingStats, live.LoadingText, live.LoadFailed).Text, vm.LiveStatus);

        // A file opened on Live Battle meanwhile: the battle still runs, but that page's figures are the file's.
        live.ShowBattle(Arena("01.10.2026 18:00:00"), live: false);
        Assert.True(vm.HasLiveBattle);
        Assert.False(vm.LiveOnScreen);
        Assert.Equal("Not on screen", vm.LiveStatus);
        Assert.StartsWith(new DateTime(2026, 12, 5, 20, 41, 0).ToString("t"), vm.LiveStarted); // still the running battle's

        // "Open live battle" brings the running one back and goes to its page.
        Page? asked = null;
        vm.PageRequested += p => asked = p;
        vm.OpenLiveBattleCommand.Execute(null);
        Assert.Equal(Page.Live, asked);
        Assert.True(live.IsInBattle);
        Assert.True(vm.LiveOnScreen);

        live.OnBattleEnded();
        Assert.False(vm.HasLiveBattle);
        Assert.False(vm.LiveOnScreen);
    });

    [Fact]
    public Task The_lists_hold_as_many_rows_as_their_tables_have_room_for() => app.OnUi(async () =>
    {
        Record("01.09.2026 18:00:00");
        Record("01.09.2026 19:00:00");
        Record("01.09.2026 20:00:00");
        app.Host.Results.Store.UpsertMany([Result(1), Result(2), Result(3), Result(4)]);
        var vm = Dashboard();
        await vm.EnsureLoadedAsync();
        Assert.Null(vm.LoadError);
        Assert.True(vm.HasHistory);
        Assert.True(vm.HasResults);
        Assert.True(vm.RecentBattles.Count is >= 3 and <= 6); // the room a table has before the view says otherwise
        Assert.True(vm.OwnBattles.Count is >= 4 and <= 12);
        Assert.NotEqual("–", vm.BattleCountText);
        Assert.StartsWith("since ", vm.BattlesSinceText);
        Assert.NotEqual("", vm.LastAgo);

        vm.RecentCapacity = 2;
        vm.OwnCapacity = 3;
        Assert.Equal(2, vm.RecentBattles.Count);
        Assert.Equal(3, vm.OwnBattles.Count);
        Assert.Same(vm.LastBattle, vm.RecentBattles[0]); // from the newest down
        Assert.True(vm.OwnBattles[0].Result.StartedAt >= vm.OwnBattles[1].Result.StartedAt);

        vm.RecentCapacity = 0; // a table is never empty for want of room
        Assert.Single(vm.RecentBattles);
        vm.RecentCapacity = 50;
        Assert.True(vm.RecentBattles.Count >= 3);
    });

    [Fact]
    public Task The_list_card_shows_your_results_or_the_recorded_battles() => app.OnUi(async () =>
    {
        Record("02.09.2026 18:00:00");
        app.Host.Results.Store.UpsertMany([Result(5)]);
        var vm = Dashboard();
        Assert.False(vm.OwnShown); // nothing loaded yet: no results to show
        Assert.True(vm.RecentShown);

        await vm.EnsureLoadedAsync();
        Assert.True(vm.OwnShown);
        Assert.False(vm.RecentShown);

        vm.ShowRecentBattles = true;
        Assert.False(vm.ShowOwnResults);
        Assert.False(vm.OwnShown);
        Assert.True(vm.RecentShown);

        vm.ShowOwnResults = true;
        Assert.False(vm.ShowRecentBattles);
        Assert.True(vm.OwnShown);
    });

    [Fact]
    public Task The_account_tile_opens_your_own_profile() => app.OnUi(async () =>
    {
        var before = app.Host.Settings.Current.PlayerName;
        try
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = "Me";
            Assert.True(app.Host.Settings.TrySave(s));
            var vm = Dashboard();
            await vm.EnsureLoadedAsync();
            Assert.True(vm.HasAccount);
            Assert.Equal("Me", vm.AccountName);
            Assert.Equal(Regions.Label(app.Host.Region), vm.RegionText);
            string? asked = null;
            vm.ProfileRequested += name => asked = name;
            vm.OpenMyProfileCommand.Execute(null);
            Assert.Equal("Me", asked);

            s = app.Host.Settings.Clone();
            s.PlayerName = null;
            Assert.True(app.Host.Settings.TrySave(s));
            await vm.EnsureLoadedAsync(); // the tiles follow the settings
            Assert.False(vm.HasAccount);
            Assert.Equal("Not known yet", vm.AccountName);
            asked = null;
            vm.OpenMyProfileCommand.Execute(null);
            Assert.Null(asked);
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = before;
            app.Host.Settings.TrySave(s);
        }
    });

    // ------------------------------------------------------------------ the panels

    [Fact]
    public Task A_row_of_blocks_drops_the_least_important_ones_whole_where_it_is_narrow() => app.OnUi(() =>
    {
        Border Block(int stepOut, double weight = 1)
        {
            var b = new Border { Height = 40 };
            FitRow.SetStepOut(b, stepOut);
            FitRow.SetWeight(b, weight);
            return b;
        }
        var row = new FitRow { MinItemWidth = 100, Children = { Block(0), Block(2), Block(1), Block(0, weight: 2) } };

        row.Measure(new Size(600, 100)); // 5 weights of 100: all four have room
        Assert.Equal(4, row.ShownCount);
        Assert.Equal(new Size(600, 40), row.DesiredSize);
        row.Arrange(new Rect(0, 0, 600, 40));
        Assert.Equal(new double[] { 120, 120, 120, 240 }, row.Children.Cast<FrameworkElement>().Select(c => c.ActualWidth));

        row.Measure(new Size(450, 100)); // the block with the highest step-out leaves first
        Assert.Equal(3, row.ShownCount);
        Assert.Equal(Visibility.Hidden, row.Children[1].Visibility);
        Assert.Equal(Visibility.Visible, row.Children[2].Visibility);
        row.Arrange(new Rect(0, 0, 450, 40));
        Assert.Equal(112.5, ((FrameworkElement)row.Children[0]).ActualWidth);
        Assert.Equal(225, ((FrameworkElement)row.Children[3]).ActualWidth);

        row.Measure(new Size(350, 100)); // then the next
        Assert.Equal(2, row.ShownCount);
        Assert.Equal(Visibility.Hidden, row.Children[2].Visibility);

        row.Measure(new Size(120, 100)); // what never steps out stays, squeezed
        Assert.Equal(2, row.ShownCount);
        Assert.Equal(Visibility.Visible, row.Children[0].Visibility);
        Assert.Equal(Visibility.Visible, row.Children[3].Visibility);

        row.Measure(new Size(600, 100)); // room again: all come back
        Assert.Equal(4, row.ShownCount);
        Assert.All(row.Children.Cast<UIElement>(), c => Assert.Equal(Visibility.Visible, c.Visibility));
    });

    [Fact]
    public Task A_block_that_fills_the_rest_gets_what_is_left_or_steps_out() => app.OnUi(() =>
    {
        var list = new Border { MinHeight = 80 };
        FitStack.SetFill(list, true);
        var stack = new FitStack { Children = { new Border { Height = 100 }, new Border { Height = 60 }, list } };

        stack.Measure(new Size(400, 500));
        Assert.Equal(3, stack.ShownCount);
        stack.Arrange(new Rect(0, 0, 400, 500));
        Assert.Equal(340, list.ActualHeight); // all that the two above leave

        stack.Measure(new Size(400, 240)); // exactly its least height is left
        Assert.Equal(3, stack.ShownCount);
        stack.Arrange(new Rect(0, 0, 400, 240));
        Assert.Equal(80, list.ActualHeight);

        stack.Measure(new Size(400, 230)); // less than that: it steps out whole
        Assert.Equal(2, stack.ShownCount);
        Assert.Equal(Visibility.Hidden, list.Visibility);

        stack.Measure(new Size(400, 150)); // and it does not come in where a block above it had to go
        Assert.Equal(1, stack.ShownCount);
        Assert.Equal(Visibility.Hidden, list.Visibility);

        stack.Measure(new Size(400, 400));
        Assert.Equal(3, stack.ShownCount);
        Assert.Equal(Visibility.Visible, list.Visibility);
    });

    [Fact]
    public void A_table_holds_whole_rows_only()
    {
        Assert.Equal(5, RowFit.Rows(height: 170, header: 30, rowHeight: 28));
        Assert.Equal(4, RowFit.Rows(169, 30, 28)); // a pixel short of the fifth
        Assert.Equal(5, RowFit.Rows(169.6, 30, 28)); // rounding of the layout does not cost a row
        Assert.Equal(1, RowFit.Rows(40, 30, 28)); // never none
    }

    // ------------------------------------------------------------------ the page

    [Fact]
    public Task The_page_does_not_scroll_and_drops_whole_blocks_in_a_small_window() => app.OnUi(async () =>
    {
        Record("03.09.2026 18:00:00");
        app.Host.Results.Store.UpsertMany(Enumerable.Range(10, 14).Select(Result).ToList());
        var vm = Dashboard();
        await vm.EnsureLoadedAsync();

        await Shown(vm, new Size(1240, 700), view =>
        {
            var page = Descendants(view).OfType<FitStack>().First();
            Assert.Equal(3, page.ShownCount); // tiles, the two cards, the lists
            Assert.Equal(5, Descendants(view).OfType<FitRow>().First().ShownCount);
            // The table of your results holds what it has room for, and no row is cut or scrolled to.
            var own = Assert.IsType<DataGrid>(view.FindName("Own"));
            Assert.True(own.IsVisible);
            Assert.Equal(vm.OwnCapacity, vm.OwnBattles.Count);
            Assert.True(vm.OwnBattles.Count is > 3 and < 14);
            var scroller = Descendants(own).OfType<ScrollViewer>().First();
            Assert.Equal(0, scroller.ScrollableHeight);
            Assert.Equal(0, scroller.ScrollableWidth);
        });

        await Shown(vm, new Size(520, 330), view =>
        {
            var page = Descendants(view).OfType<FitStack>().First();
            Assert.True(page.ShownCount is 1 or 2); // the lists have no room; nothing is cut in half
            Assert.Equal(Visibility.Hidden, page.Children[2].Visibility);
            Assert.Equal(3, Descendants(view).OfType<FitRow>().First().ShownCount); // server and API are in the top bar too
        });
    });

    private static async Task Shown(DashboardViewModel vm, Size size, Action<DashboardView> check)
    {
        var view = new DashboardView
        {
            DataContext = vm, Width = size.Width, Height = size.Height,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        var window = new Window
        {
            Content = new Grid { Children = { view } },
            Width = 800, Height = 600, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            // The tables tell how many rows fit, the lists follow, and the columns are fitted: a few passes.
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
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
