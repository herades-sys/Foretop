using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Replays;
using Visibility = System.Windows.Visibility;

namespace Foretop.App.Tests;

/// <summary>
/// The Replays page: the list turns pages and filters, a narrow window keeps every block reachable through the part
/// choice, and the score line, the capture points and the timeline marks show the replay at the moment on screen.
/// </summary>
[Collection("App")]
public class ReplaysPageTests(AppFixture app)
{
    private static ReplayEntry Entry(int i, string map) =>
        new($"replay{i:00}.wowsreplay", new DateTime(2026, 12, 1, 20, 0, 0).AddMinutes(-i), map, "PASB001-Test-Ship", "pvp", "Tester", 1_000_000);

    private static ReplayRow Row(string name) =>
        new(Entry(0, name), "01/12/2026 20:00", name, "Test Ship", "Random battle", "1.0 MB");

    private static ReplayPlayer Player(string name, int relation, int vehicle) => new(name, 0, relation, vehicle, vehicle, null);

    /// <summary>
    /// A battle of two against two: you (team 0) and an ally, two enemies (team 1). An enemy is sunk by you at 100 s,
    /// the ally by an enemy at 200 s. Points: 300 each at the start, then 340 / 275 after the first loss, and so on;
    /// point A is the enemy's until your team takes it from 150 s to 180 s.
    /// </summary>
    private static ReplayData Battle(bool withScore = true) => new()
    {
        MapSpace = "spaces/test", MapDisplayName = "test", PlayerName = "Tester", PlayerVehicle = "PASB001-Test-Ship", MatchGroup = "pvp", Scenario = "",
        Duration = 600, SelfTeam = 0,
        Players = [Player("Tester", 0, 1), Player("Friend", 1, 2), Player("Foe", 2, 3), Player("Other", 2, 4)],
        Tracks = new Dictionary<int, List<TrackPoint>>(), Seen = new Dictionary<int, List<Core.Replays.Visibility>>(),
        Health = new Dictionary<int, List<ValuePoint>>(), MaxHealth = new Dictionary<int, float>(),
        Deaths = [new ReplayDeath(100, Victim: 3, Killer: 1, Reason: 0), new ReplayDeath(200, Victim: 2, Killer: 4, Reason: 0)],
        Zones =
        [
            new ReplayZone(10, 0, 0, 50, "A", [(0f, 1), (180f, 0)], 0, 600)
            {
                Capture = [new CaptureState(150, 0.1f, 0, true, false), new CaptureState(165, 0.5f, 0, true, true), new CaptureState(180, 0, -1, false, false)],
            },
        ],
        Smokes = [], TimeLeft = [], Warnings = [],
        Scores = withScore
            ? [new TeamScore(0, 0, 300), new TeamScore(0, 1, 300), new TeamScore(100, 0, 340), new TeamScore(100, 1, 275), new TeamScore(200, 0, 315), new TeamScore(200, 1, 340)]
            : [],
        WinScore = withScore ? 1000 : null,
        WinnerTeam = 0,
        ResultAt = 590,
    };

    private ReplaysViewModel Page(ReplayData? data = null) =>
        new(app.Host) { Opener = _ => Task.FromResult((data ?? Battle(), new MapAssets(null, null, MapBounds.Default, "spaces/test"))) };

    // ------------------------------------------------------------------ the list

