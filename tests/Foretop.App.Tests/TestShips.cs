using System.Globalization;
using System.Windows.Threading;
using Foretop.Core.GameData;

namespace Foretop.App.Tests;

/// <summary>
/// Four ships as read from a game client, so the ship statistics of a test player have names, tiers and classes: a
/// tier VIII battleship, a tier X destroyer, a tier VI cruiser and a tier VIII aircraft carrier.
/// </summary>
internal static class TestShips
{
    public const long Anvil = 910001, Birch = 910002, Cedar = 910003, Dune = 910004;

    private static int _build = 7000;

    public static ShipData Ship(string name, long id, string species, int tier) => new()
    {
        Name = name, Index = name[..7], Id = id, DisplayName = name[8..], Nation = "Testland", NationName = "Testland", Species = species, Tier = tier,
        Group = "upgradeable", Availability = "Tech tree", Obtainable = true, Modules = [], Consumables = [], UpgradeSlots = [], Armour = [],
        Stock = new ShipConfig { HitPoints = 40_000 }, Top = new ShipConfig { HitPoints = 50_000 },
    };

    /// <summary>
    /// Puts the ships into the test host as the extract of a game build (each call a newer one, as after a game
    /// update), without reading game files. <paramref name="more"/>: ships this build has on top of the four.
    /// </summary>
    public static async Task LoadAsync(AppFixture app, params ShipData[] more)
    {
        var build = Interlocked.Increment(ref _build).ToString(CultureInfo.InvariantCulture);
        var root = Path.Combine(app.DataDir, "game-" + build);
        Directory.CreateDirectory(Path.Combine(root, "bin", build, "idx"));
        ShipDataStore.Save(new ShipDataSet
        {
            Build = build, ExtractedAt = DateTimeOffset.Now, Upgrades = [],
            Ships =
            [
                Ship("PXSB911_Anvil", Anvil, "Battleship", 8), Ship("PXSD912_Birch", Birch, "Destroyer", 10),
                Ship("PXSC913_Cedar", Cedar, "Cruiser", 6), Ship("PXSA914_Dune", Dune, "AirCarrier", 8),
                .. more,
            ],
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
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // the pages take the new data over a moment later
    }
}
