using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>The roster of the Live Battle page: the find box, the mark beside a name, the header, the team strip.</summary>
[Collection("App")]
public class LiveBattleRosterTests(AppFixture app)
{
    private static ArenaInfo Arena()
    {
        const string json = """
            {"matchGroup":"pvp","scenario":"domination_3point","mapDisplayName":"19_OC_prey","dateTime":"03.12.2026 20:00:00","playersPerTeam":2,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":1,"id":2,"name":"Mate"},
                         {"shipId":3,"relation":2,"id":3,"name":"Eve"},{"shipId":4,"relation":2,"id":4,"name":"Mallory"}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        return info!;
    }

    private static StatTotals Totals(int battles) => new(battles, battles / 2, battles - battles / 2, 0, battles * 50_000L, battles * 1_000L, battles, battles / 3, 0);

    [Fact]
    public Task The_find_box_keeps_the_rows_whose_player_clan_or_ship_matches() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        live.ShowBattle(Arena(), live: false);
        Assert.Equal(2, live.FriendlyView.Count);
        Assert.Equal(2, live.EnemyView.Count);

        live.FindText = "  mal ";
        Assert.Equal(0, live.FriendlyView.Count);
        Assert.Equal("Mallory", Assert.IsType<PlayerRowViewModel>(Assert.Single(live.EnemyView)).Name);

        live.FindText = "M"; // Me, Mate, Mallory: upper and lower case alike
        Assert.Equal(2, live.FriendlyView.Count);
        Assert.Equal(1, live.EnemyView.Count);

        live.FindText = "unknown ship"; // ships Foretop has no data for carry this name
        Assert.Equal(2, live.FriendlyView.Count);
        Assert.Equal(2, live.EnemyView.Count);

        live.FindText = "";
        Assert.Equal(4, live.FriendlyView.Count + live.EnemyView.Count);
    });

    [Fact]
    public Task The_header_names_the_game_mode_the_server_and_the_own_ship() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        live.ShowBattle(Arena(), live: false);
        Assert.Equal("Domination", live.ScenarioText);
        Assert.Contains(live.RegionChipText, new[] { "EU", "NA", "ASIA" });
        var me = live.FriendlyRows.Single(r => r.IsSelf);
        Assert.Contains($"{me.Name} in {me.ShipNameShown}", live.DetailsText);
        Assert.Contains(live.SortOptions, o => o.Label == "Player name" && !o.Descending);
    });

    [Fact]
    public void A_row_carries_at_most_one_mark_beside_the_name()
    {
        PlayerRowViewModel Row(PlayerSummary s) => new(s, null, Region.Eu);

        var you = Row(new PlayerSummary { Name = "Me", ShipId = 1, Relation = 0, State = LoadState.Ready, CurrentShip = Totals(3) });
        Assert.Equal("You", you.Badge);

        var hidden = Row(new PlayerSummary { Name = "H", ShipId = 1, Relation = 2, State = LoadState.Hidden, Hidden = true });
        Assert.Equal("Hidden", hidden.Badge);

        var few = Row(new PlayerSummary { Name = "F", ShipId = 1, Relation = 2, State = LoadState.Ready, CurrentShip = Totals(PlayerRowViewModel.FewBattles - 1) });
        Assert.Equal("Few battles", few.Badge);
        Assert.Contains("20 battles", few.BadgeTip);

        var first = Row(new PlayerSummary { Name = "N", ShipId = 1, Relation = 2, State = LoadState.Ready, Overall = Totals(500) });
        Assert.Equal("Few battles", first.Badge); // the first battle in the ship

        var seasoned = Row(new PlayerSummary { Name = "S", ShipId = 1, Relation = 2, State = LoadState.Ready, CurrentShip = Totals(PlayerRowViewModel.FewBattles) });
        Assert.Null(seasoned.Badge);
        Assert.Null(seasoned.BadgeTip);

        var loading = Row(new PlayerSummary { Name = "L", ShipId = 1, Relation = 2, State = LoadState.LoadingStats });
        Assert.Null(loading.Badge); // nothing is known yet
    }

    [Fact]
    public void Only_a_failed_lookup_of_a_battle_that_loads_can_be_tried_again()
    {
        var failed = new PlayerSummary { Name = "F", ShipId = 1, Relation = 2, State = LoadState.Error, StatusText = "timeout" };

        var row = new PlayerRowViewModel(failed, null, Region.Eu) { RetryAllowed = true };
        Assert.Equal("Failed", row.StateText);
        Assert.True(row.CanRetry);

        row.Update(failed with { State = LoadState.Resolving }); // the retry is under way: no second one
        Assert.False(row.CanRetry);
        row.Update(failed with { State = LoadState.Ready });
        Assert.False(row.CanRetry);
        row.Update(failed with { State = LoadState.NotFound }); // asking again would find no one again
        Assert.False(row.CanRetry);

        // A recorded battle shows the statistics of its time: a failure then stays a failure.
        Assert.False(new PlayerRowViewModel(failed, null, Region.Eu).CanRetry);
    }

    [Fact]
    public Task Rows_of_a_battle_from_a_file_can_be_retried_and_rows_from_the_history_cannot() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        var arena = Arena();
        live.ShowBattle(arena, live: false);
        Assert.All(live.FriendlyRows.Concat(live.EnemyRows), r => Assert.True(r.RetryAllowed));
        // Nothing failed: the command leaves the rows alone.
        var first = live.EnemyRows[0];
        var before = first.Summary;
        live.RetryPlayerCommand.Execute(first);
        Assert.Same(before, first.Summary);

        var failed = new PlayerSummary { Name = "Eve", ShipId = 3, Relation = 2, State = LoadState.Error, StatusText = "timeout" };
        live.ShowStored(new Core.Data.BattleRecord(1, arena.BattleKey, Region.Eu, null, DateTimeOffset.Now, "pvp", "19_OC_prey", "Me", arena.RawJson,
            BattleSummaryCodec.Serialize([failed]), "live"));
        var eve = live.EnemyRows.Single(r => r.Name == "Eve");
        Assert.Equal("Failed", eve.StateText);
        Assert.False(eve.CanRetry);
        Assert.All(live.FriendlyRows.Concat(live.EnemyRows), r => Assert.False(r.RetryAllowed));
    });

    [Fact]
    public Task The_strip_marks_the_higher_of_the_two_team_averages() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        live.ShowBattle(Arena(), live: false);
        // Nothing is loaded: no average, so nothing is marked on either side.
        Assert.False(live.FriendlyStrip.PrAhead || live.FriendlyStrip.WinRateAhead || live.FriendlyStrip.DamageAhead);
        Assert.False(live.EnemyStrip.PrAhead || live.EnemyStrip.WinRateAhead || live.EnemyStrip.DamageAhead);
    });

    [Fact]
    public void The_exported_roster_has_one_line_a_player_with_plain_numbers()
    {
        var rows = new[]
        {
            new PlayerRowViewModel(new PlayerSummary { Name = "Me", ShipId = 1, Relation = 0, ClanTag = "TAG", State = LoadState.Ready,
                Overall = Totals(1000), CurrentShip = Totals(40), Pr = 1512.6, ShipPr = 1830.2 }, null, Region.Eu),
            new PlayerRowViewModel(new PlayerSummary { Name = "Eve \"the\" Great, Esq.", ShipId = 2, Relation = 2, State = LoadState.Hidden, Hidden = true }, null, Region.Eu),
        };
        var lines = LiveBattleViewModel.RosterCsv(rows).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Equal("team,player,clan,ship,tier,class,ship_battles,ship_win_rate,ship_avg_damage,ship_pr,battles,win_rate,avg_damage,pr,karma,state", lines[0]);
        Assert.StartsWith("friendly,\"Me\",\"TAG\",", lines[1]);
        Assert.EndsWith(",40,50,50000,1830,1000,50,50000,1513,,\"\"", lines[1]);
        Assert.StartsWith("enemy,\"Eve \"\"the\"\" Great, Esq.\",,", lines[2]); // quotes doubled, the comma stays inside the quotes
        Assert.EndsWith(",,,,,,,,,\"hidden\"", lines[2]);
        Assert.Equal(15, lines[0].Count(c => c == ','));
    }

    [Fact]
    public Task The_colour_key_lists_the_six_steps_with_their_ranges() => app.OnUi(() =>
    {
        var key = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false }.ColourKey;
        Assert.Equal(new[] { "Weak", "Below average", "Average", "Strong", "Very strong", "Exceptional" }, key.Select(k => k.Label));
        Assert.Equal("under 46 %", key[0].WinRate);
        Assert.Equal("49–52 %", key[2].WinRate);
        Assert.Equal("60 % and more", key[5].WinRate);
        Assert.Equal("under 750", key[0].Pr);
        Assert.Equal("1350–1750", key[3].Pr);
        Assert.Equal("2100 and more", key[5].Pr);
        Assert.Same(RatingBrushConverter.Res("RateTeal"), key[4].Brush);
    });

    [Fact]
    public Task The_loading_bar_shows_only_while_statistics_are_fetched() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        Assert.False(live.IsLoadingStats);
        live.ShowBattle(Arena(), live: false);
        // The test host has no application ID: nothing is fetched, so no bar although no row has statistics.
        Assert.False(live.IsLoadingStats);
        Assert.Equal("", live.LoadingText);
        Assert.Equal(0, live.LoadFraction);
    });

    [Theory]
    [InlineData("domination_3point", "Domination")]
    [InlineData("Domination", "Domination")]
    [InlineData("epicenter", "Epicenter")]
    [InlineData("arms_race_domination", "Arms Race")]
    [InlineData("some_internal_name", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_a_known_scenario_gets_a_name(string? scenario, string? expected) =>
        Assert.Equal(expected, BattleTypes.ScenarioLabel(scenario));
}
