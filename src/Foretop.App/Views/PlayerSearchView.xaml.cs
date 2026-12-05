using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class PlayerSearchView : UserControl
{
    private readonly SortHeaders _headers;
    private PlayerSearchViewModel? _shown;

    public PlayerSearchView()
    {
        InitializeComponent();
        _headers = new SortHeaders(Grid);
        Loaded += (_, _) => QueryBox.Focus();
        DataContextChanged += (_, _) =>
        {
            Follow(Vm);
            MarkSortedColumn();
        };
        Loaded += (_, _) => Follow(Vm);
        Unloaded += (_, _) => Follow(null);
    }

    /// <summary>Listens to the view model on screen, and to no other (the view model outlives the view).</summary>
    private void Follow(PlayerSearchViewModel? vm)
    {
        if (ReferenceEquals(_shown, vm)) return;
        if (_shown is not null)
        {
            _shown.SortChanged -= MarkSortedColumn;
            _shown.FiguresChanged -= RefitColumns;
        }
        _shown = vm;
        if (vm is null) return;
        vm.SortChanged += MarkSortedColumn;
        vm.FiguresChanged += RefitColumns;
    }

    private void RefitColumns() => ColumnFit.Refit(Grid);

    private PlayerSearchViewModel? Vm => DataContext as PlayerSearchViewModel;

    /// <summary>Shows which column the table is sorted by, as an arrow in its header; none while it is in the order as found.</summary>
    private void MarkSortedColumn()
    {
        if (Vm is { } vm) _headers.Mark(vm.SortKey, vm.SortDescending);
    }

    private void OnQueryKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Vm is not { } vm) return;
        vm.SearchCommand.Execute(null);
        e.Handled = true;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is PlayerSearchRow row) Vm?.OpenCommand.Execute(row);
    }

    /// <summary>A click on a column header sorts every player listed, not only the page in view.</summary>
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.SortBy(e.Column.SortMemberPath);
        MarkSortedColumn();
    }

    /// <summary>Page Up and Page Down turn the pages of the table.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is { } vm && PageTurn.OnKey(e, Grid, vm.Pages.NextCommand, vm.Pages.PreviousCommand)) e.Handled = true;
    }

    // ------------------------------------------------------------------ the menu of a player

    private static PlayerSearchRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as PlayerSearchRow;

    /// <summary>The favourites entry says what it will do for this player.</summary>
    private void OnRowMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: PlayerSearchRow row } menu || Vm is not { } vm) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
            if (item.Tag is "favourite") item.Header = vm.IsFavourite(row) ? "Remove from favourites" : "Add to favourites";
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute(RowOf(sender));
    private void OnMenuFavourite(object sender, RoutedEventArgs e) => Vm?.ToggleFavouriteCommand.Execute(RowOf(sender));

    private void OnMenuCopy(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        try
        {
            Clipboard.SetText(row.Name);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program holds the clipboard right now: nothing is copied, and a second try works.
        }
    }
}
