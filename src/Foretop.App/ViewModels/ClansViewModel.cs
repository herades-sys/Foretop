using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.Core.Api;
using Foretop.Core.Clans;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>One member in the clan table.</summary>
public sealed record ClanMemberRow(long AccountId, string Name, string Role, int RoleOrder, DateTimeOffset? JoinedAt, int? DaysInClan,
    int? Battles, double? WinRate, DateTimeOffset? LastBattle, bool Hidden)
{
    public string JoinedText => JoinedAt is { } j ? j.LocalDateTime.ToString("d", CultureInfo.CurrentCulture) : "—";
    public string DaysText => DaysInClan is int d ? d.ToString("N0", CultureInfo.CurrentCulture) : "—";
    public string BattlesText => Hidden ? "hidden" : Battles is int b ? b.ToString("N0", CultureInfo.CurrentCulture) : "—";
    public string WinRateText => WinRate is double w ? w.ToString("0.0", CultureInfo.CurrentCulture) + " %" : "—";

    /// <summary>Win-rate colour from 10 battles, as in Live Battle.</summary>
    public double? WinRateRated => Battles >= RatingScale.MinBattles ? WinRate : null;
    public string LastBattleText => LastBattle is { } l ? l.LocalDateTime.ToString("d", CultureInfo.CurrentCulture) : "—";

    /// <summary>The name as the pages show it ("Player 3" in a picture taken with --anonymize); the profile opens with <see cref="Name"/>.</summary>
    public string DisplayName => Services.Anonymizer.Name(Name);

    /// <summary>No tag before the name: every member has the clan's own (for the PlayerNameCell template).</summary>
    public string? ClanTagText => null;
}

/// <summary>A change in the member list: who joined (official join date) or left (seen by Foretop).</summary>
public sealed record ClanChangeRow(string Name, string When, string Detail)
{
    /// <summary>The name as the pages show it ("Player 3" in a picture taken with --anonymize).</summary>
    public string DisplayName => Services.Anonymizer.Name(Name);
}

/// <summary>A clan the search found, as a line of the results table.</summary>
public sealed record ClanResultRow(ClanListing Clan)
{
    public string TagText => $"[{Clan.Tag}]";
    public string Name => Clan.Name;
    public int Members => Clan.Members;
    public string MembersText => Clan.Members.ToString("N0", CultureInfo.CurrentCulture);
    public string CreatedText => Clan.CreatedAt is { } c ? c.LocalDateTime.ToString("d", CultureInfo.CurrentCulture) : "—";
}

/// <summary>A tracked clan, as a line of its table.</summary>
public sealed record TrackedClanRow(ClanRecord Clan)
{
    public string TagText => $"[{Clan.Tag}]";
    public string Name => Clan.Name;
    public string Server => Regions.Short(Clan.Region);
    public string LastCheckedText => Clan.LastChecked.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);
}

/// <summary>A block of the About tab of a clan: a small head and its text.</summary>
public sealed record ClanAboutBlock(string? Title, string Text);

/// <summary>The tabs of the Clans page while no clan is open.</summary>
public enum ClanListTab
{
    Results,
    Tracked,
}

/// <summary>The tabs of an open clan.</summary>
public enum ClanTab
{
    Members,
    Joined,
    Left,
    About,
}

/// <summary>What the body of the Clans page shows.</summary>
public enum ClanBody
{
    Results,
    Tracked,
    Loading,
    Members,
    Joined,
    Left,
    About,
}

/// <summary>Clan search: find a clan, see its members, who joined recently and who left since Foretop's first check.</summary>
public sealed partial class ClansViewModel : ObservableObject
{
    /// <summary>"Joined recently" covers this many days.</summary>
    public const int RecentDays = 30;

    private readonly AppHost _host;
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _trackTimer;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _loadCts;
    private bool _settingTracked;

