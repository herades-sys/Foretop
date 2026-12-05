using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ReplaysView : UserControl
{
    public ReplaysView()
    {
        InitializeComponent();
        // The part choice in the head is there only while a block of the page has no room on screen; the timeline lies
        // under the map and the details, wherever the row puts them.
        Body.LayoutUpdated += (_, _) =>
        {
            FitPartChoice();
            PlaceTimeline();
        };
    }

    /// <summary>
    /// Puts the timeline under the blocks it drives (the map and the details, as in the mockup: the list keeps the
    /// full height) and keeps their room free above it. With only the list on screen there is nothing to drive.
    /// </summary>
    private void PlaceTimeline()
    {
        // Under the details alone only where the column stays tall enough for the battle card: in a short window the
        // timeline is still there with the map (the Map choice), and Space, the chat lines and the keys still work.
        FrameworkElement? first = MapBlock.Visibility == Visibility.Visible ? MapBlock
            : DetailsBlock.Visibility == Visibility.Visible && FitRow.GetWeight(DetailsBlock) > 0 && Body.ActualHeight >= 420 ? DetailsBlock
            : null;
        Show(Timeline, first is not null);
        if (first is not null && Timeline.Parent is FrameworkElement host)
        {
            var left = Math.Round(first.TranslatePoint(new Point(0, 0), host).X);
            if (Math.Abs(Timeline.Margin.Left - left) > 0.5) Timeline.Margin = new Thickness(left, 0, 0, 0);
        }

        var room = first is null ? 0 : Math.Round(Timeline.ActualHeight) + 8;
        foreach (var block in new FrameworkElement[] { MapBlock, DetailsBlock })
            if (Math.Abs(block.Margin.Bottom - room) > 0.5) block.Margin = new Thickness(block.Margin.Left, block.Margin.Top, block.Margin.Right, room);

        // The legend gives its line to the map where the card is short (a large text size in a small window).
        Show(Legend, Vm is { HasScene: true } && MapCard.ActualHeight >= 360);
    }

    private ReplaysViewModel? Vm => DataContext as ReplaysViewModel;

    /// <summary>
    /// Shows List / Map / Details where the row has no room for every block the page has now (the list is away in full
    /// view, the details while nothing is open), with only the choices that lead somewhere.
    /// </summary>
    private void FitPartChoice()
    {
        if (Vm is not { } vm) return;
        var listPresent = !vm.IsFullView;
        var detailsPresent = vm.HasScene;
        var missing = (listPresent && ListBlock.Visibility != Visibility.Visible)
                      || MapBlock.Visibility != Visibility.Visible
                      || (detailsPresent && DetailsBlock.Visibility != Visibility.Visible);
        Show(PartChoice, missing);
        Show(ListChoice, listPresent);
        Show(DetailsChoice, detailsPresent);
        // The summary gives its room to the choice first.
        Show(SummaryText, !missing || ActualWidth > 900);
    }

    private static void Show(UIElement element, bool shown)
    {
        var visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility != visibility) element.Visibility = visibility;
    }

    // A chat line in the chat card jumps the replay to its moment.
    private void OnChatClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChatRow row) Vm?.JumpTo(row.T);
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row opens; one on the empty space under the rows does nothing.
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(List, source) is DataGridRow { Item: ReplayRow row })
            Vm?.OpenCommand.Execute(row);
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => Minimap.ZoomIn();
    private void OnZoomOut(object sender, RoutedEventArgs e) => Minimap.ZoomOut();
    private void OnZoomReset(object sender, RoutedEventArgs e) => Minimap.ResetView();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Page Up / Page Down turn the pages of the replay list while it has the focus.
        if (Vm is { } list && List.IsKeyboardFocusWithin && PageTurn.OnKey(e, List, list.Pages.NextCommand, list.Pages.PreviousCommand))
        {
            e.Handled = true;
            base.OnPreviewKeyDown(e);
            return;
        }

        // Keys work unless a text box has the focus: Space plays and pauses, + / - / 0 zoom, F full view, Esc leaves it.
        // A drop-down keeps all its keys (letters search its list), and Space stays with a focused button, chip or
        // check box: it presses that control, as everywhere else in Windows.
        var focus = Keyboard.FocusedElement;
        if (focus is not (TextBox or ComboBox or ComboBoxItem) && Vm is { HasScene: true } vm)
        {
            var handled = true;
            switch (e.Key)
            {
                case Key.Space when focus is System.Windows.Controls.Primitives.ButtonBase: handled = false; break;
                case Key.Space: vm.PlayPauseCommand.Execute(null); break;
                case Key.Add or Key.OemPlus: Minimap.ZoomIn(); break;
                case Key.Subtract or Key.OemMinus: Minimap.ZoomOut(); break;
                case Key.D0 or Key.NumPad0: Minimap.ResetView(); break;
                case Key.F: vm.IsFullView = !vm.IsFullView; break;
                case Key.Escape when vm.IsFullView: vm.IsFullView = false; break;
                default: handled = false; break;
            }
            e.Handled = handled;
        }
        base.OnPreviewKeyDown(e);
    }
}

/// <summary>
/// Holds a list that fills a card of a <see cref="FitDeck"/>: asked how tall it would be with no limit, it answers
/// nothing, so the deck counts only the card's least height and the list then takes the room it is given (its
/// <see cref="LineFit"/> turns that room into rows).
/// </summary>
public sealed class FillHost : Decorator
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return default;
        Child.Measure(constraint);
        var height = double.IsInfinity(constraint.Height) ? 0 : Math.Min(Child.DesiredSize.Height, constraint.Height);
        return new Size(Child.DesiredSize.Width, height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }
}

/// <summary>A ring of progress from the top, clockwise: the capture progress of a point in the score line.</summary>
public sealed class ProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(ProgressRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(ProgressRing),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = Control.ForegroundProperty.AddOwner(typeof(ProgressRing),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>0 to 1.</summary>
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public ProgressRing() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        var p = Math.Clamp(Progress, 0, 1);
        if (p <= 0.001 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var pen = new Pen(Foreground, Thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        if (p >= 0.999)
        {
            dc.DrawEllipse(null, pen, c, r, r);
            return;
        }
        var angle = p * 2 * Math.PI;
        var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X, c.Y - r), false, false);
            ctx.ArcTo(end, new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>Visible only when every bound value is true.</summary>
public sealed class AllTrueToVisible : IMultiValueConverter
{
    public static readonly AllTrueToVisible Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.All(v => v is true) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>Visible only when every bound value is false.</summary>
public sealed class AllFalseToVisible : IMultiValueConverter
{
    public static readonly AllFalseToVisible Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.All(v => v is false) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}
