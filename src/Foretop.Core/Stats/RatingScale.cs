namespace Foretop.Core.Stats;

/// <summary>The six steps a win rate, a Personal Rating or damage against the expected value is coloured in.</summary>
public enum RatingStep
{
    Weak,
    BelowAverage,
    Average,
    Strong,
    VeryStrong,
    Exceptional,
}

/// <summary>What a value on the six-step scale measures.</summary>
public enum RatingMetric
{
    /// <summary>Win rate in percent.</summary>
    WinRate,

    /// <summary>Personal Rating (wows-numbers formula).</summary>
    PersonalRating,

    /// <summary>Average damage ÷ the damage expected in the same ships; 1.0 is average.</summary>
    DamageRatio,
}

/// <summary>
/// One scale for every page: the value at which each step above "weak" begins. Win rate and Personal Rating follow the
/// design's colour key; the damage ratio has no step of its own there and is spread around 1.0 the same way.
/// </summary>
public static class RatingScale
{
    /// <summary>A value over fewer battles than this says too little to be coloured.</summary>
    public const int MinBattles = 10;

    private static readonly double[] WinRate = [46, 49, 52, 56, 60];
    private static readonly double[] Pr = [750, 1100, 1350, 1750, 2100];
    private static readonly double[] Ratio = [0.7, 0.9, 1.1, 1.3, 1.5];

    /// <summary>Where "below average", "average", "strong", "very strong" and "exceptional" begin.</summary>
    public static IReadOnlyList<double> Thresholds(RatingMetric metric) => metric switch
    {
        RatingMetric.WinRate => WinRate,
        RatingMetric.PersonalRating => Pr,
        _ => Ratio,
    };

    /// <summary>The step of a value; none without a value.</summary>
    public static RatingStep? Step(double? value, RatingMetric metric)
    {
        if (value is not double v || double.IsNaN(v)) return null;
        var steps = Thresholds(metric);
        var step = 0;
        while (step < steps.Count && v >= steps[step]) step++;
        return (RatingStep)step;
    }

    /// <summary>The step of a value over this many battles; none below <see cref="MinBattles"/>.</summary>
    public static RatingStep? Step(double? value, int? battles, RatingMetric metric) =>
        battles >= MinBattles ? Step(value, metric) : null;

    public static string Label(RatingStep step) => step switch
    {
        RatingStep.Weak => "Weak",
        RatingStep.BelowAverage => "Below average",
        RatingStep.Average => "Average",
        RatingStep.Strong => "Strong",
        RatingStep.VeryStrong => "Very strong",
        _ => "Exceptional",
    };
}
