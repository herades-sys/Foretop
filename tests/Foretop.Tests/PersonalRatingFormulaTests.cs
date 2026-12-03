using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>
/// The Personal Rating formula is used in three places: per-ship totals (<see cref="PersonalRating.Compute"/>), a period
/// of own battles (<see cref="PeriodStats.Of"/>) and the analytics sums (<see cref="PrParts.Pr"/>). The same battles must
/// give the same number in all three, to the last digit. The numbers are pinned: they were taken from the three
/// separate copies of the formula before those were replaced by one.
/// </summary>
public class PersonalRatingFormulaTests
{
    private const long ShipId = 100;
    private static readonly ExpectedValues Expected = new(48_317.25, 0.83, 51.37);
    private static readonly ShipMeta Meta = new(ShipId, "Ship", 8, "Battleship", null);

    /// <summary>Every digit, the same on any PC (for the failure message).</summary>
    private static string R(double? v) => v?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "null";

    private static PersonalBattle Battle(int n, char result, long damage, int kills, bool withExpected = true)
    {
        var t = new StatTotals(1, result == 'W' ? 1 : 0, result == 'L' ? 1 : 0, result == 'D' ? 1 : 0, damage, 2000, kills, 1, 0);
        var x = new PersonalExtras
        {
            RatingExpected = withExpected ? [Expected.AvgDamage, Expected.AvgFrags, Expected.WinRate] : null,
        };
        return new PersonalBattle("k" + n, new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddHours(n), ResultModes.Random, "pvp", "Map",
            ShipId, "Ship", 8, "Battleship", t, x);
    }

    private static PersonalBattle[] Battles(params (char Result, long Damage, int Kills)[] rows) =>
        rows.Select((r, i) => Battle(i, r.Result, r.Damage, r.Kills)).ToArray();

    public static TheoryData<string, PersonalBattle[], double?> Cases() => new()
    {
        { "one victory", Battles(('W', 75_000, 1)), 2335.8845994446483 },
        { "one defeat without a kill", Battles(('L', 12_345, 0)), 0.0 },
        { "one draw at the expected damage", Battles(('D', 48_317, 1)), 1068.2670558780246 },
        { "a mixed evening", Battles(('W', 101_234, 2), ('L', 33_333, 0), ('D', 58_000, 1), ('W', 7, 0), ('L', 150_000, 3)), 1675.616024425468 },
        { "everything below the floors", Battles(('L', 1_000, 0), ('L', 2_500, 0)), 0.0 },
        { "no battles", [], null },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_three_places_that_rate_battles_give_the_same_pinned_number(string name, PersonalBattle[] battles, double? pinned)
    {
        var expected = new Dictionary<long, ExpectedValues> { [ShipId] = Expected };

        var perShip = PersonalRating.Compute(battles.Select(b => (b.ShipId, b.Totals)), expected);
        var period = PeriodStats.Of(battles).Pr;
        var analytics = battles.Select(b => AnalyticsRecord.FromBattle(b, Meta).Pr).Aggregate(PrParts.None, (a, b) => a + b).Pr;
        var fromTotals = battles.Select(b => PrParts.From(b.Totals, Expected)).Aggregate(PrParts.None, (a, b) => a + b).Pr;

        Assert.True(pinned == perShip, $"{name}: PersonalRating.Compute gave {R(perShip)}, pinned {R(pinned)}");
        Assert.True(pinned == period, $"{name}: PeriodStats.Of gave {R(period)}, pinned {R(pinned)}");
        Assert.True(pinned == analytics, $"{name}: PrParts (recorded battles) gave {R(analytics)}, pinned {R(pinned)}");
        Assert.True(pinned == fromTotals, $"{name}: PrParts (ship totals) gave {R(fromTotals)}, pinned {R(pinned)}");
    }

    [Fact]
    public void Account_totals_of_several_ships_rate_the_same_per_ship_and_as_summed_parts()
    {
        var expected = new Dictionary<long, ExpectedValues>
        {
            [1] = new(48_317.25, 0.83, 51.37),
            [2] = new(31_004.5, 0.61, 49.02),
        };
        (long ShipId, StatTotals Totals)[] ships =
        [
            (1, new StatTotals(137, 81, 55, 1, 8_912_345, 190_000, 141, 60, 12)),
            (2, new StatTotals(43, 19, 24, 0, 1_204_321, 51_000, 22, 11, 0)),
            (3, new StatTotals(500, 400, 100, 0, 99_000_000, 900_000, 900, 400, 0)), // no expected values: left out
        ];

        var perShip = PersonalRating.Compute(ships, expected);
        var parts = ships.Select(s => PrParts.From(s.Totals, expected.GetValueOrDefault(s.ShipId))).Aggregate(PrParts.None, (a, b) => a + b);

        Assert.True(1569.1056791914514 == perShip, $"PersonalRating.Compute gave {R(perShip)}");
        Assert.True(perShip == parts.Pr, $"PrParts gave {R(parts.Pr)}, PersonalRating.Compute {R(perShip)}");
        Assert.Equal(180, parts.Battles);
    }

    [Fact]
    public void Without_expected_values_there_is_no_rating_anywhere()
    {
        var battles = new[] { Battle(0, 'W', 75_000, 1, withExpected: false) };

        Assert.Null(PersonalRating.Compute(battles.Select(b => (b.ShipId, b.Totals)), new Dictionary<long, ExpectedValues>()));
        Assert.Null(PeriodStats.Of(battles).Pr);
        Assert.Null(AnalyticsRecord.FromBattle(battles[0], Meta).Pr.Pr);
        Assert.Null(PrParts.From(battles[0].Totals, null).Pr);
    }
}
