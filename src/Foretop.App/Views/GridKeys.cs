using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Foretop.App.Views;

/// <summary>
/// Keyboard access for tables whose rows open something on a double-click. With <c>EnterOpens</c> set, Enter on the
/// selected row does the same: it raises the table's own double-click, so both ways run one piece of code.
/// </summary>
public static class GridKeys
{
    public static readonly DependencyProperty EnterOpensProperty = DependencyProperty.RegisterAttached(
        "EnterOpens", typeof(bool), typeof(GridKeys), new PropertyMetadata(false, OnEnterOpensChanged));

    public static bool GetEnterOpens(DependencyObject o) => (bool)o.GetValue(EnterOpensProperty);
    public static void SetEnterOpens(DependencyObject o, bool value) => o.SetValue(EnterOpensProperty, value);

    private static void OnEnterOpensChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not DataGrid grid) return;
        grid.PreviewKeyDown -= OnPreviewKeyDown;
        if (e.NewValue is true) grid.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || sender is not DataGrid { SelectedItem: not null } grid) return;
        // A button or a text box inside the table keeps its own Enter.
        if (e.OriginalSource is ButtonBase or TextBoxBase) return;
        e.Handled = true; // the table would move the selection to the next row instead
        grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = Control.MouseDoubleClickEvent,
            Source = grid,
        });
    }
}
