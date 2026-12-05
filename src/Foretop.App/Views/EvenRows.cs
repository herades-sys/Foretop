using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// Rows of equal height that share the height the panel gets, for a page that must not scroll: where a row would get
/// less than <see cref="MinRowHeight"/>, the last row steps out whole and the others share its room. The first row
/// always stays. The panel sets the visibility of its direct children itself.
/// </summary>
public sealed class EvenRows : Panel
{
    public static readonly DependencyProperty MinRowHeightProperty =
        DependencyProperty.Register(nameof(MinRowHeight), typeof(double), typeof(EvenRows),
            new FrameworkPropertyMetadata(150.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty =
        DependencyProperty.Register(nameof(Gap), typeof(double), typeof(EvenRows),
            new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The least height of a row.</summary>
    public double MinRowHeight { get => (double)GetValue(MinRowHeightProperty); set => SetValue(MinRowHeightProperty, value); }

    /// <summary>The space between two rows.</summary>
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    /// <summary>How many rows are on screen, counted from the top.</summary>
    public int ShownCount { get; private set; }

    private double RowHeight(double height, int rows) => (height - Gap * (rows - 1)) / rows;

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        if (count == 0) return default;
        var open = double.IsInfinity(availableSize.Height); // inside something that scrolls: every row at its least height
        var shown = count;
        while (!open && shown > 1 && RowHeight(availableSize.Height, shown) + 0.5 < MinRowHeight) shown--;
        var row = open ? MinRowHeight : Math.Max(0, RowHeight(availableSize.Height, shown));
        double width = 0;
        for (var i = 0; i < count; i++)
        {
            var child = InternalChildren[i];
            var visibility = i < shown ? Visibility.Visible : Visibility.Hidden;
            if (child.Visibility != visibility) child.Visibility = visibility;
            child.Measure(new Size(availableSize.Width, row));
            if (i < shown) width = Math.Max(width, child.DesiredSize.Width);
        }
        ShownCount = shown;
        return new Size(double.IsInfinity(availableSize.Width) ? width : availableSize.Width,
            open ? shown * row + Gap * (shown - 1) : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (ShownCount == 0) return finalSize;
        var row = Math.Max(0, RowHeight(finalSize.Height, ShownCount));
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Arrange(i < ShownCount ? new Rect(0, i * (row + Gap), finalSize.Width, row) : new Rect(child.DesiredSize));
        }
        return finalSize;
    }
}
