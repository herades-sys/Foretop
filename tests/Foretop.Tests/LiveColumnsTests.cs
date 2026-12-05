using Foretop.Core.Settings;

namespace Foretop.Tests;

/// <summary>
/// The hidden Live Battle columns of the settings. Up to 1.13 the statistics in the ship of the battle were four
/// columns of their own; they are now a line of the other columns, and settings written by those versions still load.
/// </summary>
public class LiveColumnsTests
{
    [Fact]
    public void Nothing_hidden_stays_nothing_hidden()
    {
        Assert.Empty(LiveColumns.Migrate(null));
        Assert.Empty(LiveColumns.Migrate([]));
    }

    [Fact]
    public void Keys_of_this_version_are_kept()
    {
        var hidden = LiveColumns.Migrate(["XP", "KARMA", LiveColumns.AccountLine]);
        Assert.Equal(["ACCOUNT LINE", "KARMA", "XP"], hidden.Order());
    }

    [Fact]
    public void All_four_ship_columns_hidden_turn_the_ship_line_off()
    {
        var hidden = LiveColumns.Migrate(["SHIP BTL", "XP", "SHIP WR", "SHIP DMG", "SHIP PR"]);
        Assert.Equal([LiveColumns.ShipLine, "XP"], hidden.Order());
    }

    [Fact]
    public void A_single_hidden_ship_column_shows_again()
    {
        // There is no ship column to hide any more, and hiding the whole ship line for it would take away more than was asked.
        var hidden = LiveColumns.Migrate(["SHIP DMG", "SHIP PR", "7 DAYS"]);
        Assert.Equal(["7 DAYS"], hidden);
    }

    [Fact]
    public void Keys_match_whatever_their_case()
    {
        var hidden = LiveColumns.Migrate(["ship btl", "Ship Wr", "SHIP DMG", "ship pr", "karma"]);
        Assert.Contains("KARMA", hidden);
        Assert.Contains(LiveColumns.ShipLine, hidden);
        Assert.Equal(2, hidden.Count);
    }
}
