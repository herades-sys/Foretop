using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class PlayerComparisonView : UserControl
{
    private PlayerComparisonViewModel? _followed;

    public PlayerComparisonView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(Vm);
        Loaded += (_, _) => Follow(Vm);
        Unloaded += (_, _) => Follow(null);
        Body.LayoutUpdated += (_, _) => FitChoices();
        StatLines.SizeChanged += (_, _) => FitLines();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private PlayerComparisonViewModel? Vm => DataContext as PlayerComparisonViewModel;

    /// <summary>The table of ships has a column a player: their names head them, and the columns of absent players are off.</summary>
    private void Follow(PlayerComparisonViewModel? vm)
    {
        if (!ReferenceEquals(_followed, vm))
        {
            if (_followed is not null)
            {
                _followed.Players.CollectionChanged -= OnPlayersChanged;
                foreach (var p in _followed.Players) p.PropertyChanged -= OnPlayerChanged;
            }
            _followed = vm;
            if (vm is not null)
            {
                vm.Players.CollectionChanged += OnPlayersChanged;
                foreach (var p in vm.Players) p.PropertyChanged += OnPlayerChanged;
            }
        }
        HeadShipColumns();
        FitLines();
    }

    /// <summary>The least height of a line of the statistics; the same as MinRowHeight of the lines' panel.</summary>
    private const double LineHeight = 22;

    /// <summary>The statistics show as many lines as the card is high; the rest is a page further.</summary>
    private void FitLines()
    {
        if (Vm is { } vm && StatLines.ActualHeight > 0) vm.RowPages.PageSize = Math.Max(1, (int)((StatLines.ActualHeight + 0.5) / LineHeight));
    }

    private void OnPlayersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (ComparedPlayer p in e.OldItems ?? Array.Empty<ComparedPlayer>()) p.PropertyChanged -= OnPlayerChanged;
        foreach (ComparedPlayer p in e.NewItems ?? Array.Empty<ComparedPlayer>()) p.PropertyChanged += OnPlayerChanged;
        // A reset (Clear all) names no old items: those players are gone with their view model's list.
        HeadShipColumns();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComparedPlayer.DisplayName)) HeadShipColumns();
    }

    private void HeadShipColumns()
    {
        var players = _followed?.Players;
        for (var i = 0; i < PlayerComparisonViewModel.MaxPlayers; i++)
        {
            var column = ShipsGrid.Columns[i + 1];
            var player = players is not null && i < players.Count ? players[i] : null;
            column.Header = player?.DisplayName.ToUpperInvariant() ?? "";
            ColumnFit.SetEnabled(column, player is not null);
            if (player is null) column.Visibility = Visibility.Collapsed;
        }
        ColumnFit.Refit(ShipsGrid);
    }

    /// <summary>
    /// A window wide enough for the statistics beside the charts needs no choice between the two: "Statistics" is
    /// offered only where one part has the page to itself.
    /// </summary>
    private void FitChoices()
    {
        var visibility = Body.ShownCount > 1 ? Visibility.Collapsed : Visibility.Visible;
        if (StatisticsChoice.Visibility != visibility) StatisticsChoice.Visibility = visibility;
    }

    private void OnAddKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Vm is not { } vm) return;
        e.Handled = true;
        if (vm.AddCommand.CanExecute(null)) vm.AddCommand.Execute(null);
    }

    /// <summary>Page Up and Page Down turn the pages of the ships in common.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is { ShowsShips: true } vm && ShipsGrid.IsVisible && PageTurn.OnKey(e, ShipsGrid, vm.ShipPages.NextCommand, vm.ShipPages.PreviousCommand)) e.Handled = true;
    }
}
