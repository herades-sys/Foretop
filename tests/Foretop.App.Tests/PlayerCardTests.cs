using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Clans;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>The card of the player selected on a battle page: what it says, and that it follows the row.</summary>
[Collection("App")]
public class PlayerCardTests(AppFixture app)
{
    private static StatTotals Totals(int battles, int wins) => new(battles, wins, battles - wins, 0, battles * 60_000L, battles * 1_500L, battles, battles / 2, 0);

    private static PlayerRowViewModel Row(PlayerSummary s) => new(s, new ShipInfo(s.ShipId, "Moskva", 10, ShipClass.Cruiser, "ussr", false, false, null, null), Region.Eu);

    private static PlayerSummary Player(string name, int relation = 2, string? clan = null) => new()
    {
        Name = name, ShipId = 7, Relation = relation, ClanTag = clan, State = LoadState.Ready,
        CreatedAt = new DateTimeOffset(2016, 5, 1, 0, 0, 0, TimeSpan.Zero),
        Overall = Totals(12_000, 7_000), CurrentShip = Totals(1_000, 612), Pr = 1500, ShipPr = 1900, ShipDamageRatio = 1.42,
    };

    [Fact]
    public Task The_card_lays_the_row_out_in_words() => app.OnUi(() =>
    {
        var row = Row(Player("Krasny", clan: "KRKN") with { ClanLeague = ClanLeague.Hurricane });
        var mate = Row(Player("Halvard", clan: "krkn"));
        var other = Row(Player("Someone", relation: 1, clan: "SEAL"));
        var card = new PlayerCard(row, [row, mate, other], _ => null, "ACCT");

        Assert.Equal("Enemy team", card.TeamText);
        Assert.Equal("Same clan as Halvard", card.SameClan);
        Assert.Equal("In Moskva  ·  Tier X U.S.S.R. cruiser  ·  account since 2016", card.ShipLine);
        Assert.Equal("Hurricane League in Clan Battles", card.LeagueText);
        Assert.Equal("1900", card.PrText);
        Assert.Equal("Very strong in this ship", card.PrTitle);
        Assert.Contains("battles in Moskva", card.PrNote);
        Assert.Same(RatingBrushConverter.Res("RateTeal"), card.PrBrush);
        Assert.Equal("ACCOUNT", card.AccountLabel);
        Assert.Equal(new[] { "Battles", "Win rate", "Average damage", "Average XP", "Ships destroyed per battle", "Survived", "Personal Rating" },
            card.Lines.Select(l => l.Label));
        var winRate = card.Lines[1];
        Assert.Same(RatingBrushConverter.Res("RatePurple"), winRate.ShipBrush); // 61.2 %
        Assert.Same(RatingBrushConverter.Res("RateTeal"), winRate.AccountBrush); // 58.3 %
        Assert.Same(RatingBrushConverter.Res("Text"), card.Lines[0].ShipBrush); // a count has no rating
        Assert.StartsWith("Damage is 142 % of what an average player deals in Moskva", card.DamageNote);
        Assert.Null(card.RecentText); // Foretop has not seen this player before
        Assert.False(card.HasShips);

        Assert.Equal("Your team", new PlayerCard(other, [row, mate, other], _ => null, "VIII+").TeamText);
        Assert.Equal("VIII+", new PlayerCard(other, [other], _ => null, "VIII+").AccountLabel);
        Assert.Null(new PlayerCard(other, [row, mate, other], _ => null, "ACCT").SameClan);
        Assert.Equal("You", new PlayerCard(Row(Player("Me", relation: 0)), [], _ => null, "ACCT").TeamText);
    });

