using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Foretop.App.ViewModels;

namespace Foretop.App.Views;

public partial class ProfileView : UserControl
{
    private readonly SortHeaders _viewedHeaders;

    public ProfileView()
    {
        InitializeComponent();
        _viewedHeaders = new SortHeaders(ViewedGrid);
        DataContextChanged += (_, _) => MarkSortedColumn();
        MarkSortedColumn();
    }

    private ProfileViewModel? Vm => DataContext as ProfileViewModel;

    /// <summary>Shows which column the viewed profiles are sorted by, as an arrow in its header.</summary>
    private void MarkSortedColumn()
    {
        var (key, descending) = Vm is { } vm ? (vm.Lists.SortKey, vm.Lists.SortDescending) : ("At", true);
        _viewedHeaders.Mark(key, descending);
    }

    /// <summary>A click on a column header sorts every viewed profile, not only the page in view.</summary>
    private void OnViewedSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        vm.Lists.SortBy(e.Column.SortMemberPath);
        MarkSortedColumn();
    }

    /// <summary>A double-click (or Enter) on a favourite or a viewed player opens the profile.</summary>
    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The star in a row is a button of its own: a quick second click on it is not "open".
        if (e.OriginalSource is DependencyObject source && FindAncestor<System.Windows.Controls.Primitives.ToggleButton>(source) is not null) return;
        if (sender is DataGrid { SelectedItem: ListedPlayerRow row }) Vm?.Lists.OpenCommand.Execute(row);
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T found) return found;
        return null;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Vm?.SearchCommand.Execute(null);
        if (e.Key == Key.Escape && Vm is not null) Vm.ShowSuggestions = false;
    }

    private void OnEncounterDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: EncounterRow row }) Vm?.OpenEncounterCommand.Execute(row);
    }
}
