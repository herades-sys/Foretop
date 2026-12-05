using Foretop.Core.Api;
using Foretop.Core.Data;
using Xunit;

namespace Foretop.Tests;

/// <summary>Favourites, recently viewed profiles and the search history.</summary>
public class PlayerListStoreTests
{
    private static Database NewDb() => new(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));

    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static ListedPlayer Player(string name, Region region = Region.Eu, int minutesAgo = 0, double? wr = null) =>
        new(region, name, 500000000 + name.Length, Now.AddMinutes(-minutesAgo)) { WinRate = wr };

    [Fact]
    public void A_viewed_profile_goes_to_the_top_once_and_the_list_has_an_end()
    {
        var db = NewDb();
        var store = new PlayerListStore(new KvStore(db));
        var changes = 0;
        store.Changed += () => changes++;

        store.AddViewed(Player("Alpha", minutesAgo: 30, wr: 50));
        store.AddViewed(Player("Bravo", minutesAgo: 20));
        store.AddViewed(Player("alpha", minutesAgo: 10, wr: 51)); // the same player again, however the name is typed
        Assert.Equal(new[] { "alpha", "Bravo" }, store.Viewed().Select(p => p.Name));
        Assert.Equal(51, store.Viewed()[0].WinRate);
        Assert.Equal(3, changes);

        // The same name on another server is another player.
        store.AddViewed(Player("Alpha", Region.Na));
        Assert.Equal(3, store.Viewed().Count);

        for (var i = 0; i < PlayerListStore.MaxViewed + 5; i++) store.AddViewed(Player("Player_" + i));
        Assert.Equal(PlayerListStore.MaxViewed, store.Viewed().Count);
        Assert.Equal("Player_" + (PlayerListStore.MaxViewed + 4), store.Viewed()[0].Name);

        // Another store on the same database reads what was written (the lists outlive the app).
        Assert.Equal(PlayerListStore.MaxViewed, new PlayerListStore(new KvStore(db)).Viewed().Count);

        store.ClearViewed();
        Assert.Empty(store.Viewed());
        var before = changes;
        store.ClearViewed(); // nothing to clear: nobody is told
        Assert.Equal(before, changes);
    }

    [Fact]
    public void Favourites_stay_by_name_and_take_the_figures_of_the_last_view()
    {
        var store = new PlayerListStore(new KvStore(NewDb()));
        store.SetFavourite(Player("Zulu", minutesAgo: 60, wr: 48), true);
        store.SetFavourite(Player("Alpha", Region.Na, minutesAgo: 50), true);
        store.SetFavourite(Player("alpha", Region.Na, minutesAgo: 40), true); // once only
        Assert.Equal(new[] { "alpha", "Zulu" }, store.Favourites().Select(p => p.Name));
        Assert.True(store.IsFavourite(Region.Eu, "ZULU"));
        Assert.False(store.IsFavourite(Region.Na, "Zulu"));

        // Viewing a favourite brings its figures up to date; the day it became a favourite stays.
        store.AddViewed(Player("Zulu", minutesAgo: 0, wr: 49.5) with { ClanTag = "TAG", Battles = 1200, Pr = 1500, Hidden = false });
        var zulu = store.Favourites().Single(p => p.Name == "Zulu");
        Assert.Equal(49.5, zulu.WinRate);
        Assert.Equal("TAG", zulu.ClanTag);
        Assert.Equal(1200, zulu.Battles);
        Assert.Equal(Now.AddMinutes(-60), zulu.At);

        store.SetFavourite(Player("Zulu"), false);
        Assert.False(store.IsFavourite(Region.Eu, "Zulu"));
        Assert.Single(store.Favourites());
        Assert.Single(store.Viewed()); // taking a favourite out does not forget the view
    }

    [Fact]
    public void A_search_is_kept_once_with_its_server_and_kind()
    {
        var store = new PlayerListStore(new KvStore(NewDb()));
        store.AddSearch(new SearchEntry("  Krasny ", false, Region.Eu, Now.AddMinutes(-5)));
        store.AddSearch(new SearchEntry("Krasny", false, null, Now.AddMinutes(-4)));     // on all servers: another search
        store.AddSearch(new SearchEntry("549692505", true, Region.Eu, Now.AddMinutes(-3)));
        store.AddSearch(new SearchEntry("krasny", false, Region.Eu, Now.AddMinutes(-2))); // repeated: to the top, once
        store.AddSearch(new SearchEntry("   ", false, Region.Eu, Now));                    // nothing typed: not a search

        var list = store.Searches();
        Assert.Equal(3, list.Count);
        Assert.Equal(("krasny", false, (Region?)Region.Eu), (list[0].Text, list[0].ByAccountId, list[0].Region));
        Assert.Equal(("549692505", true), (list[1].Text, list[1].ByAccountId));
        Assert.Null(list[2].Region);

        for (var i = 0; i < PlayerListStore.MaxSearches + 3; i++) store.AddSearch(new SearchEntry("name_" + i, false, Region.Asia, Now));
        Assert.Equal(PlayerListStore.MaxSearches, store.Searches().Count);

        store.ClearSearches();
        Assert.Empty(store.Searches());
    }

    [Fact]
    public void The_privacy_cleanup_removes_old_views_and_searches_and_keeps_favourites()
    {
        var db = NewDb();
        var store = new PlayerListStore(new KvStore(db));
        var old = Now.AddDays(-(PrivacyCleanup.RetentionDays + 1));
        store.AddViewed(Player("Old_view") with { At = old });
        store.AddViewed(Player("New_view") with { At = Now.AddDays(-1) });
        store.AddSearch(new SearchEntry("old_search", false, Region.Eu, old));
        store.AddSearch(new SearchEntry("new_search", false, Region.Eu, Now.AddDays(-1)));
        store.SetFavourite(Player("Old_favourite") with { At = old }, true);
        var changes = 0;
        store.Changed += () => changes++;

        // Through the app's own store, so its pages hear of it ...
        var result = PrivacyCleanup.Run(db, Now, lists: store);
        Assert.Equal(2, result.ListEntries);
        Assert.Equal(2, result.Total);
        Assert.Equal(1, changes);
        Assert.Equal("New_view", Assert.Single(store.Viewed()).Name);
        Assert.Equal("new_search", Assert.Single(store.Searches()).Text);
        Assert.Equal("Old_favourite", Assert.Single(store.Favourites()).Name);

        // ... and without one, straight in the database.
        Assert.Equal(0, PrivacyCleanup.Run(db, Now).ListEntries);
        Assert.Equal(2, PrivacyCleanup.Run(db, Now.AddDays(PrivacyCleanup.RetentionDays)).ListEntries);
        Assert.Empty(store.Viewed());
        Assert.Single(store.Favourites());
    }

    [Fact]
    public void A_list_that_cannot_be_read_starts_empty_and_says_so()
    {
        var kv = new KvStore(NewDb());
        kv.Set("players.viewed", "{ not a list");
        var notes = new List<string>();
        var store = new PlayerListStore(kv, notes.Add);

        Assert.Empty(store.Viewed());
        Assert.Contains("players.viewed", Assert.Single(notes));

        store.AddViewed(Player("Alpha")); // replaces what was stored
        Assert.Single(store.Viewed());
    }
}
