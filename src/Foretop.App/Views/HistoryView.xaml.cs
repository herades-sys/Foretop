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
        _headers = new SortHeaders(Grid);
        DataContextChanged += (_, _) => MarkSortedColumn();
        MarkSortedColumn();
    }

    private readonly SortHeaders _headers;

    /// <summary>Shows which column the list is sorted by and which way, as an arrow in its header.</summary>
    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.SortKey, vm.SortDescending) : ("When", true);
        _headers.Mark(key, descending);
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
            case Key.PageDown when vm.Pages.NextCommand.CanExecute(null):
                PageTurn.Turn(Grid, vm.Pages.NextCommand);
                break;
            case Key.PageUp when vm.Pages.PreviousCommand.CanExecute(null):
                PageTurn.Turn(Grid, vm.Pages.PreviousCommand);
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
