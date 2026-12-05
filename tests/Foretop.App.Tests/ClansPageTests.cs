using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.Services;
using Foretop.App.ViewModels;
using Foretop.App.Views;
using Foretop.Core.Api;
using Foretop.Core.Clans;

namespace Foretop.App.Tests;

/// <summary>
/// The Clans page: the search with its found, nothing-found and failed states, a clan opened with its tabs, the member
/// table sorted, filtered and paged, the clan on its way, a clan that could not be loaded, and the page at the window
/// sizes. The Wargaming API is answered by made-up clans; nothing is stored.
/// </summary>
[Collection("App")]
public class ClansPageTests(AppFixture app)
{
    private static List<ClanListing> Listings(int count) =>
        Enumerable.Range(1, count).Select(i => new ClanListing(i, $"T{i}", $"Test clan {i}", 10 + i, DateTimeOffset.UtcNow.AddDays(-100 - i))).ToList();

    /// <summary>A made-up clan: a commander, officers and midshipmen, two who joined this month, one hidden, two who left.</summary>
    private static ClanView FakeClan(int members = 30, string? description = "First paragraph.\nSecond paragraph.")
    {
        var now = DateTimeOffset.UtcNow;
        var list = Enumerable.Range(1, members).Select(i => new ClanMember(i, $"Member{i:00}",
            i == 1 ? "commander" : i <= 3 ? "executive_officer" : "private", i <= 2 ? now.AddDays(-5 * i) : now.AddDays(-100 - i))).ToList();
        var stats = list.ToDictionary(m => m.AccountId, m => m.AccountId == 4
            ? new MemberStats(null, null, null, true)
            : new MemberStats((int)m.AccountId * 100, 40 + m.AccountId, now.AddDays(-m.AccountId), false));
        var left = new List<LeftMember>
        {
            new(101, "Former01", "private", now.AddDays(-300), now.AddDays(-3), now.AddDays(-2)),
            new(102, "Former02", "officer", null, now.AddDays(-9), now.AddDays(-9)),
        };
        var info = new ClanInfo(77, "TEST", "Test Flotilla", description, now.AddDays(-500), members, "Member01", "Founder", "OLD", null,
            now.AddDays(-50), false);
        return new ClanView(Region.Eu, info, list, stats, left, null);
    }

    private ClansViewModel NewVm() => new(app.Host)
    {
        SearchClans = (_, _, _) => Task.FromResult(new List<ClanListing>()),
        LoadClan = (_, _, _) => Task.FromResult<ClanView?>(FakeClan()),
    };

    [Fact]
    public Task The_search_lists_what_it_found_says_when_nothing_was_found_and_shows_a_failure_with_a_retry() => app.OnUi(async () =>
    {
        var vm = NewVm();
        Assert.Equal(ClanBody.Results, vm.Body);
        Assert.Equal("Find a clan", vm.ResultsEmptyTitle);
        Assert.False(vm.ShowsResultsNote);

        vm.SearchClans = (_, text, _) => Task.FromResult(text == "te" ? Listings(40) : []);
        vm.ListTab = ClanListTab.Tracked;
        vm.Query = "te";
        Assert.Equal(ClanListTab.Results, vm.ListTab); // typing a search shows its results
        await vm.RunSearchAsync();
        Assert.Equal(40, vm.Results.Count);
        Assert.Equal("Search results (40)", vm.ResultsTabText);
        Assert.True(vm.ShowsResultsNote);
        Assert.True(vm.ResultPages.HasRows);
        Assert.Equal("[T1]", vm.ResultPages.Rows[0].TagText);
        vm.ResultPages.PageSize = 10;
        Assert.True(vm.ResultPages.HasPages);

        vm.Query = "zz";
        await vm.RunSearchAsync();
        Assert.Empty(vm.Results);
        Assert.False(vm.ResultPages.HasRows);
        Assert.Equal("No clan found", vm.ResultsEmptyTitle);
        Assert.Contains("No clan found for \"zz\"", vm.Message);

        vm.SearchClans = (_, _, _) => Task.FromException<List<ClanListing>>(new WgApiException(WgErrorKind.Transient, "Request timed out"));
        await vm.RunSearchAsync();
        Assert.True(vm.SearchFailed);
        Assert.Equal("The search did not work", vm.ResultsEmptyTitle);
        Assert.Equal("Request timed out", vm.Message);

        vm.SearchClans = (_, _, _) => Task.FromResult(Listings(1));
        await vm.RetrySearchCommand.ExecuteAsync(null);
        Assert.False(vm.SearchFailed);
        Assert.Single(vm.Results);
        Assert.Equal("1 clan", vm.Message);

        vm.Query = "t"; // fewer than two letters: nothing listed, the prompt again
        Assert.Empty(vm.Results);
        Assert.Equal("Find a clan", vm.ResultsEmptyTitle);
    });

