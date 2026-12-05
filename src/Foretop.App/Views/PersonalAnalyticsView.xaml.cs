using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class PersonalAnalyticsView : UserControl
{
    public PersonalAnalyticsView()
    {
        InitializeComponent();
        foreach (var deck in Decks) deck.IsVisibleChanged += (_, _) => ShowDeckPager();
    }

    private PersonalAnalyticsViewModel? Vm => DataContext as PersonalAnalyticsViewModel;

    /// <summary>The parts made of several cards; the one on screen puts its page arrows on the line of the parts.</summary>
    private CardDeck[] Decks => [TrendDeck, BestDeck, MetricDeck, CompareDeck, TierDeck, TierCompareDeck, PrDeck];

    /// <summary>The paged tables; Page Up and Page Down turn the pages of the one with the keyboard focus.</summary>
    private DataGrid[] Grids => [HistoryGrid, DamageGrid, WinRateGrid, CompareGrid, TierGrid];

    private void ShowDeckPager()
    {
        // The line of parts carries the arrows; where it gives way to the narrow toolbar, the toolbar carries them.
        var deck = Decks.FirstOrDefault(d => d.IsVisible);
        DeckPager.Content = NarrowDeckButtons.Content = deck;
        if (deck is null)
        {
            BindingOperations.ClearBinding(DeckPageText, TextBlock.TextProperty);
            foreach (var line in new FrameworkElement[] { DeckPagerLine, NarrowDeckPager })
            {
                BindingOperations.ClearBinding(line, VisibilityProperty);
                line.Visibility = Visibility.Collapsed;
            }
            return;
        }
        DeckPageText.SetBinding(TextBlock.TextProperty, new Binding(nameof(CardDeck.PageText)) { Source = deck, StringFormat = "Cards {0}" });
        foreach (var line in new FrameworkElement[] { DeckPagerLine, NarrowDeckPager })
            line.SetBinding(VisibilityProperty, new Binding(nameof(CardDeck.HasPages)) { Source = deck, Converter = new BooleanToVisibilityConverter() });
        NarrowDeckPager.SetBinding(ToolTipProperty, new Binding(nameof(CardDeck.PageText)) { Source = deck, StringFormat = "Cards {0}" });
    }

    /// <summary>
    /// Page Down and Page Up: the pages of the table with the keyboard focus, else of the part's own list (the battles,
    /// the figures, the values of the last battle, the periods) or of its cards. Text boxes and open lists keep their keys.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.PageDown or Key.PageUp)) return;
        if (e.OriginalSource is TextBoxBase or ComboBox or ComboBoxItem || Vm is not { } vm) return;
        foreach (var grid in Grids)
            if (grid.IsVisible && grid.IsKeyboardFocusWithin && TableSorting.PageKey(e, grid)) { e.Handled = true; return; }

        var next = e.Key == Key.PageDown;
        ICommand? command = vm.Part switch
        {
            AnalyticsPart.Battles => next ? vm.History.NextCommand : vm.History.PreviousCommand,
            AnalyticsPart.Summary => next ? vm.CardPages.NextCommand : vm.CardPages.PreviousCommand,
            AnalyticsPart.LastBattle => next ? vm.FactPages.NextCommand : vm.FactPages.PreviousCommand,
            AnalyticsPart.Periods => next ? vm.CompareRowPages.NextCommand : vm.CompareRowPages.PreviousCommand,
            _ => Decks.FirstOrDefault(d => d.IsVisible) is { } deck ? (next ? deck.NextCommand : deck.PreviousCommand) : null,
        };
        if (command is null || !command.CanExecute(null)) return;
        if (vm.Part == AnalyticsPart.Battles) PageTurn.Turn(HistoryGrid, command);
        else command.Execute(null);
        e.Handled = true;
    }

    /// <summary>Shift+click on a tier chip selects the range from the last clicked tier (the normal toggle is skipped).</summary>
    private void OnTierChipDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FilterChip chip } && Vm is { } vm
            && vm.Filters.TierClicked(chip.Value, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))
            e.Handled = true;
    }

    /// <summary>A click on a row of the tier table filters everything by that tier.</summary>
    private void OnTierRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindRow(d) is { Item: AnalyticsRow row } && Vm is { } vm)
            vm.TierOverview.PickCommand.Execute(row);
    }

    /// <summary>Enter on a row of the tier table does what a click does (a real double-click already clicked).</summary>
    private void OnTierRowOpen(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DataGrid { SelectedItem: AnalyticsRow row } && Vm is { } vm) vm.TierOverview.PickCommand.Execute(row);
    }

    private static DataGridRow? FindRow(DependencyObject? d)
    {
        while (d is not null and not DataGridRow) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as DataGridRow;
    }

    private void OnHistoryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryGrid.SelectedItem is PersonalRow row && Vm is { } vm) vm.OpenCommand.Execute(row);
    }
}
