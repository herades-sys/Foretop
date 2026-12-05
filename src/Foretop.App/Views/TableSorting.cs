using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

/// <summary>
/// Ties a paged DataGrid to its <see cref="ISortedTable"/>: <c>views:TableSorting.Table="{Binding Table}"</c>. A click on a
/// column header sorts the whole list in the view model (not the page in view), the sorted column carries its arrow, and
/// <see cref="PageKey"/> turns the pages with Page Up and Page Down.
/// </summary>
public static class TableSorting
{
    public static readonly DependencyProperty TableProperty =
        DependencyProperty.RegisterAttached("Table", typeof(ISortedTable), typeof(TableSorting), new PropertyMetadata(null, OnTableChanged));

    public static ISortedTable? GetTable(DependencyObject d) => (ISortedTable?)d.GetValue(TableProperty);
    public static void SetTable(DependencyObject d, ISortedTable? value) => d.SetValue(TableProperty, value);

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(TableSorting), new PropertyMetadata(null));

    /// <summary>The headers of one grid and its handler of the table's sort changes.</summary>
    private sealed class State(DataGrid grid)
    {
        public SortHeaders? Headers;
        public readonly Action Changed = () => Mark(grid);
    }

    private static void OnTableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        if (grid.GetValue(StateProperty) is not State state)
        {
            state = new State(grid);
            grid.SetValue(StateProperty, state);
            grid.Sorting += OnSorting;
            grid.Loaded += (_, _) => Mark(grid);
        }
        if (e.OldValue is ISortedTable old) old.SortChanged -= state.Changed;
        if (e.NewValue is ISortedTable table) table.SortChanged += state.Changed;
        Mark(grid);
    }

    private static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (sender is DataGrid grid && GetTable(grid) is { } table && !string.IsNullOrEmpty(e.Column.SortMemberPath)) table.SortBy(e.Column.SortMemberPath);
    }

    private static void Mark(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is not State state || grid.Columns.Count == 0) return;
        state.Headers ??= new SortHeaders(grid); // takes the headers' own texts: made before the first arrow is drawn
        var table = GetTable(grid);
        // Unsorted: a key no column has (an empty one would mark the columns that do not sort).
        state.Headers.Mark(table?.SortKey is { Length: > 0 } key ? key : "\0", table?.SortDescending ?? false);
    }

    /// <summary>Page Down and Page Up for a paged table; true when the key turned a page.</summary>
    public static bool PageKey(KeyEventArgs e, DataGrid grid) =>
        GetTable(grid) is { } table && PageTurn.OnKey(e, grid, table.NextCommand, table.PreviousCommand);
}
