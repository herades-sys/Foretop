using System.Windows;

namespace Foretop.App.Views;

/// <summary>
/// Tells how many lines of a set height an element has room for, so a list of plain lines (not a table) can hold just
/// those and turn pages instead of scrolling or cutting a line in half. Set <c>LineFit.Height</c> on an element that is
/// stretched to the height it gets, and bind <c>LineFit.Capacity</c> to the view model (<c>Mode=OneWayToSource</c>).
/// The table's counterpart is <see cref="RowFit"/>.
/// </summary>
public static class LineFit
{
    public static readonly DependencyProperty CapacityProperty =
        DependencyProperty.RegisterAttached("Capacity", typeof(int), typeof(LineFit), new FrameworkPropertyMetadata(0));

    public static int GetCapacity(DependencyObject d) => (int)d.GetValue(CapacityProperty);
    public static void SetCapacity(DependencyObject d, int value) => d.SetValue(CapacityProperty, value);

    /// <summary>The height of one line; 0 switches the count off.</summary>
    public static readonly DependencyProperty HeightProperty =
        DependencyProperty.RegisterAttached("Height", typeof(double), typeof(LineFit), new PropertyMetadata(0.0, OnHeightChanged));

    public static double GetHeight(DependencyObject d) => (double)d.GetValue(HeightProperty);
    public static void SetHeight(DependencyObject d, double value) => d.SetValue(HeightProperty, value);

    private static void OnHeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SizeChanged -= OnSizeChanged;
        element.Loaded -= OnLoaded;
        if (e.NewValue is not (double and > 0)) return;
        element.SizeChanged += OnSizeChanged;
        element.Loaded += OnLoaded;
        Update(element);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((FrameworkElement)sender);
    private static void OnLoaded(object sender, RoutedEventArgs e) => Update((FrameworkElement)sender);

    private static void Update(FrameworkElement element)
    {
        if (element.ActualHeight <= 0) return;
        var lines = Lines(element.ActualHeight, GetHeight(element));
        if (GetCapacity(element) != lines) element.SetCurrentValue(CapacityProperty, lines);
    }

    /// <summary>The whole lines in this height; one at least, so a list is never empty for want of room.</summary>
    internal static int Lines(double height, double lineHeight) => lineHeight > 0 ? Math.Max(1, (int)((height + 0.5) / lineHeight)) : 1;
}
