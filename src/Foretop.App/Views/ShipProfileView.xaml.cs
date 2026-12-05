using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

public partial class ShipProfileView : UserControl
{
    public ShipProfileView()
    {
        InitializeComponent();
        ArmamentRow.LayoutUpdated += (_, _) => FitChoices();
    }

    /// <summary>
    /// The Armament tab says which part to show only where the window is too narrow for its three columns: with all of
    /// them on screen there is nothing to choose.
    /// </summary>
    private void FitChoices()
    {
        if (!ArmamentRow.IsVisible) return;
        var visibility = ArmamentRow.ShownCount < ArmamentRow.Children.Count ? Visibility.Visible : Visibility.Collapsed;
        if (ArmamentChoice.Visibility != visibility) ArmamentChoice.Visibility = visibility;
    }
}
