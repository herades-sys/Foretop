using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>
/// Player Search (a search on one server or on all, the table with its filters, sort order and pages), the lists kept
/// of players (favourites, recently viewed, search history) and the places that show them: Player Profiles and the
/// Dashboard.
/// </summary>
[Collection("App")]
public class PlayerSearchTests(AppFixture app)
{
    private static StatTotals Totals(int battles, double winRate) =>
        new(battles, (int)Math.Round(battles * winRate / 100), 0, 0, battles * 40_000L, battles * 1_000L, battles, battles / 3, 0);

    private static PlayerSummary Summary(string name, int battles, double winRate, double? pr, bool hidden = false, string? clan = null) => new()
    {
        Name = name, Relation = 1, AccountId = 500_000_000 + name.Length,
        State = hidden ? LoadState.Hidden : LoadState.Ready,
        Hidden = hidden, ClanTag = clan,
        Overall = hidden ? null : Totals(battles, winRate), Pr = hidden ? null : pr,
        CreatedAt = new DateTimeOffset(2019, 3, 4, 0, 0, 0, TimeSpan.Zero), LastBattleAt = DateTimeOffset.UtcNow.AddHours(-3),
    };

    /// <summary>The kept lists are the host's: every test starts with empty ones.</summary>
    private void ResetLists()
    {
        var lists = app.Host.PlayerLists;
        lists.ClearViewed();
        lists.ClearSearches();
        foreach (var f in lists.Favourites()) lists.SetFavourite(f, false);
    }

    /// <summary>
    /// A search page whose "Wargaming API" is the given players per server: the names found, and their statistics,
    /// which arrive as they do in the app (one change per player, then the load ends).
    /// </summary>
    private PlayerSearchViewModel Search(Dictionary<Region, PlayerSummary[]> players, Region? failing = null)
    {
        var vm = new PlayerSearchViewModel(app.Host) { HasApplicationId = () => true };
        vm.FindNames = (region, text, limit, _) =>
        {
            if (region == failing) throw new WgApiException(WgErrorKind.Transient, "SOURCE_NOT_AVAILABLE");
            IReadOnlyList<(string, long)> found = players.GetValueOrDefault(region, [])
                .Where(p => p.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).Take(limit).Select(p => (p.Name, p.AccountId!.Value)).ToList();
            return Task.FromResult(found);
        };
        vm.FindAccount = (region, id, _) =>
            Task.FromResult(players.GetValueOrDefault(region, []).FirstOrDefault(p => p.AccountId == id)?.Name);
        vm.LoadStatistics = (key, region, names, _) =>
        {
            foreach (var name in names) vm.Apply(key, players[region].First(p => p.Name == name));
            return Task.CompletedTask;
        };
        return vm;
    }

    private static async Task Finished(PlayerSearchViewModel vm)
    {
        for (var i = 0; i < 200 && (vm.IsSearching || vm.Pages.Items.Any(r => r.IsLoading)); i++) await Task.Delay(10);
        Assert.False(vm.IsSearching);
        Assert.DoesNotContain(vm.Pages.Items, r => r.IsLoading);
    }

    private static readonly PlayerSummary[] Eu =
    [
        Summary("Krasny_Ost", 12_904, 58.4, 2150, clan: "KRKN"),
        Summary("Krasny_Ostrog", 3_410, 51.2, 1220),
        Summary("krasny_ost_2", 812, 47.9, 880),
        Summary("KRASNY_OSTROV", 0, 0, null, hidden: true),
        Summary("Krasny_Oster", 8, 50, 920),
    ];

    // ------------------------------------------------------------------ pieces without a host

    [Fact]
    public void Typed_minimums_are_read_in_the_way_of_the_culture()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        var english = CultureInfo.GetCultureInfo("en-GB");
        Assert.Equal(1000, PlayerSearchViewModel.ParseBattles(" 1000 ", german));
        Assert.Equal(1000, PlayerSearchViewModel.ParseBattles("1.000", german));
        Assert.Equal(1000, PlayerSearchViewModel.ParseBattles("1,000", english));
        Assert.Null(PlayerSearchViewModel.ParseBattles("many", english));
        Assert.Null(PlayerSearchViewModel.ParseBattles("-5", english));