    [Fact]
    public Task The_list_shows_a_page_of_replays_and_the_arrows_turn_to_the_rest() => app.OnUi(async () =>
    {
        var vm = new ReplaysViewModel(app.Host) { Lister = () => Enumerable.Range(0, 25).Select(i => Entry(i, i % 2 == 0 ? "Alpha" : "Bravo")).ToList() };
        await vm.ReloadCommand.ExecuteAsync(null);
        vm.Pages.PageSize = 10; // as the view finds room for

        Assert.Equal(25, vm.Pages.Count);
        Assert.Equal(10, vm.Pages.Rows.Count);
        Assert.Equal(3, vm.Pages.PageCount);
        Assert.Equal("1–10 of 25", vm.Pages.RangeText);
        Assert.Same(vm.Replays[0], vm.Pages.Rows[0]);

        vm.Pages.NextCommand.Execute(null);
        vm.Pages.NextCommand.Execute(null);
        Assert.Equal(5, vm.Pages.Rows.Count);
        Assert.Equal("21–25 of 25", vm.Pages.RangeText);
        Assert.False(vm.Pages.NextCommand.CanExecute(null));

        // The selected replay's page is shown on request (after a reload, a jump from elsewhere).
        vm.Selected = vm.Replays[12];
        vm.ShowSelectedPage();
        Assert.Equal(1, vm.Pages.PageIndex);
        Assert.Contains(vm.Replays[12], vm.Pages.Rows);
    });

    [Fact]
    public Task The_filter_keeps_the_replays_of_a_map_or_ship_and_a_filter_that_hides_all_offers_to_clear_it() => app.OnUi(async () =>
    {
        var vm = new ReplaysViewModel(app.Host) { Lister = () => Enumerable.Range(0, 25).Select(i => Entry(i, i % 5 == 0 ? "Alpha" : "Bravo")).ToList() };
        await vm.ReloadCommand.ExecuteAsync(null);
        vm.Pages.PageSize = 10;
        vm.Pages.NextCommand.Execute(null);
        var alpha = vm.Replays[0].Map;

        vm.FilterText = alpha.ToUpperInvariant(); // any case
        Assert.Equal(5, vm.Pages.Count);
        Assert.All(vm.Pages.Rows, r => Assert.Equal(alpha, r.Map));
        Assert.Equal(0, vm.Pages.PageIndex); // a new filter starts at the top
        Assert.False(vm.IsFilteredEmpty);

        vm.FilterText = "Test Ship"; // the ship's name matches too (each word on its own)
        Assert.Equal(vm.Replays.Count(r => r.Ship.Contains("Test", StringComparison.CurrentCultureIgnoreCase) && r.Ship.Contains("Ship", StringComparison.CurrentCultureIgnoreCase)), vm.Pages.Count);

        vm.FilterText = "Nowhere";
        Assert.Equal(0, vm.Pages.Count);
        Assert.True(vm.IsFilteredEmpty);
        Assert.Null(vm.ListEmptyText); // the folder is not empty: the filter's own message is shown instead

        vm.ClearFilterCommand.Execute(null);
        Assert.Equal("", vm.FilterText);
        Assert.Equal(25, vm.Pages.Count);
        Assert.False(vm.IsFilteredEmpty);
    });

    [Fact]
    public Task An_empty_folder_says_so_and_is_not_a_filter_that_hides_all() => app.OnUi(async () =>
    {
        var vm = new ReplaysViewModel(app.Host) { Lister = () => [] };
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal("No replays to show.", vm.ListEmptyText);
        Assert.False(vm.IsFilteredEmpty);
        Assert.True(vm.ShowNothingOpen);
        Assert.Equal("Open", vm.OpenSelectedText);
    });

    // ------------------------------------------------------------------ the parts of a narrow window

    [Fact]
    public Task A_narrow_window_turns_to_the_map_while_a_replay_opens_and_details_need_a_replay() => app.OnUi(async () =>
    {
        var vm = Page();
        Assert.Equal(ReplayPart.List, vm.Part);

        vm.Part = ReplayPart.Details; // nothing open: no details to show
        Assert.Equal(ReplayPart.Map, vm.Part);

        vm.Part = ReplayPart.List;
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));
        Assert.Equal(ReplayPart.Map, vm.Part); // the replay is shown where it was asked for
        Assert.Equal(Entry(0, "Alpha").Path, vm.OpenPath);

