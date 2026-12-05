using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>The lists of the Dashboard's players card.</summary>
public enum DashboardPlayers
{
    MetMost,
    Viewed,
    Searched,
}

/// <summary>
/// Overview: the status tiles, the running battle, the last battle, your results, recent battles and frequent players.
/// Only data the app already has.
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly LiveBattleViewModel? _live;
    private readonly DispatcherTimer _statusTimer;
    private bool _dirty = true;

    /// <summary>Battles further apart than this start a new session.</summary>
    public static readonly TimeSpan SessionGap = TimeSpan.FromHours(1);

    private Dictionary<string, HistoryRow> _historyByKey = new();

    /// <param name="live">The Live Battle page: the card of the running battle shows what that page has loaded.</param>
    public DashboardViewModel(AppHost host, LiveBattleViewModel? live = null)
    {
        _host = host;
        _live = live;
        if (live is not null) live.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LiveBattleViewModel.HasRunningBattle) or nameof(LiveBattleViewModel.IsInBattle)
                or nameof(LiveBattleViewModel.IsLoadingStats) or nameof(LiveBattleViewModel.LoadingText) or nameof(LiveBattleViewModel.LoadFailed)
                or nameof(LiveBattleViewModel.LineupText) or nameof(LiveBattleViewModel.MapName)) UpdateLive();
        };
        var ui = Dispatcher.CurrentDispatcher;
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => UpdateStatus(), ui);
        _statusTimer.Start(); // the Dashboard is the first page
        UpdateStatus();
        host.Results.Changed += () => ui.BeginInvoke(() =>
        {
            _dirty = true; // a new battle also means a new history row; this reloads both
            EnsureLoadedAsync().LogFailure(_host.Log, "Loading the Dashboard");
        });
        host.PlayerLists.Changed += () => ui.BeginInvoke(LoadPlayerLists);
        LoadPlayerLists();
    }

    // ---- The players card: the players met most, the profiles viewed last, the searches made last ----

    /// <summary>Which of its three lists the players card shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMetMost), nameof(ShowViewed), nameof(ShowSearched))]
    private DashboardPlayers _playersShown;

    public bool ShowMetMost => PlayersShown == DashboardPlayers.MetMost;
    public bool ShowViewed => PlayersShown == DashboardPlayers.Viewed;
    public bool ShowSearched => PlayersShown == DashboardPlayers.Searched;

    /// <summary>How many entries the two lists take at most; the card shows as many of them as fit.</summary>
    private const int PlayerListLength = 14;

    public ObservableCollection<ListedPlayerRow> ViewedPlayers { get; } = [];
    public ObservableCollection<SearchEntryRow> RecentSearches { get; } = [];

    /// <summary>Open the profile of a viewed player (name, server).</summary>
    public event Action<string, Core.Api.Region>? PlayerRequested;

    /// <summary>Make this search again on Player Search.</summary>
    public event Action<Core.Data.SearchEntry>? SearchRequested;

    private void LoadPlayerLists()
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var favourites = _host.PlayerLists.Favourites();
            ViewedPlayers.Clear();
            foreach (var p in _host.PlayerLists.Viewed().Take(PlayerListLength))
                ViewedPlayers.Add(new ListedPlayerRow(p, favourites.Any(f => f.Is(p.Region, p.Name)), now));
            RecentSearches.Clear();
            foreach (var s in _host.PlayerLists.Searches().Take(PlayerListLength)) RecentSearches.Add(new SearchEntryRow(s));
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _host.Log.LogWarning(ex, "Viewed players and searches not read for the Dashboard");
        }
    }

    [RelayCommand]
    private void OpenViewed(ListedPlayerRow? row)
    {
        if (row is not null) PlayerRequested?.Invoke(row.Player.Name, row.Player.Region);
    }

    [RelayCommand]
    private void RepeatSearch(SearchEntryRow? row)
    {
        if (row is not null) SearchRequested?.Invoke(row.Entry);
    }

    /// <summary>
    /// The status cards are refreshed every 2 s, which counts the cached responses in the database each time. That
    /// runs only while the page is on screen (the shell says when); coming back refreshes at once.
    /// </summary>
    public void SetShown(bool shown)
    {
        if (shown == _statusTimer.IsEnabled) return;
        if (shown)
        {
            LoadPlayerLists(); // "2 min ago" moves on
            UpdateStatus();
            _statusTimer.Start();
        }
        else _statusTimer.Stop();
    }

    internal bool IsRefreshingStatus => _statusTimer.IsEnabled;

    /// <summary>The Live Battle page; the card of the running battle binds its team figures to it.</summary>
    public LiveBattleViewModel? Live => _live;

    // ---- the lists: as many rows as their tables have room for (the page does not scroll)

    private IReadOnlyList<BattleResult> _ownAll = [];
    private IReadOnlyList<HistoryRow> _recentAll = [];

    /// <summary>How many rows the table of your results has room for; set by the view.</summary>
    [ObservableProperty] private int _ownCapacity = 12;

    /// <summary>How many rows the table of recent battles has room for; set by the view.</summary>
    [ObservableProperty] private int _recentCapacity = 6;

    partial void OnOwnCapacityChanged(int value) => FillOwn();
    partial void OnRecentCapacityChanged(int value) => FillRecent();

    private void FillOwn()
    {
        OwnBattles.Clear();
        foreach (var r in _ownAll.Take(Math.Max(1, OwnCapacity)))
            OwnBattles.Add(new OwnBattleRow(r, _host.Ships.Get(r.ShipId), _historyByKey.GetValueOrDefault(r.BattleKey), _host.ShipData.FindById(r.ShipId)));
    }

    private void FillRecent()
    {
        RecentBattles.Clear();
        foreach (var r in _recentAll.Take(Math.Max(1, RecentCapacity))) RecentBattles.Add(r);
    }

    /// <summary>The list card shows your results (true) or the recorded battles. Only your choice where there are results.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRecentBattles), nameof(OwnShown), nameof(RecentShown))]
    private bool _showOwnResults = true;

    public bool ShowRecentBattles
    {
        get => !ShowOwnResults;
        set => ShowOwnResults = !value;
    }

    /// <summary>Your results are on screen: there are some from the last two days, and they are chosen.</summary>
    public bool OwnShown => HasResults && ShowOwnResults;
    public bool RecentShown => !OwnShown;

    partial void OnHasResultsChanged(bool value)
    {
        OnPropertyChanged(nameof(OwnShown));
        OnPropertyChanged(nameof(RecentShown));
    }

    /// <summary>"1 battle waiting for its result", under the two lines of totals; null when none is.</summary>
    [ObservableProperty] private string? _pendingText;

    public ObservableCollection<OwnBattleRow> OwnBattles { get; } = [];
    [ObservableProperty] private ResultSummaryView? _sessionResults;
    [ObservableProperty] private ResultSummaryView? _todayResults;
    [ObservableProperty] private bool _hasResults;

    /// <summary>Your results this session and today, from the stored battle results.</summary>
    private void LoadResults()
    {
        try
        {
            var now = DateTimeOffset.Now;
            var rows = _host.Results.Store.Since(now.AddDays(-2), 200);
            HasResults = rows.Count > 0;
            var session = ResultMath.Session(rows, SessionGap);
            if (session.Count > 0 && now - session[0].StartedAt > SessionGap) session = []; // last session is over
            var midnight = new DateTimeOffset(now.Date, now.Offset);
            var today = rows.Where(r => r.StartedAt >= midnight).ToList();
            bool Test(BattleResult r) => _host.ShipData.FindById(r.ShipId)?.IsTestShip == true;

            // Battles in ships in testing show no values, so they stay out of the totals too.
            SessionResults = new ResultSummaryView("THIS SESSION",
                session.Count == 0 ? "No battle in the last hour" : $"Since {session[^1].StartedAt.LocalDateTime:t}",
                ResultTotals.Of(session.Where(r => !Test(r)).ToList()));
            TodayResults = new ResultSummaryView("TODAY", now.ToString("D", System.Globalization.CultureInfo.CurrentCulture),
                ResultTotals.Of(today.Where(r => !Test(r)).ToList()));

            PendingText = new[] { TodayResults.Pending, SessionResults.Pending }.FirstOrDefault(p => !string.IsNullOrEmpty(p));

            _ownAll = rows;
            FillOwn();
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Loading battle results failed");
            LoadError = "Your results could not be loaded: " + FriendlyError.Of(ex) + " Details are in the log (Settings → About → Open log folder).";
        }
    }

    public event Action<string>? ProfileRequested;
    public event Action<Core.Data.BattleRecord>? BattleRequested;
    public event Action<Page>? PageRequested;

    public ObservableCollection<HistoryRow> RecentBattles { get; } = [];
    public ObservableCollection<EncounteredPlayer> FrequentPlayers { get; } = [];

    [ObservableProperty] private string _clientTitle = "";
    [ObservableProperty] private string _clientDetail = "";
    [ObservableProperty] private string _clientLevel = "Unknown";
    [ObservableProperty] private string _apiTitle = "";
    [ObservableProperty] private string _apiDetail = "";
    [ObservableProperty] private string _apiLevel = "Unknown";
    [ObservableProperty] private HistoryRow? _lastBattle;
    [ObservableProperty] private string _historySummary = "";

    // ---- the status tiles
    /// <summary>The game folder, or what the watcher says where none is known (the tile's small line).</summary>
    [ObservableProperty] private string _clientShort = "";
    /// <summary>"12 requests · 113 cached": the tile's small line; <see cref="ApiDetail"/> says it in full.</summary>
    [ObservableProperty] private string _apiShort = "";
    [ObservableProperty] private string _regionText = "";
    /// <summary>Your account as it is shown ("You" in a picture taken with --anonymize).</summary>
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty] private bool _hasAccount;
    private string? _account;
    [ObservableProperty] private string _battleCountText = "–";
    [ObservableProperty] private string? _battlesSinceText;

    // ---- the last battle
    /// <summary>"29 min ago".</summary>
    [ObservableProperty] private string _lastAgo = "";
    /// <summary>Your ship in the last battle: class ("BB") and tier ("X"); empty where the ship is not known.</summary>
    [ObservableProperty] private string _lastShipClass = "";
    [ObservableProperty] private string _lastShipTier = "";

    // ---- the running battle
    [ObservableProperty] private bool _hasLiveBattle;
    /// <summary>The Live Battle page shows the running battle (not a file or a recorded one opened meanwhile).</summary>
    [ObservableProperty] private bool _liveOnScreen;
    [ObservableProperty] private string _liveMap = "";
    [ObservableProperty] private string _liveType = "";
    /// <summary>"Random Battle · Domination · Tiers VIII–X".</summary>
    [ObservableProperty] private string _liveLine = "";
    [ObservableProperty] private string _liveStatus = "";
    [ObservableProperty] private string _liveStatusLevel = "Unknown";
    /// <summary>"24 of 24": the players the game listed, of those a full battle has.</summary>
    [ObservableProperty] private string _livePlayers = "";
    /// <summary>"20:41 · 3 min ago".</summary>
    [ObservableProperty] private string _liveStarted = "";

    /// <summary>What the card of the running battle says; follows the Live Battle page and the clock.</summary>
    internal void UpdateLive()
    {
        var info = _live?.RunningBattle;
        HasLiveBattle = info is not null;
        if (info is null || _live is null)
        {
            LiveOnScreen = false;
            return;
        }

        LiveOnScreen = _live.IsInBattle;
        LiveMap = info.MapName;
        LiveType = BattleTypes.Label(info.BattleType, info.MatchGroup);
        var tiers = info.Vehicles.Select(v => _host.Ships.Get(v.ShipId)?.Tier ?? 0).Where(t => t > 0).ToList();
        var range = tiers.Count == 0 ? null
            : tiers.Min() == tiers.Max() ? "Tier " + ShipLabels.TierMark(tiers.Min())
            : $"Tiers {ShipLabels.TierMark(tiers.Min())}–{ShipLabels.TierMark(tiers.Max())}";
        LiveLine = string.Join(" · ", new[] { LiveType, BattleTypes.ScenarioLabel(info.ScenarioName), range }.Where(s => !string.IsNullOrEmpty(s)));
        (LiveStatus, LiveStatusLevel) = LiveState(_live.IsInBattle, _host.Api.HasApplicationId, _live.IsLoadingStats, _live.LoadingText, _live.LoadFailed);
        var listed = info.Vehicles.Count;
        LivePlayers = info.PlayersPerTeam > 0 ? $"{listed} of {info.PlayersPerTeam * 2}" : listed.ToString(System.Globalization.CultureInfo.CurrentCulture);
        LiveStarted = info.StartedAt is { } started
            ? $"{started:t} · {LiveBattleViewModel.Ago(new DateTimeOffset(started), DateTimeOffset.Now)}"
            : "—";
    }

    /// <summary>The status of the running battle's statistics in a few words, and how good that is.</summary>
    internal static (string Text, string Level) LiveState(bool onScreen, bool hasId, bool loading, string loadingText, bool failed) =>
        !onScreen ? ("Not on screen", "Unknown")
        : !hasId ? ("No application ID", "Problem")
        : loading ? (loadingText.Length > 0 ? "Loading · " + loadingText : "Loading statistics", "Unknown")
        : failed ? ("Loading failed", "Problem")
        : ("Statistics ready", "Ok");

    private void UpdateLastBattle()
    {
        if (LastBattle is not { } last)
        {
            (LastAgo, LastShipClass, LastShipTier) = ("", "", "");
            return;
        }
        LastAgo = LiveBattleViewModel.Ago(last.Record.When, DateTimeOffset.Now);
        var ship = last.Arena.Self is { } self ? _host.Ships.Get(self.ShipId) : null;
        (LastShipClass, LastShipTier) = (ship?.ClassShort ?? "", ship?.TierRoman ?? "");
    }
    [ObservableProperty] private bool _hasHistory;
    /// <summary>Why the page could not be filled (shown in red under the title); null when it could.</summary>
    [ObservableProperty] private string? _loadError;

    private const string LoadingText = "Loading recorded battles…";

    /// <summary>The players met most often that are listed; the card shows as many of them as it has room for.</summary>
    internal const int FrequentShown = 12;

    public void MarkDirty() => _dirty = true;

    public async Task EnsureLoadedAsync()
    {
        UpdateStatus();
        if (!_dirty) return;
        _dirty = false;
        if (HistorySummary.Length == 0) HistorySummary = LoadingText; // the first load of a long history takes a moment
        LoadError = null;
        try
        {
            var rows = await Task.Run(() => HistoryViewModel.LoadRows(_host));
            _historyByKey = rows.GroupBy(r => r.Record.BattleKey).ToDictionary(g => g.Key, g => g.First());
            LoadResults();
            _recentAll = rows;
            FillRecent();
            LastBattle = rows.FirstOrDefault();
            UpdateLastBattle();
            HasHistory = rows.Count > 0;
            BattleCountText = rows.Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            BattlesSinceText = rows.Count == 0 ? null : $"since {rows.Min(r => r.When):d}";
            HistorySummary = rows.Count == 0
                ? "No battles recorded yet. They appear here as soon as Foretop sees one."
                : $"{rows.Count} battle{(rows.Count == 1 ? "" : "s")} recorded since {rows.Min(r => r.When):d}";

            FrequentPlayers.Clear();
            var frequent = rows.SelectMany(r => r.Arena.Vehicles.Where(v => !v.IsBot && !v.IsSelf).Select(v => (r, v)))
                .GroupBy(x => x.v.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() >= 2)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.r.When)).Take(FrequentShown);
            foreach (var g in frequent)
            {
                var last = g.OrderByDescending(x => x.r.When).First();
                FrequentPlayers.Add(new EncounteredPlayer(last.v.Name, g.Count(), g.Count(x => x.v.IsFriendly), g.Count(x => !x.v.IsFriendly),
                    last.r.When, ""));
            }
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Dashboard load failed");
            _dirty = true; // the next visit tries again
            if (HistorySummary == LoadingText) HistorySummary = "";
            LoadError = "The recorded battles could not be loaded: " + FriendlyError.Of(ex) + " Details are in the log (Settings → About → Open log folder).";
        }
    }

    private void UpdateStatus()
    {
        var s = _host.Watcher.Status;
        (ClientTitle, ClientLevel) = s.State switch
        {
            WatcherState.InBattle => ("In battle", "Ok"),
            WatcherState.WaitingForBattle => ("Client running", "Ok"),
            WatcherState.GameNotRunning => ("Client not running", "Unknown"),
            WatcherState.GameNotFound => ("Game folder not found", "Problem"),
            _ => ("Starting", "Unknown"),
        };
        ClientDetail = s.GameRoot is null ? s.Message : $"{s.Message} {s.GameRoot}";
        ClientShort = s.GameRoot ?? s.Message;
        if (!_host.Settings.Current.AutoDetectBattles)
            (ClientTitle, ClientLevel, ClientDetail, ClientShort) = ("Detection off", "Warning", "Turn it on in Settings.", "Turn it on in Settings.");

        var api = _host.Api;
        (ApiTitle, ApiLevel) = !api.HasApplicationId
            ? ("No application ID", "Problem")
            : api.Health switch
            {
                ApiHealth.Ok => ("Connected", "Ok"),
                ApiHealth.Offline => ("Offline — showing cached data", "Warning"),
                ApiHealth.Rejected => ("Application ID rejected", "Problem"),
                _ => ("Not checked yet", "Unknown"),
            };
        var cached = _host.Cache.Count();
        ApiDetail = $"{api.RequestCount} requests this session · {cached:N0} cached responses";
        ApiShort = $"{api.RequestCount} requests · {cached:N0} cached";

        RegionText = Regions.Label(_host.Region);
        _account = string.IsNullOrWhiteSpace(_host.Settings.Current.PlayerName) ? null : _host.Settings.Current.PlayerName;
        HasAccount = _account is not null;
        AccountName = _account is null ? "Not known yet" : Anonymizer.Name(_account);
        UpdateLive();
        UpdateLastBattle(); // "29 min ago" moves on
    }

    [RelayCommand]
    private void OpenBattle(HistoryRow? row)
    {
        row ??= LastBattle;
        if (row is not null) BattleRequested?.Invoke(row.Record);
    }

    [RelayCommand]
    private void OpenOwnBattle(OwnBattleRow? row)
    {
        if (row?.History is { } h) BattleRequested?.Invoke(h.Record);
    }

    [RelayCommand]
    private void OpenPlayer(EncounteredPlayer? p)
    {
        if (p is not null) ProfileRequested?.Invoke(p.Name);
    }

    [RelayCommand]
    private void Go(Page page) => PageRequested?.Invoke(page);

    [RelayCommand]
    private void OpenMyProfile()
    {
        if (_account is not null) ProfileRequested?.Invoke(_account); // the real name, also with --anonymize
    }

    /// <summary>The running battle on its page, also where that page shows another battle at the moment.</summary>
    [RelayCommand]
    private void OpenLiveBattle()
    {
        if (_live is { CanReturnToLive: true }) _live.BackToLiveBattleCommand.Execute(null);
        PageRequested?.Invoke(Page.Live);
    }
}
