using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.GameData;

namespace Foretop.App.Tests;

/// <summary>
/// The pages of Ship Intelligence in the new look: the ship list a page at a time, the tabs of a ship, the armament
/// card, equipment and comparison as paged lists, and the two layout pieces these pages brought (pages of whole
/// blocks, and a row that says whether one of its blocks has stepped out).
/// </summary>
[Collection("App")]
public class ShipPagesTests(AppFixture app)
{
    private static int _build = 8000;

    private static ShellData Shell(string type, double damage) => new()
    {
        Name = "PXPA_" + type, DisplayName = "Test " + type, Type = type, Damage = damage, Velocity = 780, Mass = 1460, Diameter = 0.46, Krupp = 2574, AirDrag = 0.292,
        FireChance = type == "HE" ? 0.35 : null, HePenetration = type == "HE" ? 77 : null, RicochetAt = 45, AlwaysRicochetAt = 60, FuseDelay = 0.033, FuseThreshold = 77,
    };

    private static ShipData Ship(string name, long id, string species, int tier, double hitPoints, bool armed = false) => new()
    {
        Name = name, Index = name[..7], Id = id, DisplayName = name[8..], Nation = "Testland", NationName = "Testland", Species = species, Tier = tier,
        Group = "upgradeable", Availability = "Tech tree", Obtainable = true, Armour = [],
        Modules = armed ? [new ModuleData("PXUH001", "Hull (B)", "_Hull", null, 50_000, 2_000_000, false, true)] : [],
        Consumables = armed ? [new ConsumableSlot(0, [new ConsumableOption("PCY009", "Default", "Damage Control Party", "crashCrew", -1, 60, 15)])] : [],
        UpgradeSlots = armed ? [new UpgradeSlot(0, ["PCM030", "PCM031"]), new UpgradeSlot(1, ["PCM032"])] : [],
        Stock = new ShipConfig { HitPoints = hitPoints - 10_000 },
        Top = new ShipConfig
        {
            HitPoints = hitPoints,
            Main = !armed ? null : new MainBattery
            {
                GunName = "460 mm/45 Test gun in a triple turret", Turrets = [new TurretGroup(3, 3)], Guns = 9, Calibre = 460, Reload = 30, Turn180 = 60, Range = 26.6,
                Dispersion = 270, Sigma = 2.1, Shells = [Shell("AP", 14_800), Shell("HE", 7_300)], TurretArmour = [],
            },
        },
    };

    /// <summary>Six ships as the extract of a game build (each call a newer one), without reading game files.</summary>
    private async Task LoadShips()
    {
        var build = Interlocked.Increment(ref _build).ToString(CultureInfo.InvariantCulture);
        var root = Path.Combine(app.DataDir, "game-" + build);
        Directory.CreateDirectory(Path.Combine(root, "bin", build, "idx"));
        ShipDataStore.Save(new ShipDataSet
        {
            Build = build, ExtractedAt = DateTimeOffset.Now,
            Upgrades = new()
            {
                ["PCM030"] = new UpgradeData("PCM030", "Main Armaments Modification 1", 0, 0, false, ["Main battery survivability +50%"], 125_000),
                ["PCM031"] = new UpgradeData("PCM031", "Auxiliary Armaments Modification 1", 0, 0, false, [], 125_000),
                ["PCM032"] = new UpgradeData("PCM032", "Test Unique Upgrade", 1, 0, true, ["Reload −5%"], null),
            },
            Ships =
            [
                Ship("PXSB921_Gamma", 920921, "Battleship", 10, 97_200, armed: true), Ship("PXSB922_Delta", 920922, "Battleship", 9, 82_900),
                Ship("PXSC923_Eagle", 920923, "Cruiser", 10, 50_600), Ship("PXSC924_Flint", 920924, "Cruiser", 8, 41_500),
                Ship("PXSD925_Gale", 920925, "Destroyer", 10, 21_100), Ship("PXSD926_Heron", 920926, "Destroyer", 6, 14_400),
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
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static string[] Names(ShipIntelligenceViewModel vm) => vm.Pages.Rows.Select(r => r.Name).ToArray();

    // ------------------------------------------------------------------ the ship list

    [Fact]
    public Task The_ship_list_shows_a_page_and_sorts_all_ships_not_the_page() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        vm.Pages.PageSize = 2;

        Assert.Equal(6, vm.Pages.Count);
        Assert.Equal(3, vm.Pages.PageCount);
        Assert.Equal(2, vm.Pages.Rows.Count);

        // The most hit points first: the two at the top are the two of all six, and the order holds on the next page.
        vm.SortBy("HitPoints");
        Assert.True(vm.SortDescending);
        Assert.Equal(["Gamma", "Delta"], Names(vm));
        vm.Pages.NextCommand.Execute(null);
        Assert.Equal(["Eagle", "Flint"], Names(vm));

        // The same header again turns the order round and starts at the first page.
        vm.SortBy("HitPoints");
        Assert.False(vm.SortDescending);
        Assert.Equal(["Heron", "Gale"], Names(vm));
    });

    [Fact]
    public Task The_ship_list_filters_before_it_pages_and_says_so() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        vm.Pages.PageSize = 2;
        vm.Pages.NextCommand.Execute(null);
        Assert.False(vm.HasFilters);

        vm.ShowBB = false;
        vm.ShowCA = false;

        Assert.True(vm.HasFilters);
        Assert.Equal(2, vm.Pages.Count);
        Assert.False(vm.Pages.HasPages);
        Assert.Equal(["Gale", "Heron"], Names(vm)); // back on the first page: the second no longer exists
        Assert.StartsWith("2 ", vm.CountText);

        vm.SearchText = "her";
        Assert.Equal(["Heron"], Names(vm));

        vm.ClearFiltersCommand.Execute(null);
        Assert.False(vm.HasFilters);
        Assert.Equal(6, vm.Pages.Count);
    });

