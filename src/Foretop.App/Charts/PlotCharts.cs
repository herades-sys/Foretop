using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Foretop.App.Charts;

/// <summary>A column of a <see cref="ColumnChart"/>; X is its place on the axis (a day number).</summary>
public sealed record ChartColumn(double X, double Value, Brush? Fill = null, string? Tip = null);

/// <summary>A dot of a <see cref="ScatterChart"/>.</summary>
public sealed record ChartDot(double X, double Y, Brush Fill, string? Tip = null);

/// <summary>
/// Base for the charts whose marks say what they are under the mouse: a chart notes the area of each mark while it
/// draws (<see cref="Marks"/>), and the mark under the mouse shows its text and is drawn highlighted
/// (<see cref="Hover"/>).
/// </summary>
public abstract class HoverChart : ChartBase
{
    public static readonly DependencyProperty EmptyTextProperty =
        DependencyProperty.Register(nameof(EmptyText), typeof(string), typeof(HoverChart),
            new FrameworkPropertyMetadata("Not enough data yet", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What the chart says while it has nothing to draw.</summary>
    public string EmptyText { get => (string)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    private readonly ToolTip _tip = new() { Placement = PlacementMode.Mouse };

    /// <summary>The marks as drawn: where each is, and its text.</summary>
    protected List<(Rect Area, string? Tip)> Marks { get; } = [];

    /// <summary>The index of the mark under the mouse; -1 for none.</summary>
    protected int Hover { get; private set; } = -1;

    protected HoverChart()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 0);
        ToolTipService.SetBetweenShowDelay(this, 0);
        ToolTipService.SetShowDuration(this, 60_000);
        _tip.Opened += (_, _) => { if (Hover < 0) _tip.IsOpen = false; };
    }

    /// <summary>New data: the hovered index belongs to the old marks.</summary>
    protected static void Reset(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (HoverChart)d;
        chart.Hover = -1;
        chart._tip.IsOpen = false;
        Redraw(d, e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        var found = -1;
        for (var i = 0; i < Marks.Count && found < 0; i++)
            if (Marks[i].Tip is not null && Marks[i].Area.Contains(at)) found = i;
        if (found == Hover) return;
        Hover = found;
        if (found >= 0) _tip.Content = Marks[found].Tip;
        _tip.IsOpen = found >= 0;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (Hover < 0) return;
        Hover = -1;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    /// <summary>Starts a drawing: the whole area takes the mouse, and the marks are noted afresh.</summary>
    protected void Begin(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        Marks.Clear();
    }

    /// <summary>No room for a plot between the margins (a card squeezed by a small window): nothing is drawn.</summary>
    protected bool TooSmall(double left, double right, double top, double bottom) =>
        ActualWidth < left + right + 24 || ActualHeight < top + bottom + 16;

    protected void DrawEmpty(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(EmptyText) || ActualHeight < 1) return;
        var t = Text(EmptyText, 12, Res("TextDim"));
        t.MaxTextWidth = Math.Max(10, ActualWidth - 8);
        t.MaxTextHeight = Math.Max(t.Height, ActualHeight);
        t.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(t, new Point(4, Math.Max(0, ActualHeight / 2 - t.Height / 2)));
    }

    /// <summary>The value axis: three lines with their values on the left.</summary>
    protected void DrawValueAxis(DrawingContext dc, double minY, double maxY, Func<double, double> y, double left, double right, string format)
    {
        var line = new Pen(Res("Border"), 1);
        for (var i = 0; i <= 2; i++)
        {
            var v = minY + (maxY - minY) * i / 2;
            dc.DrawLine(line, new Point(left, y(v)), new Point(ActualWidth - right, y(v)));
            var label = Text(v.ToString(format, CultureInfo.CurrentCulture), 10.5, Res("TextDim"));
            dc.DrawText(label, new Point(left - label.Width - 6, y(v) - label.Height / 2));
        }
    }

    /// <summary>A dashed line at a value, with what it is at its right end.</summary>
    protected void DrawReference(DrawingContext dc, double atY, double left, double right, string? label)
    {
        dc.DrawLine(new Pen(Res("TextDim"), 1) { DashStyle = DashStyles.Dash }, new Point(left, atY), new Point(ActualWidth - right, atY));
        if (string.IsNullOrEmpty(label)) return;
        var t = Text(label, 10.5, Res("TextDim"));
        var box = new Rect(ActualWidth - right - t.Width - 8, atY - t.Height - 3, t.Width + 8, t.Height + 2);
        if (box.Top < 0) box.Y = atY + 2;
        dc.DrawRoundedRectangle(Res("Panel"), null, box, 2, 2);
        dc.DrawText(t, new Point(box.X + 4, box.Y + 1));
    }
}

/// <summary>
/// Columns over an axis of days: one slot a day from <see cref="From"/> to <see cref="To"/>, so days without a column
/// stay empty and the picture keeps its scale in time.
/// </summary>
public sealed class ColumnChart : HoverChart
{
    public static readonly DependencyProperty ItemsProperty =
        DependencyProperty.Register(nameof(Items), typeof(IEnumerable), typeof(ColumnChart), new PropertyMetadata(null, Reset));

    public static readonly DependencyProperty FromProperty = Number(nameof(From), double.NaN);
    public static readonly DependencyProperty ToProperty = Number(nameof(To), double.NaN);
    public static readonly DependencyProperty FromLabelProperty = Render<string?>(nameof(FromLabel), null);
    public static readonly DependencyProperty ToLabelProperty = Render<string?>(nameof(ToLabel), null);
    public static readonly DependencyProperty FormatProperty = Render(nameof(Format), "0");
    public static readonly DependencyProperty ReferenceProperty = Render<double?>(nameof(Reference), null);
    public static readonly DependencyProperty ReferenceLabelProperty = Render<string?>(nameof(ReferenceLabel), null);
    public static readonly DependencyProperty FromZeroProperty = Render(nameof(FromZero), true);

    private static DependencyProperty Number(string name, double value) => Render(name, value);

    private static DependencyProperty Render<T>(string name, T value) =>
        DependencyProperty.Register(name, typeof(T), typeof(ColumnChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Items { get => (IEnumerable?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }

    /// <summary>The first and the last slot of the axis; NaN: those of the columns.</summary>
    public double From { get => (double)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => (double)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public string? FromLabel { get => (string?)GetValue(FromLabelProperty); set => SetValue(FromLabelProperty, value); }
    public string? ToLabel { get => (string?)GetValue(ToLabelProperty); set => SetValue(ToLabelProperty, value); }
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }
    public double? Reference { get => (double?)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public string? ReferenceLabel { get => (string?)GetValue(ReferenceLabelProperty); set => SetValue(ReferenceLabelProperty, value); }

    /// <summary>The value axis starts at zero (counts); otherwise a little below the smallest value (rates).</summary>
    public bool FromZero { get => (bool)GetValue(FromZeroProperty); set => SetValue(FromZeroProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        Begin(dc);
        var columns = Items?.OfType<ChartColumn>().ToList() ?? [];
        if (columns.Count == 0)
        {
            DrawEmpty(dc);
            return;
        }

        const double left = 46, bottom = 20, top = 8, right = 10;
        if (TooSmall(left, right, top, bottom)) return;
        double w = ActualWidth, h = ActualHeight;
        var minX = double.IsNaN(From) ? columns.Min(c => c.X) : Math.Min(From, columns.Min(c => c.X));
        var maxX = double.IsNaN(To) ? columns.Max(c => c.X) : Math.Max(To, columns.Max(c => c.X));
        var slot = Math.Max(1, w - left - right) / (maxX - minX + 1);
        var bar = Math.Clamp(slot * 0.7, 2, 16);

        double maxY = columns.Max(c => c.Value), minY = FromZero ? 0 : columns.Min(c => c.Value);
        if (Reference is double r) (minY, maxY) = (Math.Min(minY, r), Math.Max(maxY, r));
        var pad = Math.Max((maxY - minY) * 0.12, 1e-6);
        maxY += pad;
        if (!FromZero) minY = Math.Max(0, minY - pad);
        if (maxY - minY < 1e-9) maxY = minY + 1;
        double floor = h - bottom;
        double Y(double v) => top + (maxY - v) / (maxY - minY) * (floor - top);

        DrawValueAxis(dc, minY, maxY, Y, left, right, Format);

        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var x = left + (c.X - minX) * slot;
            var y = Math.Min(Y(c.Value), floor - 1.5);
            var whole = new Rect(x, top, slot, floor - top);
            if (i == Hover) dc.DrawRectangle(Res("Selected"), null, whole);
            dc.DrawRoundedRectangle(c.Fill ?? Res("Accent"), null, new Rect(x + (slot - bar) / 2, y, bar, floor - y), 1.5, 1.5);
            Marks.Add((whole, c.Tip));
        }

        if (Reference is double at) DrawReference(dc, Y(at), left, right, ReferenceLabel);

        if (FromLabel is not null) dc.DrawText(Text(FromLabel, 10.5, Res("TextDim")), new Point(left, floor + 4));
        if (ToLabel is not null)
        {
            var t = Text(ToLabel, 10.5, Res("TextDim"));
            dc.DrawText(t, new Point(w - right - t.Width, floor + 4));
        }
    }
}

/// <summary>Dots over two values (a ship's battles and its win rate); the x-axis may be logarithmic.</summary>
public sealed class ScatterChart : HoverChart
{
    public static readonly DependencyProperty ItemsProperty =
        DependencyProperty.Register(nameof(Items), typeof(IEnumerable), typeof(ScatterChart), new PropertyMetadata(null, Reset));

    public static readonly DependencyProperty LogXProperty = Render(nameof(LogX), false);
    public static readonly DependencyProperty FormatProperty = Render(nameof(Format), "0");
    public static readonly DependencyProperty XFormatProperty = Render(nameof(XFormat), "N0");
    public static readonly DependencyProperty XTitleProperty = Render<string?>(nameof(XTitle), null);
    public static readonly DependencyProperty ReferenceProperty = Render<double?>(nameof(Reference), null);
    public static readonly DependencyProperty ReferenceLabelProperty = Render<string?>(nameof(ReferenceLabel), null);

    private static DependencyProperty Render<T>(string name, T value) =>
        DependencyProperty.Register(name, typeof(T), typeof(ScatterChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Items { get => (IEnumerable?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public bool LogX { get => (bool)GetValue(LogXProperty); set => SetValue(LogXProperty, value); }
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }
    public string XFormat { get => (string)GetValue(XFormatProperty); set => SetValue(XFormatProperty, value); }
    public string? XTitle { get => (string?)GetValue(XTitleProperty); set => SetValue(XTitleProperty, value); }
    public double? Reference { get => (double?)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public string? ReferenceLabel { get => (string?)GetValue(ReferenceLabelProperty); set => SetValue(ReferenceLabelProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        Begin(dc);
        var dots = Items?.OfType<ChartDot>().ToList() ?? [];
        if (dots.Count == 0)
        {
            DrawEmpty(dc);
            return;
        }

        const double left = 46, bottom = 22, top = 10, right = 12;
        if (TooSmall(left, right, top, bottom)) return;
        double w = ActualWidth, h = ActualHeight;
        double Scale(double x) => LogX ? Math.Log10(Math.Max(1, x)) : x;
        double minX = dots.Min(d => d.X), maxX = dots.Max(d => d.X);
        double lowX = Scale(minX), highX = Scale(maxX);
        if (highX - lowX < 1e-9) (lowX, highX) = (lowX - 0.5, highX + 0.5);
        double minY = dots.Min(d => d.Y), maxY = dots.Max(d => d.Y);
        if (Reference is double r) (minY, maxY) = (Math.Min(minY, r), Math.Max(maxY, r));
        var pad = Math.Max((maxY - minY) * 0.1, 0.5);
        (minY, maxY) = (minY - pad, maxY + pad);
        double floor = h - bottom;
        double X(double x) => left + 6 + (Scale(x) - lowX) / (highX - lowX) * Math.Max(1, w - left - right - 12);
        double Y(double y) => top + (maxY - y) / (maxY - minY) * (floor - top);

        DrawValueAxis(dc, minY, maxY, Y, left, right, Format);
        if (Reference is double at) DrawReference(dc, Y(at), left, right, ReferenceLabel);

        for (var i = 0; i < dots.Count; i++)
        {
            var d = dots[i];
            var p = new Point(X(d.X), Y(d.Y));
            if (i == Hover) dc.DrawEllipse(Res("Panel"), new Pen(d.Fill, 2), p, 6, 6);
            else dc.DrawEllipse(d.Fill, null, p, 3.5, 3.5);
            Marks.Add((new Rect(p.X - 7, p.Y - 7, 14, 14), d.Tip));
        }

        var first = Text(minX.ToString(XFormat, CultureInfo.CurrentCulture), 10.5, Res("TextDim"));
        var last = Text(maxX.ToString(XFormat, CultureInfo.CurrentCulture), 10.5, Res("TextDim"));
        dc.DrawText(first, new Point(left, floor + 5));
        dc.DrawText(last, new Point(w - right - last.Width, floor + 5));
        if (XTitle is null) return;
        var title = Text(XTitle, 10.5, Res("TextDim"));
        var room = w - right - last.Width - (left + first.Width) - 16;
        if (title.Width <= room) dc.DrawText(title, new Point(left + first.Width + 8 + (room - title.Width) / 2, floor + 5));
    }
}
