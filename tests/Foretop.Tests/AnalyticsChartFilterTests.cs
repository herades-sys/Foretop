using Foretop.Core.Personal;
using Foretop.Core.Stats;
using Xunit;

namespace Foretop.Tests;

/// <summary>A chart's own filter on top of the page's filter with "Last N battles".</summary>
public class AnalyticsChartFilterTests
{
    private static readonly ShipMeta Bb = new(1, "Bb Eight", 8, "Battleship", "usa");
    private static readonly ShipMeta Dd = new(2, "Dd Eight", 8, "Destroyer", "usa");
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly AnalyticsFilter Destroyers = new() { Classes = new HashSet<string> { "Destroyer" } };
    private static readonly AnalyticsFilter Battleships = new() { Classes = new HashSet<string> { "Battleship" } };

    // 30 battles, one an hour: the 10 oldest in a destroyer, the 20 newest in a battleship.
    private static readonly List<AnalyticsRecord> Thirty = Enumerable.Range(0, 30)
        .Select(n => new AnalyticsRecord(n < 10 ? Dd : Bb, new StatTotals(1, 1, 0, 0, 50_000, 1000, 1, 1, 0), Start.AddHours(n), "pvp", PrParts.None, null))
        .ToList();

    [Fact]
    public void A_chart_filter_picks_from_the_global_last_battles_and_not_from_older_ones()
    {
        var global = new AnalyticsFilter { LastBattles = 20 };
        Assert.All(global.Apply(Thirty), r => Assert.Equal(Bb, r.Ship)); // what the page itself shows: 20 battleship battles

        // Before, the chart showed the 10 older destroyer battles, none of which is among the last 20.
        Assert.Empty(global.Intersect(Destroyers).Apply(Thirty));
        Assert.Equal(20, global.Intersect(Battleships).Apply(Thirty).Count);

        // The last 25 hold the 5 newest destroyer battles: the chart shows those 5, not all 10.
        var five = (global with { LastBattles = 25 }).Intersect(Destroyers).Apply(Thirty);
        Assert.Equal(Enumerable.Range(5, 5).Reverse().Select(n => Start.AddHours(n)), five.Select(r => r.When!.Value));
    }

    [Fact]
    public void A_chart_filter_keeps_the_global_minimum_counted_over_the_global_last_battles()
    {
        // Last 25 = 20 battleship + 5 destroyer battles; with 10+ battles per ship the page leaves the destroyer out.
        var global = new AnalyticsFilter { LastBattles = 25, MinBattles = 10 };
        Assert.All(global.Apply(Thirty), r => Assert.Equal(Bb, r.Ship));

        Assert.Empty(global.Intersect(Destroyers).Apply(Thirty)); // before: all 10 destroyer battles, which reach the minimum
        Assert.Equal(20, global.Intersect(Battleships).Apply(Thirty).Count);
    }

    [Fact]
    public void Without_last_battles_a_chart_filter_narrows_as_before()
    {
        var global = new AnalyticsFilter { From = Start.AddHours(5) };
        Assert.Equal(5, global.Intersect(Destroyers).Apply(Thirty).Count);
        Assert.Equal(20, global.Intersect(Battleships).Apply(Thirty).Count);
        Assert.Equal(10, AnalyticsFilter.All.Intersect(Destroyers).Apply(Thirty).Count);
    }
}