    // ------------------------------------------------------------------ an open ship

    [Fact]
    public Task The_tabs_of_a_ship_and_the_sections_choose_what_the_page_shows() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        Assert.Equal("List", vm.Body);

        Assert.True(vm.TryOpenShip("Gamma"));
        Assert.Equal("Profile", vm.Body);
        vm.Tab = ShipTab.Armament;
        Assert.Equal("Profile", vm.Body);
        vm.Tab = ShipTab.Equipment;
        Assert.Equal("Equipment", vm.Body); // the tab and the page of that name are one view
        vm.Tab = ShipTab.Overview;

        vm.Section = ShipSection.Equipment;
        Assert.Equal("Equipment", vm.Body);
        vm.Section = ShipSection.Comparison;
        Assert.Equal("Comparison", vm.Body);
        vm.Section = ShipSection.Statistics;
        Assert.Equal("Statistics", vm.Body);

        vm.Section = ShipSection.Database;
        vm.BackToListCommand.Execute(null);
        Assert.Equal("List", vm.Body);
    });

    [Fact]
    public Task The_overview_lists_the_facts_of_a_ship_under_headings_a_page_at_a_time() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        Assert.True(vm.TryOpenShip("Gamma"));

        Assert.Equal(6, vm.Tiles.Count);
        var headings = vm.FactPages.Items.Where(r => r.Tag == ShipIntelligenceViewModel.FactSectionTag).Select(r => r.Label).ToArray();
        Assert.Equal(["MAIN ARMAMENT", "MORE"], headings);
        Assert.Contains(vm.FactPages.Items, r => r.Label == "Hit points");
        Assert.Contains(vm.FactPages.Items, r => r.Label == "AP shell");
        Assert.Contains(vm.FactPages.Items, r => r.Label == "Consumables" && r.Value.Contains("Damage Control Party"));

        vm.FactPages.PageSize = 5;
        Assert.Equal(5, vm.FactPages.Rows.Count);
        Assert.True(vm.FactPages.HasPages);

        // A ship without guns has no armament heading, and nothing of the last ship is left.
        Assert.True(vm.TryOpenShip("Delta"));
        Assert.DoesNotContain(vm.FactPages.Items, r => r.Label == "MAIN ARMAMENT");
        Assert.False(vm.HasMainBattery);
    });

    [Fact]
    public Task The_armament_tab_shows_one_shell_at_a_time_with_its_penetration_curve() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        Assert.True(vm.TryOpenShip("Gamma"));
        vm.Tab = ShipTab.Armament;

        Assert.True(vm.HasMainBattery);
        Assert.Equal(ArmamentPart.Guns, vm.Part);
        Assert.Equal(["AP", "HE"], vm.Shells.Select(s => s.Kind));
        Assert.Equal("AP", vm.Shell?.Kind);
        Assert.True(vm.HasCurve);
        Assert.NotEmpty(vm.Curve.Single().Points);
        Assert.Contains(vm.Shell!.Rows, r => r.Label == "Overmatch");

        vm.ShowShellCommand.Execute(vm.Shells[1]);
        Assert.Equal("HE", vm.Shell?.Kind);
        Assert.Contains(vm.Shell!.Rows, r => r.Label == "Fire chance");
        Assert.DoesNotContain(vm.Shell.Rows, r => r.Label == "Overmatch"); // HE does not overmatch
    });

    [Theory]
    [InlineData("155 mm/60 3rd Year Type in a triple turret", "155 mm/60 3rd Year Type")]
    [InlineData("127 mm/38 Mk.12 on a Mk.30 mount", "127 mm/38 Mk.12")]
    [InlineData("100 mm/65 Type 98", "100 mm/65 Type 98")]
    public void A_gun_is_named_without_its_mount_where_the_line_counts_the_mounts(string name, string expected) =>
        Assert.Equal(expected, ShipIntelligenceViewModel.ShortGun(name));

    // ------------------------------------------------------------------ equipment, comparison

    [Fact]
    public Task Equipment_is_two_paged_lists_with_a_heading_for_every_part() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        Assert.True(vm.TryOpenShip("Gamma"));

        // Upgrades: a heading for each slot, its options under it.
        var upgrades = vm.UpgradePages.Items;
        Assert.Equal(2, upgrades.Count(u => u.IsHeader));
        Assert.Equal([true, false, false, true, false], upgrades.Select(u => u.IsHeader));
        Assert.Equal("Main battery survivability +50%", upgrades[1].Effects);
        Assert.Equal("No effects listed in the game data", upgrades[2].Effects);
        Assert.True(upgrades[4].ShipSpecific);

        // Modules, what they change, consumables: one list, each part under its heading.
        var lines = vm.EquipPages.Items;
        Assert.Equal(["MODULES", "MODULES CHANGE", "CONSUMABLES"], lines.Where(l => l.IsHeader).Select(l => l.Label));
        Assert.Contains(lines, l => l.A == "Hull (B)" && l.Tag == "top");
        Assert.Contains(lines, l => l.Label == "Hit points" && l.Strong);
        Assert.Contains(lines, l => l.A.Contains("Damage Control Party"));

        // A ship with nothing of all this says so under each heading instead of leaving a gap.
        Assert.True(vm.TryOpenShip("Delta"));
        Assert.Empty(vm.UpgradePages.Items);
        Assert.Contains(vm.EquipPages.Items, l => l.A == "The game data lists no modules for this ship.");
        Assert.Contains(vm.EquipPages.Items, l => l.A == "This ship has no consumables.");
    });

    [Fact]
    public Task The_comparison_pages_its_lines_and_stays_on_its_page_when_a_ship_is_added() => app.OnUi(async () =>
    {
        await LoadShips();
        var vm = new ShipIntelligenceViewModel(app.Host);
        foreach (var name in new[] { "Gamma", "Delta" })
        {
            Assert.True(vm.TryOpenShip(name));
            vm.AddCurrentToComparisonCommand.Execute(null);
        }
        Assert.Equal(vm.ComparisonRows.Count, vm.ComparePages.Count);
        vm.ComparePages.PageSize = 4;
        Assert.True(vm.ComparePages.HasPages);
        vm.ComparePages.NextCommand.Execute(null);
        var second = vm.ComparePages.Rows.Select(r => r.Label).ToArray();

        Assert.True(vm.TryOpenShip("Eagle"));
        vm.AddCurrentToComparisonCommand.Execute(null);

        Assert.Equal(second, vm.ComparePages.Rows.Select(r => r.Label));
        Assert.Equal(3, vm.ComparePages.Items.Single(r => r.Label == "Hit points").Cells.Count); // a heading line has no cells
    });

    [Fact]
    public Task Your_battles_in_a_ship_open_the_battle_history_with_the_ship_in_its_find_box() => app.OnUi(async () =>
    {
        await LoadShips();
        // The Ships page is not shown here: showing it starts a look at the game folder in the background, which
        // the next test's own ship data would run into.
        var shell = new ShellViewModel(app.Host);
        Assert.NotEqual(ViewModels.Page.History, shell.SelectedPage);
        Assert.True(shell.Ships.TryOpenShip("Gamma"));

        shell.Ships.OpenBattlesCommand.Execute(null);

        Assert.Equal(ViewModels.Page.History, shell.SelectedPage);
        Assert.Equal("Gamma", shell.History.FindText);
    });

    // ------------------------------------------------------------------ layout pieces

    private static Border Block(double height, bool fill = false)
    {
        var block = fill ? new Border { MinHeight = height } : new Border { Height = height };
        if (fill) FitDeck.SetFill(block, true);
        return block;
    }

    private static void Lay(FrameworkElement panel, double width, double height)
    {
        panel.Measure(new Size(width, height));
        panel.Arrange(new Rect(0, 0, width, height));
    }

    [Fact]
    public Task Blocks_that_do_not_fit_under_each_other_follow_on_further_pages() => app.OnUi(() =>
    {
        var deck = new FitDeck();
        foreach (var height in new[] { 60.0, 80, 50 }) deck.Children.Add(Block(height));

        Lay(deck, 200, 300);
        Assert.False(deck.HasPages);
        Assert.All(deck.Children.Cast<UIElement>(), c => Assert.Equal(Visibility.Visible, c.Visibility));

        // 150 high: the first two make a page, the third follows whole on the next.
        Lay(deck, 200, 150);
        Assert.True(deck.HasPages);
        Assert.Equal("1 / 2", deck.PageText);
        Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Hidden], deck.Children.Cast<UIElement>().Select(c => c.Visibility));
        Assert.False(deck.PreviousCommand.CanExecute(null));

        deck.NextCommand.Execute(null);
        Lay(deck, 200, 150);
        Assert.Equal("2 / 2", deck.PageText);
        Assert.Equal([Visibility.Hidden, Visibility.Hidden, Visibility.Visible], deck.Children.Cast<UIElement>().Select(c => c.Visibility));
        Assert.False(deck.NextCommand.CanExecute(null));

        // A page that no longer exists (the window grew) shows the last one there is.
        Lay(deck, 200, 300);
        Assert.False(deck.HasPages);
        Assert.All(deck.Children.Cast<UIElement>(), c => Assert.Equal(Visibility.Visible, c.Visibility));
    });

    [Fact]
    public Task A_filling_block_takes_the_height_its_page_has_left_and_counts_with_its_least() => app.OnUi(() =>
    {
        var deck = new FitDeck();
        var head = Block(40);
        var chart = Block(50, fill: true);
        deck.Children.Add(head);
        deck.Children.Add(chart);

        Lay(deck, 200, 200);
        Assert.False(deck.HasPages);
        Assert.Equal(160, chart.ActualHeight, 3);

        // Too low for the head and the least of the chart: the chart has the next page to itself.
        Lay(deck, 200, 80);
        Assert.True(deck.HasPages);
        deck.Page = 1;
        Lay(deck, 200, 80);
        Assert.Equal(Visibility.Visible, chart.Visibility);
        Assert.Equal(80, chart.ActualHeight, 3);
    });

    [Fact]
    public Task A_row_says_whether_one_of_its_blocks_has_stepped_out() => app.OnUi(() =>
    {
        var row = new FitRow { MinItemWidth = 100 };
        var blocks = new[] { new Border(), new Border(), new Border() };
        FitRow.SetStepOut(blocks[1], 1);
        FitRow.SetStepOut(blocks[2], 2);
        foreach (var b in blocks) row.Children.Add(b);

        Lay(row, 320, 100);
        Assert.True(row.AllShown);

        // Too narrow for three: the block with the highest step-out goes, and a choice of parts can now be offered.
        Lay(row, 250, 100);
        Assert.False(row.AllShown);
        Assert.Equal(2, row.ShownCount);
        Assert.Equal(Visibility.Hidden, blocks[2].Visibility);

        Lay(row, 320, 100);
        Assert.True(row.AllShown);
    });

    [Theory]
    [InlineData(100, 24, 4)]
    [InlineData(95.6, 24, 4)]  // half a pixel short of four lines is four lines
    [InlineData(10, 24, 1)]    // never none: a list is not empty for want of room
    [InlineData(100, 0, 1)]
    public void A_list_of_lines_holds_the_whole_lines_its_height_has_room_for(double height, double line, int expected) =>
        Assert.Equal(expected, LineFit.Lines(height, line));

    [Fact]
    public void A_mount_fires_into_its_sector_without_its_dead_zones()
    {
        // 300° of training, nothing in the way: one part, the whole sector.
        var free = new GunMount("HP_AGM_1", 3, -150, 150, []);
        Assert.Equal([(-150.0, 300.0)], FiringArcs.FreeParts(free));

        // The superstructure blocks 40° in the middle: two parts, 260° together.
        var blocked = new GunMount("HP_AGM_2", 3, -150, 150, [new SectorRange(-20, 20)]);
        var parts = FiringArcs.FreeParts(blocked);
        Assert.Equal(2, parts.Count);
        Assert.Equal(260, parts.Sum(p => p.Width), 3);
        Assert.Equal(blocked.Arc, parts.Sum(p => p.Width), 3);
    }
}
