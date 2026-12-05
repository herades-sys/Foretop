using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// A vertical stack that never overflows: it shows its children from the top for as long as they fit in the height it
/// gets, and hides the rest whole, so a page that must not scroll drops its least important block (the last one)
/// in a short window or at a large text size. The first child is always shown. The panel sets the visibility of
/// its direct children itself: an element that is shown or hidden by a binding goes inside one, not directly in it.
/// A child marked <see cref="FillProperty"/> takes all the height that is left (a list that shows as many rows as
/// fit); it is shown where at least its MinHeight is left, and nothing below it is.
/// </summary>
public sealed class FitStack : Panel
{
    /// <summary>The child takes the height the ones above it leave, where that is at least its MinHeight.</summary>
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.RegisterAttached("Fill", typeof(bool), typeof(FitStack),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetFill(DependencyObject d) => (bool)d.GetValue(FillProperty);
    public static void SetFill(DependencyObject d, bool value) => d.SetValue(FillProperty, value);

    /// <summary>How many children are on screen, counted from the top.</summary>
    public int ShownCount { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0, width = 0;
        var shown = 0;
        var row = new Size(availableSize.Width, double.PositiveInfinity);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (GetFill(child) && !double.IsInfinity(availableSize.Height))
            {
                var least = (child as FrameworkElement)?.MinHeight ?? 0;
                var rest = Math.Max(0, availableSize.Height - height);
                var room = i == shown && (i == 0 || rest + 0.5 >= least);
                Show(child, room);
                child.Measure(new Size(availableSize.Width, room ? rest : least));
                if (!room) continue;
                for (var j = i + 1; j < InternalChildren.Count; j++) // nothing below the child that fills the rest
                {
                    Show(InternalChildren[j], false);
                    InternalChildren[j].Measure(row);
                }
                ShownCount = i + 1;
                return new Size(Math.Min(Math.Max(width, child.DesiredSize.Width), availableSize.Width), availableSize.Height);
            }
            child.Measure(row); // hidden children measure too (collapsed ones would not), so one can come back
            var fits = i == shown && (i == 0 || height + child.DesiredSize.Height <= availableSize.Height + 0.5);
            Show(child, fits);
            if (!fits) continue;
            shown++;
            height += child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }
        ShownCount = shown;
        return new Size(Math.Min(width, availableSize.Width), Math.Min(height, availableSize.Height));
    }

    private static void Show(UIElement child, bool shown)
    {
        var visibility = shown ? Visibility.Visible : Visibility.Hidden;
        if (child.Visibility != visibility) child.Visibility = visibility;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (i >= ShownCount)
            {
                child.Arrange(new Rect(child.DesiredSize));
                continue;
            }
            var height = GetFill(child) && i == ShownCount - 1 ? Math.Max(0, finalSize.Height - y) : child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }
        return finalSize;
    }
}
