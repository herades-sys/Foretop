using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// The list of Battle History: filters and sort order over the whole history, a page as long as the window is high,
/// and the things done from the list (import replays, export, delete a battle, compare two).
/// </summary>
[Collection("App")]
public class BattleHistoryTests(AppFixture app)
{
    private static string ArenaJson(string time, string map, string group = "pvp") => $$"""
        {"matchGroup":"{{group}}","mapDisplayName":"{{map}}","dateTime":"{{time}}","playersPerTeam":1,
         "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":2,"id":2,"name":"Eve"}]}
        """;

    private static ArenaInfo Arena(string time, string map, string group = "pvp")
    {
        Assert.True(ArenaInfoParser.TryParse(ArenaJson(time, map, group), out var info, out var error), error);
        return info!;
    }

    private static StatTotals Totals(double winRate) => new(1000, (int)Math.Round(winRate * 10), 0, 0, 50_000_000, 1_000_000, 800, 400, 0);

    private static List<PlayerSummary> Players(double friendlyWr, double enemyWr) =>
    [
        new() { Name = "Me", Relation = 0, ShipId = 1, Overall = Totals(friendlyWr), Pr = 1500 },
        new() { Name = "Eve", Relation = 2, ShipId = 2, Overall = Totals(enemyWr), Pr = 1200 },
    ];

    /// <summary>A battle in the test host's history. Each test uses a map of its own, so its find text lists only its battles.</summary>
    private BattleRecord Record(string time, string map, double? friendlyWr = null, string group = "pvp", string source = "live")
    {
        var info = Arena(time, map, group);
        var summary = friendlyWr is double wr ? BattleSummaryCodec.Serialize(Players(wr, 50)) : null;
        app.Host.History.Upsert(info.BattleKey, Region.Eu, info.StartedAt, info.MatchGroup, info.MapName, "Me", info.RawJson, summary, source);
        return app.Host.History.GetByKey(info.BattleKey)!;
    }

    /// <summary>A row as the list holds it, made by hand for the rules that need no database.</summary>
    private static HistoryRow Row(string time, string map = "19_OC_prey", double? friendlyWr = null, string ship = "Iowa", string group = "pvp")
    {
        var info = Arena(time, map, group);
        var friendly = friendlyWr is double wr ? Players(wr, 50).Where(p => p.IsFriendly).ToList() : [];
        return new HistoryRow
        {
            Record = new BattleRecord(0, info.BattleKey, Region.Eu, info.StartedAt is { } at ? new DateTimeOffset(at) : null, DateTimeOffset.Now,
                info.MatchGroup, info.MapName, "Me", info.RawJson, null, "live"),
            Arena = info,
            Friendly = TeamSummary.From(friendly),
            Enemy = TeamSummary.From([]),
            Share = null,
            OwnShip = ship,
            AvgTier = null,
            Players = friendly,
        };
    }

    private async Task<HistoryViewModel> Loaded(string find)
    {
        var vm = new HistoryViewModel(app.Host) { Tell = _ => { } };
        await vm.EnsureLoadedAsync();
        vm.FindText = find;
        return vm;
    }

    [Fact]
    public void A_battle_says_when_it_was_in_few_words()
    {
        var uk = CultureInfo.GetCultureInfo("en-GB");
        var now = new DateTime(2026, 12, 5, 21, 0, 0);
        Assert.Equal("Today, 20:41", HistoryRow.ShortDate(new DateTime(2026, 12, 5, 20, 41, 0), now, uk));
        Assert.Equal("Yesterday, 18:25", HistoryRow.ShortDate(new DateTime(2026, 12, 4, 18, 25, 0), now, uk));
        Assert.Equal("3 Dec, 21:17", HistoryRow.ShortDate(new DateTime(2026, 12, 3, 21, 17, 0), now, uk));
        // Another year is said, so last December is not taken for this one.
        Assert.Equal("30 Dec 2025, 09:05", HistoryRow.ShortDate(new DateTime(2025, 12, 30, 9, 5, 0), now, uk));
    }

