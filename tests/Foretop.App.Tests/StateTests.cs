using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Foretop.App.ViewModels;
using Foretop.App.Views;

namespace Foretop.App.Tests;

[Collection("App")]
public class ThemeColourTests(AppFixture app)
{
    /// <summary>
    /// Stat cards and chart bars keep the brush they were built with. After a theme switch that brush has to show the
    /// new palette's colour (before, it stayed the old theme's until the page was loaded again).
    /// </summary>
    [Fact]
    public Task A_brush_kept_from_before_a_theme_switch_shows_the_new_colour() => app.OnUi(() =>
    {
        var kept = Assert.IsType<SolidColorBrush>(RatingBrushConverter.Res("Accent"));
        var before = kept.Color;
        var other = Color.FromRgb((byte)(before.R ^ 0xFF), 0x12, 0x34);
        Application.Current.Resources["Accent"] = new SolidColorBrush(other); // stands in for another palette
        try
        {
            RatingBrushConverter.ThemeChanged();
            Assert.Equal(other, kept.Color);
            Assert.Same(kept, RatingBrushConverter.Res("Accent"));
        }
        finally
        {
            Application.Current.Resources.Remove("Accent");
            RatingBrushConverter.ThemeChanged();
        }
        Assert.Equal(before, kept.Color);
    });

    [Fact]
    public async Task Off_the_UI_thread_the_palette_brush_itself_is_given()
    {
        var brush = await Task.Run(() => RatingBrushConverter.Res("Accent"));
        Assert.True(brush.IsFrozen); // usable from any thread, as before
    }
}

[Collection("App")]
public class PageStateTests(AppFixture app)
{
    [Fact]
    public Task Statistics_does_not_say_nothing_is_recorded_while_it_is_still_loading() => app.OnUi(async () =>
    {
        var vm = new StatisticsViewModel(app.Host);
        var whileLoading = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsLoading) && vm.IsLoading) whileLoading.Add(vm.ShowEmpty);
        };
        await vm.EnsureLoadedAsync();
        Assert.Equal([false], whileLoading);
        Assert.False(vm.IsLoading);
        Assert.Null(vm.LoadError);
        Assert.Equal(!vm.HasData, vm.ShowEmpty);
    });

    [Fact]
    public Task Battle_History_says_what_an_empty_table_means() => app.OnUi(async () =>
    {
        var vm = new HistoryViewModel(app.Host);
        var texts = new List<string?>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.EmptyText)) texts.Add(vm.EmptyText);
        };
        await vm.EnsureLoadedAsync();
        Assert.Equal("Loading recorded battles…", texts[0]);
        Assert.False(vm.LoadFailed);
        Assert.Equal(vm.Battles.Count == 0 ? "No battles recorded yet." : null, vm.EmptyText);
    });

    [Fact]
    public Task The_Dashboard_ends_its_first_load_without_the_loading_line_or_an_error() => app.OnUi(async () =>
    {
        var vm = new DashboardViewModel(app.Host);
        vm.SetShown(false); // no status timer left running after the test
        var texts = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.HistorySummary)) texts.Add(vm.HistorySummary);
        };
        await vm.EnsureLoadedAsync();
        Assert.Equal("Loading recorded battles…", texts[0]);
        Assert.NotEqual("Loading recorded battles…", vm.HistorySummary);
        Assert.NotEqual("", vm.HistorySummary);
        Assert.Null(vm.LoadError);
    });

    [Fact]
    public Task The_replay_list_says_so_when_it_is_empty() => app.OnUi(async () =>
    {
        var vm = new ReplaysViewModel(app.Host);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(vm.Replays.Count == 0 ? "No replays to show." : null, vm.ListEmptyText);
    });
}

[Collection("App")]
public class GridKeysTests(AppFixture app)
{
    private static int Press(DataGrid grid, Key key, out bool handled)
    {
        var opened = 0;
        grid.MouseDoubleClick += (_, _) => opened++;
        using var source = new HwndSource(new HwndSourceParameters("grid keys test") { Width = 10, Height = 10 });
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        grid.RaiseEvent(e);
        handled = e.Handled;
        return opened;
    }

    [Fact]
    public Task Enter_on_the_selected_row_does_what_a_double_click_does() => app.OnUi(() =>
    {
        var grid = new DataGrid { ItemsSource = new[] { "a", "b" }, SelectedIndex = 1 };
        GridKeys.SetEnterOpens(grid, true);
        Assert.Equal(1, Press(grid, Key.Enter, out var handled));
        Assert.True(handled); // else the table moves the selection down a row
    });

    [Fact]
    public Task Enter_does_nothing_without_a_selected_row_and_other_keys_are_left_alone() => app.OnUi(() =>
    {
        var none = new DataGrid { ItemsSource = new[] { "a", "b" } };
        GridKeys.SetEnterOpens(none, true);
        Assert.Equal(0, Press(none, Key.Enter, out var handled));
        Assert.False(handled);

        var other = new DataGrid { ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
        GridKeys.SetEnterOpens(other, true);
        Assert.Equal(0, Press(other, Key.Down, out handled));
        Assert.False(handled);

        var off = new DataGrid { ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
        Assert.Equal(0, Press(off, Key.Enter, out handled)); // not switched on for this table
        Assert.False(handled);
    });
}