    [Fact]
    public Task An_opened_clan_shows_its_figures_and_tabs_and_Close_goes_back_to_the_search() => app.OnUi(async () =>
    {
        var vm = NewVm();
        await vm.LoadAsync(Region.Eu, 77);
        Assert.True(vm.HasClan);
        Assert.Equal("[TEST] Test Flotilla", vm.Title);
        Assert.Equal("EU", vm.Server);
        Assert.Equal(ClanBody.Members, vm.Body);
        Assert.Equal("Members (30)", vm.MembersTabText);
        Assert.Equal("Joined (2)", vm.JoinedTabText);
        Assert.Equal("Left (2)", vm.LeftTabText);
        Assert.Equal(["MEMBERS", "COMMANDER", "CREATED", "JOINED", "LEFT", "LAST CHECK"], vm.Tiles.Select(t => t.Label));
        Assert.Equal("2", vm.Tiles.Single(t => t.Label == "JOINED").Value);
        Assert.Equal(["CLAN", "RENAMED", "DESCRIPTION", null], vm.AboutBlocks.Select(b => b.Title));
        Assert.Equal("Second paragraph.", vm.AboutBlocks[^1].Text);
        Assert.Equal(2, vm.JoinedPages.Rows.Count);
        Assert.Equal(2, vm.LeftPages.Rows.Count);

        foreach (var (tab, body) in new[] { (ClanTab.Joined, ClanBody.Joined), (ClanTab.Left, ClanBody.Left), (ClanTab.About, ClanBody.About) })
        {
            vm.Tab = tab;
            Assert.Equal(body, vm.Body);
        }

        // Refreshing the same clan keeps the tab; another clan starts on its members.
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(ClanTab.About, vm.Tab);
        vm.LoadClan = (_, _, _) => Task.FromResult<ClanView?>(FakeClan() with { Info = FakeClan().Info with { ClanId = 78, Tag = "OTHER" } });
        await vm.LoadAsync(Region.Eu, 78);
        Assert.Equal(ClanTab.Members, vm.Tab);

        vm.MemberFilter = "Member0";
        vm.CloseCommand.Execute(null);
        Assert.False(vm.HasClan);
        Assert.Equal(ClanBody.Results, vm.Body);
        Assert.Equal("", vm.MemberFilter);
        Assert.Empty(vm.Tiles);

        // A clan without a description says so on its About tab.
        vm.LoadClan = (_, _, _) => Task.FromResult<ClanView?>(FakeClan(description: null));
        await vm.LoadAsync(Region.Eu, 77);
        Assert.Equal("The clan has no description.", vm.AboutBlocks[^1].Text);
    });

    [Fact]
    public Task The_member_table_sorts_every_member_filters_by_name_and_turns_pages() => app.OnUi(async () =>
    {
        var (enabled, self) = (Anonymizer.Enabled, Anonymizer.Self);
        try
        {
            Anonymizer.Enabled = false;
            var vm = NewVm();
            await vm.LoadAsync(Region.Eu, 77);
            vm.MemberPages.PageSize = 10;
            Assert.True(vm.MemberPages.HasPages);
            Assert.Equal(("RoleOrder", false), (vm.MemberSortKey, vm.MemberSortDescending));
            Assert.Equal("Member01", vm.MemberPages.Rows[0].Name); // the commander first

            vm.SortMembersBy("WinRate");
            Assert.True(vm.MemberSortDescending); // the best first
            Assert.Equal("Member30", vm.MemberPages.Rows[0].Name);
            vm.MemberPages.NextCommand.Execute(null);
            vm.SortMembersBy("WinRate"); // a new order starts on the first page
            Assert.False(vm.MemberSortDescending);
            Assert.Equal("1–10 of 30", vm.MemberPages.RangeText);

            vm.MemberFilter = "member2";
            Assert.Equal(10, vm.MemberPages.Count); // Member20–29
            Assert.Null(vm.MemberEmptyText);
            vm.MemberFilter = "nobody";
            Assert.False(vm.MemberPages.HasRows);
            Assert.Equal("No member's name contains \"nobody\".", vm.MemberEmptyText);
            vm.ClearMemberFilterCommand.Execute(null);
            Assert.Equal(30, vm.MemberPages.Count);

            // A picture taken with --anonymize: the names are hidden, and the find box looks in what is shown.
            Anonymizer.Enabled = true;
            Anonymizer.Self = "Member01";
            var row = vm.Members.Single(m => m.Name == "Member01");
            Assert.Equal("You", row.DisplayName);
            Assert.Null(row.ClanTagText);
            vm.MemberFilter = "Member";
            Assert.False(vm.MemberPages.HasRows);
            vm.MemberFilter = "You";
            Assert.Equal(1, vm.MemberPages.Count);
            Assert.DoesNotContain("Member01", vm.Facts);
        }
        finally
        {
            (Anonymizer.Enabled, Anonymizer.Self) = (enabled, self);
        }
    });