    [Fact]
    public void The_filters_go_by_text_battle_type_period_and_statistics()
    {
        var now = new DateTime(2026, 12, 5, 21, 0, 0);
        var all = new HistoryPeriod("All time", null);
        var today = Row("05.12.2026 09:00:00", ship: "Yamato", friendlyWr: 52);
        var lastWeek = Row("30.11.2026 22:00:00", group: "ranked");
        var old = Row("01.09.2026 12:00:00");

        // The find box looks in the map, your ship and the battle type, whatever the case.
        Assert.True(HistoryViewModel.Matches(today, " yama ", HistoryViewModel.AllTypes, all, false, now));
        Assert.True(HistoryViewModel.Matches(today, "PREY", HistoryViewModel.AllTypes, all, false, now));
        Assert.True(HistoryViewModel.Matches(lastWeek, "ranked", HistoryViewModel.AllTypes, all, false, now));
        Assert.False(HistoryViewModel.Matches(today, "shards", HistoryViewModel.AllTypes, all, false, now));

        Assert.True(HistoryViewModel.Matches(lastWeek, "", lastWeek.Type, all, false, now));
        Assert.False(HistoryViewModel.Matches(today, "", lastWeek.Type, all, false, now));

        // "Today" starts at midnight; "last 7 days" counts back from now.
        var onlyToday = new HistoryPeriod("Today", 0);
        var week = new HistoryPeriod("Last 7 days", 7);
        Assert.True(HistoryViewModel.Matches(today, "", HistoryViewModel.AllTypes, onlyToday, false, now));
        Assert.False(HistoryViewModel.Matches(lastWeek, "", HistoryViewModel.AllTypes, onlyToday, false, now));
        Assert.True(HistoryViewModel.Matches(lastWeek, "", HistoryViewModel.AllTypes, week, false, now));
        Assert.False(HistoryViewModel.Matches(old, "", HistoryViewModel.AllTypes, week, false, now));

        Assert.True(HistoryViewModel.Matches(today, "", HistoryViewModel.AllTypes, all, statisticsOnly: true, now));
        Assert.False(HistoryViewModel.Matches(old, "", HistoryViewModel.AllTypes, all, statisticsOnly: true, now));
    }

    [Fact]
    public void Battles_without_a_value_come_last_whichever_way_the_column_is_sorted()
    {
        var low = Row("01.12.2026 10:00:00", friendlyWr: 48);
        var high = Row("02.12.2026 10:00:00", friendlyWr: 55);
        var none = Row("03.12.2026 10:00:00");
        var noneOlder = Row("30.11.2026 10:00:00");
        HistoryRow[] rows = [none, low, noneOlder, high];

        Assert.Equal(new[] { high, low, none, noneOlder }, HistoryViewModel.Sorted(rows, "FriendlyWr", descending: true));
        Assert.Equal(new[] { low, high, none, noneOlder }, HistoryViewModel.Sorted(rows, "FriendlyWr", descending: false));
        // A column the list does not know sorts by date.
        Assert.Equal(new[] { none, high, low, noneOlder }, HistoryViewModel.Sorted(rows, "Nonsense", descending: true));

        // Texts sort without regard to case, and battles that are equal there stay newest first.
        var a = Row("01.12.2026 11:00:00", ship: "alaska");
        var b = Row("02.12.2026 11:00:00", ship: "Bismarck");
        var a2 = Row("03.12.2026 11:00:00", ship: "Alaska");
        Assert.Equal(new[] { a2, a, b }, HistoryViewModel.Sorted(new[] { a, b, a2 }, "OwnShip", descending: false));
    }

