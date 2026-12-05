using Foretop.Core.Stats;

namespace Foretop.Tests;

/// <summary>Win rate, Personal Rating and damage against the expected value share one six-step scale.</summary>
public class RatingScaleTests
{
    [Theory]
    [InlineData(45.9, RatingStep.Weak)]
    [InlineData(46.0, RatingStep.BelowAverage)]
    [InlineData(48.9, RatingStep.BelowAverage)]
    [InlineData(49.0, RatingStep.Average)]
    [InlineData(51.9, RatingStep.Average)]
    [InlineData(52.0, RatingStep.Strong)]
    [InlineData(55.9, RatingStep.Strong)]
    [InlineData(56.0, RatingStep.VeryStrong)]
    [InlineData(59.9, RatingStep.VeryStrong)]
    [InlineData(60.0, RatingStep.Exceptional)]
    [InlineData(100.0, RatingStep.Exceptional)]
    [InlineData(0.0, RatingStep.Weak)]
    public void Win_rate_steps_begin_at_46_49_52_56_and_60_percent(double winRate, RatingStep expected) =>
        Assert.Equal(expected, RatingScale.Step(winRate, RatingMetric.WinRate));

    [Theory]
    [InlineData(749, RatingStep.Weak)]
    [InlineData(750, RatingStep.BelowAverage)]
    [InlineData(1099, RatingStep.BelowAverage)]
    [InlineData(1100, RatingStep.Average)]
    [InlineData(1349, RatingStep.Average)]
    [InlineData(1350, RatingStep.Strong)]
    [InlineData(1749, RatingStep.Strong)]
    [InlineData(1750, RatingStep.VeryStrong)]
    [InlineData(2099, RatingStep.VeryStrong)]
    [InlineData(2100, RatingStep.Exceptional)]
    public void Personal_rating_steps_begin_at_750_1100_1350_1750_and_2100(double pr, RatingStep expected) =>
        Assert.Equal(expected, RatingScale.Step(pr, RatingMetric.PersonalRating));

    [Theory]
    [InlineData(0.69, RatingStep.Weak)]
    [InlineData(0.7, RatingStep.BelowAverage)]
    [InlineData(0.9, RatingStep.Average)]
    [InlineData(1.0, RatingStep.Average)]
    [InlineData(1.1, RatingStep.Strong)]
    [InlineData(1.3, RatingStep.VeryStrong)]
    [InlineData(1.5, RatingStep.Exceptional)]
    public void Damage_against_the_expected_value_is_average_around_one(double ratio, RatingStep expected) =>
        Assert.Equal(expected, RatingScale.Step(ratio, RatingMetric.DamageRatio));

    [Fact]
    public void Nothing_is_rated_without_a_value()
    {
        Assert.Null(RatingScale.Step(null, RatingMetric.WinRate));
        Assert.Null(RatingScale.Step(double.NaN, RatingMetric.PersonalRating));
    }

    [Fact]
    public void A_value_over_fewer_than_ten_battles_is_not_rated()
    {
        Assert.Null(RatingScale.Step(70, 9, RatingMetric.WinRate));
        Assert.Null(RatingScale.Step(70, null, RatingMetric.WinRate));
        Assert.Equal(RatingStep.Exceptional, RatingScale.Step(70, 10, RatingMetric.WinRate));
    }

    [Fact]
    public void Every_metric_has_five_rising_thresholds_and_every_step_a_name()
    {
        foreach (var metric in Enum.GetValues<RatingMetric>())
        {
            var t = RatingScale.Thresholds(metric);
            Assert.Equal(5, t.Count);
            Assert.Equal(t.OrderBy(x => x), t);
            Assert.Equal(5, t.Distinct().Count());
        }
        Assert.Equal(6, Enum.GetValues<RatingStep>().Select(RatingScale.Label).Distinct().Count());
    }
}
