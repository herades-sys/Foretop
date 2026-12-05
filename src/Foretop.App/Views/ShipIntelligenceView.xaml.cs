using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ShipIntelligenceView : UserControl
{
    public ShipIntelligenceView() => InitializeComponent();

    private ShipIntelligenceViewModel? Vm => DataContext as ShipIntelligenceViewModel;

    /// <summary>The More button of a narrow window opens its menu on a click.</summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Enter in the ship box takes the first match; Escape gives the typing up.</summary>
    private void OnPickKey(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (e.Key == Key.Enter) vm.PickCommand.Execute(null);
        if (e.Key == Key.Escape) vm.PickText = "";
    }

    /// <summary>Leaving the ship box without choosing leaves the ship on the page as it is.</summary>
    private void OnPickLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Vm is { } vm) vm.PickText = "";
    }
}
