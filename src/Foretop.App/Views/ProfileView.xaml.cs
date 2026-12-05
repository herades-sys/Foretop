using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ProfileView : UserControl
{
    private readonly SortHeaders _viewedHeaders;
    private readonly SortHeaders _shipHeaders;
    private readonly SortHeaders _encounterHeaders;
    private ProfileViewModel? _followed;

    public ProfileView()
    {
        InitializeComponent();
        _viewedHeaders = new SortHeaders(ViewedGrid);
        _shipHeaders = new SortHeaders(ShipsGrid);
        _encounterHeaders = new SortHeaders(EncountersGrid);
        DataContextChanged += (_, _) => Follow();
        Unloaded += (_, _) => Follow(null);
        Loaded += (_, _) => Follow();
        PreviewKeyDown += OnPreviewKeyDown;
        Follow();
    }

    private ProfileViewModel? Vm => DataContext as ProfileViewModel;

    private void Follow() => Follow(Vm);

    /// <summary>The view model sorts the ship table also without a click here (a new search order from a test or a switch).</summary>
    private void Follow(ProfileViewModel? vm)
    {
        if (!ReferenceEquals(_followed, vm))
        {
            if (_followed is not null) _followed.ShipSortChanged -= MarkShipColumn;
            _followed = vm;
            if (vm is not null) vm.ShipSortChanged += MarkShipColumn;
        }
        MarkSortedColumn();
        MarkShipColumn();
        MarkEncounterColumn();
    }

    private void MarkShipColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.ShipSortKey, vm.ShipSortDescending) : ("Battles", true);
        _shipHeaders.Mark(key, descending);
    }

    private void MarkEncounterColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.EncounterSortKey, vm.EncounterSortDescending) : ("When", true);
        _encounterHeaders.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every ship listed, not only the page in view.</summary>
    private void OnShipsSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Column.SortMemberPath)) Vm?.SortShipsBy(e.Column.SortMemberPath);
    }

    private void OnEncountersSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.SortEncountersBy(e.Column.SortMemberPath);
        MarkEncounterColumn();
    }

    /// <summary>A double-click (or Enter) on a ship opens it in Ship Intelligence.</summary>
    private void OnShipDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: ShipStatRow row }) Vm?.OpenShipCommand.Execute(row);
    }

    /// <summary>Page Up and Page Down turn the pages of the table of the tab on screen.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { HasPlayer: true } vm) return;
        var (grid, pages) = vm.Tab switch
        {
            ProfileTab.Ships => (ShipsGrid, (object)vm.ShipPages),
            ProfileTab.Battles => (EncountersGrid, vm.EncounterPages),
            _ => (null, null),
        };
        e.Handled = pages switch
        {
            PagedList<ShipStatRow> ships => PageTurn.OnKey(e, grid!, ships.NextCommand, ships.PreviousCommand),
            PagedList<EncounterRow> battles => PageTurn.OnKey(e, grid!, battles.NextCommand, battles.PreviousCommand),
            _ => false,
        };
    }

    /// <summary>The More button of a narrow window opens its menu on a click.</summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Shows which column the viewed profiles are sorted by, as an arrow in its header.</summary>
    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.Lists.SortKey, vm.Lists.SortDescending) : ("At", true);
        _viewedHeaders.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every viewed profile, not only the page in view.</summary>
    private void OnViewedSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.Lists.SortBy(e.Column.SortMemberPath);
        MarkSortedColumn();
    }

    /// <summary>A double-click (or Enter) on a favourite or a viewed player opens the profile.</summary>
    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The star in a row is a button of its own: a quick second click on it is not "open".
        if (e.OriginalSource is DependencyObject source && FindAncestor<System.Windows.Controls.Primitives.ToggleButton>(source) is not null) return;
        if (sender is DataGrid { SelectedItem: ListedPlayerRow row }) Vm?.Lists.OpenCommand.Execute(row);
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T found) return found;
        return null;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Vm?.SearchCommand.Execute(null);
        if (e.Key == Key.Escape && Vm is not null) Vm.ShowSuggestions = false;
    }

    private void OnEncounterDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: EncounterRow row }) Vm?.OpenEncounterCommand.Execute(row);
    }
}
