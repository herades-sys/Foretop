using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Foretop.App.Views;

/// <summary>
/// Tells how many whole rows a table has room for, so that its list can hold just those and the table never scrolls
/// or cuts a row in half (the pages do not scroll: a list shows as many rows as fit). Set <c>RowFit.Watch="True"</c>
/// on a DataGrid that is stretched to the height it gets, and bind <c>RowFit.Capacity</c> to the view model
/// (<c>Mode=OneWayToSource</c>), which fills the list with that many rows.
/// </summary>
public static class RowFit
{
    public static readonly DependencyProperty CapacityProperty =
        DependencyProperty.RegisterAttached("Capacity", typeof(int), typeof(RowFit), new FrameworkPropertyMetadata(0));

    public static int GetCapacity(DependencyObject d) => (int)d.GetValue(CapacityProperty);
    public static void SetCapacity(DependencyObject d, int value) => d.SetValue(CapacityProperty, value);

    public static readonly DependencyProperty WatchProperty =
        DependencyProperty.RegisterAttached("Watch", typeof(bool), typeof(RowFit), new PropertyMetadata(false, OnWatchChanged));

    public static bool GetWatch(DependencyObject d) => (bool)d.GetValue(WatchProperty);
    public static void SetWatch(DependencyObject d, bool value) => d.SetValue(WatchProperty, value);

    private static void OnWatchChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.SizeChanged -= OnSizeChanged;
        grid.Loaded -= OnLoaded;
        if (e.NewValue is not true) return;
        grid.SizeChanged += OnSizeChanged;
        grid.Loaded += OnLoaded;
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((DataGrid)sender);
    private static void OnLoaded(object sender, RoutedEventArgs e) => Update((DataGrid)sender);

    private static void Update(DataGrid grid)
    {
        if (grid.ActualHeight <= 0 || double.IsNaN(grid.RowHeight) || grid.RowHeight <= 0) return;
        var header = Find<DataGridColumnHeadersPresenter>(grid)?.ActualHeight ?? 0;
        var rows = Rows(grid.ActualHeight, header, grid.RowHeight);
        if (GetCapacity(grid) != rows) grid.SetCurrentValue(CapacityProperty, rows);
    }

    /// <summary>The whole rows in a table of this height; one at least, so a table is never empty for want of room.</summary>
    internal static int Rows(double height, double header, double rowHeight) =>
        Math.Max(1, (int)Math.Floor((height - header + 0.5) / rowHeight));

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