    [Fact]
    public Task The_list_shows_a_page_at_a_time_and_the_filters_work_on_all_of_it() => app.OnUi(async () =>
    {
        for (var i = 0; i < 7; i++) Record($"10.10.2026 1{i}:00:00", "71_histlist", friendlyWr: i % 2 == 0 ? 50 + i : null);
        var ranked = Record("10.10.2026 19:00:00", "71_histlist", group: "ranked");
        var vm = await Loaded("histlist");
        var rankedType = BattleTypes.Label(Arena("10.10.2026 19:00:00", "71_histlist", "ranked").BattleType, "ranked");
        Assert.Contains(rankedType, vm.TypeChoices);

        vm.Pages.PageSize = 3;
        Assert.Equal(3, vm.Battles.Count);
        Assert.Equal(ranked.Id, vm.Battles[0].Record.Id); // newest first
        Assert.Equal("1–3 of 8", vm.Pages.RangeText);
        Assert.StartsWith("8 of ", vm.CountText);
        Assert.Equal(3, vm.Pages.PageCount);
        Assert.False(vm.Pages.PreviousCommand.CanExecute(null));

        vm.Pages.NextCommand.Execute(null);
        vm.Pages.NextCommand.Execute(null);
        Assert.Equal("7–8 of 8", vm.Pages.RangeText);
        Assert.Equal(2, vm.Battles.Count);
        Assert.False(vm.Pages.NextCommand.CanExecute(null));

        // The history is read again (a result arrived, a battle was recorded): the page in view stays.
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal("7–8 of 8", vm.Pages.RangeText);

        // The window gets higher: the battle at the top of the page stays on the page.
        var top = vm.Battles[0];
        vm.Pages.PageSize = 4;
        Assert.Equal("5–8 of 8", vm.Pages.RangeText);
        Assert.Contains(top, vm.Battles);

        // A filter lists from the first page again.
        vm.WithStatisticsOnly = true;
        Assert.Equal(0, vm.Pages.PageIndex);
        Assert.Equal("1–4 of 4", vm.Pages.RangeText);
        Assert.All(vm.Battles, r => Assert.True(r.HasStatistics));

        vm.SelectedType = rankedType; // the ranked battle has no statistics
        Assert.Empty(vm.Battles);
        Assert.False(vm.HasRows);
        Assert.Equal("No battle matches the filters.", vm.EmptyText);
        Assert.True(vm.ShowClearFilters);

        vm.ClearFiltersCommand.Execute(null);
        Assert.False(vm.HasFilters);
        Assert.Equal("", vm.CountText);
        Assert.Null(vm.EmptyText);
        Assert.Equal(4, vm.Battles.Count);
    });

    [Fact]
    public Task A_column_header_sorts_the_whole_list_and_again_the_other_way_round() => app.OnUi(async () =>
    {
        var low = Record("11.10.2026 10:00:00", "72_histsort", friendlyWr: 48);
        var none = Record("11.10.2026 11:00:00", "72_histsort");
        var high = Record("11.10.2026 12:00:00", "72_histsort", friendlyWr: 55);
        var vm = await Loaded("histsort");
        vm.Pages.PageSize = 2;
        Assert.Equal(("When", true), (vm.SortKey, vm.SortDescending));
        Assert.Equal(new[] { high.Id, none.Id }, vm.Battles.Select(r => r.Record.Id));

        vm.Pages.NextCommand.Execute(null);
        vm.SortBy("FriendlyWr");
        Assert.Equal(("FriendlyWr", false), (vm.SortKey, vm.SortDescending));
        Assert.Equal(0, vm.Pages.PageIndex);
        Assert.Equal(new[] { low.Id, high.Id }, vm.Battles.Select(r => r.Record.Id));

        vm.SortBy("FriendlyWr");
        Assert.True(vm.SortDescending);
        Assert.Equal(new[] { high.Id, low.Id }, vm.Battles.Select(r => r.Record.Id));
        vm.Pages.NextCommand.Execute(null);
        Assert.Equal(new[] { none.Id }, vm.Battles.Select(r => r.Record.Id)); // no value: last either way

        vm.SortBy("Nonsense");
        Assert.Equal("FriendlyWr", vm.SortKey);
    });

