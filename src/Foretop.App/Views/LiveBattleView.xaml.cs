using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Foretop.App.Views;

public partial class LiveBattleView : UserControl
{
    public LiveBattleView()
    {
        InitializeComponent();
        // The Columns button sits at the right edge of the page, so its list opens flush with the button's right edge
        // (below it, or above where there is no room below) and stays inside the window.
        ColumnPicker.CustomPopupPlacementCallback = (popup, target, _) =>
        [
            new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(target.Width - popup.Width, -popup.Height), PopupPrimaryAxis.Horizontal),
        ];
    }
}
