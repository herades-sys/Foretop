using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Foretop.App.Views;

/// <summary>
/// Shows which column a paged table is sorted by and which way, as an arrow in the header: the view model sorts the
/// whole list (not the page in view), and the header style of the tables draws no sort mark of its own.
/// </summary>
public sealed class SortHeaders
{
    /// <summary>The columns' own header texts; the sorted one carries an arrow behind it.</summary>
    private readonly Dictionary<DataGridColumn, string> _headers = [];

    public SortHeaders(DataGrid grid)
    {
        foreach (var column in grid.Columns) _headers[column] = column.Header as string ?? "";
    }

    /// <param name="key">The <c>SortMemberPath</c> of the sorted column; a key no column has leaves every header plain.</param>
    public void Mark(string key, bool descending)
    {
        foreach (var (column, header) in _headers)
        {
            var sorted = column.SortMemberPath == key;
            column.SortDirection = !sorted ? null : descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            column.Header = !sorted ? header : header + (descending ? " ↓" : " ↑");
        }
    }
}

/// <summary>Turning the pages of a paged table from the keyboard.</summary>
public static class PageTurn
{
    /// <summary>
    /// Turns the page. Where the table had the keyboard focus, the first row of the new page gets it, so the arrow
    /// keys and Enter go on from there (the rows that had it are gone).
    /// </summary>
    public static void Turn(DataGrid grid, ICommand command)
    {
        var inTable = grid.IsKeyboardFocusWithin;
        command.Execute(null);
        if (!inTable) return;
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (grid.Items.Count == 0) return;
            grid.SelectedIndex = 0;
            if (grid.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow row)
                row.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        });
    }

    /// <summary>
    /// Page Down and Page Up for the table of a page; true when the key turned a page. A text box and an open list
    /// keep their own keys.
    /// </summary>
    public static bool OnKey(KeyEventArgs e, DataGrid grid, ICommand next, ICommand previous)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return false;
        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase or ComboBox or ComboBoxItem) return false;
        var command = e.Key switch
        {
            Key.PageDown => next,
            Key.PageUp => previous,
            _ => null,
        };
        if (command is null || !command.CanExecute(null)) return false;
        Turn(grid, command);
        return true;
    }
}