    [Fact]
    public Task A_battle_is_deleted_from_the_list_only_after_a_yes_and_never_while_it_runs() => app.OnUi(async () =>
    {
        var record = Record("12.10.2026 10:00:00", "73_histdel");
        var vm = await Loaded("histdel");
        var row = Assert.Single(vm.Battles);
        var changed = new List<long?>();
        vm.HistoryChanged += changed.Add;
        string? question = null, told = null;
        vm.Tell = text => told = text;

        vm.ConfirmDelete = text => { question = text; return false; };
        await vm.DeleteCommand.ExecuteAsync(row);
        Assert.Contains("cannot be undone", question);
        Assert.NotNull(app.Host.History.Get(record.Id));
        Assert.Empty(changed);

        // The running battle carries the mark and is not deleted: Foretop would record it again.
        vm.SetRunning(record.BattleKey);
        Assert.True(Assert.Single(vm.Battles).IsRunning);
        question = null;
        vm.ConfirmDelete = text => { question = text; return true; };
        await vm.DeleteCommand.ExecuteAsync(row);
        Assert.Null(question);
        Assert.Contains("still running", told);
        Assert.NotNull(app.Host.History.Get(record.Id));

        vm.SetRunning(null);
        Assert.False(Assert.Single(vm.Battles).IsRunning);
        await vm.DeleteCommand.ExecuteAsync(row);
        Assert.Null(app.Host.History.Get(record.Id));
        Assert.Equal(new long?[] { record.Id }, changed);
        Assert.Empty(vm.Battles);
    });

