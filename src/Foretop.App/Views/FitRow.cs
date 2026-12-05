using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// One row of blocks that share the width (each by its <see cref="WeightProperty"/>) and never squeeze below
/// <see cref="MinItemWidth"/>: where the row is too narrow for all of them, blocks step out whole, the one with the
/// highest <see cref="StepOutProperty"/> first. A block with step-out 0 always stays. The horizontal twin of
/// <see cref="FitStack"/>: a strip of status tiles or a small table of figures drops its least important column in a
/// narrow window or at a large text size. The panel sets the visibility of its direct children itself.
/// </summary>
public sealed class FitRow : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(FitRow),
            new FrameworkPropertyMetadata(150.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The least width of a block of weight 1.</summary>
    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    /// <summary>When a block steps out: the highest goes first; 0 (the default) never does.</summary>
    public static readonly DependencyProperty StepOutProperty =
        DependencyProperty.RegisterAttached("StepOut", typeof(int), typeof(FitRow),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static int GetStepOut(DependencyObject d) => (int)d.GetValue(StepOutProperty);
    public static void SetStepOut(DependencyObject d, int value) => d.SetValue(StepOutProperty, value);

    /// <summary>A block's share of the width, and of the least width, against the others (default 1).</summary>
    public static readonly DependencyProperty WeightProperty =
        DependencyProperty.RegisterAttached("Weight", typeof(double), typeof(FitRow),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static double GetWeight(DependencyObject d) => (double)d.GetValue(WeightProperty);
    public static void SetWeight(DependencyObject d, double value) => d.SetValue(WeightProperty, value);

    private static readonly DependencyPropertyKey AllShownKey =
        DependencyProperty.RegisterReadOnly(nameof(AllShown), typeof(bool), typeof(FitRow), new PropertyMetadata(true));

    public static readonly DependencyProperty AllShownProperty = AllShownKey.DependencyProperty;

    /// <summary>
    /// No block has stepped out. A choice of which part to keep on screen binds its visibility to this, so it is
    /// offered only in a window too narrow for all the parts.
    /// </summary>
    public bool AllShown => (bool)GetValue(AllShownProperty);

    private readonly List<UIElement> _shown = [];

    /// <summary>How many blocks are on screen.</summary>
    public int ShownCount => _shown.Count;

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown.Clear();
        foreach (UIElement child in InternalChildren) _shown.Add(child);

        // Too narrow for all: the block with the highest step-out leaves, then the next, until the rest has room.
        if (!double.IsInfinity(availableSize.Width))
        {
            while (_shown.Count > 1 && _shown.Sum(GetWeight) * MinItemWidth > availableSize.Width + 0.5)
            {
                var leaving = _shown.Where(c => GetStepOut(c) > 0).OrderByDescending(GetStepOut).FirstOrDefault();
                if (leaving is null) break; // what is left always stays, squeezed
                _shown.Remove(leaving);
            }
        }

        var all = _shown.Count == InternalChildren.Count;
        if (AllShown != all) SetValue(AllShownKey, all);

        var weights = _shown.Sum(GetWeight);
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            var shown = _shown.Contains(child);
            var visibility = shown ? Visibility.Visible : Visibility.Hidden;
            if (child.Visibility != visibility) child.Visibility = visibility;
            var share = double.IsInfinity(availableSize.Width) || !shown
                ? GetWeight(child) * MinItemWidth
                : availableSize.Width * GetWeight(child) / weights;
            child.Measure(new Size(share, availableSize.Height)); // hidden blocks measure too, so one can come back
            if (!shown) continue;
            width += share;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var weights = _shown.Sum(GetWeight);
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (!_shown.Contains(child))
            {
                child.Arrange(new Rect(child.DesiredSize));
                continue;
            }
            var share = finalSize.Width * GetWeight(child) / weights;
            child.Arrange(new Rect(x, 0, share, finalSize.Height));
            x += share;
        }
        return finalSize;
    }
}
