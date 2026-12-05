using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ClansView : UserControl
{
    private ClansViewModel? _vm;
    private readonly SortHeaders _memberHeaders;

    /// <summary>The panel of the About tab's list, once it has been made, and the one the pager in its head turns.</summary>
    private FitDeck? _aboutDeck;

    public ClansView()
    {
        InitializeComponent();
        _memberHeaders = new SortHeaders(MembersGrid);
        DataContextChanged += (_, _) => Follow(DataContext as ClansViewModel);
        Loaded += (_, _) => Follow(DataContext as ClansViewModel);
        Unloaded += (_, _) => Follow(null);
        // The deck of the About tab is made by its list: it exists once the tab has been laid out.
        AboutList.LayoutUpdated += (_, _) => HookAboutPager();
        Root.SizeChanged += (_, _) => FitHeight();
    }

    /// <summary>Below this height of the page the clan's figures leave and the note on departures keeps to one line.</summary>
    internal const double ShortHeight = 400;

    /// <summary>The smallest window at a large text size leaves little height: the tables get it.</summary>
    private void FitHeight()
    {
        var isShort = Root.ActualHeight < ShortHeight;
        TileRow.Visibility = isShort ? Visibility.Collapsed : Visibility.Visible;
        HistoryNoteText.MaxHeight = isShort ? HistoryNoteText.FontSize * HistoryNoteText.FontFamily.LineSpacing + 1 : double.PositiveInfinity;
    }

    private void Follow(ClansViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (vm is not null) vm.PropertyChanged += OnVmChanged;
        MarkSortedColumn();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClansViewModel.Members)) MarkSortedColumn();
    }

    /// <summary>Shows which column the member table is sorted by and which way, as an arrow in its header.</summary>
    private void MarkSortedColumn()
    {
        var (key, descending) = _vm is { } vm ? (vm.MemberSortKey, vm.MemberSortDescending) : ("RoleOrder", false);
        _memberHeaders.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every member, not only the page in view.</summary>
    private void OnMembersSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (_vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.SortMembersBy(e.Column.SortMemberPath);
        MarkSortedColumn();
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultsGrid.SelectedItem is ClanResultRow row) _vm?.OpenCommand.Execute(row.Clan);
    }

    private void OnTrackedDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TrackedGrid.SelectedItem is TrackedClanRow row) _vm?.OpenTrackedCommand.Execute(row.Clan);
    }

    private void OnMemberDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (MembersGrid.SelectedItem is ClanMemberRow row) _vm?.OpenMemberCommand.Execute(row);
    }

    /// <summary>The arrows and "2 / 3" in the About tab's head belong to the deck of its paragraphs.</summary>
    private void HookAboutPager()
    {
        if (_aboutDeck is not null || FindDeck(AboutList) is not { } deck) return;
        _aboutDeck = deck;
        // The arrows get the deck's two commands, not the deck itself, which would become the pager's logical child.
        AboutPager.Content = new PagerCommands(deck.NextCommand, deck.PreviousCommand);
        var shown = (IValueConverter)FindResource("BoolVis");
        AboutPager.SetBinding(VisibilityProperty, new Binding(nameof(FitDeck.HasPages)) { Source = deck, Converter = shown });
        AboutPageText.SetBinding(VisibilityProperty, new Binding(nameof(FitDeck.HasPages)) { Source = deck, Converter = shown });
        AboutPageText.SetBinding(TextBlock.TextProperty, new Binding(nameof(FitDeck.PageText)) { Source = deck });
    }

    private static FitDeck? FindDeck(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FitDeck deck) return deck;
            if (FindDeck(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// Page Up and Page Down turn the pages of the table on screen (the paragraphs on the About tab); Esc goes back
    /// from a clan to the search. Text boxes and lists keep their keys.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is not { } vm) return;
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && vm.HasClan && e.OriginalSource is not (TextBoxBase or ComboBox or ComboBoxItem))
        {
            vm.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        e.Handled = vm.Body switch
        {
            ClanBody.Results => PageTurn.OnKey(e, ResultsGrid, vm.ResultPages.NextCommand, vm.ResultPages.PreviousCommand),
            ClanBody.Tracked => PageTurn.OnKey(e, TrackedGrid, vm.TrackedPages.NextCommand, vm.TrackedPages.PreviousCommand),
            ClanBody.Members => PageTurn.OnKey(e, MembersGrid, vm.MemberPages.NextCommand, vm.MemberPages.PreviousCommand),
            ClanBody.Joined => PageTurn.OnKey(e, JoinedGrid, vm.JoinedPages.NextCommand, vm.JoinedPages.PreviousCommand),
            ClanBody.Left => PageTurn.OnKey(e, LeftGrid, vm.LeftPages.NextCommand, vm.LeftPages.PreviousCommand),
            ClanBody.About => TurnAbout(e),
            _ => false,
        };
    }

    private bool TurnAbout(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || _aboutDeck is not { } deck) return false;
        var command = e.Key switch { Key.PageDown => deck.NextCommand, Key.PageUp => deck.PreviousCommand, _ => null };
        if (command is null || !command.CanExecute(null)) return false;
        command.Execute(null);
        return true;
    }
}