    [Fact]
    public Task Several_clan_mates_are_counted_and_recent_battles_and_ships_are_listed() => app.OnUi(() =>
    {
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var row = Row(Player("A", clan: "TAG") with
        {
            Recent7 = new RecentStats(Totals(54, 34), since),
            Ships =
            [
                new ShipPerformance(1, Totals(5, 5), null, null),
                new ShipPerformance(2, Totals(902, 540), null, null),
                new ShipPerformance(3, Totals(1486, 909), null, null),
                new ShipPerformance(4, Totals(611, 349), null, null),
                new ShipPerformance(5, Totals(0, 0), null, null),
            ],
        });
        var mates = new[] { "B", "C", "D" }.Select(n => Row(Player(n, clan: "TAG"))).ToList();
        var card = new PlayerCard(row, [row, .. mates], id => id == 3 ? new ShipInfo(3, "Stalingrad", 10, ShipClass.Cruiser, "ussr", true, false, null, null) : null, "ACCT");

        Assert.Equal("Same clan as B and 2 more", card.SameClan);
        Assert.StartsWith("Last 7 days: 54 battles, 63", card.RecentText);
        Assert.Equal(3, card.Ships.Count); // the three most played, most battles first
        Assert.Equal(("X", "Stalingrad"), (card.Ships[0].Tier, card.Ships[0].Name));
        Assert.Equal("Ship 2", card.Ships[1].Name); // a ship the list does not know yet
        Assert.True(card.HasShips);
        Assert.Equal("Same clan as B and C", new PlayerCard(row, [row, mates[0], mates[1]], _ => null, "ACCT").SameClan);
    });

    [Fact]
    public Task A_player_without_statistics_gets_the_reason_in_place_of_a_rating() => app.OnUi(() =>
    {
        var hidden = new PlayerCard(Row(new PlayerSummary { Name = "H", ShipId = 7, Relation = 2, State = LoadState.Hidden, Hidden = true }), [], _ => null, "ACCT");
        Assert.Equal("—", hidden.PrText);
        Assert.Equal("Hidden profile", hidden.PrTitle);
        Assert.Null(hidden.DamageNote);

        var failed = new PlayerCard(Row(new PlayerSummary { Name = "F", ShipId = 7, Relation = 2, State = LoadState.Error, StatusText = "timeout" }), [], _ => null, "ACCT");
        Assert.Equal("Statistics could not be loaded", failed.PrTitle);
        Assert.Equal("timeout", failed.PrNote);

        var few = new PlayerCard(Row(Player("N") with { CurrentShip = Totals(4, 3) }), [], _ => null, "ACCT");
        Assert.Equal("Too few battles in this ship to rate", few.PrTitle); // the number is shown, without a colour
        Assert.Same(RatingBrushConverter.Res("TextDim"), few.PrBrush);
    });

    [Fact]
    public Task The_card_follows_the_selected_row_and_closes_with_the_roster() => app.OnUi(() =>
    {
        const string json = """
            {"matchGroup":"pvp","mapDisplayName":"19_OC_prey","dateTime":"09.11.2026 18:00:00","playersPerTeam":1,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":2,"id":2,"name":"Eve"}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        var live = new LiveBattleViewModel(app.Host) { PersistStatsFilter = false, PersistColumns = false };
        live.ShowBattle(info!, live: false);
        Assert.Null(live.Card);

        var eve = live.EnemyRows[0];
        live.SelectedPlayer = eve;
        var first = live.Card;
        Assert.NotNull(first);
        Assert.Same(eve, first.Row);

        eve.Update(eve.Summary with { State = LoadState.Ready, Overall = Totals(100, 60) }); // statistics arrive
        Assert.NotSame(first, live.Card);
        Assert.Equal("100", live.Card!.Lines[0].Account);

        live.ClosePlayerCardCommand.Execute(null);
        Assert.Null(live.SelectedPlayer);
        Assert.Null(live.Card);

        live.SelectedPlayer = live.EnemyRows[0];
        live.ShowBattle(info!, live: false); // another roster: the player selected before is not in it
        Assert.Null(live.SelectedPlayer);
        Assert.Null(live.Card);
    });
}
