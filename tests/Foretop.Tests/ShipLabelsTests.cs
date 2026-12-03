using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>
/// Tier and class texts. They were written out in several view models with different results (tier 11 was "XI", "★"
/// or "X", depending on the page); the texts each page showed are pinned here.
/// </summary>
public class ShipLabelsTests
{
    [Theory]
    [InlineData(1, "I")]
    [InlineData(4, "IV")]
    [InlineData(9, "IX")]
    [InlineData(10, "X")]
    [InlineData(11, "XI")]
    [InlineData(0, "0")]
    [InlineData(12, "12")]
    public void Roman_numerals_with_XI_for_superships(int tier, string text) => Assert.Equal(text, ShipLabels.Roman(tier));

    [Theory]
    [InlineData(1, "I")]
    [InlineData(10, "X")]
    [InlineData(11, "★")]
    [InlineData(12, "12")]
    public void Ship_lists_show_a_star_for_tier_11_as_the_game_does(int tier, string text)
    {
        Assert.Equal(text, ShipLabels.TierMark(tier));
        Assert.Equal(text, new ShipInfo(1, "Ship", tier, ShipClass.Cruiser, "usa", false, false, null, null).TierRoman);
    }

    [Theory]
    [InlineData("Destroyer", ShipClass.Destroyer, "DD", "Destroyer", "Destroyers")]
    [InlineData("Cruiser", ShipClass.Cruiser, "CA", "Cruiser", "Cruisers")]
    [InlineData("Battleship", ShipClass.Battleship, "BB", "Battleship", "Battleships")]
    [InlineData("AirCarrier", ShipClass.AirCarrier, "CV", "Aircraft carrier", "Aircraft carriers")]
    [InlineData("Submarine", ShipClass.Submarine, "SS", "Submarine", "Submarines")]
    public void The_five_classes(string species, ShipClass cls, string code, string one, string many)
    {
        Assert.Equal(cls, ShipInfo.ParseClass(species));
        Assert.Equal(code, ShipLabels.ClassShort(cls));
        Assert.Equal(one, ShipLabels.ClassName(species));
        Assert.Equal(many, ShipLabels.ClassPlural(cls));
        Assert.Equal(many, AnalyticsGroups.ClassName(species));
    }

    [Fact]
    public void A_class_Foretop_does_not_know_keeps_the_games_name_for_it()
    {
        Assert.Equal(ShipClass.Unknown, ShipInfo.ParseClass("Auxiliary"));
        Assert.Equal("?", ShipLabels.ClassShort(ShipClass.Unknown));
        Assert.Equal("Auxiliary", ShipLabels.ClassName("Auxiliary"));
        Assert.Null(ShipLabels.ClassPlural(ShipClass.Unknown));
        Assert.Equal("Auxiliary", AnalyticsGroups.ClassName("Auxiliary"));
        Assert.Equal("Unknown class", AnalyticsGroups.ClassName(null));
        Assert.Equal("Unknown class", AnalyticsGroups.ClassName(""));
    }

    [Fact]
    public void The_rating_of_one_battle_comes_with_the_values_it_was_measured_against()
    {
        var expected = new Dictionary<long, ExpectedValues> { [100] = new(48_317.25, 0.83, 51.37) };
        var victory = new StatTotals(1, 1, 0, 0, 75_000, 2000, 1, 1, 0);

        var rated = PersonalRating.OfBattle(100, victory, expected);

        Assert.NotNull(rated);
        Assert.Equal(PersonalRating.Compute([(100, victory)], expected), rated.Value.Rating);
        Assert.Equal(2335.8845994446483, rated.Value.Rating!.Value, 9); // the pinned value of PersonalRatingFormulaTests
        Assert.Equal([48_317.25, 0.83, 51.37], rated.Value.Expected);
        Assert.Null(PersonalRating.OfBattle(999, victory, expected)); // no expected values for the ship: no rating, nothing stored
    }
}
