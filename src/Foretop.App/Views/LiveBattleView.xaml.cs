using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

public partial class LiveBattleView : UserControl
{
    public LiveBattleView()
    {
        InitializeComponent();
        ViewBar.SizeChanged += (_, e) => { if (e.WidthChanged) FitViewBar(e.NewSize.Width); };
    }

    /// <summary>
    /// The sort and filter controls need about 830 px and the strength bar some room beside them. In a narrower page
    /// both were cut off at the right edge; there the controls wrap and the bar moves to a line of its own.
    /// </summary>
    private void FitViewBar(double width)
    {
        var narrow = width < 1100;
        ViewBarControls.Width = narrow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        ViewBarRest.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        ViewControls.ItemHeight = narrow ? 36 : double.NaN;
        Grid.SetRow(StrengthPanel, narrow ? 1 : 0);
        Grid.SetColumn(StrengthPanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(StrengthPanel, narrow ? 2 : 1);
        StrengthPanel.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(24, 0, 0, 0);
    }
}
