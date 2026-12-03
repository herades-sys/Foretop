using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Personal;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

[Collection("App")]
public class PersonalAnalyticsViewModelTests(AppFixture app)
{
    private static BattleResult Battle(int n, long shipId, string ship)
    {
        var at = DateTimeOffset.UtcNow.AddHours(-n);
        return new BattleResult("analytics-test-" + n, Region.Eu, 500000001, ResultModes.Random, shipId, at, at.AddMinutes(15), ResultStatus.Ok,
            null, new StatTotals(1, 1, 0, 0, 50_000 + n, 1500, 1, 1, 0), at.AddMinutes(20),
            // Everything the page would otherwise look up (map, ship, expected values) is here: no network in tests.
            new PersonalExtras
            {
                Map = "Two Brothers", MatchGroup = "pvp", ShipName = ship, ShipTier = 8, ShipClass = "Battleship",
                Rating = 1500, RatingExpected = [45_000, 0.8, 50],
            });
    }

    [Fact]
    public Task The_battle_table_keeps_its_ship_filter_when_the_page_reloads() => app.OnUi(async () =>
    {
        app.Host.Results.Store.UpsertMany([Battle(1, 101, "Alpha"), Battle(2, 101, "Alpha"), Battle(3, 202, "Bravo")]);
        var vm = new PersonalAnalyticsViewModel(app.Host);
        vm.Filters.Source = AnalyticsSource.Recorded; // the battle table is for the battles Foretop recorded
        // The page's ship filter, bound as in PersonalAnalyticsView.xaml.
        var box = new ComboBox { DataContext = vm };
        box.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(vm.ShipNames)));
        box.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(vm.TableShip)) { Mode = BindingMode.TwoWay });

        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(["All ships", "Alpha", "Bravo"], vm.ShipNames);
        Assert.Equal(3, vm.Rows.Count);

        vm.TableShip = "Alpha";
        Assert.Equal("Alpha", box.SelectedItem);
        Assert.Equal(2, vm.Rows.Count);

        // A reload (after each battle, and from the Reload button) rebuilds the list. The ComboBox then writes "nothing
        // selected" into the filter; before, the table stayed empty from there on, with no way to see why.
        var wroteNothing = false;
        vm.PropertyChanged += (_, e) => wroteNothing |= e.PropertyName == nameof(vm.TableShip) && vm.TableShip is null;
        await vm.ReloadCommand.ExecuteAsync(null);

        Assert.True(wroteNothing, "the ComboBox did not clear the filter: this test no longer covers the case");
        Assert.Equal("Alpha", vm.TableShip);
        Assert.Equal("Alpha", box.SelectedItem);
        Assert.Equal(2, vm.Rows.Count);

        // "Nothing selected" by itself means no filter, not "no battle matches".
        box.SelectedItem = null;
        Assert.Null(vm.TableShip);
        Assert.Equal(3, vm.Rows.Count);
    });
}
