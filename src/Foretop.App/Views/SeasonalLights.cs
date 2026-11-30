using System.Windows;
using System.Windows.Media;

namespace Foretop.App.Views;

/// <summary>
/// A thin row of small static lights (cyan, green, red) for seasonal themes, drawn under the top bar. Static by design:
/// drawn once per layout pass like any element, no timer, animation or render loop. Shown only when the theme sets
/// <c>SeasonalDecor</c> (see MainWindow).
/// </summary>
public sealed class SeasonalLights : FrameworkElement
{
    private const double Spacing = 26;
    private const double Radius = 1.6;
    private const double Halo = 3.6;

    public SeasonalLights()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    protected override Size MeasureOverride(Size available) => new(0, Halo * 2);

    protected override void OnRender(DrawingContext dc)
    {
        var colours = new[] { Find("Accent"), Find("ChristmasGreen"), Find("ChristmasRed") };
        var halos = colours.Select(b => Faint(b, 0.18)).ToArray();
        var y = ActualHeight / 2;
        var i = 0;
        for (var x = Spacing / 2; x < ActualWidth; x += Spacing, i++)
        {
            var c = i % colours.Length;
            var p = new Point(x, y);
            dc.DrawEllipse(halos[c], null, p, Halo, Halo);
            dc.DrawEllipse(colours[c], null, p, Radius, Radius);
        }
    }

    private Brush Find(string key) => TryFindResource(key) as Brush ?? TryFindResource("Accent") as Brush ?? Brushes.Gray;

    private static Brush Faint(Brush b, double opacity)
    {
        var f = b.CloneCurrentValue();
        f.Opacity = opacity;
        f.Freeze();
        return f;
    }
}