        vm.Part = ReplayPart.Details;
        Assert.Equal(ReplayPart.Details, vm.Part);
    });

    [Fact]
    public Task Full_view_takes_the_list_away_and_asking_for_the_list_ends_it() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));
        vm.Part = ReplayPart.List;

        vm.ToggleFullViewCommand.Execute(null);
        Assert.True(vm.IsFullView);
        Assert.Equal(ReplayPart.Map, vm.Part); // the list is not on the page in full view

        vm.Part = ReplayPart.List;
        Assert.False(vm.IsFullView);
        Assert.Equal(ReplayPart.List, vm.Part);
    });

    [Fact]
    public Task A_narrow_page_shows_the_part_choice_and_the_block_chosen() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));
        vm.Time = 300;

        // Wide: list, map and details side by side, no choice to make.
        await Shown(vm, new Size(1240, 640), view =>
        {
            Assert.Equal(Visibility.Collapsed, Named(view, "PartChoice").Visibility);
            Assert.All(new[] { "ListBlock", "MapBlock", "DetailsBlock" }, b => Assert.Equal(Visibility.Visible, Named(view, b).Visibility));
            Assert.True(Named(view, "Timeline").IsVisible);
        });

        // A large text size in a small window: one block at a time, each reachable through the choice.
        foreach (var (part, block) in new[] { (ReplayPart.List, "ListBlock"), (ReplayPart.Map, "MapBlock"), (ReplayPart.Details, "DetailsBlock") })
        {
            vm.Part = part;
            await Shown(vm, new Size(480, 420), view =>
            {
                Assert.Equal(Visibility.Visible, Named(view, "PartChoice").Visibility);
                Assert.Equal(Visibility.Visible, Named(view, block).Visibility);
                Assert.All(new[] { "ListBlock", "MapBlock", "DetailsBlock" }.Where(b => b != block),
                    b => Assert.NotEqual(Visibility.Visible, Named(view, b).Visibility));
                Assert.Equal(part == ReplayPart.Map, Named(view, "Timeline").IsVisible); // with the map; nothing to drive under the list
            });
        }
    });

    [Fact]
    public Task Nothing_open_leaves_no_details_and_no_details_choice() => app.OnUi(async () =>
    {
        var vm = Page();
        vm.Part = ReplayPart.Map;
        await Shown(vm, new Size(480, 420), view =>
        {
            Assert.Equal(Visibility.Visible, Named(view, "PartChoice").Visibility);
            Assert.Equal(Visibility.Collapsed, Named(view, "DetailsChoice").Visibility);
            Assert.Equal(Visibility.Visible, Named(view, "MapBlock").Visibility);
        });
        await Shown(vm, new Size(1240, 640), view =>
        {
            Assert.Equal(Visibility.Collapsed, Named(view, "PartChoice").Visibility); // list and map fit: nothing missing
            Assert.True(vm.ShowNothingOpen);
        });
    });

    // ------------------------------------------------------------------ score, capture points, marks

    [Fact]
    public Task The_score_line_shows_the_points_and_ships_afloat_at_the_moment_on_screen() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));

        Assert.True(vm.HasScore);
        Assert.Equal("300", vm.AllyScoreText);
        Assert.Equal("300", vm.EnemyScoreText);
        Assert.Equal(0.3, vm.AllyScoreFraction, 3);
        Assert.Equal("2/2", vm.AllyAfloatText);
        Assert.Equal("2/2", vm.EnemyAfloatText);

        vm.Time = 150;
        Assert.Equal("340", vm.AllyScoreText);
        Assert.Equal("275", vm.EnemyScoreText);
        Assert.Equal("2/2", vm.AllyAfloatText);
        Assert.Equal("1/2", vm.EnemyAfloatText);

        vm.Time = 400;
        Assert.Equal("315", vm.AllyScoreText);
        Assert.Equal("340", vm.EnemyScoreText);
        Assert.Equal(0.34, vm.EnemyScoreFraction, 3);
        Assert.Equal("1/2", vm.AllyAfloatText);
        Assert.Contains(1000.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " win the battle", vm.ScoreTip);

        // Back again: the score follows the slider both ways.
        vm.Time = 50;
        Assert.Equal("300", vm.AllyScoreText);
    });

    [Fact]
    public Task A_replay_without_a_score_shows_no_score_line_but_its_battle_card() => app.OnUi(async () =>
    {
        var vm = Page(Battle(withScore: false));
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));
        vm.Time = 300;
        Assert.False(vm.HasScore);
        Assert.Equal("Victory", vm.ResultText);
        Assert.Equal("9:50", vm.LengthText); // up to the result, not to the end of the recording
    });

    [Fact]
    public Task A_capture_point_shows_its_holder_and_who_is_taking_it() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));

        vm.Time = 100;
        var a = Assert.Single(vm.Captures);
        Assert.Equal(("A", "Enemy", "", 0.0, false), (a.Label, a.OwnerLevel, a.InvaderLevel, a.Progress, a.Contested));

        vm.Time = 155;
        a = Assert.Single(vm.Captures);
        Assert.Equal(("Enemy", "Ally", 0.1, false), (a.OwnerLevel, a.InvaderLevel, a.Progress, a.Contested));
        Assert.Contains("your team is taking it", a.Tip);

        vm.Time = 170;
        a = Assert.Single(vm.Captures);
        Assert.True(a.Contested); // both teams inside: the capture stands still
        Assert.Equal(0.5, a.Progress);

        vm.Time = 300;
        a = Assert.Single(vm.Captures);
        Assert.Equal(("Ally", "", 0.0), (a.OwnerLevel, a.InvaderLevel, a.Progress));
        Assert.Contains("held by your team", a.Tip);
    });

    [Fact]
    public Task The_timeline_marks_every_ship_sunk_in_the_colour_of_the_side_that_sank_it() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));

        Assert.Equal(2, vm.Marks.Count);
        var (yours, theirs) = (vm.Marks[0], vm.Marks[1]);
        Assert.Equal(100 / 600.0, yours.Fraction, 3);
        Assert.Equal("Ally", yours.Level);
        Assert.True(yours.Own); // your ship sank it: a diamond
        Assert.Equal(200 / 600.0, theirs.Fraction, 3);
        Assert.Equal("Enemy", theirs.Level);
        Assert.False(theirs.Own);
    });

    [Fact]
    public Task The_kill_feed_and_chat_show_the_newest_first_up_to_the_moment_on_screen() => app.OnUi(async () =>
    {
        var vm = Page();
        await vm.OpenCommand.ExecuteAsync(Row("Alpha"));
        Assert.Equal("none yet", vm.KillCountText);

        vm.Time = 250;
        Assert.Equal("2 so far", vm.KillCountText);
        Assert.Equal(2, vm.KillPages.Count);
        Assert.Equal("Enemy", vm.KillPages.Rows[0].KillerLevel); // the later one on top
        Assert.Equal("Self", vm.KillPages.Rows[1].KillerLevel);

        // The ship list: a head for each team with its ships afloat, then its ships.
        var heads = vm.ShipPages.Items.OfType<ShipGroupRow>().ToList();
        Assert.Equal(2, heads.Count);
        Assert.Equal("1 of 2 afloat", heads[0].CountText);
        Assert.Equal(6, vm.ShipPages.Count);
    });

    // ------------------------------------------------------------------ helpers

    private static FrameworkElement Named(ReplaysView view, string name) => Assert.IsAssignableFrom<FrameworkElement>(view.FindName(name));

    /// <summary>Lays the page out at the given size and runs the check once the panels have settled.</summary>
    private static async Task Shown(ReplaysViewModel vm, Size size, Action<ReplaysView> check)
    {
        var view = new ReplaysView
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
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
        }
        finally
        {
            window.Close();
        }
    }
}
