using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;

namespace Foretop.App.Tests;

/// <summary>
/// The battle page under Battle History: a recorded battle with the tables of Live Battle, on a page of its own, so the
/// running battle and the recorded one do not take each other's place.
/// </summary>
[Collection("App")]
public class BattlePageTests(AppFixture app)
{
    private static ArenaInfo Arena(string time)
    {
        var json = $$"""
            {"matchGroup":"pvp","mapDisplayName":"19_OC_prey","dateTime":"{{time}}","playersPerTeam":1,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":2,"id":2,"name":"Eve"}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        return info!;
    }

    /// <summary>A battle in the test host's history, as Foretop records one.</summary>
    private BattleRecord Recorded(string time, string source = "live")
    {
        var info = Arena(time);
        app.Host.History.Upsert(info.BattleKey, Region.Eu, info.StartedAt, info.MatchGroup, info.MapName, "Me", info.RawJson, null, source);
        return app.Host.History.GetByKey(info.BattleKey)!;
    }

    private LiveBattleViewModel Page(bool recorded = true) =>
        new(app.Host, recordedPage: recorded) { PersistStatsFilter = false, PersistColumns = false };

    [Fact]
    public Task A_recorded_battle_says_where_it_comes_from_and_when_its_statistics_were_captured() => app.OnUi(() =>
    {
        var page = Page();
        Assert.True(page.ShowNoBattle);
        Assert.False(page.ShowWaiting); // "the game is not running" belongs to Live Battle
        Assert.Equal("Battle", page.PageTitle);

        page.ShowStored(Recorded("01.11.2026 18:00:00"));
        Assert.True(page.HasBattle);
        Assert.False(page.ShowNoBattle);
        Assert.Equal("Live recording", page.SourceText);
        Assert.Contains("statistics as captured", page.DetailsText);

        page.ShowStored(Recorded("01.11.2026 18:30:00", source: "file"));
        Assert.Equal("From a replay", page.SourceText);

        // Live Battle keeps its own words for the same things.
        var live = Page(recorded: false);
        Assert.True(live.ShowWaiting);
        Assert.Equal("Live Battle", live.PageTitle);
    });

    [Fact]
    public Task A_battle_that_starts_leaves_the_recorded_one_on_its_page() => app.OnUi(() =>
    {
        var page = Page();
        page.ShowStored(Recorded("02.11.2026 18:00:00"));
        Assert.False(page.CanReturnToLive);

        page.OnBattleStarted(Arena("03.12.2026 20:00:00"));
        Assert.False(page.IsInBattle); // still the recorded battle
        Assert.Equal("Live recording", page.SourceText);
        Assert.True(page.HasRunningBattle);
        Assert.True(page.CanReturnToLive);

        ViewModels.Page? asked = null;
        page.PageRequested += p => asked = p;
        page.BackToLiveBattleCommand.Execute(null);
        Assert.Equal(ViewModels.Page.Live, asked); // the running battle is on Live Battle
        Assert.Equal("Live recording", page.SourceText);

        page.OnBattleEnded();
        Assert.False(page.CanReturnToLive);
    });

    [Fact]
    public Task Refresh_shows_todays_statistics_and_the_recorded_ones_are_one_click_back() => app.OnUi(() =>
    {
        var page = Page();
        var record = Recorded("03.11.2026 18:00:00");
        page.ShowStored(record);
        Assert.False(page.IsCurrentOverRecorded);
        Assert.All(page.FriendlyRows.Concat(page.EnemyRows), r => Assert.False(r.RetryAllowed));

        page.RefreshCommand.Execute(null);
        Assert.True(page.IsCurrentOverRecorded);
        Assert.Equal("Today's statistics", page.SourceText);
        Assert.Contains("not saved", page.DetailsText);
        Assert.Equal(record.SummaryJson, app.Host.History.Get(record.Id)!.SummaryJson); // the record is as it was

        page.ShowRecordedStatisticsCommand.Execute(null);
        Assert.False(page.IsCurrentOverRecorded);
        Assert.Equal("Live recording", page.SourceText);
    });

    [Fact]
    public Task A_battle_is_deleted_only_after_a_yes_and_then_it_is_gone_from_the_history() => app.OnUi(() =>
    {
        var page = Page();
        var record = Recorded("04.11.2026 18:00:00");
        var other = Recorded("04.11.2026 19:00:00");
        page.ShowStored(record);
        int deleted = 0, changed = 0;
        page.BattleDeleted += () => deleted++;
        page.HistoryChanged += () => changed++;

        string? question = null;
        page.ConfirmDelete = text => { question = text; return false; };
        page.DeleteBattleCommand.Execute(null);
        Assert.NotNull(question);
        Assert.Contains("cannot be undone", question);
        Assert.Contains("Your own result", question);
        Assert.NotNull(app.Host.History.Get(record.Id)); // answered No: nothing happened
        Assert.True(page.HasBattle);
        Assert.Equal(0, deleted);

        page.ConfirmDelete = _ => true;
        page.DeleteBattleCommand.Execute(null);
        Assert.Null(app.Host.History.Get(record.Id));
        Assert.NotNull(app.Host.History.Get(other.Id)); // only this one
        Assert.False(page.HasBattle);
        Assert.True(page.ShowNoBattle);
        Assert.Empty(page.FriendlyRows);
        Assert.Empty(page.EnemyRows);
        Assert.Equal((1, 1), (deleted, changed));

        // Nothing is open any more: the command asks nothing and deletes nothing.
        question = null;
        page.ConfirmDelete = text => { question = text; return true; };
        page.DeleteBattleCommand.Execute(null);
        Assert.Null(question);
        Assert.NotNull(app.Host.History.Get(other.Id));
    });

    [Fact]
    public Task A_battle_opened_from_a_file_has_nothing_to_delete() => app.OnUi(() =>
    {
        var live = Page(recorded: false);
        live.ShowBattle(Arena("05.11.2026 18:00:00"), live: false);
        var asked = false;
        live.ConfirmDelete = _ => asked = true;
        live.DeleteBattleCommand.Execute(null);
        Assert.False(asked);
        Assert.True(live.HasBattle);
    });

    [Fact]
    public Task Todays_statistics_over_a_recorded_battle_can_be_deleted_as_the_battle_they_belong_to() => app.OnUi(() =>
    {
        var page = Page();
        var record = Recorded("06.11.2026 18:00:00");
        page.ShowStored(record);
        page.RefreshCommand.Execute(null);
        page.ConfirmDelete = _ => true;
        page.DeleteBattleCommand.Execute(null);
        Assert.Null(app.Host.History.Get(record.Id));
        Assert.False(page.IsCurrentOverRecorded);
    });

    [Fact]
    public Task A_recorded_battle_opens_on_its_own_page_under_Battle_History() => app.OnUi(() =>
    {
        var shell = new ShellViewModel(app.Host);
        var record = Recorded("07.11.2026 18:00:00");
        shell.SelectedPage = ViewModels.Page.History;

        shell.OpenRecorded(record);
        Assert.Equal(ViewModels.Page.Battle, shell.SelectedPage);
        Assert.True(shell.IsBattlePage);
        Assert.Same(shell.Battle, shell.CurrentContent);
        Assert.Equal(("Battle History", "Battle"), (shell.BreadcrumbParent, shell.BreadcrumbTitle));
        Assert.True(shell.Battle.HasBattle);
        Assert.False(shell.Live.HasBattle); // Live Battle keeps what it shows: here, nothing

        shell.GoBackCommand.Execute(null);
        Assert.Equal(ViewModels.Page.History, shell.SelectedPage);
        Assert.False(shell.IsBattlePage);
        shell.GoForwardCommand.Execute(null);
        Assert.Equal(ViewModels.Page.Battle, shell.SelectedPage);

        // Deleted: back in the list, and neither Back nor Forward leads to the page of the battle that is gone.
        shell.Battle.ConfirmDelete = _ => true;
        shell.Battle.DeleteBattleCommand.Execute(null);
        Assert.Equal(ViewModels.Page.History, shell.SelectedPage);
        Assert.False(shell.CanGoForward);
        while (shell.CanGoBack)
        {
            shell.GoBackCommand.Execute(null);
            Assert.NotEqual(ViewModels.Page.Battle, shell.SelectedPage);
        }
    });

    [Fact]
    public Task The_last_battle_of_Live_Battle_opens_on_the_battle_page() => app.OnUi(() =>
    {
        var shell = new ShellViewModel(app.Host);
        Recorded("08.11.2026 18:00:00");
        shell.SelectedPage = ViewModels.Page.Live; // reads the newest recorded battle
        Assert.NotNull(shell.Live.LastBattleText);

        shell.Live.OpenLastBattleCommand.Execute(null);
        Assert.Equal(ViewModels.Page.Battle, shell.SelectedPage);
        Assert.True(shell.Battle.HasBattle);
        Assert.False(shell.Live.HasBattle);
    });

    [Fact]
    public Task Both_battle_pages_show_the_same_columns() => app.OnUi(async () =>
    {
        var before = app.Host.Settings.Current.HiddenLiveColumns?.ToList();
        try
        {
            var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false };
            var page = new LiveBattleViewModel(app.Host, recordedPage: true) { PersistStatsFilter = false };
            Assert.True(page.ColumnChoices.Single(c => c.Key == "XP").IsShown);

            live.ColumnChoices.Single(c => c.Key == "XP").IsShown = false; // saved to the settings
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(page.ColumnChoices.Single(c => c.Key == "XP").IsShown);

            page.ShowAllColumnsCommand.Execute(null);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(live.ColumnChoices.Single(c => c.Key == "XP").IsShown);
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.HiddenLiveColumns = before!;
            app.Host.Settings.TrySave(s);
        }
    });

    [Fact]
    public Task Whole_account_first_is_saved_and_both_battle_pages_follow() => app.OnUi(async () =>
    {
        Assert.True(app.Host.Settings.Current.LiveAccountLineFirst); // ticked unless turned off
        try
        {
            var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false };
            var page = new LiveBattleViewModel(app.Host, recordedPage: true) { PersistStatsFilter = false };
            Assert.True(live.AccountLineFirst);
            Assert.True(page.AccountLineFirst);

            live.AccountLineFirst = false;
            Assert.False(app.Host.Settings.Current.LiveAccountLineFirst);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(page.AccountLineFirst);
            Assert.False(new LiveBattleViewModel(app.Host) { PersistStatsFilter = false }.AccountLineFirst); // the next start

            page.AccountLineFirst = true;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(live.AccountLineFirst);
            Assert.True(app.Host.Settings.Current.LiveAccountLineFirst);

            // A development run (--ship-first) shows the other order without saving it.
            var trial = new LiveBattleViewModel(app.Host) { PersistColumns = false, PersistStatsFilter = false };
            trial.AccountLineFirst = false;
            Assert.True(app.Host.Settings.Current.LiveAccountLineFirst);
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.LiveAccountLineFirst = true;
            app.Host.Settings.TrySave(s);
        }
    });
}
