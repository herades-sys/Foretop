using System.Windows;
using System.Windows.Controls;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Page = Foretop.App.ViewModels.Page;

namespace Foretop.App.Tests;

/// <summary>The Live Battle page between battles, and the notice of a battle shown without an application ID.</summary>
[Collection("App")]
public class LiveBattleWaitingTests(AppFixture app)
{
    private const string ArenaJson = """
        {"matchGroup":"pvp","scenario":"domination_3point","mapDisplayName":"19_OC_prey","dateTime":"04.12.2026 21:15:00","playersPerTeam":1,
         "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":3,"relation":2,"id":3,"name":"Eve"}]}
        """;

    [Fact]
    public void The_waiting_text_follows_what_the_game_is_doing()
    {
        var off = LiveBattleViewModel.Waiting(detect: false, WatcherState.WaitingForBattle, "Me");
        Assert.Equal("Battle detection is off", off.Title);
        Assert.Equal("Open settings", off.Action);

        var notFound = LiveBattleViewModel.Waiting(true, WatcherState.GameNotFound, "Me");
        Assert.Equal("Game folder not found", notFound.Title);
        Assert.Equal("Choose the game folder", notFound.Action);

        var notRunning = LiveBattleViewModel.Waiting(true, WatcherState.GameNotRunning, "Me");
        Assert.Equal("The game is not running", notRunning.Title);
        Assert.Contains("Start World of Warships", notRunning.Text);
        Assert.Null(notRunning.Action);

        var running = LiveBattleViewModel.Waiting(true, WatcherState.WaitingForBattle, "Me");
        Assert.Equal("Waiting for a battle", running.Title);
        Assert.Contains("Your account: Me.", running.Text);
        Assert.Null(running.Action);

        // No account seen yet: no empty "Your account: ." in the text.
        var unknown = LiveBattleViewModel.Waiting(true, WatcherState.WaitingForBattle, null);
        Assert.DoesNotContain("account", unknown.Text);
        Assert.StartsWith("The game is running. Both teams", unknown.Text);

        Assert.Null(LiveBattleViewModel.Waiting(true, WatcherState.Stopped, null).Action);
    }

    [Theory]
    [InlineData(-5, "just now")] // a clock that was set back
    [InlineData(40, "just now")]
    [InlineData(18 * 60, "18 min ago")]
    [InlineData(59 * 60 + 59, "59 min ago")]
    [InlineData(3 * 3600 + 100, "3 h ago")]
    [InlineData(30 * 3600, "yesterday")]
    [InlineData(4 * 86400 + 5, "4 days ago")]
    public void The_age_of_a_battle_reads_as_a_person_would_say_it(int seconds, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, LiveBattleViewModel.Ago(now.AddSeconds(-seconds), now));
    }

    [Fact]
    public void A_battle_older_than_a_week_shows_its_date()
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var when = now.AddDays(-20);
        Assert.Equal(when.LocalDateTime.ToString("d"), LiveBattleViewModel.Ago(when, now));
    }

    [Fact]
    public void The_last_battle_line_names_map_type_and_age_and_leaves_out_an_estimate_it_does_not_have()
    {
        var detected = new DateTimeOffset(2026, 12, 4, 21, 15, 30, TimeSpan.Zero);
        var record = new BattleRecord(1, "key", Region.Eu, null, detected, "pvp", "19_OC_prey", "Me", ArenaJson, SummaryJson: null, Source: "live");

        var line = LiveBattleViewModel.LastBattleLine(record, detected.AddMinutes(18));
        Assert.NotNull(line);
        var parts = line.Split("  ·  ");
        Assert.Equal(3, parts.Length); // no statistics were recorded: no "51 : 49"
        Assert.Equal("Random Battle", parts[1]);
        Assert.Equal("18 min ago", parts[2]);

        Assert.Null(LiveBattleViewModel.LastBattleLine(record with { ArenaJson = "not json" }, detected));
    }

    [Fact]
    public Task The_last_recorded_battle_is_offered_between_battles_and_asks_for_its_own_page() => app.OnUi(() =>
    {
        Assert.True(ArenaInfoParser.TryParse(ArenaJson, out var info, out var error), error);
        app.Host.History.Upsert(info!.BattleKey, Region.Eu, DateTime.Now, info.MatchGroup, info.MapName, "Me", info.RawJson, null, "file");

        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        Assert.Null(live.LastBattleText); // nothing is read before the page is shown
        live.OnShown();
        Assert.NotNull(live.LastBattleText);
        Assert.False(live.HasBattle);

        // A recorded battle has a page of its own under Battle History: Live Battle asks for it and stays as it is.
        BattleRecord? asked = null;
        live.RecordedRequested += r => asked = r;
        live.OpenLastBattleCommand.Execute(null);
        Assert.NotNull(asked);
        Assert.False(live.HasBattle);
    });

    [Fact]
    public Task Without_an_application_ID_the_notice_leads_to_the_settings() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        Assert.False(app.Host.Api.HasApplicationId); // the test host has none
        Assert.Equal("Add application ID", live.NoticeAction);
        Assert.StartsWith("No Wargaming application ID set", live.Notice);

        Page? asked = null;
        live.PageRequested += p => asked = p;
        live.OpenSettingsCommand.Execute(null);
        Assert.Equal(Page.Settings, asked);

        Assert.True(ArenaInfoParser.TryParse(ArenaJson, out var info, out var error), error);
        live.ShowBattle(info!, live: false);
        Assert.StartsWith("Ships and players are shown.", live.Notice); // the roster is there; only the statistics are missing
        Assert.Equal("Add application ID", live.NoticeAction);
    });

    [Fact]
    public Task The_waiting_state_is_filled_from_the_start() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        Assert.NotEqual("", live.WaitingTitle);
        Assert.NotEqual("", live.WaitingText);
        var expected = LiveBattleViewModel.Waiting(app.Host.Settings.Current.AutoDetectBattles, app.Host.Watcher.Status.State, null);
        Assert.Equal(expected.Title, live.WaitingTitle);
        Assert.Equal(expected.Action, live.WaitingAction);
    });

    [Fact]
    public Task A_stack_that_must_not_overflow_drops_its_last_blocks_whole() => app.OnUi(() =>
    {
        var stack = new FitStack
        {
            Children = { new Border { Width = 200, Height = 100 }, new Border { Width = 300, Height = 100 }, new Border { Width = 250, Height = 100 } },
        };

        stack.Measure(new Size(400, 320));
        Assert.Equal(3, stack.ShownCount);
        Assert.Equal(new Size(300, 300), stack.DesiredSize);

        stack.Measure(new Size(400, 250)); // the third has no room
        Assert.Equal(2, stack.ShownCount);
        Assert.Equal(new Size(300, 200), stack.DesiredSize);
        Assert.Equal(Visibility.Hidden, stack.Children[2].Visibility);

        stack.Measure(new Size(400, 60)); // the first is always shown
        Assert.Equal(1, stack.ShownCount);
        Assert.Equal(Visibility.Visible, stack.Children[0].Visibility);
        Assert.Equal(Visibility.Hidden, stack.Children[1].Visibility);

        stack.Measure(new Size(400, 300)); // room again: all three come back
        Assert.Equal(3, stack.ShownCount);
        Assert.Equal(Visibility.Visible, stack.Children[2].Visibility);

        stack.Measure(new Size(400, double.PositiveInfinity));
        Assert.Equal(3, stack.ShownCount);
    });
}
