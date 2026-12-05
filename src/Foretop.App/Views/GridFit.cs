using System.Windows;

namespace Foretop.App.Views;

/// <summary>
/// Tells how many tiles of a least width and a set height an element has room for, in whole rows, so a list of tiles
/// (figures of a selection, the facts of a battle) can hold just those and turn pages instead of scrolling or cutting a
/// tile in half. Set <c>GridFit.ItemWidth</c> and <c>GridFit.ItemHeight</c> on an element stretched to the room it gets,
/// bind <c>GridFit.Capacity</c> to the view model (<c>Mode=OneWayToSource</c>) and the columns of its UniformGrid to
/// <c>GridFit.Columns</c>. The line-by-line counterpart is <see cref="LineFit"/>.
/// </summary>
public static class GridFit
{
    public static readonly DependencyProperty CapacityProperty =
        DependencyProperty.RegisterAttached("Capacity", typeof(int), typeof(GridFit), new FrameworkPropertyMetadata(0));

    public static int GetCapacity(DependencyObject d) => (int)d.GetValue(CapacityProperty);
    public static void SetCapacity(DependencyObject d, int value) => d.SetValue(CapacityProperty, value);

    /// <summary>How many tiles stand side by side.</summary>
    public static readonly DependencyProperty ColumnsProperty =
        DependencyProperty.RegisterAttached("Columns", typeof(int), typeof(GridFit), new FrameworkPropertyMetadata(1));

    public static int GetColumns(DependencyObject d) => (int)d.GetValue(ColumnsProperty);
    public static void SetColumns(DependencyObject d, int value) => d.SetValue(ColumnsProperty, value);

    /// <summary>The least width of a tile; 0 switches the count off.</summary>
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.RegisterAttached("ItemWidth", typeof(double), typeof(GridFit), new PropertyMetadata(0.0, OnSizeSet));

    public static double GetItemWidth(DependencyObject d) => (double)d.GetValue(ItemWidthProperty);
    public static void SetItemWidth(DependencyObject d, double value) => d.SetValue(ItemWidthProperty, value);

    /// <summary>The height of a tile with the space under it.</summary>
    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.RegisterAttached("ItemHeight", typeof(double), typeof(GridFit), new PropertyMetadata(0.0, OnSizeSet));

    public static double GetItemHeight(DependencyObject d) => (double)d.GetValue(ItemHeightProperty);
    public static void SetItemHeight(DependencyObject d, double value) => d.SetValue(ItemHeightProperty, value);

    private static void OnSizeSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SizeChanged -= OnSizeChanged;
        element.Loaded -= OnLoaded;
        element.SizeChanged += OnSizeChanged;
        element.Loaded += OnLoaded;
        Update(element);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((FrameworkElement)sender);
    private static void OnLoaded(object sender, RoutedEventArgs e) => Update((FrameworkElement)sender);

    private static void Update(FrameworkElement element)
    {
        if (element.ActualHeight <= 0 || element.ActualWidth <= 0) return;
        var (columns, rows) = Tiles(element.ActualWidth, element.ActualHeight, GetItemWidth(element), GetItemHeight(element));
        if (GetColumns(element) != columns) element.SetCurrentValue(ColumnsProperty, columns);
        if (GetCapacity(element) != columns * rows) element.SetCurrentValue(CapacityProperty, columns * rows);
    }

    /// <summary>The columns and whole rows of tiles in this room; one of each at least, so a list is never empty for want of room.</summary>
    internal static (int Columns, int Rows) Tiles(double width, double height, double itemWidth, double itemHeight) =>
        (itemWidth > 0 ? Math.Max(1, (int)((width + 0.5) / itemWidth)) : 1, itemHeight > 0 ? Math.Max(1, (int)((height + 0.5) / itemHeight)) : 1);
}
