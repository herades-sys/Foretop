using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ShipStatisticsView : UserControl
{
    private readonly SortHeaders _headers;
    private ShipIntelligenceViewModel? _followed;

    public ShipStatisticsView()
    {
        InitializeComponent();
        _headers = new SortHeaders(Grid);
        DataContextChanged += (_, _) => Follow(Vm);
        Loaded += (_, _) => Follow(Vm);
        Unloaded += (_, _) => Follow(null);
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private ShipIntelligenceViewModel? Vm => DataContext as ShipIntelligenceViewModel;

    private void Follow(ShipIntelligenceViewModel? vm)
    {
        if (!ReferenceEquals(_followed, vm))
        {
            if (_followed is not null) _followed.OwnSortChanged -= MarkSortedColumn;
            _followed = vm;
            if (vm is not null) vm.OwnSortChanged += MarkSortedColumn;
        }
        MarkSortedColumn();
    }

    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.OwnSortKey, vm.OwnSortDescending) : ("Battles", true);
        _headers.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every ship of the account, not only the page in view.</summary>
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Column.SortMemberPath)) Vm?.SortOwnBy(e.Column.SortMemberPath);
    }

    /// <summary>A double-click (or Enter) on a row opens the ship's profile.</summary>
    private void OnRowOpen(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is OwnShipRow row) Vm?.OpenOwnShipCommand.Execute(row);
    }

    /// <summary>Page Up and Page Down turn the pages of the table.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is { } vm && Grid.IsVisible && PageTurn.OnKey(e, Grid, vm.OwnPages.NextCommand, vm.OwnPages.PreviousCommand)) e.Handled = true;
    }
}
