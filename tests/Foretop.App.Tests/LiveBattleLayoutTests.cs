using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// The Live Battle page fits what it shows into the room there is: the rows of a team share the height of the table,
/// the enemy table mirrors the friendly one, and the toolbar folds its controls into one Filters button where they
/// have no room. The page is laid out here at a size of its own, whatever the screen of the test machine.
/// </summary>
[Collection("App")]
public class LiveBattleLayoutTests(AppFixture app)
{
    /// <summary>The page on a 1920 × 1080 screen at a text size of 150 %, beside the sidebar and under the title bar.</summary>
    private static readonly Size At150Percent = new(1064, 620);

    private static readonly Size Wide = new(1700, 900);

    private static ArenaInfo Battle(int perTeam)
    {
        var vehicles = Enumerable.Range(0, perTeam * 2).Select(i =>
            $$"""{"shipId":{{100 + i}},"relation":{{(i == 0 ? 0 : i < perTeam ? 1 : 2)}},"id":{{i + 1}},"name":"Player{{i + 1}}"}""");
        var json = $$"""
            {"matchGroup":"pvp","mapDisplayName":"19_OC_prey","dateTime":"03.12.2026 20:00:00","playersPerTeam":{{perTeam}},
             "vehicles":[{{string.Join(",", vehicles)}}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        return info!;
    }

    /// <summary>A page with a battle on it whose choices are not saved to the settings.</summary>
    private LiveBattleViewModel Live(int perTeam = 12)
    {
        var live = new LiveBattleViewModel(app.Host) { PersistColumns = false, PersistStatsFilter = false };
        live.SetHiddenColumns([]);
        live.ShowBattle(Battle(perTeam), live: false);
        return live;
    }

    [Fact]
    public Task Twelve_rows_a_team_fit_without_scrolling_at_150_percent() => OnPage(Live(), At150Percent, view =>
    {
        foreach (var grid in Tables(view).Select(t => t.Grid))
        {
            Assert.Equal(12, grid.Items.Count);
            Assert.Equal(0, Scroller(grid).ScrollableHeight, 3);
            Assert.InRange(grid.RowHeight, 32, 46); // both lines of a row: in this ship, whole account
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_failed_row_offers_Retry_beside_the_name_and_no_other_row_does() => app.OnUi(async () =>
    {
        var live = Live(perTeam: 3);
        var failed = live.EnemyRows[1];
        failed.Update(failed.Summary with { State = LoadState.Error, StatusText = "timeout" });
        await Shown(live, Wide, view =>
        {
            var retry = Descendants(view).OfType<Button>().Where(b => b.Content as string == "Retry").ToList();
            Assert.Equal(6, retry.Count); // one in every row's cell, shown in one
            var shown = Assert.Single(retry, b => b.IsVisible);
            Assert.Same(failed, shown.DataContext);
            Assert.InRange(shown.ActualHeight, 1, 16); // inside the name line, which keeps its height
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task The_selected_player_is_selected_in_one_table_only_and_the_card_opens_on_the_other_side() => app.OnUi(async () =>
    {
        var live = Live(perTeam: 3);
        await Shown(live, Wide, async view =>
        {
            var tables = Tables(view);
            var (friendly, enemy) = (tables.Single(t => !t.Mirrored), tables.Single(t => t.Mirrored));
            var card = Descendants(view).OfType<PlayerCardView>().Single();
            Assert.False(card.IsVisible);

            live.SelectedPlayer = live.FriendlyRows[1];
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(live.FriendlyRows[1], friendly.Grid.SelectedItem);
            Assert.Null(enemy.Grid.SelectedItem);
            Assert.True(card.IsVisible);
            Assert.Equal(HorizontalAlignment.Right, card.HorizontalAlignment); // over the enemy table

            // A click in the other table: the selection moves there, the card to the other side.
            enemy.Grid.SelectedItem = live.EnemyRows[0];
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(live.EnemyRows[0], live.SelectedPlayer);
            Assert.Null(friendly.Grid.SelectedItem);
            Assert.Equal(HorizontalAlignment.Left, card.HorizontalAlignment);
            Assert.InRange(card.ActualHeight, 1, view.ActualHeight); // never higher than the page

            live.ClosePlayerCardCommand.Execute(null);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Null(enemy.Grid.SelectedItem);
            Assert.False(card.IsVisible);
        });
    });

    [Fact]
    public Task Rows_are_no_higher_than_is_comfortable_in_a_large_window() => OnPage(Live(perTeam: 7), Wide, view =>
    {
        Assert.All(Tables(view), t => Assert.Equal(46, t.Grid.RowHeight));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_statistics_filter_adds_no_line_to_the_rows() => app.OnUi(async () =>
    {
        // The filtered statistics take the place of the account line; the rows stay as high as without a filter.
        var live = Live();
        live.SelectedStatsFilter = live.StatsFilterOptions.Single(o => o.MinTier == 8);
        await Shown(live, At150Percent, view =>
        {
            Assert.All(Tables(view), t =>
            {
                Assert.InRange(t.Grid.RowHeight, 32, 46);
                Assert.Equal(0, Scroller(t.Grid).ScrollableHeight, 3);
                Assert.NotEqual("ACCT", t.AccountLabel); // the line says which ships it counts
            });
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task One_line_a_row_needs_less_height() => app.OnUi(async () =>
    {
        var live = Live();
        live.LineChoices.Single(c => c.Key == LiveBattleViewModel.AccountLineKey).IsShown = false;
        await Shown(live, Wide, view =>
        {
            Assert.All(Tables(view), t => Assert.InRange(t.Grid.RowHeight, 24, 34));
            return Task.CompletedTask;
        });
        // Where the ship stands under the player's name, the row holds those two lines whatever the values need.
        await Shown(live, new Size(700, 440), view =>
        {
            Assert.All(Tables(view), t =>
            {
                Assert.True(t.StackShip);
                Assert.InRange(t.Grid.RowHeight, 32, 46);
            });
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task Whole_account_first_swaps_the_two_lines_of_every_cell() => app.OnUi(async () =>
    {
        var live = Live();
        await Shown(live, Wide, async view =>
        {
            var table = Tables(view)[0];
            var rowHeight = table.Grid.RowHeight;
            TextBlock ship = Line(table, "ShipWinRateText"), account = Line(table, "WinRateText");
            TextBlock shipPr = Line(table, "ShipPrText"), accountPr = Line(table, "PrText");
            TextBlock shipLabel = Label(table, "SHIP"), accountLabel = Label(table, "ACCT");

            // Unticked, as it was up to 1.14.2: in this ship on top and large, the account below and small.
            Assert.True(live.AccountLineFirst); // ticked unless turned off
            Assert.All(Tables(view), t => Assert.True(t.AccountOnTop));
            live.AccountLineFirst = false;
            await Settle();
            Assert.All(Tables(view), t => Assert.False(t.AccountOnTop));
            Assert.Equal(rowHeight, table.Grid.RowHeight, 3);
            Assert.True(Top(ship, table) < Top(account, table));
            Assert.True(Top(shipLabel, table) < Top(accountLabel, table));
            Assert.True(ship.FontSize > account.FontSize);
            Assert.Equal(FontWeights.SemiBold, ship.FontWeight);
            Assert.Equal(Visibility.Visible, Tint(shipPr).Visibility);
            Assert.Equal(Visibility.Collapsed, Tint(accountPr).Visibility);

            live.AccountLineFirst = true;
            await Settle();
            Assert.All(Tables(view), t => Assert.True(t.AccountOnTop));
            Assert.True(Top(account, table) < Top(ship, table));
            Assert.True(Top(accountPr, table) < Top(shipPr, table));
            Assert.True(Top(accountLabel, table) < Top(shipLabel, table));
            Assert.True(account.FontSize > ship.FontSize);
            Assert.Equal(FontWeights.SemiBold, account.FontWeight);
            Assert.Equal(FontWeights.Normal, ship.FontWeight);
            Assert.Equal(Visibility.Visible, Tint(accountPr).Visibility);  // the badge goes with the large line
            Assert.Equal(Visibility.Collapsed, Tint(shipPr).Visibility);
            Assert.Equal(rowHeight, table.Grid.RowHeight, 3);              // the same two lines: the rows keep their height
            Assert.Equal(0, Scroller(table.Grid).ScrollableHeight, 3);

            // With one line only the order has nothing to decide: the account line alone looks as it always did.
            live.LineChoices.Single(c => c.Key == LiveBattleViewModel.ShipLineKey).IsShown = false;
            await Settle();
            Assert.All(Tables(view), t => Assert.False(t.AccountOnTop));
            Assert.Equal(Visibility.Collapsed, Tint(accountPr).Visibility);
            Assert.False(live.BothLinesShown);
        });
    });

    [Fact]
    public Task The_enemy_table_is_the_mirror_image_of_the_friendly_one() => OnPage(Live(), Wide, view =>
    {
        var tables = Tables(view);
        Assert.Equal(2, tables.Count);
        var (friendly, enemy) = (tables.Single(t => !t.Mirrored).Grid, tables.Single(t => t.Mirrored).Grid);
        var n = friendly.Columns.Count;
        Assert.Equal(n, enemy.Columns.Count);
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(i, friendly.Columns[i].DisplayIndex);
            Assert.Equal(n - 1 - i, enemy.Columns[i].DisplayIndex);
            // The same columns on both sides, at the same width, so the teams line up across the middle.
            Assert.Equal(friendly.Columns[i].Visibility, enemy.Columns[i].Visibility);
            if (friendly.Columns[i].Visibility == Visibility.Visible)
                Assert.Equal(friendly.Columns[i].ActualWidth, enemy.Columns[i].ActualWidth, 3);
        }
        Assert.Equal(friendly.RowHeight, enemy.RowHeight);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_ship_moves_under_the_player_where_its_column_has_no_room() => app.OnUi(async () =>
    {
        await Shown(Live(), Wide, view =>
        {
            Assert.All(Tables(view), t => Assert.False(t.StackShip));
            return Task.CompletedTask;
        });
        var live = Live();
        await Shown(live, At150Percent, view =>
        {
            Assert.All(Tables(view), t => Assert.True(t.StackShip));
            // The ship is still on screen, so it is not reported as a column without room.
            Assert.DoesNotContain("SHIP", live.ColumnsLeftOut);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task The_toolbar_folds_its_controls_into_the_filters_button_where_they_have_no_room() => app.OnUi(async () =>
    {
        await Shown(Live(), Wide, view =>
        {
            Assert.Equal(0, FilterBar(view).Shown); // every control in view
            return Task.CompletedTask;
        });
        await Shown(Live(), At150Percent, view =>
        {
            var bar = FilterBar(view);
            Assert.Equal(1, bar.Shown);
            // The controls that are not shown take no clicks and no keyboard focus.
            Assert.Equal(Visibility.Hidden, bar.Children[0].Visibility);
            Assert.Equal(Visibility.Visible, bar.Children[1].Visibility);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task A_panel_shows_its_fallback_only_where_the_full_form_does_not_fit() => app.OnUi(() =>
    {
        var panel = new FitOrFallback { Children = { new Border { Width = 300, Height = 20 }, new Border { Width = 100, Height = 30 } } };

        panel.Measure(new Size(400, 100));
        Assert.Equal(0, panel.Shown);
        Assert.Equal(new Size(300, 20), panel.DesiredSize);
        Assert.Equal(Visibility.Hidden, panel.Children[1].Visibility);

        panel.Measure(new Size(200, 100));
        Assert.Equal(1, panel.Shown);
        Assert.Equal(new Size(100, 30), panel.DesiredSize);
        Assert.Equal(Visibility.Hidden, panel.Children[0].Visibility);

        panel.Measure(new Size(300, 100)); // exactly enough
        Assert.Equal(0, panel.Shown);

        // Without a fallback there is nothing to show in its place.
        var alone = new FitOrFallback { Children = { new Border { Width = 300, Height = 20 } } };
        alone.Measure(new Size(200, 100));
        Assert.Equal(default, alone.DesiredSize);
        Assert.Equal(Visibility.Hidden, alone.Children[0].Visibility);
        alone.Measure(new Size(320, 100));
        Assert.Equal(new Size(300, 20), alone.DesiredSize);
        Assert.Equal(Visibility.Visible, alone.Children[0].Visibility);
    });

    [Fact]
    public Task A_row_always_keeps_one_of_its_two_lines() => app.OnUi(() =>
    {
        var live = Live(perTeam: 1);
        var ship = live.LineChoices.Single(c => c.Key == LiveBattleViewModel.ShipLineKey);
        var account = live.LineChoices.Single(c => c.Key == LiveBattleViewModel.AccountLineKey);
        Assert.True(live.ShowShipLine && live.ShowAccountLine);

        ship.IsShown = false;
        Assert.False(live.ShowShipLine);
        Assert.Equal([LiveBattleViewModel.ShipLineKey], live.HiddenColumns);

        account.IsShown = false; // the last one: the other comes back
        Assert.True(live.ShowShipLine);
        Assert.False(live.ShowAccountLine);

        live.SetHiddenColumns([LiveBattleViewModel.ShipLineKey, LiveBattleViewModel.AccountLineKey]);
        Assert.True(live.ShowShipLine || live.ShowAccountLine);

        live.ShowAllColumnsCommand.Execute(null);
        Assert.True(live.ShowShipLine && live.ShowAccountLine);
        Assert.Empty(live.HiddenColumns);
    });

    [Fact]
    public Task Column_choices_of_older_versions_still_apply() => app.OnUi(() =>
    {
        var live = Live(perTeam: 1);
        live.SetHiddenColumns(["XP", "SHIP BTL", "SHIP WR", "SHIP DMG", "SHIP PR"]); // as saved by 1.13
        Assert.False(live.ShowShipLine);
        Assert.True(live.ShowAccountLine);
        Assert.False(live.ColumnChoices.Single(c => c.Key == "XP").IsShown);
        Assert.Equal("Columns 6/7", live.ColumnButtonText);
    });

    [Fact]
    public Task The_filters_button_says_what_is_set_and_reset_clears_it() => app.OnUi(() =>
    {
        var live = Live(perTeam: 1);
        live.SelectedGameMode = live.GameModeOptions.Single(o => o.Mode == Core.Stats.GameMode.Random);
        Assert.False(live.IsFiltered);
        Assert.EndsWith("all classes", live.FiltersSummary);

        live.ShowDD = false;
        live.SelectedTier = live.TierOptions[1];
        live.SelectedStatsFilter = live.StatsFilterOptions.Single(o => o.MinTier == 8);
        Assert.True(live.IsFiltered);
        Assert.Contains(live.SelectedStatsFilter.Label, live.FiltersSummary);
        Assert.Contains("CA BB CV SS", live.FiltersSummary);
        Assert.Contains("ship tier " + live.TierOptions[1], live.FiltersSummary);
        Assert.Equal("VIII+", live.AccountLineLabel); // the account line shows filtered statistics and says so

        var mode = live.SelectedGameMode;
        live.ResetFiltersCommand.Execute(null);
        Assert.False(live.IsFiltered);
        Assert.True(live.ShowDD);
        Assert.Equal(live.TierOptions[0], live.SelectedTier);
        Assert.False(live.IsStatsFilterActive);
        Assert.Equal("ACCT", live.AccountLineLabel);
        Assert.Same(mode, live.SelectedGameMode); // which battles the statistics count is not a filter to clear
    });

    // ------------------------------------------------------------------ helpers

    private Task OnPage(LiveBattleViewModel live, Size size, Func<LiveBattleView, Task> check) => app.OnUi(() => Shown(live, size, check));

    /// <summary>
    /// Lays the page out at the given size and runs the check once the tables have settled. The page keeps that size
    /// in a window of any size (a test machine's screen can be smaller than the page).
    /// </summary>
    private static async Task Shown(LiveBattleViewModel live, Size size, Func<LiveBattleView, Task> check)
    {
        var view = new LiveBattleView
        {
            DataContext = live, Width = size.Width, Height = size.Height,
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
            // Columns and rows are fitted after layout and settle over a few passes.
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await check(view);
        }
        finally
        {
            window.Close();
        }
    }

    private static List<TeamTable> Tables(DependencyObject root) => Descendants(root).OfType<TeamTable>().ToList();

    private static async Task Settle()
    {
        for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The text of the first row that shows the given value of a player ("ShipWinRateText").</summary>
    private static TextBlock Line(TeamTable table, string value) =>
        Descendants(table.Grid).OfType<TextBlock>().First(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == value);

    /// <summary>The label of a line in the first row ("SHIP", "ACCT").</summary>
    private static TextBlock Label(TeamTable table, string text) =>
        Descendants(table.Grid).OfType<TextBlock>().First(t => t.Text == text && t.FontSize == 10);

    /// <summary>The tint behind a Personal Rating: shown, the value is a badge.</summary>
    private static Border Tint(TextBlock pr) => Assert.IsType<Grid>(pr.Parent).Children.OfType<Border>().Single();

    private static double Top(UIElement element, UIElement within) => element.TranslatePoint(new Point(0, 0), within).Y;

    private static ScrollViewer Scroller(DataGrid grid) => Descendants(grid).OfType<ScrollViewer>().First();

    /// <summary>The panel of the toolbar that shows either every control or the Filters button.</summary>
    private static FitOrFallback FilterBar(LiveBattleView view) =>
        Assert.IsType<FitOrFallback>(Assert.IsType<Grid>(view.FindName("FilterBar")).Children[0]);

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