    public ClansViewModel(AppHost host)
    {
        _host = host;
        SearchClans = (region, text, ct) => _host.Clans.SearchAsync(region, text, ct);
        LoadClan = (region, clanId, ct) => _host.Clans.LoadAsync(region, clanId, withStats: true, ct);
        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, async (_, _) => await RunSearchAsync(),
            Dispatcher.CurrentDispatcher);
        _debounce.Stop();
        // Tracked clans: a first check a minute after start, then every half hour (each clan at most every 6 hours).
        _trackTimer = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, async (_, _) => await CheckTrackedAsync(),
            Dispatcher.CurrentDispatcher);
        _trackTimer.Stop();
        Results.CollectionChanged += (_, _) => ListResults();
        TrackedClans.CollectionChanged += (_, _) => ListTracked();
    }

    /// <summary>How a search asks the server; the tests answer instead of the Wargaming API.</summary>
    internal Func<Region, string, CancellationToken, Task<List<ClanListing>>> SearchClans { get; set; }

    /// <summary>How a clan is loaded with its members and their statistics; the tests answer instead of the Wargaming API.</summary>
    internal Func<Region, long, CancellationToken, Task<ClanView?>> LoadClan { get; set; }

    /// <summary>Starts the background checks of tracked clans (not in development snapshot runs).</summary>
    public void StartTracking() => _trackTimer.Start();

    public event Action<string, Region>? ProfileRequested;

    public ObservableCollection<ClanListing> Results { get; } = [];
    public ObservableCollection<ClanRecord> TrackedClans { get; } = [];

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _message = "Type at least two letters of a clan tag or name.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsEmptyTitle))]
    private bool _isSearching;

    /// <summary>The last search did not reach the server or was refused: the results tab shows it as an error.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsEmptyTitle))]
    private bool _searchFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLoadingState), nameof(Body))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClan), nameof(Title), nameof(Facts), nameof(RenameText), nameof(HistoryNote), nameof(ShowsLoadingState),
        nameof(IsDisbanded), nameof(Server), nameof(TrackTip), nameof(Body), nameof(MemberEmptyText))]
    private ClanView? _clan;

    [ObservableProperty] private IReadOnlyList<ClanMemberRow> _members = [];
    [ObservableProperty] private IReadOnlyList<ClanChangeRow> _joined = [];
    [ObservableProperty] private IReadOnlyList<ClanChangeRow> _left = [];
    [ObservableProperty] private bool _isTracked;
    [ObservableProperty] private string? _error;

    public bool HasClan => Clan is not null;
    public string Title => Clan is { } c ? $"[{c.Info.Tag}] {c.Info.Name}" : "";

    /// <summary>The page has nothing to show but the clan that is coming.</summary>
    public bool ShowsLoadingState => IsLoading && Clan is null;

    public bool IsDisbanded => Clan?.Info.Disbanded == true;

    /// <summary>The server of the open clan ("EU").</summary>
    public string Server => Clan is { } c ? Regions.Short(c.Region) : "";

    public string TrackTip => Clan?.Record is { Tracked: true }
        ? "Tracked: checked every 6 hours while Foretop runs, so departures are noticed even when you do not open it"
        : "Check this clan every 6 hours while Foretop runs, so departures are noticed even when you do not open it";

    public string Facts => Clan is not { Info: var i } ? "" : string.Join("  ·  ", new[]
    {
        $"{i.MembersCount} members",
        i.CreatedAt is { } created ? $"created {created.LocalDateTime:d}" : null,
        i.LeaderName is { } leader ? $"commander {Services.Anonymizer.Name(leader)}" : null,
        i.CreatorName is { } creator && creator != i.LeaderName ? $"founded by {Services.Anonymizer.Name(creator)}" : null,
        i.Disbanded ? "disbanded" : null,
        Regions.Label(Clan!.Region),
    }.Where(s => s is not null));

    public string? RenameText => Clan?.Info is { RenamedAt: { } at } i && (i.OldTag is not null || i.OldName is not null)
        ? $"Renamed {at.LocalDateTime:d} from [{i.OldTag ?? i.Tag}] {i.OldName ?? i.Name}"
        : null;

    public string HistoryNote => Clan?.Record is not { } r ? ""
        : r.FirstChecked >= DateTimeOffset.UtcNow.AddMinutes(-1) && Left.Count == 0
            ? "First look at this clan: from now on Foretop notices who leaves, each time it checks the clan. The Wargaming API lists only current members, so earlier departures are unknown. Track the clan to have it checked every 6 hours while Foretop runs."
            : $"Foretop has checked this clan since {r.FirstChecked.LocalDateTime:g} (last check {r.LastChecked.LocalDateTime:g}); departures before the first check are unknown, and departures are kept for {Core.Data.PrivacyCleanup.RetentionDays} days (privacy)."
              + (r.Tracked ? " Tracked: checked every 6 hours while Foretop runs." : " Track the clan to have it checked every 6 hours while Foretop runs.");

    // ------------------------------------------------------------------ tabs

    /// <summary>The tab of the page while no clan is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Body), nameof(ShowsResultsNote))]
    private ClanListTab _listTab;

    /// <summary>The line beside the tabs says what the search found; while the results list nothing, the list itself says it.</summary>
    public bool ShowsResultsNote => ListTab == ClanListTab.Results && Results.Count > 0;

    /// <summary>The tab of the open clan.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Body))]
    private ClanTab _tab;

    /// <summary>The one card the body shows: a list while no clan is open, the clan's tab, or the clan on its way.</summary>
    public ClanBody Body => ShowsLoadingState ? ClanBody.Loading
        : Clan is null ? ListTab == ClanListTab.Tracked ? ClanBody.Tracked : ClanBody.Results
        : Tab switch { ClanTab.Joined => ClanBody.Joined, ClanTab.Left => ClanBody.Left, ClanTab.About => ClanBody.About, _ => ClanBody.Members };

    public string ResultsTabText => Results.Count == 0 ? "Search results" : $"Search results ({Results.Count})";
    public string TrackedTabText => TrackedClans.Count == 0 ? "Tracked clans" : $"Tracked clans ({TrackedClans.Count})";
    public string MembersTabText => $"Members ({Members.Count})";
    public string JoinedTabText => $"Joined ({Joined.Count})";
    public string LeftTabText => $"Left ({Left.Count})";

    /// <summary>The head of the results tab while it lists nothing.</summary>
    public string ResultsEmptyTitle => SearchFailed ? "The search did not work" : IsSearching ? "Searching…" : _noneFound ? "No clan found" : "Find a clan";

    /// <summary>The last search answered and found nothing.</summary>
    private bool _noneFound;

    private void SetNoneFound(bool value)
    {
        if (_noneFound == value) return;
        _noneFound = value;
        OnPropertyChanged(nameof(ResultsEmptyTitle));
    }

    // ------------------------------------------------------------------ the lists, a page at a time

    public PagedList<ClanResultRow> ResultPages { get; } = new();
    public PagedList<TrackedClanRow> TrackedPages { get; } = new();
    public PagedList<ClanMemberRow> MemberPages { get; } = new();
    public PagedList<ClanChangeRow> JoinedPages { get; } = new();
    public PagedList<ClanChangeRow> LeftPages { get; } = new();

    private void ListResults()
    {
        ResultPages.Set(Results.Select(c => new ClanResultRow(c)).ToList(), firstPage: true);
        OnPropertyChanged(nameof(ResultsTabText));
        OnPropertyChanged(nameof(ShowsResultsNote));
    }

    private void ListTracked()
    {
        TrackedPages.Set(TrackedClans.Select(c => new TrackedClanRow(c)).ToList(), firstPage: false);
        OnPropertyChanged(nameof(TrackedTabText));
    }

    /// <summary>Only members whose name contains this are listed.</summary>
    [ObservableProperty] private string _memberFilter = "";

    partial void OnMemberFilterChanged(string value) => ListMembers(firstPage: true);

    private readonly TableSort<ClanMemberRow> _memberSort = new("RoleOrder", false, MemberColumn,
        key => key is "JoinedAt" or "DaysInClan" or "Battles" or "WinRate" or "LastBattle");

    public string MemberSortKey => _memberSort.Key;
    public bool MemberSortDescending => _memberSort.Descending;

    /// <summary>A click on a column header of the member table: it sorts every member, not the page in view.</summary>
    public void SortMembersBy(string key)
    {
        if (!_memberSort.Toggle(key)) return;
        ListMembers(firstPage: true);
    }

    private static Func<ClanMemberRow, IComparable?>? MemberColumn(string key) => key switch
    {
        "Name" => r => r.DisplayName,
        "RoleOrder" => r => r.RoleOrder,
        "JoinedAt" => r => r.JoinedAt,
        "DaysInClan" => r => r.DaysInClan,
        "Battles" => r => r.Battles,
        "WinRate" => r => r.WinRate,
        "LastBattle" => r => r.LastBattle,
        _ => null,
    };

    /// <summary>What the member table says when the find box leaves nobody; null while it lists members.</summary>
    public string? MemberEmptyText => MemberPages.HasRows || Clan is null ? null
        : Members.Count == 0 ? "The Wargaming API lists no members for this clan."
        : $"No member's name contains \"{MemberFilter.Trim()}\".";

    private void ListMembers(bool firstPage)
    {
        var find = MemberFilter.Trim();
        var shown = find.Length == 0 ? Members : Members.Where(m => m.DisplayName.Contains(find, StringComparison.CurrentCultureIgnoreCase)).ToList();
        MemberPages.Set(_memberSort.Apply(shown), firstPage);
        OnPropertyChanged(nameof(MemberEmptyText));
    }

    [RelayCommand]
    private void ClearMemberFilter() => MemberFilter = "";

    partial void OnMembersChanged(IReadOnlyList<ClanMemberRow> value)
    {
        ListMembers(firstPage: true);
        OnPropertyChanged(nameof(MembersTabText));
    }

    partial void OnJoinedChanged(IReadOnlyList<ClanChangeRow> value)
    {
        JoinedPages.Set(value, firstPage: true);
        OnPropertyChanged(nameof(JoinedTabText));
    }

    partial void OnLeftChanged(IReadOnlyList<ClanChangeRow> value)
    {
        LeftPages.Set(value, firstPage: true);
        OnPropertyChanged(nameof(LeftTabText));
    }

    // ------------------------------------------------------------------ the open clan: figures and the About tab

    /// <summary>The clan's figures in one strip; the ones with the highest step-out leave a narrow window first.</summary>
    [ObservableProperty] private IReadOnlyList<ProfileTile> _tiles = [];

    /// <summary>The About tab: what the clan is, a rename, its own description paragraph by paragraph.</summary>
    [ObservableProperty] private IReadOnlyList<ClanAboutBlock> _aboutBlocks = [];

    partial void OnClanChanged(ClanView? value)
    {
        Tiles = value is null ? [] : BuildTiles(value);
        AboutBlocks = value is null ? [] : BuildAbout();
    }

    private List<ProfileTile> BuildTiles(ClanView c)
    {
        var i = c.Info;
        var r = c.Record;
        return
        [
            new("MEMBERS", i.MembersCount.ToString("N0", CultureInfo.CurrentCulture), Regions.Label(c.Region), null, 0,
                "Members now, as the Wargaming API lists them"),
            new("COMMANDER", i.LeaderName is { } leader ? Services.Anonymizer.Name(leader) : "—", null, null, 2, "The clan's commander"),
            new("CREATED", i.CreatedAt is { } created ? created.LocalDateTime.ToString("d", CultureInfo.CurrentCulture) : "—",
                i.CreatorName is { } creator && creator != i.LeaderName ? $"founded by {Services.Anonymizer.Name(creator)}" : null, null, 3,
                "When the clan was founded"),
            new("JOINED", Joined.Count.ToString("N0", CultureInfo.CurrentCulture), $"in the last {RecentDays} days", null, 1,
                "Current members who joined in the last 30 days (official join dates)"),
            new("LEFT", Left.Count.ToString("N0", CultureInfo.CurrentCulture), "seen by Foretop", null, 4,
                "Members who left since Foretop's first check of the clan"),
            new("LAST CHECK", r is null ? "—" : r.LastChecked.LocalDateTime.ToString("g", CultureInfo.CurrentCulture),
                r?.Tracked == true ? "tracked, every 6 hours" : "not tracked", null, 5, "When Foretop last looked at the member list"),
        ];
    }

    private List<ClanAboutBlock> BuildAbout()
    {
        var blocks = new List<ClanAboutBlock> { new("CLAN", Facts) };
        if (RenameText is { } renamed) blocks.Add(new("RENAMED", renamed));
        var paragraphs = (Clan?.Info.Description ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var p = 0; p < paragraphs.Length; p++) blocks.Add(new(p == 0 ? "DESCRIPTION" : null, paragraphs[p]));
        if (paragraphs.Length == 0) blocks.Add(new("DESCRIPTION", "The clan has no description."));
        return blocks;
    }

    // ------------------------------------------------------------------ search

    partial void OnQueryChanged(string value)
    {
        _debounce.Stop();
        SetNoneFound(false);
        if (value.Trim().Length >= 2)
        {
            _debounce.Start();
            ListTab = ClanListTab.Results;
        }
        else
        {
            Results.Clear();
            SearchFailed = false;
            Message = "Type at least two letters of a clan tag or name.";
        }
    }

    partial void OnIsTrackedChanged(bool value)
    {
        if (_settingTracked || Clan is not { } c) return;
        _host.Clans.Store.SetTracked(c.Region, c.Info.ClanId, value);
        Clan = c with { Record = _host.Clans.Store.Get(c.Region, c.Info.ClanId) };
        LoadTracked();
    }

    public void OnShown() => LoadTracked();

    private void LoadTracked()
    {
        TrackedClans.Clear();
        foreach (var t in _host.Clans.Store.Tracked()) TrackedClans.Add(t);
    }

    /// <summary>The search again, after it failed.</summary>
    [RelayCommand]
    private Task RetrySearch() => RunSearchAsync();

    internal async Task RunSearchAsync()
    {
        _debounce.Stop();
        _searchCts?.Cancel();
        var mine = _searchCts = new CancellationTokenSource();
        var text = Query.Trim();
        if (text.Length < 2) return;
        IsSearching = true;
        try
        {
            var found = await SearchClans(_host.Region, text, mine.Token);
            if (mine.IsCancellationRequested) return;
            SearchFailed = false;
            SetNoneFound(found.Count == 0);
            Results.Clear();
            foreach (var c in found) Results.Add(c);
            Message = found.Count switch
            {
                0 => $"No clan found for \"{text}\" on {Regions.Label(_host.Region)}.",
                >= 30 => "The first 30 clans; type more of the tag or name to narrow it down.",
                1 => "1 clan",
                var n => $"{n} clans",
            };
        }
        catch (WgApiException ex)
        {
            if (mine.IsCancellationRequested) return;
            Results.Clear();
            SetNoneFound(false);
            SearchFailed = true;
            Message = ex.Message;
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(mine, _searchCts)) IsSearching = false; }
    }

    // ------------------------------------------------------------------ opening a clan

    [RelayCommand]
    private Task Open(ClanListing? clan) => clan is null ? Task.CompletedTask : LoadAsync(_host.Region, clan.ClanId);

    [RelayCommand]
    private Task OpenTracked(ClanRecord? clan) => clan is null ? Task.CompletedTask : LoadAsync(clan.Region, clan.ClanId);

    [RelayCommand]
    private Task Refresh() => Clan is { } c ? LoadAsync(c.Region, c.Info.ClanId) : Task.CompletedTask;

    /// <summary>Back from the clan to the search results and the tracked clans; a load still on its way is dropped.</summary>
    [RelayCommand]
    private void Close()
    {
        _loadCts?.Cancel();
        IsLoading = false;
        Error = null;
        Clan = null;
        Tab = ClanTab.Members;
        MemberFilter = "";
    }

    [RelayCommand]
    private void DismissError() => Error = null;

    [RelayCommand]
    private void OpenMember(ClanMemberRow? row)
    {
        if (row is not null && Clan is { } c) ProfileRequested?.Invoke(row.Name, c.Region);
    }

    [RelayCommand]
    private void OpenWowsNumbers()
    {
        if (Clan is { } c) Process.Start(new ProcessStartInfo(ClanService.WowsNumbersUrl(c.Region, c.Info.ClanId, c.Info.Tag)) { UseShellExecute = true });
    }

    /// <summary>Opens the clan with this tag (Live Battle → right-click → Open clan).</summary>
    public async Task OpenTagAsync(string tag, Region region)
    {
        Query = tag;
        _debounce.Stop();
        Results.Clear();
        Message = $"Clan [{tag}] from the battle";
        try
        {
            if (await _host.Clans.FindByTagAsync(region, tag, CancellationToken.None) is { } c) await LoadAsync(region, c.ClanId);
            else Error = $"No clan [{tag}] found on {Regions.Label(region)}.";
        }
        catch (WgApiException ex) { Error = ex.Message; }
    }

    public async Task LoadAsync(Region region, long clanId)
    {
        _loadCts?.Cancel();
        var mine = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        Error = null;
        try
        {
            var view = await LoadClan(region, clanId, mine.Token);
            if (mine.IsCancellationRequested) return;
            if (view is null)
            {
                Error = "The server has no clan with this ID any more.";
                return;
            }
            var other = Clan is not { } shown || shown.Region != view.Region || shown.Info.ClanId != view.Info.ClanId;
            Show(view);
            if (other)
            {
                Tab = ClanTab.Members;
                MemberFilter = "";
            }
            LoadTracked();
        }
        catch (WgApiException ex) { Error = ex.Message; }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            _host.Log.LogWarning(ex, "Clan {Id} could not be shown", clanId);
            Error = "The clan could not be loaded: " + Services.FriendlyError.Of(ex);
        }
        finally { if (ReferenceEquals(mine, _loadCts)) IsLoading = false; }
    }

    private void Show(ClanView view)
    {
        var now = DateTimeOffset.UtcNow;
        Members = view.Members.Select(m =>
        {
            view.Stats.TryGetValue(m.AccountId, out var s);
            return new ClanMemberRow(m.AccountId, m.Name, ClanService.RoleLabel(m.Role), ClanService.RoleOrder(m.Role), m.JoinedAt,
                m.JoinedAt is { } j ? (int)(now - j).TotalDays : null, s?.Battles, s?.WinRate, s?.LastBattle, s?.Hidden == true);
        }).ToList();
        Joined = view.Members.Where(m => m.JoinedAt is { } j && now - j <= TimeSpan.FromDays(RecentDays))
            .OrderByDescending(m => m.JoinedAt)
            .Select(m => new ClanChangeRow(m.Name, m.JoinedAt!.Value.LocalDateTime.ToString("d", CultureInfo.CurrentCulture),
                ClanService.RoleLabel(m.Role)))
            .ToList();
        Left = view.Left.Select(l => new ClanChangeRow(l.Name,
                l.LastSeen.LocalDateTime.Date == l.Noticed.LocalDateTime.Date
                    ? l.Noticed.LocalDateTime.ToString("d", CultureInfo.CurrentCulture)
                    : $"{l.LastSeen.LocalDateTime:d} – {l.Noticed.LocalDateTime:d}",
                ClanService.RoleLabel(l.Role) + (l.JoinedAt is { } j ? $", member since {j.LocalDateTime:d}" : "")))
            .ToList();
        _settingTracked = true;
        IsTracked = view.Record?.Tracked == true;
        _settingTracked = false;
        Clan = view;
    }

    private async Task CheckTrackedAsync()
    {
        _trackTimer.Interval = TimeSpan.FromMinutes(30);
        try
        {
            if (await _host.Clans.CheckTrackedAsync(CancellationToken.None) > 0)
            {
                LoadTracked();
                if (Clan is { } c && !IsLoading) // the clan on screen may have changed
                    Show(c with { Left = _host.Clans.Store.Left(c.Region, c.Info.ClanId), Record = _host.Clans.Store.Get(c.Region, c.Info.ClanId) });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _host.Log.LogWarning(ex, "Tracked clans not checked");
        }
    }
}
