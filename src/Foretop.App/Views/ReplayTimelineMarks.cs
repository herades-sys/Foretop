using System.Windows;
using System.Windows.Media;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

/// <summary>
/// The ships sunk, as marks along the replay's timeline: a tick in the colour of the side that sank the ship, a
/// diamond where your own ship sank one or was sunk. It lies over the slider's track (inset by half the thumb) and
/// takes no clicks, so the slider keeps every click and drag.
/// </summary>
public sealed class ReplayTimelineMarks : FrameworkElement
{
    public static readonly DependencyProperty MarksProperty = DependencyProperty.Register(nameof(Marks), typeof(IReadOnlyList<TimelineMark>),
        typeof(ReplayTimelineMarks), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<TimelineMark>? Marks
    {
        get => (IReadOnlyList<TimelineMark>?)GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    public ReplayTimelineMarks()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Marks is not { Count: > 0 } marks || ActualWidth <= 0) return;
        var ally = TryFindResource("Friendly") as Brush ?? Brushes.SeaGreen;
        var enemy = TryFindResource("Enemy") as Brush ?? Brushes.IndianRed;
        var dim = TryFindResource("TextDim") as Brush ?? Brushes.Gray;
        var h = ActualHeight;
        foreach (var m in marks)
        {
            var x = Math.Round(m.Fraction * ActualWidth) + 0.5;
            var brush = m.Level switch { "Ally" => ally, "Enemy" => enemy, _ => dim };
            if (m.Own)
            {
                const double r = 3.5;
                var c = new Point(x, h / 2);
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(c.X, c.Y - r), true, true);
                    ctx.LineTo(new Point(c.X + r, c.Y), true, false);
                    ctx.LineTo(new Point(c.X, c.Y + r), true, false);
                    ctx.LineTo(new Point(c.X - r, c.Y), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(brush, null, g);
            }
            else
            {
                dc.DrawRectangle(brush, null, new Rect(x - 1, h / 2 - 4, 2, 8));
            }
        }
    }
}
