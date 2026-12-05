using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// Shows its first child where that has room at its full width, and its second child (a shorter form of the same
/// thing) where it has not. A toolbar can so keep every control in view in a wide window and fold them into one menu
/// button in a narrow one, at any font and text size, without fixed widths. The child not shown is hidden, so it takes
/// no clicks and no keyboard focus. With one child, that child is shown where it fits and nothing where it does not.
/// </summary>
public sealed class FitOrFallback : Panel
{
    /// <summary>The child on screen: 0 the full form, 1 the fallback, -1 before the first layout.</summary>
    public int Shown { get; private set; } = -1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count == 0) return default;
        var full = InternalChildren[0];
        // Hidden children still measure (collapsed ones would not), so the full form's width is known while it is not shown.
        full.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var index = full.DesiredSize.Width <= availableSize.Width + 0.5 ? 0 : 1;
        Show(index);
        if (index >= InternalChildren.Count) return default;
        var shown = InternalChildren[index];
        if (index == 1) shown.Measure(availableSize);
        return new Size(Math.Min(shown.DesiredSize.Width, availableSize.Width), shown.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Arrange(i == Shown ? new Rect(finalSize) : new Rect(child.DesiredSize));
        }
        return finalSize;
    }

    private void Show(int index)
    {
        Shown = index;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var visibility = i == index ? Visibility.Visible : Visibility.Hidden;
            if (InternalChildren[i].Visibility != visibility) InternalChildren[i].Visibility = visibility;
        }
    }
}
