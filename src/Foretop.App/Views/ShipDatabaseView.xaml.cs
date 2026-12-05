using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ShipDatabaseView : UserControl
{
    private readonly SortHeaders _headers;
    private ShipIntelligenceViewModel? _followed;

    public ShipDatabaseView()
    {
        InitializeComponent();
        _headers = new SortHeaders(Grid);
        DataContextChanged += (_, _) => Follow(Vm);
        Loaded += (_, _) => Follow(Vm);
        Unloaded += (_, _) => Follow(null);
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private ShipIntelligenceViewModel? Vm => DataContext as ShipIntelligenceViewModel;

    /// <summary>The view model sorts the list also without a click here (the filters were cleared).</summary>
    private void Follow(ShipIntelligenceViewModel? vm)
    {
        if (!ReferenceEquals(_followed, vm))
        {
            if (_followed is not null) _followed.SortChanged -= MarkSortedColumn;
            _followed = vm;
            if (vm is not null) vm.SortChanged += MarkSortedColumn;
        }
        MarkSortedColumn();
    }

    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.SortKey, vm.SortDescending) : ("Tier", true);
        _headers.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every ship listed, not only the page in view.</summary>
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Column.SortMemberPath)) Vm?.SortBy(e.Column.SortMemberPath);
    }

    /// <summary>A double-click (or Enter) on a row opens the ship.</summary>
    private void OnRowOpen(object sender, MouseButtonEventArgs e)
    {
        // The tick in a row is a control of its own: a quick second click on it is not "open".
        for (var d = e.OriginalSource as DependencyObject; d is not null and not DataGridRow;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is CheckBox) return;
        if (Grid.SelectedItem is ShipRow row) Vm?.OpenRowCommand.Execute(row);
    }

    /// <summary>Page Up and Page Down turn the pages of the ship list.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is { } vm && Grid.IsVisible && PageTurn.OnKey(e, Grid, vm.Pages.NextCommand, vm.Pages.PreviousCommand)) e.Handled = true;
    }
}
