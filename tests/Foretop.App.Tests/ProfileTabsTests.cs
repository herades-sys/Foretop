using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.Charts;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// An open player profile: its tabs (Overview, Ships, Best ships, Battles together), the day charts from Foretop's
/// own snapshots, the ship table with its filters, sort order, pages and export, and the layout at both window sizes.
/// </summary>
[Collection("App")]
public class ProfileTabsTests(AppFixture app)
{
    private const long Anvil = TestShips.Anvil, Birch = TestShips.Birch, Cedar = TestShips.Cedar, Dune = TestShips.Dune;
    private static int _account = 610_000_000;

    private static StatTotals Totals(int battles, int wins, long damagePerBattle = 40_000) =>
        new(battles, wins, battles - wins, 0, battles * damagePerBattle, battles * 1_000L, battles, battles / 3, battles / 10);

    private Task GameData() => TestShips.LoadAsync(app);

    private static readonly DateTimeOffset LastBattle = new(2026, 11, 20, 18, 0, 0, TimeSpan.Zero);

    /// <summary>A player with four ships (and one the ship data does not know), each test a new account.</summary>
    private static PlayerSummary Player(string name = "Halvard", long? account = null) => new()
    {
        Name = name, Relation = 1, AccountId = account ?? Interlocked.Increment(ref _account), State = LoadState.Ready, ClanTag = "NOR",
        Overall = new StatTotals(1_000, 560, 430, 10, 60_000_000, 1_500_000, 900, 400, 250), Pr = 1_800, DamageRatio = 1.25,
        Ranked = Totals(40, 24),
        CreatedAt = new DateTimeOffset(2019, 3, 4, 0, 0, 0, TimeSpan.Zero), LastBattleAt = LastBattle,
        Recent7 = new RecentStats(Totals(4, 1), DateTimeOffset.UtcNow.AddDays(-7)),
        Ships =
        [
            new ShipPerformance(Anvil, Totals(300, 180, 80_000), 2_100, LastBattle),
            new ShipPerformance(Birch, Totals(120, 54, 30_000), 1_200, LastBattle.AddDays(-40)),
            new ShipPerformance(Cedar, Totals(40, 22, 35_000), 1_500, LastBattle.AddDays(-400)),
            new ShipPerformance(Dune, Totals(6, 5, 50_000), 2_600, null),
            new ShipPerformance(999_999, Totals(3, 1), null, null),
        ],
    };