        Assert.Equal(52.5, PlayerSearchViewModel.ParsePercent("52,5", german));
        Assert.Equal(52.5, PlayerSearchViewModel.ParsePercent("52.5 %", english));
        Assert.Equal(52, PlayerSearchViewModel.ParsePercent("52", german));
        Assert.Null(PlayerSearchViewModel.ParsePercent("120", english));
        Assert.Null(PlayerSearchViewModel.ParsePercent("good", english));
    }

    [Fact]
    public void A_figure_that_is_not_known_does_not_reach_a_minimum()
    {
        PlayerSearchRow Row(PlayerSummary s)
        {
            var row = new PlayerSearchRow(Region.Eu, s.Name, s.AccountId, 0);
            row.Apply(s);
            return row;
        }
        var strong = Row(Eu[0]);
        var hidden = Row(Eu[3]);
        var loading = new PlayerSearchRow(Region.Eu, "Somebody", 1, 0);

        Assert.True(PlayerSearchViewModel.Matches(strong, 10_000, 55, RatingStep.Strong, hideHidden: true));
        Assert.False(PlayerSearchViewModel.Matches(strong, 20_000, null, null, false));
        Assert.False(PlayerSearchViewModel.Matches(strong, null, 60, null, false));
        Assert.True(PlayerSearchViewModel.Matches(hidden, null, null, null, false));
        Assert.False(PlayerSearchViewModel.Matches(hidden, null, null, null, hideHidden: true));
        Assert.False(PlayerSearchViewModel.Matches(hidden, 1, null, null, false));
        Assert.False(PlayerSearchViewModel.Matches(loading, null, null, RatingStep.BelowAverage, false));
        Assert.True(PlayerSearchViewModel.Matches(loading, null, null, null, true));
    }

    [Fact]
    public void A_paged_list_keeps_its_place_and_sorting_puts_rows_without_a_value_last()
    {
        var pages = new PagedList<int> { PageSize = 3 };
        pages.Set(Enumerable.Range(1, 8).ToList(), firstPage: true);
        Assert.Equal(new[] { 1, 2, 3 }, pages.Rows);
        Assert.Equal("1–3 of 8", pages.RangeText);
        Assert.Equal(3, pages.PageCount);
        Assert.False(pages.PreviousCommand.CanExecute(null));
        pages.NextCommand.Execute(null);
        pages.NextCommand.Execute(null);
        Assert.Equal(new[] { 7, 8 }, pages.Rows);
        Assert.False(pages.NextCommand.CanExecute(null));

        // A taller table: the row at the top of the page stays on the page.
        pages.PageSize = 4;
        Assert.Equal(new[] { 5, 6, 7, 8 }, pages.Rows);
        // A shorter list while on its last page: the last page there is.
        pages.Set(new[] { 1, 2, 3 }, firstPage: false);
        Assert.Equal(0, pages.PageIndex);
        Assert.Equal("1–3 of 3", pages.RangeText);
        pages.Set(Array.Empty<int>(), firstPage: false);
        Assert.Equal("", pages.RangeText);
        Assert.False(pages.HasRows);

        (string Name, int? Value, int Order)[] rows = [("a", 5, 0), ("b", null, 1), ("c", 9, 2), ("d", 5, 3), ("e", null, 4)];
        Assert.Equal("adcbe", string.Concat(RowSort.By(rows, r => r.Value, descending: false, asListed: r => r.Order).Select(r => r.Name)));
        Assert.Equal("cadbe", string.Concat(RowSort.By(rows, r => r.Value, descending: true, asListed: r => r.Order).Select(r => r.Name)));
        Assert.Equal("cdaeb", string.Concat(RowSort.By(rows, r => r.Value, descending: true, newestFirst: r => r.Order).Select(r => r.Name)));
    }

    // ------------------------------------------------------------------ searching

    [Fact]
    public Task A_search_lists_the_players_found_with_their_statistics() => app.OnUi(async () =>
    {
        ResetLists();
        var vm = Search(new() { [Region.Eu] = Eu });
        vm.Server = SearchServer.Eu;
        vm.Query = " krasny ";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);

        Assert.False(vm.IsRecent);
        Assert.Equal("RESULTS FOR “KRASNY”", vm.Title);
        Assert.Equal(5, vm.Pages.Count);
        Assert.Equal("5 players", vm.ResultText);
        Assert.Null(vm.Message);
        Assert.Null(vm.EmptyText);
        var first = vm.Pages.Rows[0];
        Assert.Equal(("Krasny_Ost", "EU", "[KRKN]", 12_904), (first.Name, first.Server, first.ClanTagText, first.Battles));
        Assert.Equal(58.4, first.WinRate!.Value, 1);
        Assert.Equal(2150, first.Pr);
        Assert.Equal("3 h ago", first.LastBattleText);
        Assert.True(vm.Pages.Rows[3].Hidden);
        Assert.Equal("—", vm.Pages.Rows[3].PrText);
        // Too few battles for a colour of its own.
        Assert.Null(vm.Pages.Rows[4].WinRateRated);
        Assert.Equal((920, null, false), (vm.Pages.Rows[4].Pr, vm.Pages.Rows[4].PrRated, vm.Pages.Rows[4].HasPr));
        Assert.True(first.HasPr);

        // The search is in the history, once, however often it is made.
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        var entry = Assert.Single(app.Host.PlayerLists.Searches());
        Assert.Equal(("krasny", false, (Region?)Region.Eu), (entry.Text, entry.ByAccountId, entry.Region));

        // Filters pick from every player found.
        vm.MinBattlesText = "800";
        Assert.Equal(new[] { "Krasny_Ost", "Krasny_Ostrog", "krasny_ost_2" }, vm.Pages.Rows.Select(r => r.Name));
        Assert.Equal("3 of 5 players", vm.ResultText);
        vm.MinWinRateText = "50";
        Assert.Equal(2, vm.Pages.Count);
        vm.SelectedRating = vm.Ratings.Single(r => r.Min == RatingStep.VeryStrong);
        Assert.Equal("Krasny_Ost", Assert.Single(vm.Pages.Rows).Name);
        vm.MinWinRateText = "sixty";
        Assert.Contains("win rate", vm.FilterError);
        vm.MinBattlesText = "50000";
        vm.MinWinRateText = "";
        Assert.Null(vm.FilterError);
        Assert.Empty(vm.Pages.Rows);
        Assert.Equal("No player matches the filters.", vm.EmptyText);
        Assert.True(vm.ShowClearFilters);
        vm.ClearFiltersCommand.Execute(null);
        Assert.False(vm.HasFilters);
        Assert.Equal(5, vm.Pages.Count);
        vm.HideHidden = true;
        Assert.DoesNotContain(vm.Pages.Rows, r => r.Hidden);
        vm.HideHidden = false;

        // A column header sorts every player found; the hidden profile has no rating and comes last either way.
        vm.SortBy("Pr");
        Assert.Equal(new[] { "krasny_ost_2", "Krasny_Oster", "Krasny_Ostrog", "Krasny_Ost", "KRASNY_OSTROV" }, vm.Pages.Rows.Select(r => r.Name));
        vm.SortBy("Pr");
        Assert.Equal(new[] { "Krasny_Ost", "Krasny_Ostrog", "Krasny_Oster", "krasny_ost_2", "KRASNY_OSTROV" }, vm.Pages.Rows.Select(r => r.Name));

        // A new search starts in the order as found again.
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        Assert.Equal(("Order", false), (vm.SortKey, vm.SortDescending));
        Assert.Equal("Krasny_Ost", vm.Pages.Rows[0].Name);
    });

    [Fact]
    public Task A_search_on_all_servers_tells_the_servers_apart_and_names_the_one_that_failed() => app.OnUi(async () =>
    {
        ResetLists();
        var players = new Dictionary<Region, PlayerSummary[]>
        {
            [Region.Eu] = Eu,
            [Region.Na] = [Summary("krasny_ost", 5_120, 53.4, 1480), Summary("Krasny_Nord", 900, 49, 1000)],
            [Region.Asia] = [Summary("Krasny_Asia", 120, 50, 1100)],
        };
        var vm = Search(players);
        vm.Server = SearchServer.All;
        vm.Query = "Krasny";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);

        Assert.Equal(8, vm.Pages.Count);
        Assert.Equal(new[] { "EU", "NA", "ASIA" }, vm.Pages.Items.Select(r => r.Server).Distinct());
        Assert.False(vm.MessageIsError);
        Assert.StartsWith("“Krasny_Ost” exists on more than one server.", vm.Message);
        Assert.Null(Assert.Single(app.Host.PlayerLists.Searches()).Region);
        // The two accounts of one name are two players: each has the figures of its own server.
        Assert.Equal(new int?[] { 12_904, 5_120 },
            vm.Pages.Items.Where(r => r.Name.Equals("krasny_ost", StringComparison.OrdinalIgnoreCase)).Select(r => r.Battles));

        // One server does not answer: the others are listed, and the message names it.
        var partly = Search(players, failing: Region.Asia);
        partly.Server = SearchServer.All;
        partly.Query = "Krasny";
        await partly.SearchCommand.ExecuteAsync(null);
        await Finished(partly);
        Assert.Equal(7, partly.Pages.Count);
        Assert.True(partly.MessageIsError);
        Assert.Equal("Asia: SOURCE_NOT_AVAILABLE", partly.Message);

        // Fewer players are asked of each server when all are searched, and the count says when more exist.
        var many = Enumerable.Range(0, 60).Select(i => Summary($"Krasny_{i:00}", 100 + i, 50, 1000)).ToArray();
        var all = Search(new() { [Region.Eu] = many, [Region.Na] = [], [Region.Asia] = [] });
        all.Server = SearchServer.All;
        all.Query = "Krasny";
        await all.SearchCommand.ExecuteAsync(null);
        await Finished(all);
        Assert.Equal(PlayerSearchViewModel.PerServerOfAll, all.Pages.Count);
        Assert.Contains("more exist", all.ResultText);
        all.Server = SearchServer.Eu;
        await all.SearchCommand.ExecuteAsync(null);
        await Finished(all);
        Assert.Equal(PlayerSearchViewModel.PerServer, all.Pages.Count);
    });

    [Fact]
    public Task A_text_that_cannot_be_searched_is_refused_with_the_reason() => app.OnUi(async () =>
    {
        ResetLists();
        var vm = Search(new() { [Region.Eu] = Eu });
        vm.Server = SearchServer.Eu;

        async Task<string?> Refused(string text)
        {
            vm.Query = text;
            await vm.SearchCommand.ExecuteAsync(null);
            Assert.True(vm.MessageIsError);
            return vm.Message;
        }
        Assert.Contains("3 to 24", await Refused("kr"));
        Assert.Contains("3 to 24", await Refused("krasny ost"));
        vm.Kind = SearchKind.AccountId;
        Assert.Contains("6 to 12 digits", await Refused("krasny"));
        Assert.Contains("6 to 12 digits", await Refused("12345"));
        vm.Kind = SearchKind.Username;
        vm.HasApplicationId = () => false;
        Assert.Contains("application ID", await Refused("krasny"));
        Assert.Empty(app.Host.PlayerLists.Searches()); // none of these was a search

        // Nobody found: the table says so, in the words of the search.
        vm.HasApplicationId = () => true;
        vm.Query = "nobody_here";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        Assert.Equal("No player on Europe starts with “nobody_here”.", vm.EmptyText);
        Assert.False(vm.ShowClearFilters);

        // An account ID finds the one player who has it.
        vm.Kind = SearchKind.AccountId;
        vm.Query = Eu[1].AccountId!.Value.ToString(CultureInfo.InvariantCulture);
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        Assert.Equal("Krasny_Ostrog", Assert.Single(vm.Pages.Rows).Name);
        Assert.StartsWith("ACCOUNT ID ", vm.Title);
        Assert.True(app.Host.PlayerLists.Searches()[0].ByAccountId);
    });

    // ------------------------------------------------------------------ before a search: the players of the recorded battles

    [Fact]
    public Task Until_a_search_the_table_lists_the_players_of_the_recent_battles_as_recorded() => app.OnUi(async () =>
    {
        ResetLists();
        string Arena(string time, params string[] others) => $$"""
            {"matchGroup":"pvp","mapDisplayName":"81_searchrecent","dateTime":"{{time}}","playersPerTeam":2,
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{{string.Join(",", others.Select((n, i) => $$"""{"shipId":2,"relation":{{1 + i % 2}},"id":{{i + 2}},"name":"{{n}}"}"""))}}]}
            """;
        void Record(string time, PlayerSummary[] recorded, params string[] others)
        {
            Assert.True(ArenaInfoParser.TryParse(Arena(time, others), out var info, out var error), error);
            app.Host.History.Upsert(info!.BattleKey, Region.Eu, info.StartedAt, info.MatchGroup, info.MapName, "Me", info.RawJson,
                BattleSummaryCodec.Serialize(recorded), "live");
        }
        Record("20.10.2026 10:00:00", [Summary("Old_Mate", 2_000, 50, 1100), Summary("Seen_Twice", 5_000, 55, 1600)], "Old_Mate", "Seen_Twice");
        Record("21.10.2026 10:00:00", [Summary("Seen_Twice", 5_050, 55.2, 1620, clan: "TIDE")], "Seen_Twice", "No_Figures");

        var battles = (await Task.Run(() => HistoryViewModel.LoadRows(app.Host))).Where(r => r.Map.Contains("searchrecent")).ToList();
        var rows = PlayerSearchViewModel.RecentRows(battles, DateTimeOffset.UtcNow);

        // The one met last first, each player once, with the figures of the newest battle they were in.
        Assert.Equal(new[] { "Seen_Twice", "No_Figures", "Old_Mate" }, rows.Select(r => r.Name));
        Assert.Equal((5_050, "[TIDE]"), (rows[0].Battles, rows[0].ClanTagText));
        Assert.StartsWith("Met 2 times", rows[0].MetText);
        Assert.StartsWith("Met once", rows[2].MetText);
        Assert.Null(rows[1].Battles);
        Assert.Equal("—", rows[1].WinRateText);
        Assert.DoesNotContain(rows, r => r.IsLoading || r.Name == "Me");

        // The page starts with that list, a search replaces it, and an emptied box brings it back.
        var vm = Search(new() { [Region.Eu] = Eu });
        vm.Server = SearchServer.Eu;
        vm.OnShown();
        for (var i = 0; i < 200 && vm.Pages.Count == 0; i++) await Task.Delay(10);
        Assert.True(vm.IsRecent);
        Assert.Equal("FROM YOUR RECENT BATTLES", vm.Title);
        Assert.Contains(vm.Pages.Items, r => r.Name == "Seen_Twice");
        Assert.Contains("as recorded", vm.ResultText);

        vm.Query = "krasny";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        Assert.False(vm.IsRecent);
        vm.Query = "";
        for (var i = 0; i < 200 && !vm.Pages.Items.Any(r => r.Name == "Seen_Twice"); i++) await Task.Delay(10);
        Assert.True(vm.IsRecent);
        Assert.Contains(vm.Pages.Items, r => r.Name == "Seen_Twice");
    });

    // ------------------------------------------------------------------ the kept lists

    [Fact]
    public Task The_lists_beside_the_table_repeat_a_search_and_open_a_viewed_profile() => app.OnUi(async () =>
    {
        ResetLists();
        var lists = app.Host.PlayerLists;
        lists.AddSearch(new SearchEntry("512345678", true, Region.Na, DateTimeOffset.UtcNow.AddMinutes(-9)));
        lists.AddSearch(new SearchEntry("krasny", false, null, DateTimeOffset.UtcNow.AddMinutes(-5)));
        lists.AddViewed(new ListedPlayer(Region.Asia, "Halvard", 7, DateTimeOffset.UtcNow.AddMinutes(-3)) { WinRate = 55.5, Pr = 1800, Battles = 4000 });

        var vm = Search(new() { [Region.Eu] = Eu, [Region.Na] = [], [Region.Asia] = [] });
        vm.OnShown();
        Assert.Equal(new[] { ("krasny", "All"), ("512345678", "NA") }, vm.SearchHistory.Select(s => (s.Text, s.Server)));
        var viewed = Assert.Single(vm.Viewed);
        Assert.Equal(("Halvard", "ASIA", false), (viewed.DisplayName, viewed.Server, viewed.IsFavourite));

        // A search of the history is made again as it was made.
        await vm.RepeatSearchCommand.ExecuteAsync(vm.SearchHistory[0]);
        await Finished(vm);
        Assert.Equal((SearchKind.Username, SearchServer.All, "krasny"), (vm.Kind, vm.Server, vm.Query));
        Assert.Equal(5, vm.Pages.Count);
        await vm.RepeatSearchCommand.ExecuteAsync(vm.SearchHistory.Single(s => s.ByAccountId));
        Assert.Equal((SearchKind.AccountId, SearchServer.Na, 1, 2), (vm.Kind, vm.Server, vm.KindIndex, vm.ServerIndex));

        // A viewed player and a player of the table open on their own server.
        var opened = new List<(string, Region)>();
        vm.ProfileRequested += (name, region) => opened.Add((name, region));
        vm.OpenCommand.Execute(viewed);
        await vm.RepeatSearchCommand.ExecuteAsync(vm.SearchHistory.Single(s => !s.ByAccountId));
        await Finished(vm);
        vm.OpenCommand.Execute(vm.Pages.Rows[1]);
        Assert.Equal(new[] { ("Halvard", Region.Asia), ("Krasny_Ostrog", Region.Eu) }, opened);

        // The star of a viewed player and the menu of a table row put players on the favourites and take them off.
        vm.ToggleFavouriteCommand.Execute(viewed);
        vm.ToggleFavouriteCommand.Execute(vm.Pages.Rows[0]);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // the lists are read again
        Assert.True(Assert.Single(vm.Viewed).IsFavourite);
        Assert.True(vm.IsFavourite(vm.Pages.Rows[0]));
        var favourite = lists.Favourites().Single(f => f.Name == "Krasny_Ost");
        Assert.Equal((Region.Eu, 12_904, "KRKN"), (favourite.Region, favourite.Battles, favourite.ClanTag));
        vm.ToggleFavouriteCommand.Execute(vm.Pages.Rows[0]);
        Assert.False(vm.IsFavourite(vm.Pages.Rows[0]));

        vm.ClearSearchHistoryCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Empty(vm.SearchHistory);
        Assert.False(vm.HasSearchHistory);
    });

    [Fact]
    public Task Player_profiles_lists_your_account_favourites_and_the_profiles_viewed_last() => app.OnUi(async () =>
    {
        ResetLists();
        var before = app.Host.Settings.Current.PlayerName;
        var own = app.Host.Region;
        try
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = "My_Own_Name";
            Assert.True(app.Host.Settings.TrySave(s));
            var profile = new ProfileViewModel(app.Host);
            var lists = profile.Lists;
            profile.OnShown();
            Assert.Equal(("My_Own_Name", Regions.Short(own)), (lists.OwnName, lists.OwnServer));
            Assert.Contains("Open your profile once", lists.OwnFigures);
            Assert.False(lists.HasViewed);
            Assert.False(lists.ClearViewedCommand.CanExecute(null));

            // A profile on screen is a view: it leads the list, and so does your own.
            profile.Show(Summary("Halvard", 4_000, 55.5, 1800, clan: "NOR"), Region.Na);
            profile.Show(Summary("Tidewright", 900, 48, 950), Region.Eu);
            profile.Show(Summary("My_Own_Name", 6_000, 52.4, 1480), own);
            Assert.True(profile.HasPlayer);
            Assert.False(profile.IsFavourite);
            profile.ToggleFavouriteCommand.Execute(null);
            Assert.True(profile.IsFavourite);
            Assert.Equal("Remove from favourites", profile.FavouriteTip);

            // Back to the lists.
            profile.CloseCommand.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(profile.HasPlayer);
            Assert.Equal(new[] { "My_Own_Name", "Tidewright", "Halvard" }, lists.Viewed.Rows.Select(r => r.Player.Name));
            Assert.Equal("3 profiles", lists.ViewedCountText);
            Assert.Equal("My_Own_Name", Assert.Single(lists.Favourites.Rows).Player.Name);
            Assert.StartsWith(PlayerFigures.Percent(52.4) + " · PR ", lists.OwnFigures);
            Assert.Equal(("NA", "[NOR]", 4_000), (lists.Viewed.Rows[2].Server, lists.Viewed.Rows[2].ClanTagText, lists.Viewed.Rows[2].Battles));

            // The viewed profiles sort by their columns.
            lists.SortBy("WinRate");
            Assert.Equal(new[] { "Tidewright", "My_Own_Name", "Halvard" }, lists.Viewed.Rows.Select(r => r.Player.Name));
            lists.SortBy("At");
            lists.SortBy("At");
            Assert.Equal(("At", true), (lists.SortKey, lists.SortDescending));

            // The star of a row, and a profile opened from the list on the player's own server.
            lists.ToggleFavouriteCommand.Execute(lists.Viewed.Rows[2]);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(new[] { "Halvard", "My_Own_Name" }, lists.Favourites.Rows.Select(r => r.Player.Name));
            Assert.True(lists.Viewed.Rows.Single(r => r.Player.Name == "Halvard").IsFavourite);
            var opened = new List<(string, Region)>();
            lists.ProfileRequested += (name, region) => opened.Add((name, region));
            lists.OpenCommand.Execute(lists.Favourites.Rows[0]);
            lists.OpenOwnCommand.Execute(null);
            Assert.Equal(new[] { ("Halvard", Region.Na), ("My_Own_Name", own) }, opened);

            // Clearing asks first; favourites stay.
            var asked = 0;
            lists.Confirm = _ => { asked++; return false; };
            lists.ClearViewedCommand.Execute(null);
            Assert.Equal(3, app.Host.PlayerLists.Viewed().Count);
            lists.Confirm = _ => { asked++; return true; };
            lists.ClearViewedCommand.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(2, asked);
            Assert.False(lists.HasViewed);
            Assert.Equal(2, lists.Favourites.Count);

            // A player that was not found is no view.
            profile.Show(new PlayerSummary { Name = "Nobody", State = LoadState.NotFound, StatusText = "Player not found on Europe" }, Region.Eu);
            Assert.Empty(app.Host.PlayerLists.Viewed());
        }
        finally
        {
            var s = app.Host.Settings.Clone();
            s.PlayerName = before;
            app.Host.Settings.TrySave(s);
        }
    });

    [Fact]
    public Task The_dashboard_shows_the_viewed_profiles_and_searches_and_leads_on_from_them() => app.OnUi(async () =>
    {
        ResetLists();
        var lists = app.Host.PlayerLists;
        var shell = new ShellViewModel(app.Host);
        Assert.Equal(DashboardPlayers.MetMost, shell.Dashboard.PlayersShown);
        Assert.Empty(shell.Dashboard.ViewedPlayers);

        lists.AddViewed(new ListedPlayer(Region.Na, "Halvard", 7, DateTimeOffset.UtcNow.AddMinutes(-3)));
        lists.AddSearch(new SearchEntry("zz", false, Region.Asia, DateTimeOffset.UtcNow));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal("Halvard", Assert.Single(shell.Dashboard.ViewedPlayers).DisplayName);
        shell.Dashboard.PlayersShown = DashboardPlayers.Searched;
        Assert.True(shell.Dashboard.ShowSearched);
        Assert.False(shell.Dashboard.ShowMetMost);

        // A search of the list is made again on Player Search (here refused: "zz" is too short to search).
        shell.Dashboard.RepeatSearchCommand.Execute(Assert.Single(shell.Dashboard.RecentSearches));
        Assert.Equal(ViewModels.Page.PlayerSearch, shell.SelectedPage);
        Assert.Equal(("zz", SearchServer.Asia), (shell.PlayerSearch.Query, shell.PlayerSearch.Server));
        Assert.True(shell.PlayerSearch.MessageIsError);

        // A viewed player opens on Player Profiles.
        shell.Dashboard.OpenViewedCommand.Execute(shell.Dashboard.ViewedPlayers[0]);
        Assert.Equal(ViewModels.Page.Profiles, shell.SelectedPage);
        Assert.Equal("Halvard", shell.Profiles.SearchText);
    });

    // ------------------------------------------------------------------ the pages on screen

    [Fact]
    public Task Ticked_players_go_to_the_comparison() => app.OnUi(async () =>
    {
        ResetLists();
        var many = Enumerable.Range(0, 8).Select(i => Summary($"Krasny_{i:00}", 100 + i * 200, 45 + i, 700 + i * 40)).ToArray();
        var vm = Search(new() { [Region.Eu] = many });
        vm.Server = SearchServer.Eu;
        vm.Query = "krasny";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        var sent = new List<IReadOnlyList<(string Name, Region Region)>>();
        vm.CompareRequested += sent.Add;

        // Nothing ticked: nothing to compare.
        Assert.Equal(0, vm.ComparedCount);
        Assert.False(vm.CompareCommand.CanExecute(null));
        Assert.DoesNotContain("selected", vm.ResultText);

        var rows = vm.Pages.Items;
        vm.ToggleComparedCommand.Execute(rows[2]);
        Assert.Equal((1, "Compare 1 player"), (vm.ComparedCount, vm.CompareText));
        vm.ToggleComparedCommand.Execute(rows[5]);
        Assert.True(rows[5].IsCompared);
        Assert.Equal((2, "Compare 2 players"), (vm.ComparedCount, vm.CompareText));
        Assert.Contains("2 selected", vm.ResultText);
        Assert.True(vm.CompareCommand.CanExecute(null));
        vm.ToggleComparedCommand.Execute(rows[5]); // a second click takes the tick off
        Assert.False(rows[5].IsCompared);
        vm.ToggleComparedCommand.Execute(rows[5]);

        // As many as the comparison holds, and not one more.
        foreach (var i in new[] { 0, 1, 3 }) vm.ToggleComparedCommand.Execute(rows[i]);
        Assert.Equal(5, vm.ComparedCount);
        vm.ToggleComparedCommand.Execute(rows[7]);
        Assert.False(rows[7].IsCompared);
        Assert.Equal("Up to 5 players can be compared.", vm.Message);

        // The ticks stay over a sort order and a filter; the button sends them all, in the order found, and takes them off.
        vm.SortBy("Battles");
        vm.MinBattlesText = "1000";
        Assert.Equal(5, vm.ComparedCount);
        vm.CompareCommand.Execute(null);
        Assert.Equal(new[] { "Krasny_00", "Krasny_01", "Krasny_02", "Krasny_03", "Krasny_05" }, Assert.Single(sent).Select(p => p.Name));
        Assert.All(sent[0], p => Assert.Equal(Region.Eu, p.Region));
        Assert.Equal(0, vm.ComparedCount);
        Assert.False(vm.CompareCommand.CanExecute(null));
        Assert.DoesNotContain("selected", vm.ResultText);

        // Another search starts without ticks.
        vm.MinBattlesText = "";
        vm.ToggleComparedCommand.Execute(vm.Pages.Items[0]);
        Assert.Equal(1, vm.ComparedCount);
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);
        Assert.Equal(0, vm.ComparedCount);
        Assert.False(vm.CompareCommand.CanExecute(null));
    });

    [Fact]
    public Task The_search_page_does_not_scroll_and_folds_in_a_small_window() => app.OnUi(async () =>
    {
        ResetLists();
        var many = Enumerable.Range(0, 40).Select(i => Summary($"Krasny_{i:00}", 100 + i * 200, 45 + i % 15, 700 + i * 40, hidden: i == 7)).ToArray();
        var vm = Search(new() { [Region.Eu] = many });
        vm.Server = SearchServer.Eu;
        vm.Query = "krasny";
        await vm.SearchCommand.ExecuteAsync(null);
        await Finished(vm);

        await Shown(new PlayerSearchView { DataContext = vm }, new Size(1240, 700), view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("Grid"));
            Assert.InRange(vm.Pages.PageSize, 8, 30);
            Assert.Equal(vm.Pages.PageSize, vm.Pages.Rows.Count);
            var scroller = Descendants(grid).OfType<ScrollViewer>().First();
            Assert.Equal((0, 0), (scroller.ScrollableHeight, scroller.ScrollableWidth));
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("SearchLine")).Shown);
            Assert.Equal(0, Assert.IsType<FitOrFallback>(view.FindName("FilterLine")).Shown);
            Assert.Equal(2, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.All(grid.Columns, c => Assert.Equal(Visibility.Visible, c.Visibility));
            Assert.Equal("", grid.Columns[0].Header); // the ticks for the comparison
            Assert.Equal("PLAYER", grid.Columns[1].Header); // as found: no arrow

            vm.SortBy("Battles");
            vm.SortBy("Battles");
        });
        Assert.Equal(many.Max(p => p.Overall?.Battles), vm.Pages.Rows[0].Battles);

        // Small: drop-downs for the two choices, shorter filter labels, the lists beside the table step out and so do columns.
        await Shown(new PlayerSearchView { DataContext = vm }, new Size(480, 330), view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("Grid"));
            Assert.InRange(vm.Pages.PageSize, 1, 6);
            Assert.Equal(vm.Pages.PageSize, vm.Pages.Rows.Count);
            var scroller = Descendants(grid).OfType<ScrollViewer>().First();
            Assert.Equal((0, 0), (scroller.ScrollableHeight, scroller.ScrollableWidth));
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("SearchLine")).Shown);
            Assert.Equal(1, Assert.IsType<FitOrFallback>(view.FindName("FilterLine")).Shown);
            Assert.Equal(1, Assert.IsType<FitRow>(view.FindName("Body")).ShownCount);
            Assert.Equal(Visibility.Visible, grid.Columns[0].Visibility);
            Assert.Equal(Visibility.Visible, grid.Columns[1].Visibility);
            Assert.NotEqual(Visibility.Visible, grid.Columns[3].Visibility); // the day the account was created goes first
            Assert.Equal("BATTLES ↓", grid.Columns[4].Header);
        });
    });

    [Fact]
    public Task The_lists_of_player_profiles_fit_the_page_and_turn_pages() => app.OnUi(async () =>
    {
        ResetLists();
        var lists = app.Host.PlayerLists;
        for (var i = 0; i < 40; i++)
        {
            var player = new ListedPlayer(Region.Eu, $"Viewed_{i:00}", 100 + i, DateTimeOffset.UtcNow.AddMinutes(-i)) { Battles = 100 * i, WinRate = 45 + i % 12, Pr = 800 + 30 * i };
            lists.AddViewed(player);
            if (i % 2 == 0) lists.SetFavourite(player, true);
        }
        var profile = new ProfileViewModel(app.Host);
        profile.OnShown();

        await Shown(new ProfileView { DataContext = profile }, new Size(1240, 700), view =>
        {
            foreach (var (name, pages) in new[] { ("ViewedGrid", profile.Lists.Viewed), ("FavouritesGrid", profile.Lists.Favourites) })
            {
                var grid = Assert.IsType<DataGrid>(view.FindName(name));
                Assert.InRange(pages.PageSize, 6, 30);
                Assert.Equal(Math.Min(pages.PageSize, pages.Count), pages.Rows.Count);
                var scroller = Descendants(grid).OfType<ScrollViewer>().First();
                Assert.Equal((0, 0), (scroller.ScrollableHeight, scroller.ScrollableWidth));
            }
            Assert.Equal("VIEWED ↓", Assert.IsType<DataGrid>(view.FindName("ViewedGrid")).Columns[5].Header);
            Assert.True(profile.Lists.Viewed.NextCommand.CanExecute(null));
        });

        await Shown(new ProfileView { DataContext = profile }, new Size(480, 330), view =>
        {
            var grid = Assert.IsType<DataGrid>(view.FindName("ViewedGrid"));
            Assert.InRange(profile.Lists.Viewed.PageSize, 1, 6);
            var scroller = Descendants(grid).OfType<ScrollViewer>().First();
            Assert.Equal((0, 0), (scroller.ScrollableHeight, scroller.ScrollableWidth));
            Assert.Equal(Visibility.Visible, grid.Columns[0].Visibility);
        });
    });

    private static async Task Shown<T>(T view, Size size, Action<T> check) where T : FrameworkElement
    {
        (view.Width, view.Height) = (size.Width, size.Height);
        (view.HorizontalAlignment, view.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        var window = new Window
        {
            Content = new Grid { Children = { view } },
            Width = 800, Height = 600, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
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
