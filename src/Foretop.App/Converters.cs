using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Foretop.Core.Clans;
using Foretop.Core.Stats;

namespace Foretop.App;

/// <summary>
/// Colours a value in the six steps of <see cref="RatingScale"/>: red, orange, yellow, green, teal, purple.
/// Parameter picks the metric: "wr" win rate in percent, "pr" Personal Rating, "ratio" damage ÷ expected damage.
/// </summary>
public sealed class RatingBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double v || double.IsNaN(v)) return Res("TextDim");
        RatingMetric? metric = (parameter as string) switch
        {
            "wr" => RatingMetric.WinRate,
            "pr" => RatingMetric.PersonalRating,
            "ratio" => RatingMetric.DamageRatio,
            _ => null,
        };
        // A value without a known metric keeps the middle colour, as before the six steps.
        return Res(Key(metric is { } m ? RatingScale.Step(v, m) ?? RatingStep.Average : RatingStep.Average));
    }

    /// <summary>The palette key of a step.</summary>
    public static string Key(RatingStep step) => step switch
    {
        RatingStep.Weak => "RateRed",
        RatingStep.BelowAverage => "RateOrange",
        RatingStep.Average => "RateYellow",
        RatingStep.Strong => "RateGreen",
        RatingStep.VeryStrong => "RateTeal",
        _ => "RatePurple",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;

    /// <summary>
    /// The theme colour with this key. View models keep these brushes in stat cards and chart bars, which outlive a
    /// theme switch, so a brush handed out here is not the palette's own (frozen) one but a copy that
    /// <see cref="ThemeChanged"/> recolours: everything already built shows the new theme without being built again.
    /// </summary>
    internal static Brush Res(string key)
    {
        var app = Application.Current;
        var now = (Brush)app.Resources[key];
        // A brush that can change belongs to the thread that made it: off the UI thread, the palette's frozen one.
        if (now is not SolidColorBrush solid || !app.Dispatcher.CheckAccess()) return now;
        if (!Live.TryGetValue(key, out var live)) Live[key] = live = new SolidColorBrush(solid.Color);
        return live;
    }

    private static readonly Dictionary<string, SolidColorBrush> Live = [];

    /// <summary>Called on the UI thread after another palette was applied.</summary>
    internal static void ThemeChanged()
    {
        foreach (var (key, brush) in Live)
            if (Application.Current.Resources[key] is SolidColorBrush now) brush.Color = now.Color;
    }

    /// <summary>Same thresholds as the converter, for view models that build chart data.</summary>
    public static Brush For(double? value, string metric) =>
        (Brush)new RatingBrushConverter().Convert(value, typeof(Brush), metric, CultureInfo.InvariantCulture);

    public static Brush ForClass(ShipClass c) =>
        (Brush)new ShipClassBrushConverter().Convert(c, typeof(Brush), null, CultureInfo.InvariantCulture);
}

/// <summary>Status level ("Ok", "Warning", "Problem", anything else) to the status colours.</summary>
public sealed class LevelBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "Ok" => RatingBrushConverter.Res("StatusGreen"),
        "Warning" => RatingBrushConverter.Res("StatusAmber"),
        "Problem" => RatingBrushConverter.Res("StatusRed"),
        _ => RatingBrushConverter.Res("TextFaint"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ShipClassBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ShipClass.Destroyer => RatingBrushConverter.Res("ClassDD"),
        ShipClass.Cruiser => RatingBrushConverter.Res("ClassCA"),
        ShipClass.Battleship => RatingBrushConverter.Res("ClassBB"),
        ShipClass.AirCarrier => RatingBrushConverter.Res("ClassCV"),
        ShipClass.Submarine => RatingBrushConverter.Res("ClassSS"),
        _ => RatingBrushConverter.Res("TextDim"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A clan's league in Clan Battles to the colour of its tag, as in the game; without a league the dim text colour.</summary>
public sealed class ClanLeagueBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ClanLeague.Hurricane => RatingBrushConverter.Res("LeagueHurricane"),
        ClanLeague.Typhoon => RatingBrushConverter.Res("LeagueTyphoon"),
        ClanLeague.Storm => RatingBrushConverter.Res("LeagueStorm"),
        ClanLeague.Gale => RatingBrushConverter.Res("LeagueGale"),
        ClanLeague.Squall => RatingBrushConverter.Res("LeagueSquall"),
        _ => RatingBrushConverter.Res("TextDim"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is not null && value is not "") ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
