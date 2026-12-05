using Foretop.App.ViewModels;
using Foretop.Core.Game;

namespace Foretop.App.Tests;

[Collection("App")]
public class LiveBattleViewModelTests(AppFixture app)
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

    [Fact]
    public Task The_running_battle_can_be_shown_again_after_another_roster_was_opened() => app.OnUi(() =>
    {
        var nameBefore = app.Host.Settings.Current.PlayerName; // a live battle teaches the account name; undone below
        try
        {
            var live = new LiveBattleViewModel(app.Host);
            ArenaInfo running = Arena("03.12.2026 20:00:00"), older = Arena("01.12.2026 18:00:00");

            live.OnBattleStarted(running);
            Assert.True(live.IsInBattle);
            Assert.False(live.CanReturnToLive); // it is on screen

            live.ShowBattle(older, live: false); // a file; a battle opened from History leaves the live one the same way
            Assert.False(live.IsInBattle);
            Assert.True(live.CanReturnToLive);

            live.BackToLiveBattleCommand.Execute(null);
            Assert.True(live.IsInBattle);
            Assert.False(live.CanReturnToLive);

            // Once the battle is over there is nothing to go back to.
            live.ShowBattle(older, live: false);
            live.OnBattleEnded();
            Assert.False(live.CanReturnToLive);
            live.BackToLiveBattleCommand.Execute(null);
            Assert.False(live.IsInBattle);
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = nameBefore;
            app.Host.Settings.TrySave(s);
        }
    });

    [Fact]
    public Task The_mark_on_the_navigation_entry_follows_the_running_battle_not_the_roster_on_screen() => app.OnUi(() =>
    {
        var nameBefore = app.Host.Settings.Current.PlayerName;
        try
        {
            var live = new LiveBattleViewModel(app.Host);
            var raised = 0;
            live.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveBattleViewModel.HasRunningBattle)) raised++; };
            Assert.False(live.HasRunningBattle);

            live.OnBattleStarted(Arena("03.12.2026 20:00:00"));
            Assert.True(live.HasRunningBattle);
            Assert.Equal(1, raised);

            live.ShowBattle(Arena("01.12.2026 18:00:00"), live: false); // another roster on screen: the game is still in battle
            Assert.True(live.HasRunningBattle);

            live.OnBattleEnded();
            Assert.False(live.HasRunningBattle);
            Assert.Equal(2, raised);
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = nameBefore;
            app.Host.Settings.TrySave(s);
        }
    });
}

[Collection("App")]
public class ShellViewModelTests(AppFixture app)
{
    [Fact]
    public Task The_status_timers_run_only_while_something_on_screen_shows_them() => app.OnUi(() =>
    {
        var shell = new ShellViewModel(app.Host);
        try
        {
            Assert.True(shell.IsRefreshingStatus);
            Assert.True(shell.Dashboard.IsRefreshingStatus); // the first page

            shell.SelectedPage = Page.Settings;
            Assert.True(shell.IsRefreshingStatus);
            Assert.False(shell.Dashboard.IsRefreshingStatus);

            shell.SetWindowShown(false); // minimised
            Assert.False(shell.IsRefreshingStatus);
            shell.SelectedPage = Page.Dashboard; // a page change while minimised starts nothing
            Assert.False(shell.Dashboard.IsRefreshingStatus);

            shell.SetWindowShown(true);
            Assert.True(shell.IsRefreshingStatus);
            Assert.True(shell.Dashboard.IsRefreshingStatus);
        }
        finally
        {
            shell.SetWindowShown(false); // no timers left behind for the other tests
        }
    });
}

[Collection("App")]
public class SettingsViewModelTests(AppFixture app)
{
    [Fact]
    public Task Fonts_are_read_and_the_game_is_looked_for_only_when_Settings_shows_them() => app.OnUi(async () =>
    {
        var before = app.Host.Settings.Clone();
        try
        {
            var s = app.Host.Settings.Clone();
            s.FontFamily = "Consolas"; // on every Windows
            app.Host.Settings.TrySave(s);

            var vm = new SettingsViewModel(app.Host);
            Assert.Null(vm.Font); // building the view model (before the first window) has not read the fonts

            Assert.NotEmpty(vm.FontOptions); // the Settings page asks for the list
            Assert.Equal("Consolas", vm.Font?.Name);

            // The search for the game folder runs in the background; the page shows its answer when it is there.
            Assert.Equal("searching…", vm.DetectedRoot);
            for (var i = 0; i < 200 && vm.DetectedRoot == "searching…"; i++) await Task.Delay(50);
            Assert.NotEqual("searching…", vm.DetectedRoot);
        }
        finally
        {
            app.Host.Settings.TrySave(before);
        }
    });
}