    [Fact]
    public Task The_listed_battles_and_one_battles_roster_are_saved_as_CSV() => app.OnUi(async () =>
    {
        Record("13.10.2026 10:00:00", "74_histexp", friendlyWr: 52.5);
        Record("13.10.2026 11:00:00", "74_histexp");
        var vm = await Loaded("histexp");
        var path = Path.Combine(app.DataDir, "history-export-test.csv");
        string? suggested = null, told = null;
        vm.Tell = text => told = text;
        vm.AskSavePath = name => { suggested = name; return path; };

        // Every battle the filters list, one line each.
        vm.Pages.PageSize = 1;
        vm.ExportAllCommand.Execute(null);
        var lines = File.ReadAllLines(path);
        Assert.StartsWith("foretop-battles-", suggested);
        Assert.StartsWith("date,time,battle_type,", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("2026-10-13,11:00,", lines[1]);
        Assert.Contains(",52.5,", lines[2]); // the friendly win rate, with a point whatever the system's language
        Assert.Equal(lines[0].Split(',').Length, lines[2].Split(',').Length);

        // One battle: both teams, also the players without statistics.
        vm.ExportBattleCommand.Execute(vm.Battles[0]);
        lines = File.ReadAllLines(path);
        Assert.StartsWith("foretop-roster-", suggested);
        Assert.StartsWith("team,player,", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("friendly,\"Me\"", lines[1]);
        Assert.StartsWith("enemy,\"Eve\"", lines[2]);

        // Cancelled: nothing is written.
        File.Delete(path);
        vm.AskSavePath = _ => null;
        vm.ExportAllCommand.Execute(null);
        Assert.False(File.Exists(path));

        // Nothing listed: said, not saved as an empty file.
        vm.AskSavePath = _ => path;
        vm.FindText = "no battle has this text";
        vm.ExportAllCommand.Execute(null);
        Assert.Contains("nothing to export", told);
        Assert.False(File.Exists(path));
    });

    [Fact]
    public void Texts_in_the_CSV_are_quoted()
    {
        var csv = HistoryViewModel.BattlesCsv([Row("01.12.2026 10:00:00", ship: "The \"Big\" One, really")]);
        Assert.Contains("\"The \"\"Big\"\" One, really\"", csv);
    }

    private static void WriteReplay(string path, string json)
    {
        using var writer = new BinaryWriter(File.Create(path));
        var bytes = Encoding.UTF8.GetBytes(json);
        writer.Write(0x11343212u); // the signature of a replay file
        writer.Write(1u);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    [Fact]
    public Task Replays_are_imported_with_their_roster_and_what_could_not_be_read_is_named() => app.OnUi(async () =>
    {
        var dir = Path.Combine(app.DataDir, "history-import-test");
        Directory.CreateDirectory(dir);
        var fresh = Path.Combine(dir, "fresh.wowsreplay");
        var known = Path.Combine(dir, "known.wowsreplay");
        var broken = Path.Combine(dir, "broken.wowsreplay");
        var noRoster = Path.Combine(dir, "no-roster.wowsreplay");
        WriteReplay(fresh, ArenaJson("14.10.2026 10:00:00", "75_histimp"));
        var recorded = Record("14.10.2026 11:00:00", "75_histimp", friendlyWr: 51);
        WriteReplay(known, ArenaJson("14.10.2026 11:00:00", "75_histimp"));
        File.WriteAllBytes(broken, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        WriteReplay(noRoster, "{\"clientVersionFromExe\":\"15,10,0\"}");

        var vm = await Loaded("histimp");
        var changed = new List<long?>();
        vm.HistoryChanged += changed.Add;
        string? told = null;
        vm.Tell = text => told = text;
        vm.AskReplayFiles = () => [fresh, known, broken, noRoster];

        await vm.ImportReplaysCommand.ExecuteAsync(null);
        Assert.Null(vm.ImportText);
        Assert.Contains("1 battle imported", told);
        Assert.Contains("1 battle was in the history already", told);
        Assert.Contains("2 files could not be read", told);
        Assert.Contains("broken.wowsreplay", told);
        Assert.Contains("no-roster.wowsreplay", told);
        Assert.Equal(new long?[] { null }, changed);

        // The new battle is in the list, from a replay and without statistics; the one that was there keeps what it had.
        Assert.Equal(2, vm.Battles.Count);
        var imported = Assert.Single(vm.Battles, r => r.Record.Id != recorded.Id);
        Assert.Equal("Replay", imported.Source);
        Assert.False(imported.HasStatistics);
        var kept = Assert.Single(vm.Battles, r => r.Record.Id == recorded.Id);
        Assert.Equal("Live", kept.Source);
        Assert.True(kept.HasStatistics);

        // Once more: nothing is new, nothing changes.
        vm.AskReplayFiles = () => [fresh, known];
        await vm.ImportReplaysCommand.ExecuteAsync(null);
        Assert.Contains("No battle was imported", told);
        Assert.Contains("2 battles were in the history already", told);
        Assert.Single(changed);

        // The file window was closed without a choice.
        told = null;
        vm.AskReplayFiles = () => null;
        await vm.ImportReplaysCommand.ExecuteAsync(null);
        Assert.Null(told);
    });

    [Fact]
    public Task Two_battles_are_compared_by_selecting_them_or_from_the_menu_of_each() => app.OnUi(async () =>
    {
        Record("15.10.2026 10:00:00", "76_histcmp", friendlyWr: 49);
        Record("15.10.2026 11:00:00", "76_histcmp", friendlyWr: 53);
        var vm = await Loaded("histcmp");
        var (a, b) = (vm.Battles[0], vm.Battles[1]);

        vm.SetSelection([a]);
        Assert.False(vm.ShowCompare);
        vm.SetSelection([a, b]);
        Assert.True(vm.ShowCompare);
        Assert.Contains(vm.CompareLines, l => l.Label == "Friendly avg win rate");
        vm.SetSelection([a]); // opened by the selection, closed by it
        Assert.False(vm.ShowCompare);
        Assert.Empty(vm.CompareLines);

        // From the menu: mark one battle, then pick the other (which may be on another page).
        Assert.Null(vm.CompareWithText);
        vm.MarkForCompareCommand.Execute(a);
        Assert.StartsWith("Compare with ", vm.CompareWithText);
        vm.CompareToCommand.Execute(a); // with itself: nothing
        Assert.False(vm.ShowCompare);
        vm.CompareToCommand.Execute(b);
        Assert.True(vm.ShowCompare);
        Assert.Null(vm.CompareWith);
        Assert.NotEmpty(vm.CompareLines);

        // It stays while single battles are selected (turning the page clears the selection), until it is closed.
        vm.SetSelection([b]);
        vm.SetSelection([]);
        Assert.True(vm.ShowCompare);
        vm.CloseCompareCommand.Execute(null);
        Assert.False(vm.ShowCompare);
        Assert.Empty(vm.CompareLines);
    });

    [Fact]
    public Task Deleting_a_battle_in_the_list_closes_its_page() => app.OnUi(async () =>
    {
        var record = Record("16.10.2026 10:00:00", "77_histshell");
        var shell = new ShellViewModel(app.Host);
        shell.SelectedPage = ViewModels.Page.History;
        shell.OpenRecorded(record);
        Assert.True(shell.Battle.HasBattle);
        shell.GoBackCommand.Execute(null);
        Assert.True(shell.CanGoForward);
        while (shell.History.IsLoading) await Task.Delay(20);

        shell.History.FindText = "histshell";
        shell.History.ConfirmDelete = _ => true;
        await shell.History.DeleteCommand.ExecuteAsync(Assert.Single(shell.History.Battles));

        Assert.False(shell.Battle.HasBattle);
        Assert.Equal(ViewModels.Page.History, shell.SelectedPage);
        Assert.False(shell.CanGoForward);
        while (shell.CanGoBack)
        {
            shell.GoBackCommand.Execute(null);
            Assert.NotEqual(ViewModels.Page.Battle, shell.SelectedPage);
        }
    });

    [Fact]
    public Task The_page_does_not_scroll_and_a_page_of_the_list_is_as_long_as_the_table_is_high() => app.OnUi(async () =>
    {
        for (var i = 0; i < 40; i++) Record($"17.10.2026 {10 + i / 6:00}:{i % 6 * 10:00}:00", "78_histview", friendlyWr: i % 3 == 0 ? null : 50);
        var vm = await Loaded("histview");

        await Shown(vm, new Size(1240, 700), view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("Grid"));
            Assert.InRange(vm.Pages.PageSize, 10, 30);
            Assert.Equal(vm.Pages.PageSize, vm.Battles.Count);
            var scroller = Descendants(grid).OfType<ScrollViewer>().First();
            Assert.Equal(0, scroller.ScrollableHeight);
            Assert.Equal(0, scroller.ScrollableWidth);
            // Head and toolbar in full, and the sorted column says so.
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("HeadButtons")).Shown);
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("Toolbar")).Shown);
            Assert.Equal("DATE AND TIME ↓", grid.Columns[0].Header);
        });

        // Small: shorter names in the head, a shorter toolbar, fewer columns and rows; still nothing to scroll.
        await Shown(vm, new Size(480, 330), view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("Grid"));
            Assert.InRange(vm.Pages.PageSize, 1, 9);
            Assert.Equal(vm.Pages.PageSize, vm.Battles.Count);
            var scroller = Descendants(grid).OfType<ScrollViewer>().First();
            Assert.Equal(0, scroller.ScrollableHeight);
            Assert.Equal(0, scroller.ScrollableWidth);
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("HeadButtons")).Shown);
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("Toolbar")).Shown);
            // Date, map and your ship always stay; the ship counts are the first to step out.
            Assert.All(new[] { 0, 2, 3 }, i => Assert.Equal(Visibility.Visible, grid.Columns[i].Visibility));
            Assert.NotEqual(Visibility.Visible, grid.Columns[4].Visibility);
        });
    });

    private static async Task Shown(HistoryViewModel vm, Size size, Action<HistoryView> check)
    {
        var view = new HistoryView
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
            // The table tells how many rows fit, the list follows, and the columns are fitted: a few passes.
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
