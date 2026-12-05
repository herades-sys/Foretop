using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        foreach (var column in Grid.Columns) _headers[column] = column.Header as string ?? "";
        DataContextChanged += (_, _) => MarkSortedColumn();
        MarkSortedColumn();
    }

    /// <summary>The columns' own header texts; the sorted one carries an arrow behind it.</summary>
    private readonly Dictionary<DataGridColumn, string> _headers = [];

    /// <summary>
    /// Shows which column the list is sorted by and which way, as an arrow in the header (the header style of the
    /// tables draws no sort mark of its own).
    /// </summary>
    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.SortKey, vm.SortDescending) : ("When", true);
        foreach (var (column, header) in _headers)
        {
            var sorted = column.SortMemberPath == key;
            column.SortDirection = !sorted ? null : descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            column.Header = !sorted ? header : header + (descending ? " ↓" : " ↑");
        }
    }

    private HistoryViewModel? Vm => DataContext as HistoryViewModel;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Vm?.SetSelection(Grid.SelectedItems.OfType<HistoryRow>().ToList());

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is HistoryRow row) Vm?.OpenCommand.Execute(row);
    }

    /// <summary>
    /// A click on a column header sorts the whole history, not only the page in view: the view model sorts and shows
    /// the first page, and the header gets its arrow.
    /// </summary>
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.SortBy(e.Column.SortMemberPath);
        MarkSortedColumn();
    }

    /// <summary>Page Up and Page Down turn the pages; Delete asks to delete the selected battle; Esc closes the comparison.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || Keyboard.Modifiers != ModifierKeys.None) return;
        // A text box and an open list keep their own keys.
        if (e.OriginalSource is TextBoxBase or ComboBox or ComboBoxItem) return;
        switch (e.Key)
        {
            case Key.PageDown when vm.NextPageCommand.CanExecute(null):
                Turn(vm.NextPageCommand);
                break;
            case Key.PageUp when vm.PreviousPageCommand.CanExecute(null):
                Turn(vm.PreviousPageCommand);
                break;
            case Key.Delete when Grid.IsKeyboardFocusWithin && Grid.SelectedItems.Count == 1 && Grid.SelectedItem is HistoryRow row:
                vm.DeleteCommand.Execute(row);
                break;
            case Key.Escape when vm.ShowCompare:
                vm.CloseCompareCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Turns the page from the keyboard. Where the list had the keyboard focus, the first battle of the new page gets
    /// it, so the arrow keys and Enter go on from there (the rows that had it are gone).
    /// </summary>
    private void Turn(ICommand command)
    {
        var inList = Grid.IsKeyboardFocusWithin;
        command.Execute(null);
        if (!inList) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (Grid.Items.Count == 0) return;
            Grid.SelectedIndex = 0;
            if (Grid.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow row)
                row.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        });
    }

    // ------------------------------------------------------------------ the menu of a battle

    private static HistoryRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as HistoryRow;

    /// <summary>The two entries for comparing say what they will do: mark this battle, or compare it with the marked one.</summary>
    private void OnRowMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || Vm is not { } vm) return;
        var row = menu.DataContext as HistoryRow;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is "compare")
            {
                var offered = vm.CompareWith is { } marked && !ReferenceEquals(marked, row);
                item.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
                item.Header = vm.CompareWithText;
            }
            else if (item.Tag is "mark")
            {
                item.Header = vm.CompareWith is null ? "Compare with another battle" : "Compare this battle instead";
                item.Visibility = ReferenceEquals(vm.CompareWith, row) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute(RowOf(sender));
    private void OnMenuExport(object sender, RoutedEventArgs e) => Vm?.ExportBattleCommand.Execute(RowOf(sender));
    private void OnMenuMark(object sender, RoutedEventArgs e) => Vm?.MarkForCompareCommand.Execute(RowOf(sender));
    private void OnMenuCompare(object sender, RoutedEventArgs e) => Vm?.CompareToCommand.Execute(RowOf(sender));
    private void OnMenuDelete(object sender, RoutedEventArgs e) => Vm?.DeleteCommand.Execute(RowOf(sender));
}
