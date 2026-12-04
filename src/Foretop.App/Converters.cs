using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Foretop.Core.Clans;
using Foretop.Core.Stats;

namespace Foretop.App;

/// <summary>
/// Colours a value. Parameter picks the metric:
///   wr    win rate %      red &lt; 47 ≤ yellow &lt; 53 ≤ green &lt; 60 ≤ purple
///   pr    Personal Rating red &lt; 1100 ≤ yellow &lt; 1550 ≤ green &lt; 2100 ≤ purple
///   ratio dmg ÷ expected  red &lt; 0.85 ≤ yellow &lt; 1.15 ≤ green &lt; 1.5 ≤ purple
/// </summary>
public sealed class RatingBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double v) return Res("TextDim");
        var (low, mid, high) = (parameter as string) switch
        {
            "wr" => (47.0, 53.0, 60.0),
            "pr" => (1100.0, 1550.0, 2100.0),
            "ratio" => (0.85, 1.15, 1.5),
            _ => (double.MinValue, double.MaxValue, double.MaxValue),
        };
        return v < low ? Res("RateRed") : v < mid ? Res("RateYellow") : v < high ? Res("RateGreen") : Res("RatePurple");
    }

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