    /// <summary>A stored look at an account on a day in the past (the store itself only writes the present).</summary>
    private void Snapshot(long account, int daysAgo, StatTotals t, int hour = 12)
    {
        using var c = app.Host.Database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO player_snapshots(region, account_id, taken_at, battles, wins, damage, xp, frags, survived, planes)
            VALUES ($r, $a, $t, $b, $w, $d, $x, $f, $s, $p)
            """;
        cmd.Parameters.AddWithValue("$r", Region.Eu.ToString());
        cmd.Parameters.AddWithValue("$a", account);
        cmd.Parameters.AddWithValue("$t", new DateTimeOffset(DateTime.Today.AddDays(-daysAgo).AddHours(hour)).ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$b", t.Battles);
        cmd.Parameters.AddWithValue("$w", t.Wins);
        cmd.Parameters.AddWithValue("$d", t.Damage);
        cmd.Parameters.AddWithValue("$x", t.Xp);
        cmd.Parameters.AddWithValue("$f", t.Frags);
        cmd.Parameters.AddWithValue("$s", t.Survived);
        cmd.Parameters.AddWithValue("$p", t.PlanesKilled);
        cmd.ExecuteNonQuery();
    }

    private ProfileViewModel Profile() => new(app.Host) { AskSavePath = _ => null, Copy = _ => { } };

    // ------------------------------------------------------------------ the parts on their own

    [Fact]
    public void The_days_seen_are_the_last_look_of_each_day_and_what_was_played_since()
    {
        var day = DateTime.Today.AddDays(-10);
        PlayerSnapshot At(int dayOffset, int hour, StatTotals t) => new(new DateTimeOffset(day.AddDays(dayOffset).AddHours(hour)), t);

        var days = ProfileHistory.Days(
        [
            At(0, 9, Totals(100, 50)),
            At(0, 21, Totals(104, 53)),  // the later look of the same day counts
            At(3, 12, Totals(110, 55)),  // three days later: what was played since covers them all
            At(4, 12, Totals(0, 0)),     // an account without battles is no day
            At(5, 12, Totals(90, 45)),   // totals went down (statistics reset): nothing "played since"
            At(6, 12, Totals(95, 50)),
        ]);

        Assert.Equal(new[] { day, day.AddDays(3), day.AddDays(5), day.AddDays(6) }, days.Select(d => d.Day));
        Assert.Null(days[0].Since);
        Assert.Null(days[0].Before);
        Assert.Equal(104, days[0].Totals.Battles);
        Assert.Equal((6, 2, day), (days[1].Since!.Battles, days[1].Since!.Wins, days[1].Before!.Value));
        Assert.Null(days[2].Since);
        Assert.Equal((5, 5), (days[3].Since!.Battles, days[3].Since!.Wins));
        Assert.Equal(1, ProfileHistory.Axis(day.AddDays(1)) - ProfileHistory.Axis(day));
        Assert.Empty(ProfileHistory.Days([]));
    }

    [Fact]
    public void A_table_sort_turns_on_the_same_column_and_starts_figures_with_the_largest()
    {
        var rows = new (string Name, int? Battles)[] { ("b", 5), ("a", null), ("c", 9), ("d", 5) };
        var sort = new TableSort<(string Name, int? Battles)>("Battles", true,
            key => key switch { "Name" => r => r.Name, "Battles" => r => r.Battles, _ => null }, key => key == "Battles");

        Assert.Equal(new[] { "c", "b", "d", "a" }, sort.Apply(rows).Select(r => r.Name)); // equal ones as listed, no value last
        Assert.True(sort.Toggle("Battles"));
        Assert.Equal(("Battles", false), (sort.Key, sort.Descending));
        Assert.Equal(new[] { "b", "d", "c", "a" }, sort.Apply(rows).Select(r => r.Name));
        Assert.True(sort.Toggle("Name"));
        Assert.Equal(("Name", false), (sort.Key, sort.Descending)); // a name starts with A
        Assert.Equal(new[] { "a", "b", "c", "d" }, sort.Apply(rows).Select(r => r.Name));
        Assert.True(sort.Toggle("Battles"));
        Assert.True(sort.Descending); // a figure starts with the largest
        Assert.False(sort.Toggle("Unknown"));
        Assert.Equal(("Battles", true), (sort.Key, sort.Descending));
        sort.Toggle("Name");
        sort.Reset();
        Assert.Equal(("Battles", true), (sort.Key, sort.Descending));
    }

    [Fact]
    public void The_ship_file_has_one_line_per_ship_in_a_format_every_program_reads()
    {
        var known = new ShipStatRow(new ShipPerformance(1, new StatTotals(8, 5, 3, 0, 500_004, 9_000, 10, 4, 0), 1234.6, new DateTimeOffset(2026, 3, 9, 12, 0, 0, TimeSpan.Zero)),
            new ShipInfo(1, "Say \"Yes\", Minister", 9, ShipClass.Cruiser, "uk", false, false, null, null));
        var unlisted = new ShipStatRow(new ShipPerformance(77, new StatTotals(0, 0, 0, 0, 0, 0, 0, 0, 0), null, null), null);

        var lines = ProfileViewModel.ShipsCsv([known, unlisted]).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("ship,tier,class,battles,win_rate,avg_damage,avg_xp,avg_frags,pr,last_battle", lines[0]);
        Assert.Equal("\"Say \"\"Yes\"\", Minister\",9,Cruiser,8,62.5,62501,1125,1.25,1235," + known.LastBattle!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), lines[1]);
        Assert.Equal("\"Unlisted ship 77\",,,0,,,,,,", lines[2]);
        Assert.Equal(3, lines.Length);
    }

    // ------------------------------------------------------------------ the view model

    [Fact]
    public Task An_open_profile_shows_its_figures_as_tiles() => app.OnUi(async () =>
    {
        await GameData();
        var c = CultureInfo.CurrentCulture;
        var profile = Profile();
        profile.Show(Player(), Region.Eu);

        Assert.True(profile.HasPlayer);
        Assert.Equal(("Halvard", "[NOR]", "EU"), (profile.DisplayName, profile.ClanTag, profile.Server));
        Assert.Equal(new[] { "VICTORIES", "DEFEATS", "WIN RATE", "AVG DAMAGE", "AVG EXPERIENCE", "AVG FRAGS", "SURVIVAL", "PLANES", "RANKED", "PERSONAL RATING" },
            profile.Tiles.Select(t => t.Label));
        ProfileTile Tile(string label) => profile.Tiles.Single(t => t.Label == label);
        Assert.Equal((560.ToString("N0", c), $"of {1_000.ToString("N0", c)} battles"), (Tile("VICTORIES").Value, Tile("VICTORIES").Sub));
        Assert.Equal(430.ToString("N0", c), Tile("DEFEATS").Value);
        Assert.Contains("10 draws", Tile("DEFEATS").Sub);
        Assert.Equal(56.0.ToString("0.0", c) + "%", Tile("WIN RATE").Value);
        Assert.Equal(60_000.ToString("N0", c), Tile("AVG DAMAGE").Value);
        Assert.Equal(1.25.ToString("P0", c) + " of expected", Tile("AVG DAMAGE").Sub);
        Assert.Equal(40.ToString("N0", c), Tile("RANKED").Value);
        Assert.Equal(1_800.ToString("N0", c), Tile("PERSONAL RATING").Value);
        Assert.Equal(RatingScale.Label(RatingScale.Step(1_800, RatingMetric.PersonalRating)!.Value), Tile("PERSONAL RATING").Sub);
        // The three figures a narrow window keeps, and the origin of each as its tooltip.
        Assert.Equal(new[] { "VICTORIES", "WIN RATE", "PERSONAL RATING" }, profile.Tiles.Where(t => t.StepOut == 0).Select(t => t.Label));
        Assert.All(profile.Tiles, t => Assert.False(string.IsNullOrWhiteSpace(t.Tip)));

        // What Foretop saw lately: the last week in figures, the four weeks not yet.
        Assert.Equal(new[] { "7 days", "28 days" }, profile.RecentLines.Select(l => l.Label));
        Assert.StartsWith("4 battles", profile.RecentLines[0].Text);
        Assert.Null(profile.RecentLines[0].WinRateRated); // four battles are too few for a colour
        Assert.Equal("not seen long enough", profile.RecentLines[1].Text);

        // A hidden profile has no figures.
        profile.Show(new PlayerSummary { Name = "Shy", Relation = 1, AccountId = 5, State = LoadState.Hidden, Hidden = true }, Region.Eu);
        Assert.Empty(profile.Tiles);
        Assert.Empty(profile.RecentLines);
        Assert.Contains("hidden", profile.Message);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task The_day_charts_come_from_the_days_foretop_saw_the_player() => app.OnUi(async () =>
    {
        await GameData();
        var player = Player();
        var account = player.AccountId!.Value;
        var profile = Profile();

        // Never seen before: the charts say why they are empty.
        profile.Show(player, Region.Eu);
        Assert.Equal("not seen by Foretop before", profile.HistoryNote);
        Assert.Empty(profile.WinRateSeries);
        Assert.Empty(profile.BattleColumns);
        Assert.Contains("Wargaming publishes no history", profile.HistoryEmpty);

        // Seen on four days: two of them longer ago than four weeks.
        Snapshot(account, 60, Totals(900, 495));
        Snapshot(account, 40, Totals(940, 520));
        Snapshot(account, 9, Totals(980, 545));
        Snapshot(account, 2, Totals(1_000, 560));
        profile.Show(player, Region.Eu);

        Assert.Equal(HistoryRange.Last28Days, profile.Range);
        Assert.StartsWith("seen on 4 days since ", profile.HistoryNote);
        Assert.Equal(2, Assert.Single(profile.WinRateSeries).Points.Count);
        Assert.Equal(2, Assert.Single(profile.DamageSeries).Points.Count);
        Assert.Equal(new[] { 40.0, 20.0 }, profile.BattleColumns.Select(b => b.Value)); // each since the day seen before
        Assert.Equal(new[] { 62.5, 75.0 }, profile.RecentColumns.Select(b => b.Value));
        Assert.Equal(27, profile.AxisTo - profile.AxisFrom);
        Assert.Equal(ProfileHistory.Axis(DateTime.Today), profile.AxisTo);
        Assert.Equal(56.0, profile.OverallWinRate!.Value, 6);
        Assert.All(profile.BattleColumns, b => Assert.Contains("since", b.Tip));

        // Everything stored.
        profile.SetRangeCommand.Execute(HistoryRange.Stored);
        Assert.Equal(4, profile.WinRateSeries[0].Points.Count);
        Assert.Equal(new[] { 40.0, 40.0, 20.0 }, profile.BattleColumns.Select(b => b.Value));
        Assert.Equal(60, profile.AxisTo - profile.AxisFrom);

        // Seen on one day of the last four weeks only: the chart points at the stored history.
        var other = Player("Tidewright");
        Snapshot(other.AccountId!.Value, 50, Totals(500, 250));
        Snapshot(other.AccountId!.Value, 3, Totals(520, 262));
        profile.SetRangeCommand.Execute(HistoryRange.Last28Days);
        profile.Show(other, Region.Eu);
        Assert.Empty(profile.WinRateSeries);
        Assert.Single(profile.BattleColumns);
        Assert.Contains("Stored history", profile.HistoryEmpty);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task The_ship_table_filters_sorts_and_turns_pages() => app.OnUi(async () =>
    {
        await GameData();
        var c = CultureInfo.CurrentCulture;
        var profile = Profile();
        profile.ClearShipFilterCommand.Execute(null);
        profile.Show(Player(), Region.Eu);
        var pages = profile.ShipPages;

        // Every ship, the most played first.
        Assert.Equal(new[] { "Anvil", "Birch", "Cedar", "Dune", "Unlisted ship 999999" }, pages.Items.Select(r => r.ShipName));
        Assert.Equal(("Battles", true), (profile.ShipSortKey, profile.ShipSortDescending));
        Assert.Equal("5 ships", profile.ShipCountText);
        Assert.False(profile.IsShipFilterActive);
        Assert.Equal(new[] { 300.0, 120.0, 40.0, 6.0 }, profile.ShipDots.Select(d => d.X)); // a dot from five battles, for ships with a class

        // A click on a column sorts all ships; the view is told to mark the column.
        var marked = 0;
        profile.ShipSortChanged += () => marked++;
        profile.SortShipsBy("Pr");
        Assert.Equal(new[] { "Dune", "Anvil", "Cedar", "Birch", "Unlisted ship 999999" }, pages.Items.Select(r => r.ShipName)); // no rating comes last
        profile.SortShipsBy("Pr");
        Assert.Equal("Birch", pages.Items[0].ShipName);
        Assert.Equal("Unlisted ship 999999", pages.Items[^1].ShipName);
        profile.SortShipsBy("ShipName");
        Assert.Equal(("ShipName", false), (profile.ShipSortKey, profile.ShipSortDescending));
        Assert.Equal("Anvil", pages.Items[0].ShipName);
        profile.SortShipsBy("NoSuchColumn");
        Assert.Equal(3, marked);
        profile.SortShipsBy("Battles");

        // The pages of a small table.
        pages.PageSize = 2;
        Assert.Equal(new[] { "Anvil", "Birch" }, pages.Rows.Select(r => r.ShipName));
        pages.NextCommand.Execute(null);
        Assert.Equal(new[] { "Cedar", "Dune" }, pages.Rows.Select(r => r.ShipName));
        pages.PageSize = 18;

        // Fewest battles, a part of the name, a class and a tier; they add up.
        profile.ShipMin = profile.ShipMinOptions.Single(o => o.Value == 10);
        Assert.Equal(new[] { "Anvil", "Birch", "Cedar" }, pages.Items.Select(r => r.ShipName));
        Assert.True(profile.IsShipFilterActive);
        Assert.Equal("3 of 5 ships", profile.ShipCountText);
        Assert.Contains($"{460.ToString("N0", c)} battles", profile.ShipFilterSummary);
        profile.ShipFind = " IR ";
        Assert.Equal("Birch", Assert.Single(pages.Items).ShipName);
        profile.ShipFind = "";
        profile.ClassChips.Single(chip => chip.Value == (int)ShipClass.Battleship).IsChecked = true;
        Assert.Equal("Anvil", Assert.Single(pages.Items).ShipName);
        profile.TierChips.Single(chip => chip.Value == 10).IsChecked = true;
        Assert.Empty(pages.Items);
        Assert.Equal("No ship matches the filters.", profile.ShipsEmpty);
        Assert.Empty(profile.ShipDots);

        profile.ClearShipFilterCommand.Execute(null);
        Assert.Equal(5, pages.Count);
        Assert.Null(profile.ShipsEmpty);
        Assert.Equal(("", 0), (profile.ShipFind, profile.ShipMin.Value));

        // By class and by tier on the Overview: the share of the battles, the largest first by class, the highest tier first.
        Assert.Equal(new[] { "Battleships", "Destroyers", "Cruisers", "Aircraft carriers" }, profile.ClassShares.Select(s => s.Label));
        Assert.Equal(1.0, profile.ClassShares[0].BarScale);
        Assert.Equal(new[] { 120, 306, 40 }, profile.TierShares.Select(s => s.Battles)); // tier X, VIII (two ships), VI
        Assert.Null(profile.ClassShares[3].WinRateRated); // six battles are too few for a colour
        Assert.Null(profile.SharesEmpty);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task An_account_without_a_battle_says_so_in_place_of_empty_figures() => app.OnUi(async () =>
    {
        await GameData();
        var profile = Profile();
        var fresh = new PlayerSummary
        {
            Name = "Fresh", Relation = 1, AccountId = Interlocked.Increment(ref _account), State = LoadState.Ready,
            Overall = Totals(0, 0), CreatedAt = new DateTimeOffset(2026, 6, 5, 0, 0, 0, TimeSpan.Zero), Ships = [],
        };

        // Wargaming answered, and the answer is an account that never fought: the page says so, also in its empty cards.
        profile.Show(fresh, Region.Eu);
        Assert.Contains("no battles on record", profile.Message);
        Assert.Equal("No Random battles to chart.", profile.HistoryEmpty);
        Assert.Equal("No ship has a Random battle.", profile.SharesEmpty);
        Assert.Empty(profile.ClassShares);

        // Battles, but none of them Random: the page is about Random battles.
        profile.Show(fresh with { LastBattleAt = LastBattle }, Region.Eu);
        Assert.Contains("no Random battles", profile.Message);
        Assert.DoesNotContain("on record", profile.Message);

        // A hidden profile keeps its own words, a player with battles has none of this.
        Assert.Null(ProfileViewModel.NoBattlesNote(fresh with { Hidden = true }));
        profile.Show(Player(), Region.Eu);
        Assert.Null(profile.Message);
        Assert.Null(profile.SharesEmpty);
        Assert.Contains("Wargaming publishes no history", profile.HistoryEmpty);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task A_profile_opened_before_the_ship_data_takes_its_ships_once_they_arrive() => app.OnUi(async () =>
    {
        await GameData();
        const long elm = 910_077; // a ship no build so far has
        var profile = Profile();
        profile.Show(Player() with { Ships = [new ShipPerformance(elm, Totals(50, 30), 1_500, LastBattle)] }, Region.Eu);
        Assert.Empty(profile.ClassShares);
        Assert.Empty(profile.TierShares);
        Assert.Equal("The ships' tiers and classes are not loaded yet.", profile.SharesEmpty);

        // The ship data arrives (as it does some seconds after the start): the profile on screen takes it.
        await TestShips.LoadAsync(app, TestShips.Ship("PXSC977_Elm", elm, "Cruiser", 7));
        Assert.Equal("Cruisers", Assert.Single(profile.ClassShares).Label);
        Assert.Equal(50, Assert.Single(profile.TierShares).Battles);
        Assert.Null(profile.SharesEmpty);
        Assert.Equal("Elm", Assert.Single(profile.ShipPages.Items).ShipName);

        await GameData(); // the four ships again, for the tests that follow
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task Export_saves_the_ships_listed_and_the_head_copies_name_and_account() => app.OnUi(async () =>
    {
        await GameData();
        var profile = Profile();
        profile.ClearShipFilterCommand.Execute(null);
        var player = Player();
        profile.Show(player, Region.Eu);
        var file = Path.Combine(app.DataDir, $"ships-{Guid.NewGuid():N}.csv");
        string? suggested = null;
        profile.AskSavePath = name => { suggested = name; return file; };

        profile.ShipMin = profile.ShipMinOptions.Single(o => o.Value == 100);
        profile.SortShipsBy("ShipName");
        profile.SortShipsBy("ShipName"); // Z first
        profile.ExportCommand.Execute(null);

        Assert.Equal($"foretop-ships-Halvard-{DateTime.Now:yyyyMMdd}.csv", suggested);
        var lines = File.ReadAllLines(file);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("\"Birch\",10,Destroyer,120,45,30000,", lines[1]);
        Assert.StartsWith("\"Anvil\",8,Battleship,300,60,80000,", lines[2]);
        Assert.Null(profile.Message);

        // Nothing listed: nothing to save, and the page says so instead of writing an empty file.
        File.Delete(file);
        profile.ShipFind = "no such ship";
        profile.ExportCommand.Execute(null);
        Assert.False(File.Exists(file));
        Assert.Contains("nothing to export", profile.Message);

        // A cancelled file window changes nothing.
        profile.ClearShipFilterCommand.Execute(null);
        profile.AskSavePath = _ => null;
        profile.ExportCommand.Execute(null);
        Assert.False(File.Exists(file));

        // A folder in place of a file: the error is shown, not thrown.
        profile.AskSavePath = _ => app.DataDir;
        profile.ExportCommand.Execute(null);
        Assert.Contains("could not be saved", profile.Message);

        var copied = new List<string>();
        profile.Copy = copied.Add;
        profile.CopyNameCommand.Execute(null);
        profile.CopyAccountIdCommand.Execute(null);
        Assert.Equal(new[] { "Halvard", player.AccountId!.Value.ToString(CultureInfo.InvariantCulture) }, copied);
        app.Host.PlayerLists.ClearViewed();
    });

    [Fact]
    public Task A_ship_opens_in_ship_intelligence_and_another_player_starts_on_the_overview() => app.OnUi(async () =>
    {
        await GameData();
        var profile = Profile();
        var player = Player();
        profile.Show(player, Region.Eu);

        // A double-click on a ship asks the shell for it by name; a ship the game data does not have is explained.
        var asked = new List<string>();
        profile.ShipOpener = name => { asked.Add(name); return name == "Anvil"; };
        profile.OpenShipCommand.Execute(profile.ShipPages.Items.Single(r => r.ShipName == "Anvil"));
        Assert.Null(profile.Message);
        profile.OpenShipCommand.Execute(profile.ShipPages.Items.Single(r => r.ShipName == "Birch"));
        Assert.Contains("Ship Intelligence has no data for Birch", profile.Message);
        profile.OpenShipCommand.Execute(profile.ShipPages.Items.Single(r => r.Ship is null)); // no ship behind the row: nothing to open
        Assert.Equal(new[] { "Anvil", "Birch" }, asked);

        // The tab and the ship name typed stay over a refresh of the same player …
        profile.Tab = ProfileTab.Ships;
        profile.ShipFind = "an";
        profile.Show(player, Region.Eu);
        Assert.Equal((ProfileTab.Ships, "an"), (profile.Tab, profile.ShipFind));
        Assert.True(profile.ShowShips);
        // … and another player starts on the Overview with every ship.
        profile.Show(Player("Tidewright"), Region.Eu);
        Assert.Equal((ProfileTab.Overview, ""), (profile.Tab, profile.ShipFind));
        Assert.True(profile.ShowOverview);

        // Back to the lists: the next profile starts on the Overview too.
        profile.Tab = ProfileTab.Battles;
        profile.CloseCommand.Execute(null);
        Assert.False(profile.HasPlayer);
        Assert.Equal((ProfileTab.Overview, ""), (profile.Tab, profile.DisplayName));
        app.Host.PlayerLists.ClearViewed();
    });

    /// <summary>A recorded battle of "Me" with the mate on one side or the other.</summary>
    private BattleRecord Battle(string time, string map, string mate, int relation, double? mateWinRate)
    {
        var json = $$"""
            {"matchGroup":"pvp","mapDisplayName":"{{map}}","dateTime":"{{time}}","playersPerTeam":1,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":{{Anvil}},"relation":{{relation}},"id":2,"name":"{{mate}}"}]}
            """;
        Assert.True(ArenaInfoParser.TryParse(json, out var info, out var error), error);
        var summary = mateWinRate is double wr
            ? BattleSummaryCodec.Serialize([new PlayerSummary { Name = mate, Relation = relation, ShipId = Anvil, Overall = Totals(1_000, (int)(wr * 10)), Pr = 1_450 }])
            : null;
        app.Host.History.Upsert(info!.BattleKey, Region.Eu, info.StartedAt, info.MatchGroup, info.MapName, "Me", info.RawJson, summary, "live");
        return app.Host.History.GetByKey(info.BattleKey)!;
    }

    [Fact]
    public Task The_battles_together_list_the_recorded_battles_with_the_player() => app.OnUi(async () =>
    {
        var c = CultureInfo.CurrentCulture;
        var mate = "Mate_" + Guid.NewGuid().ToString("N")[..8];
        var records = new[]
        {
            Battle("03.11.2026 20:00:00", "Profile Strait", mate, 1, 52.0),
            Battle("04.11.2026 20:00:00", "Profile Atoll", mate, 2, 53.0),
            Battle("05.11.2026 20:00:00", "Profile Bay", mate, 2, null),
        };
        try
        {
            var profile = Profile();
            profile.Show(Player(mate), Region.Eu);
            Assert.Equal("Battles together", profile.BattlesTabText); // read off the UI thread: not there at once
            for (var wait = 0; wait < 200 && !profile.HasEncounters; wait++) await Task.Delay(10);

            // The newest first, with the side and the statistics of the time.
            var pages = profile.EncounterPages;
            Assert.Equal("Battles together (3)", profile.BattlesTabText);
            Assert.Equal(records.Reverse().Select(r => r.Id), pages.Items.Select(r => r.BattleId));
            Assert.Equal(new[] { "Against you", "Against you", "With you" }, pages.Items.Select(r => r.Side));
            Assert.EndsWith("· Profile Bay", pages.Items[0].Battle);
            Assert.Equal(new[] { "—", $"{53.0.ToString("0.0", c)}% WR · PR 1450", $"{52.0.ToString("0.0", c)}% WR · PR 1450" }, pages.Items.Select(r => r.StatsAtTheTime));
            Assert.Equal(("When", true), (profile.EncounterSortKey, profile.EncounterSortDescending));

            // A column sorts every battle; a name starts with A, the date with the newest.
            profile.SortEncountersBy("Side");
            Assert.Equal(("Side", false), (profile.EncounterSortKey, profile.EncounterSortDescending));
            Assert.Equal(new[] { "Against you", "Against you", "With you" }, pages.Items.Select(r => r.Side));
            profile.SortEncountersBy("Side");
            Assert.Equal("With you", pages.Items[0].Side);
            profile.SortEncountersBy("When");
            Assert.Equal(records[2].Id, pages.Items[0].BattleId);
            profile.SortEncountersBy("StatsAtTheTime"); // no such order: nothing changes
            Assert.Equal(("When", true), (profile.EncounterSortKey, profile.EncounterSortDescending));

            // A double-click asks the shell for the battle.
            var asked = new List<long>();
            profile.BattleRequested += asked.Add;
            profile.OpenEncounterCommand.Execute(pages.Items[1]);
            profile.OpenEncounterCommand.Execute(null);
            Assert.Equal(new[] { records[1].Id }, asked);

            // On screen the table pages instead of scrolling.
            profile.Tab = ProfileTab.Battles;
            await Shown(new ProfileView { DataContext = profile }, new Size(1008, 600), view =>
            {
                var grid = Assert.IsType<DataGrid>(view.FindName("EncountersGrid"));
                Assert.True(grid.IsVisible);
                Assert.Equal(3, grid.Items.Count);
                Assert.Equal("DATE ↓", grid.Columns[0].Header);
                var scroller = Descendants(grid).OfType<ScrollViewer>().First();
                Assert.Equal((0, 0), (scroller.ScrollableHeight, scroller.ScrollableWidth));
            });
        }
        finally
        {
            foreach (var r in records) app.Host.History.Delete(r.Id);
            app.Host.PlayerLists.ClearViewed();
        }
    });

    // ------------------------------------------------------------------ on screen

    [Fact]
    public Task Even_rows_share_the_height_and_the_last_steps_out_where_it_is_short() => app.OnUi(async () =>
    {
        var rows = new EvenRows { MinRowHeight = 100, Gap = 10, Children = { new Border(), new Border(), new Border() } };

        await Shown(rows, new Size(300, 330), panel =>
        {
            Assert.Equal(3, panel.ShownCount);
            Assert.All(panel.Children.OfType<Border>(), b => Assert.Equal(103.33, b.ActualHeight, 2));
        });
        rows = new EvenRows { MinRowHeight = 100, Gap = 10, Children = { new Border(), new Border(), new Border() } };
        await Shown(rows, new Size(300, 300), panel =>
        {
            Assert.Equal(2, panel.ShownCount);
            Assert.Equal(new[] { 145.0, 145.0 }, panel.Children.OfType<Border>().Take(2).Select(b => b.ActualHeight));
            Assert.NotEqual(Visibility.Visible, panel.Children[2].Visibility);
        });
        rows = new EvenRows { MinRowHeight = 100, Gap = 10, Children = { new Border(), new Border() } };
        await Shown(rows, new Size(300, 60), panel => Assert.Equal(1, panel.ShownCount)); // the first row always stays
    });

    [Fact]
    public Task The_charts_draw_whole_rows_and_nothing_where_there_is_no_room() => app.OnUi(async () =>
    {
        var bars = Enumerable.Range(1, 10).Select(i => new ChartBar($"Ship {i}", i, i.ToString(CultureInfo.InvariantCulture))).ToList();
        var chart = new BarChart { Items = bars };
        chart.Measure(new Size(300, 100));
        Assert.Equal(88, chart.DesiredSize.Height); // four rows of 22: the fifth would be cut through
        chart.Measure(new Size(300, double.PositiveInfinity));
        Assert.Equal(220, chart.DesiredSize.Height);

        // A card squeezed to almost nothing while a window opens: the charts draw nothing rather than fail.
        foreach (var size in new[] { new Size(4, 4), new Size(60, 20), new Size(420, 180) })
        {
            var columns = new ColumnChart { Items = new[] { new ChartColumn(1, 5, null, "one"), new ChartColumn(3, 2, null, "two") }, From = 0, To = 5, Reference = 3.0, ReferenceLabel = "overall" };
            var dots = new ScatterChart { Items = new[] { new ChartDot(5, 50, Brushes.White, "a"), new ChartDot(500, 60, Brushes.White, "b") }, LogX = true, XTitle = "battles" };
            await Shown(new Grid { Children = { columns, dots, new ColumnChart { EmptyText = "" }, new ColumnChart(), new LineChart { Area = true } } }, size, _ => { });
        }
    });

    [Fact]
    public Task Every_tab_of_a_profile_fits_the_page_without_scrolling() => app.OnUi(async () =>
    {
        await GameData();
        var player = Player() with
        {
            Ships = Enumerable.Range(0, 60).Select(i => new ShipPerformance(i % 4 == 0 ? Anvil : 800_000 + i, Totals(20 + 5 * i, 10 + 3 * i), 900 + 20 * i, LastBattle.AddDays(-i))).ToList(),
        };
        var account = player.AccountId!.Value;
        for (var day = 1; day <= 12; day++) Snapshot(account, day, Totals(1_000 - 5 * day, 560 - 3 * day));
        var profile = Profile();
        profile.ClearShipFilterCommand.Execute(null);
        profile.Show(player, Region.Eu);

        async Task Tab(ProfileTab tab, Size size, Action<ProfileView> check)
        {
            profile.Tab = tab;
            await Shown(new ProfileView { DataContext = profile }, size, view =>
            {
                // Nothing on the page scrolls, whatever the tab.
                Assert.All(Descendants(view).OfType<ScrollViewer>().Where(s => s.IsVisible),
                    s => Assert.Equal((0, 0), (s.ScrollableHeight, s.ScrollableWidth)));
                check(view);
            });
        }

        // The window Foretop opens with.
        var wide = new Size(1008, 600);
        await Tab(ProfileTab.Overview, wide, view =>
        {
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("ProfileHead")).Shown);
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("TabLine")).Shown);
            Assert.Equal(2, Assert.IsType<EvenRows>(view.FindName("OverviewRows")).ShownCount);
            var strip = Assert.IsType<ItemsControl>(view.FindName("TileStrip"));
            Assert.InRange(Descendants(strip).OfType<FitRow>().Single().ShownCount, 7, 10);
        });
        await Tab(ProfileTab.Ships, wide, view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("ShipsGrid"));
            Assert.InRange(profile.ShipPages.PageSize, 6, 30);
            Assert.Equal(profile.ShipPages.PageSize, profile.ShipPages.Rows.Count);
            Assert.True(profile.ShipPages.NextCommand.CanExecute(null));
            Assert.Equal("BATTLES ↓", grid.Columns[1].Header);
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("ShipFilterLine")).Shown);
            Assert.Equal(2, Assert.IsType<FitRow>(view.FindName("ShipsBody")).ShownCount); // the table and the chart of battles and win rate
        });
        await Tab(ProfileTab.BestShips, wide, view => Assert.Equal(2, Assert.IsType<FitRow>(view.FindName("BestBody")).ShownCount));
        await Tab(ProfileTab.Battles, wide, view => Assert.False(Assert.IsType<DataGrid>(view.FindName("EncountersGrid")).IsVisible)); // no battle together

        // The smallest window at a text size of 150 %.
        var small = new Size(480, 330);
        await Tab(ProfileTab.Overview, small, view =>
        {
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("ProfileHead")).Shown); // the buttons fold into More
            Assert.Equal(1, Assert.IsType<EvenRows>(view.FindName("OverviewRows")).ShownCount);
            var strip = Assert.IsType<ItemsControl>(view.FindName("TileStrip"));
            Assert.Equal(3, Descendants(strip).OfType<FitRow>().Single().ShownCount);
        });
        await Tab(ProfileTab.Ships, small, view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("ShipsGrid"));
            Assert.InRange(profile.ShipPages.PageSize, 1, 6);
            Assert.Equal(profile.ShipPages.PageSize, profile.ShipPages.Rows.Count);
            Assert.Equal(Visibility.Visible, grid.Columns[0].Visibility);
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("ShipFilterLine")).Shown); // the filters fold into one button
            Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("ShipsBody")).ShownCount);
        });
        await Tab(ProfileTab.BestShips, small, view => Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("BestBody")).ShownCount));
        await Tab(ProfileTab.Battles, small, _ => { });
        app.Host.PlayerLists.ClearViewed();
    });

    private static async Task Shown<T>(T view, Size size, Action<T> check) where T : FrameworkElement
    {
        (view.Width, view.Height) = (size.Width, size.Height);
        (view.HorizontalAlignment, view.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        var host = new Grid { Children = { view } };
        var window = new Window
        {
            Content = host,
            Width = 1100, Height = 700, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            // The tables tell how many rows fit, the lists follow, and the columns are fitted: a few passes.
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
            for (var pass = 0; pass < 3; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            window.Close();
            host.Children.Clear(); // the same element may be shown again at another size
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
