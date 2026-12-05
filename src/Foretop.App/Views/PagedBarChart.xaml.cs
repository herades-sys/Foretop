using System.Windows;
using System.Windows.Controls;

namespace Foretop.App.Views;

/// <summary>
/// A bar chart that does not scroll and loses no bar: its DataContext is a <c>BarPages</c>; it shows the bars it has room
/// for and turns pages of the rest, every page on the same scale.
/// </summary>
public partial class PagedBarChart : UserControl
{
    public static readonly DependencyProperty LabelWidthProperty =
        DependencyProperty.Register(nameof(LabelWidth), typeof(double), typeof(PagedBarChart), new PropertyMetadata(150.0));

    /// <summary>The width of the column of labels left of the bars.</summary>
    public double LabelWidth { get => (double)GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }

    public PagedBarChart() => InitializeComponent();
}
