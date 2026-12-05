using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class StatisticsView : UserControl
{
    public StatisticsView() => InitializeComponent();

    private void OnPlayerDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: EncounteredPlayer p }) (DataContext as StatisticsViewModel)?.OpenPlayerCommand.Execute(p);
    }

    /// <summary>Page Down and Page Up: the players' pages when the table has the keyboard focus, else the cards' pages.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (PlayersGrid.IsVisible && PlayersGrid.IsKeyboardFocusWithin)
        {
            if (TableSorting.PageKey(e, PlayersGrid)) e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBoxBase or ComboBox or ComboBoxItem) return;
        ICommand? command = e.Key switch
        {
            Key.PageDown => Deck.NextCommand,
            Key.PageUp => Deck.PreviousCommand,
            _ => null,
        };
        if (command is null || !command.CanExecute(null)) return;
        command.Execute(null);
        e.Handled = true;
    }
}
