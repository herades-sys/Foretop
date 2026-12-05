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
    public Task The_strip_marks_the_higher_of_the_two_team_averages() => app.OnUi(() =>
    {
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        live.ShowBattle(Arena(), live: false);
        // Nothing is loaded: no average, so nothing is marked on either side.
        Assert.False(live.FriendlyStrip.PrAhead || live.FriendlyStrip.WinRateAhead || live.FriendlyStrip.DamageAhead);
        Assert.False(live.EnemyStrip.PrAhead || live.EnemyStrip.WinRateAhead || live.EnemyStrip.DamageAhead);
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
