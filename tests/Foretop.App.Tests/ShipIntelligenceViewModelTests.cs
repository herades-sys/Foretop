using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.Core.GameData;

namespace Foretop.App.Tests;

[Collection("App")]
public class ShipIntelligenceViewModelTests(AppFixture app)
{
    private const string Alpha = "PXSB901_Alpha";
    private const string Bravo = "PXSB902_Bravo";
    private static int _build = 1000;

    private static ShipData Ship(string name, long id, double topHitPoints) => new()
    {
        Name = name, Index = name[..7], Id = id, DisplayName = name[8..], Nation = "Testland", NationName = "Testland", Species = "Battleship", Tier = 8,
        Group = "upgradeable", Availability = "Tech tree", Obtainable = true, Modules = [], Consumables = [], UpgradeSlots = [], Armour = [],
        Stock = new ShipConfig { HitPoints = topHitPoints - 10_000 }, Top = new ShipConfig { HitPoints = topHitPoints },
    };

    /// <summary>
    /// Ship data as read from a game client: a game folder with one build, and that build's extract in Foretop's
    /// cache. Each call is a newer build, as after a game update.
    /// </summary>
    private async Task GameData(double alphaHitPoints, double bravoHitPoints)
    {
        var build = Interlocked.Increment(ref _build).ToString();
        var root = Path.Combine(app.DataDir, "game-" + build);
        Directory.CreateDirectory(Path.Combine(root, "bin", build, "idx"));
        ShipDataStore.Save(new ShipDataSet
        {
            Build = build, ExtractedAt = DateTimeOffset.Now, Upgrades = [],
            Ships = [Ship(Alpha, 900901, alphaHitPoints), Ship(Bravo, 900902, bravoHitPoints)],
        }, ShipDataStore.CacheFile(Path.Combine(app.DataDir, "shipdata"), build));
        var settings = app.Host.Settings.Current;
        var before = settings.GameRoot;
        settings.GameRoot = root;
        try
        {
            await app.Host.ShipData.EnsureAsync((_, _, _, _) => throw new InvalidOperationException("The extract is in the cache: the game files are not read."), CancellationToken.None);
        }
        finally
        {
            settings.GameRoot = before;
        }
        Assert.Equal(build, app.Host.ShipData.Data?.Build);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // the page takes the new data over a moment later
    }

    private static string[] HitPoints(ShipIntelligenceViewModel vm) =>
        vm.ComparisonRows.Single(r => r.Label == "Hit points").Cells.Select(c => c.Text).ToArray();

    [Theory]
    [InlineData(ShipSection.Armour, "Armour Viewer")]
    [InlineData(ShipSection.Statistics, "Ship Statistics")]
    [InlineData(ShipSection.Comparison, "Ship Comparison")]
    [InlineData(ShipSection.Equipment, "Equipment & Upgrades")]
    public Task Ship_data_read_again_leaves_the_user_in_the_section_they_are_on(ShipSection section, string title) => app.OnUi(async () =>
    {
        await GameData(60_000, 70_000);
        var vm = new ShipIntelligenceViewModel(app.Host);
        vm.OpenRowCommand.Execute(vm.Rows.Single(r => r.Ship.Name == Alpha));
        Assert.Equal(60_000, vm.Current!.Top.HitPoints);
        vm.Section = section;

        // The game was updated and its files were read again. Before, this opened the ship profile.
        await GameData(65_000, 70_000);

        Assert.Equal(section, vm.Section);
        Assert.Equal(title, vm.SectionTitle);
        Assert.Same(app.Host.ShipData.Find(Alpha), vm.Current); // and the ship is shown from the new data
        Assert.Equal(65_000, vm.Current!.Top.HitPoints);
        Assert.Equal(2, vm.Rows.Count);
    });

    [Fact]
    public Task A_comparison_is_rebuilt_for_new_ship_data_and_for_the_stock_or_upgraded_choice() => app.OnUi(async () =>
    {
        await GameData(60_000, 70_000);
        var vm = new ShipIntelligenceViewModel(app.Host);
        foreach (var row in vm.Rows) row.IsSelected = true;
        vm.CompareSelectedCommand.Execute(null);
        Assert.Equal(ShipSection.Comparison, vm.Section);
        Assert.Equal([60_000.ToString("N0"), 70_000.ToString("N0")], HitPoints(vm));

        // Ship data read again: still on the comparison, with the new values.
        await GameData(65_000, 70_000);
        Assert.Equal(ShipSection.Comparison, vm.Section);
        Assert.Equal([Alpha, Bravo], vm.Compared.Select(s => s.Name));
        Assert.All(vm.Compared, s => Assert.Same(app.Host.ShipData.Find(s.Name), s));
        Assert.Equal([65_000.ToString("N0"), 70_000.ToString("N0")], HitPoints(vm));

        // "Stock" on the ship profile applies to the comparison as well. Before, it kept the upgraded values until a
        // ship was added or removed.
        vm.UseTop = false;
        Assert.Equal([55_000.ToString("N0"), 60_000.ToString("N0")], HitPoints(vm));
        vm.UseTop = true;
        Assert.Equal([65_000.ToString("N0"), 70_000.ToString("N0")], HitPoints(vm));
    });
}
