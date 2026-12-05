using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// A vertical stack that never overflows: it shows its children from the top for as long as they fit in the height it
/// gets, and hides the rest whole, so a page that must not scroll drops its least important block (the last one)
/// in a short window or at a large text size. The first child is always shown. The panel sets the visibility of
/// its direct children itself: an element that is shown or hidden by a binding goes inside one, not directly in it.
/// </summary>
public sealed class FitStack : Panel
{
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
            child.Measure(row); // hidden children measure too (collapsed ones would not), so one can come back
            var fits = i == shown && (i == 0 || height + child.DesiredSize.Height <= availableSize.Height + 0.5);
            var visibility = fits ? Visibility.Visible : Visibility.Hidden;
            if (child.Visibility != visibility) child.Visibility = visibility;
            if (!fits) continue;
            shown++;
            height += child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }
        ShownCount = shown;
        return new Size(Math.Min(width, availableSize.Width), Math.Min(height, availableSize.Height));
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
            child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return finalSize;
    }
}