    [Fact]
    public Task A_clan_on_its_way_shows_the_loading_state_and_one_that_fails_shows_why() => app.OnUi(async () =>
    {
        var vm = NewVm();
        var arriving = new TaskCompletionSource<ClanView?>();
        vm.LoadClan = (_, _, _) => arriving.Task;
        var load = vm.LoadAsync(Region.Eu, 77);
        Assert.True(vm.ShowsLoadingState);
        Assert.Equal(ClanBody.Loading, vm.Body);

        vm.CloseCommand.Execute(null); // Cancel
        Assert.False(vm.IsLoading);
        Assert.Equal(ClanBody.Results, vm.Body);
        arriving.SetResult(FakeClan());
        await load;
        Assert.False(vm.HasClan); // the cancelled clan does not open after all

        vm.LoadClan = (_, _, _) => Task.FromException<ClanView?>(new WgApiException(WgErrorKind.Transient, "HTTP 503", 503));
        await vm.LoadAsync(Region.Eu, 77);
        Assert.Equal("HTTP 503", vm.Error);
        Assert.False(vm.IsLoading);
        vm.DismissErrorCommand.Execute(null);
        Assert.Null(vm.Error);

        vm.LoadClan = (_, _, _) => Task.FromResult<ClanView?>(null);
        await vm.LoadAsync(Region.Eu, 77);
        Assert.Equal("The server has no clan with this ID any more.", vm.Error);
    });

    [Fact]
    public Task The_page_does_not_scroll_and_keeps_every_tab_in_the_smallest_window() => app.OnUi(async () =>
    {
        var vm = NewVm();
        vm.LoadClan = (_, _, _) => Task.FromResult<ClanView?>(FakeClan(members: 44));
        await vm.LoadAsync(Region.Eu, 77);
        var view = new ClansView { DataContext = vm };

        // The window Foretop opens with: the figures in their strip, a page of members.
        await Shown(view, new Size(1008, 600), v =>
        {
            Assert.Equal(Visibility.Visible, Named<Border>(v, "TileRow").Visibility);
            Assert.True(vm.MemberPages.PageSize >= 8);
            NoScrolling(v);
        });

        // The smallest window at a text size of 150 %: the figures give way to the table, every tab stays in view.
        await Shown(view, new Size(480, 330), v =>
        {
            Assert.Equal(Visibility.Collapsed, Named<Border>(v, "TileRow").Visibility);
            Assert.True(vm.MemberPages.PageSize >= 4, $"{vm.MemberPages.PageSize} rows");
            Assert.True(vm.MemberPages.HasPages);
            foreach (var tab in Descendants(v).OfType<RadioButton>().Where(r => r.GroupName == "clanTab"))
            {
                Assert.True(tab.IsVisible);
                var right = tab.TransformToAncestor(v).Transform(new Point(tab.ActualWidth, 0)).X;
                Assert.True(right <= v.ActualWidth, $"{tab.Content} ends at {right}");
            }
            NoScrolling(v);
        });

        // The About tab turns pages of whole paragraphs.
        vm.LoadClan = (_, _, _) => Task.FromResult<ClanView?>(FakeClan(description: string.Join('\n', Enumerable.Range(1, 12).Select(i =>
            $"Paragraph {i}, long enough to wrap onto a second line in a narrow window at a large text size."))));
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.Tab = ClanTab.About;
        await Shown(view, new Size(480, 330), v =>
        {
            var pager = Named<ContentControl>(v, "AboutPager");
            Assert.Equal(Visibility.Visible, pager.Visibility);
            Assert.IsType<PagerCommands>(pager.Content);
            NoScrolling(v);
        });
    });

    private static T Named<T>(FrameworkElement view, string name) => Assert.IsType<T>(view.FindName(name));

    private static void NoScrolling(DependencyObject view) =>
        Assert.All(Descendants(view).OfType<ScrollViewer>().Where(s => s.IsVisible && s.TemplatedParent is not System.Windows.Controls.Primitives.TextBoxBase and not ComboBox),
            s => Assert.Equal((0.0, 0.0), (s.ScrollableHeight, s.ScrollableWidth)));

    private static async Task Shown<T>(T view, Size size, Action<T> check) where T : FrameworkElement
    {
        (view.Width, view.Height) = (size.Width, size.Height);
        (view.HorizontalAlignment, view.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        var window = new Window
        {
            Content = new Grid { Children = { view } },
            Width = 1100, Height = 700, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false,
        };
        try
        {
            window.Show();
            for (var pass = 0; pass < 8; pass++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(view);
        }
        finally
        {
            window.Content = null;
            ((Grid)view.Parent)?.Children.Remove(view);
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
