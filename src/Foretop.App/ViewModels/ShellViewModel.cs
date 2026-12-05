using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Game;

namespace Foretop.App.ViewModels;

/// <summary>Sidebar pages, in the design's order.</summary>
public enum Page
{
    Dashboard,
    Live,
    PlayerSearch,
    Clans,
    Profiles,
    Ships,
    History,
    Replays,
    Analytics,
    Settings,

    /// <summary>A recorded battle. Not in the sidebar: it belongs to Battle History, which stays marked.</summary>
    Battle,
}

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _statusTimer;
    private readonly List<Page> _back = [];
    private readonly List<Page> _forward = [];
    private bool _navigatingHistory;

    public ShellViewModel(AppHost host)
    {
        _host = host;
        Live = new LiveBattleViewModel(host);
        Battle = new LiveBattleViewModel(host, recordedPage: true);
        Settings = new SettingsViewModel(host);
        Profiles = new ProfileViewModel(host);
        History = new HistoryViewModel(host);
        Statistics = new StatisticsViewModel(host);
        Personal = new PersonalAnalyticsViewModel(host);
        Comparison = new PlayerComparisonViewModel(host);
        Analytics = new AnalyticsViewModel(Personal, Statistics, Comparison);
        Dashboard = new DashboardViewModel(host, Live);
        PlayerSearch = new PlayerSearchViewModel(host);
        Clans = new ClansViewModel(host);
        Ships = new ShipIntelligenceViewModel(host);
        Replays = new ReplaysViewModel(host);

        IsSidebarCollapsed = host.Settings.Current.SidebarCollapsed;
        UiScale = Services.FontManager.ClampScale(host.Settings.Current.TextScale);
        // Every settings save comes through here (window size, sidebar, columns too): the font is applied again only
        // when it was changed, since that lays out the whole window anew.
        var font = host.Settings.Current.FontFamily;
        host.Settings.Changed += s => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            UiScale = Services.FontManager.ClampScale(s.TextScale);
            if (s.FontFamily == font) return;
            font = s.FontFamily;
            Services.FontManager.Apply(font);
        });
        Live.ProfileRequested += (name, region) => OpenProfile(name, region);
        Statistics.ProfileRequested += OpenProfile;
        PlayerSearch.ProfileRequested += (name, region) => OpenProfile(name, region);
        Clans.ProfileRequested += (name, region) => OpenProfile(name, region);
        void OpenClan(string tag, Region region)
        {
            SelectedPage = Page.Clans;
            Clans.OpenTagAsync(tag, region).LogFailure(_host.Log, "Opening a clan");
        }
        void HistoryChanged()
        {
            History.MarkDirty();
            Statistics.MarkDirty();
            Dashboard.MarkDirty();
        }
        Live.ClanRequested += OpenClan;
        Live.CompareRequested += (name, region) => Compare([(name, region)]);
        Battle.CompareRequested += (name, region) => Compare([(name, region)]);
        Profiles.CompareRequested += (name, region) => Compare([(name, region)]);
        PlayerSearch.CompareRequested += Compare;
        Dashboard.ProfileRequested += OpenProfile;
        Dashboard.PlayerRequested += (name, region) => OpenProfile(name, region);
        Dashboard.SearchRequested += entry =>
        {
            SelectedPage = Page.PlayerSearch;
            PlayerSearch.RepeatSearchCommand.Execute(new SearchEntryRow(entry));
        };
        Live.HistoryChanged += HistoryChanged;
        // The battle page under Battle History: a recorded battle, with the same tables as Live Battle.
        Battle.ProfileRequested += (name, region) => OpenProfile(name, region);
        Battle.ClanRequested += OpenClan;
        Battle.HistoryChanged += HistoryChanged;
        Battle.PageRequested += p => SelectedPage = p;
        // Back and Forward do not lead to the page of a battle that is gone.
        void ForgetBattlePage()
        {
            _back.RemoveAll(p => p == Page.Battle);
            _forward.RemoveAll(p => p == Page.Battle);
            while (_back.Count > 0 && _back[^1] == SelectedPage) _back.RemoveAt(_back.Count - 1);
            CanGoBack = _back.Count > 0;
            CanGoForward = _forward.Count > 0;
        }
        Battle.BattleDeleted += () =>
        {
            SelectedPage = Page.History;
            ForgetBattlePage();
        };
        // Battles imported, or one deleted, in the list of Battle History (which reloads itself).
        History.HistoryChanged += deleted =>
        {
            Statistics.MarkDirty();
            Dashboard.MarkDirty();
            if (deleted is long id && Battle.CloseIfShowing(id)) ForgetBattlePage();
        };
        // The running battle carries a mark in the list, and cannot be deleted there.
        History.SetRunning(Live.RunningBattle?.BattleKey);
        Live.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LiveBattleViewModel.HasRunningBattle)) History.SetRunning(Live.RunningBattle?.BattleKey);
        };
        Live.RecordedRequested += OpenRecorded;
        // Your result (and PR) for a battle arrives about 30 s after it ends: Battle History shows it then.
        host.Results.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            History.MarkDirty();
            if (SelectedPage == Page.History) History.EnsureLoadedAsync().LogFailure(_host.Log, "Loading Battle History");
        });
        host.Ships.Updated += () =>
        {
            HistoryViewModel.ClearRowCache();
            History.MarkDirty();
            Statistics.MarkDirty();
            Dashboard.MarkDirty();
        };
        // Map names come from the game texts, which load in the background with the ship data. Lists built before
        // that show folder names ("naval mission"); rebuild them once the names are there.
        var mapNames = Core.Game.BattleTypes.MapNames;
        host.ShipData.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(Core.Game.BattleTypes.MapNames, mapNames)) return;
            mapNames = Core.Game.BattleTypes.MapNames;
            HistoryViewModel.ClearRowCache();
            History.MarkDirty();
            Statistics.MarkDirty();
            Dashboard.MarkDirty();
            if (SelectedPage == Page.Dashboard) Dashboard.EnsureLoadedAsync().LogFailure(_host.Log, "Loading the Dashboard");
            if (SelectedPage == Page.History) History.EnsureLoadedAsync().LogFailure(_host.Log, "Loading Battle History");
            Replays.RefreshNames();
            Live.RefreshNames();
            Battle.RefreshNames();
        });
        History.OpenRequested += OpenRecorded;
        Dashboard.BattleRequested += OpenRecorded;
        Personal.BattleRequested += OpenRecorded;
        Personal.PageRequested += p => SelectedPage = p;
        Dashboard.PageRequested += p => SelectedPage = p;
        Live.PageRequested += p => SelectedPage = p;
        Ships.SettingsRequested += () => SelectedPage = Page.Settings;
        // "Open your battles in this ship": the Battle History with the ship's name in its find box
        Ships.BattlesRequested += ship =>
        {
            History.FindText = ship;
            SelectedPage = Page.History;
        };
        Profiles.ShipOpener = name =>
        {
            if (!Ships.TryOpenShip(name)) return false;
            SelectedPage = Page.Ships;
            return true;
        };
        Profiles.BattleRequested += id =>
        {
            if (host.History.Get(id) is { } record) OpenRecorded(record);
        };

        _currentContent = Dashboard;
        Dashboard.EnsureLoadedAsync().LogFailure(_host.Log, "Loading the Dashboard");

        Live.BattleShown += live =>
        {
            if (!live || _host.Settings.Current.SwitchToLiveOnBattle) SelectedPage = Page.Live;
        };
        Profiles.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProfileViewModel.Title)) UpdateBreadcrumb();
        };
        Clans.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClansViewModel.Title)) UpdateBreadcrumb();
        };
        Ships.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShipIntelligenceViewModel.SectionTitle)) UpdateBreadcrumb();
        };

        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateStatus(),
            Dispatcher.CurrentDispatcher);
        _statusTimer.Start();
        UpdateStatus();
        UpdateBreadcrumb();
    }

    public LiveBattleViewModel Live { get; }

    /// <summary>A recorded battle, opened from Battle History (or the Dashboard, Analytics, a profile).</summary>
    public LiveBattleViewModel Battle { get; }

    /// <summary>The battle page is open: Battle History stays marked in the sidebar.</summary>
    public bool IsBattlePage => SelectedPage == Page.Battle;
    public SettingsViewModel Settings { get; }
    public ProfileViewModel Profiles { get; }
    public HistoryViewModel History { get; }
    public StatisticsViewModel Statistics { get; }
    public PersonalAnalyticsViewModel Personal { get; }
    public AnalyticsViewModel Analytics { get; }
    public PlayerComparisonViewModel Comparison { get; }
    public DashboardViewModel Dashboard { get; }
    public PlayerSearchViewModel PlayerSearch { get; }
    public ClansViewModel Clans { get; }
    public ShipIntelligenceViewModel Ships { get; }
    public ReplaysViewModel Replays { get; }

    [ObservableProperty] private Page _selectedPage = Page.Dashboard;
    [ObservableProperty] private object _currentContent;

    // Top bar
    [ObservableProperty] private string? _breadcrumbParent;
    [ObservableProperty] private string _breadcrumbTitle = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _apiStatusText = "";
    [ObservableProperty] private string _apiStatusLevel = "Unknown";
    [ObservableProperty] private string _apiStatusTooltip = "";
    [ObservableProperty] private string _regionText = "";

    // Sidebar footer
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty] private string _clientText = "";
    [ObservableProperty] private bool _clientRunning;

    /// <summary>Sidebar with icons only; remembered in the settings.</summary>
    [ObservableProperty] private bool _isSidebarCollapsed;

    /// <summary>Update notice in the top bar.</summary>
    public Services.UpdateService Updates => _host.Updates;
    public string VersionShort => "Foretop " + Services.AppInfo.Version;

    /// <summary>Interface scale from Settings → Text size.</summary>
    [ObservableProperty] private double _uiScale = 1.0;

    partial void OnUiScaleChanged(double value) => Services.FontManager.ApplyScale(value);

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
        var s = _host.Settings.Clone();
        s.SidebarCollapsed = IsSidebarCollapsed;
        _host.Settings.TrySave(s); // keeps working for this run when the file cannot be written
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    private bool _canGoBack;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoForwardCommand))]
    private bool _canGoForward;

    public void OpenProfile(string name) => OpenProfile(name, null);

    /// <summary>Puts players beside those already compared and shows the comparison (Analytics, Player comparison).</summary>
    public void Compare(IReadOnlyList<(string Name, Region Region)> players)
    {
        foreach (var (name, region) in players) Comparison.Add(name, region);
        Analytics.Tab = AnalyticsTab.Comparison;
        SelectedPage = Page.Analytics;
    }

    /// <summary>Opens a profile on a given server (a recorded battle's), or the Settings server when null.</summary>
    public void OpenProfile(string name, Region? region)
    {
        SelectedPage = Page.Profiles;
        Profiles.OpenAsync(name, region: region).LogFailure(_host.Log, "Opening a player profile");
    }

    private bool _windowShown = true;

    /// <summary>
    /// Called by the window when it is minimised or shown again. The status texts are refreshed by timers (every
    /// second here, every 2 s with a database count on the Dashboard); they run only while there is something on
    /// screen to refresh.
    /// </summary>
    public void SetWindowShown(bool shown)
    {
        if (shown == _windowShown) return;
        _windowShown = shown;
        if (shown)
        {
            UpdateStatus();
            _statusTimer.Start();
        }
        else _statusTimer.Stop();
        Dashboard.SetShown(shown && SelectedPage == Page.Dashboard);
    }

    internal bool IsRefreshingStatus => _statusTimer.IsEnabled;

    /// <summary>Opens a recorded battle on its own page under Battle History; Live Battle keeps what it shows.</summary>
    internal void OpenRecorded(Core.Data.BattleRecord record)
    {
        Battle.ShowStored(record);
        SelectedPage = Page.Battle;
    }

    partial void OnSelectedPageChanged(Page oldValue, Page newValue)
    {
        if (!_navigatingHistory)
        {
            _back.Add(oldValue);
            _forward.Clear();
        }
        CanGoBack = _back.Count > 0;
        CanGoForward = _forward.Count > 0;

        CurrentContent = PageContent(newValue);
        if (newValue == Page.History) History.EnsureLoadedAsync().LogFailure(_host.Log, "Loading Battle History");
        if (newValue == Page.Replays) Replays.EnsureLoadedAsync().LogFailure(_host.Log, "Loading the replay list");
        if (oldValue == Page.Replays && newValue != Page.Replays) Replays.OnHidden();
        if (newValue == Page.Analytics) Analytics.EnsureLoadedAsync().LogFailure(_host.Log, "Loading Analytics");
        if (newValue == Page.Dashboard) Dashboard.EnsureLoadedAsync().LogFailure(_host.Log, "Loading the Dashboard");
        Dashboard.SetShown(_windowShown && newValue == Page.Dashboard);
        if (newValue == Page.Live) Live.OnShown();
        if (oldValue == Page.Battle || newValue == Page.Battle) OnPropertyChanged(nameof(IsBattlePage));
        if (newValue == Page.PlayerSearch) PlayerSearch.OnShown();
        if (newValue == Page.Profiles) Profiles.OnShown();
        if (newValue == Page.Clans) Clans.OnShown();
        if (newValue == Page.Ships) Ships.OnShown();
        UpdateBreadcrumb();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => Step(_back, _forward);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward() => Step(_forward, _back);

    private void Step(List<Page> from, List<Page> to)
    {
        if (from.Count == 0) return;
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(SelectedPage);
        _navigatingHistory = true;
        SelectedPage = target;
        _navigatingHistory = false;
        CanGoBack = _back.Count > 0;
        CanGoForward = _forward.Count > 0;
    }

    /// <summary>Top-bar search: a ship name opens Ship Intelligence, anything else a player profile.</summary>
    [RelayCommand]
    private void Search()
    {
        var text = SearchText.Trim();
        if (text.Length == 0) return;
        if (Ships.TryOpenShip(text))
        {
            SelectedPage = Page.Ships;
        }
        else if (text.Length >= 3)
        {
            OpenProfile(text);
        }
        SearchText = "";
    }

    private object PageContent(Page value) => value switch
    {
        Page.Dashboard => Dashboard,
        Page.Live => Live,
        Page.PlayerSearch => PlayerSearch,
        Page.Clans => Clans,
        Page.Profiles => Profiles,
        Page.Ships => Ships,
        Page.History => History,
        Page.Replays => Replays,
        Page.Analytics => Analytics,
        Page.Settings => Settings,
        Page.Battle => Battle,
        _ => Dashboard,
    };

    private void UpdateBreadcrumb()
    {
        (BreadcrumbParent, BreadcrumbTitle) = SelectedPage switch
        {
            Page.Dashboard => (null, "Dashboard"),
            Page.Live => (null, "Live Battle"),
            Page.PlayerSearch => (null, "Player Search"),
            Page.Clans => Clans.HasClan ? ("Clans", Clans.Title) : (null, "Clans"),
            Page.Profiles => (string.IsNullOrEmpty(Profiles.Title) ? (null, "Player Profiles") : ("Player Profiles", Profiles.DisplayName)),
            Page.Ships => ("Ship Intelligence", Ships.SectionTitle),
            Page.History => (null, "Battle History"),
            Page.Replays => (null, "Replays"),
            Page.Analytics => (null, "Analytics"),
            Page.Settings => (null, "Settings"),
            Page.Battle => ("Battle History", "Battle"),
            _ => (null, ""),
        };
    }

    private void UpdateStatus()
    {
        var region = _host.Region;
        RegionText = Regions.Short(region);

        var api = _host.Api;
        (ApiStatusText, ApiStatusLevel) = !api.HasApplicationId
            ? ("No API ID", "Problem")
            : api.Health switch
            {
                ApiHealth.Ok => ("Connected", "Ok"),
                ApiHealth.Offline => ("Offline", "Warning"),
                ApiHealth.Rejected => ("ID rejected", "Problem"),
                _ => ("Not checked yet", "Unknown"),
            };
        var queue = _host.Scheduler.QueueLength;
        ApiStatusTooltip = $"Wargaming API, {Regions.Label(region)} · {api.RequestCount} requests this session" +
                           (queue > 0 ? $" · {queue} queued" : "") +
                           (api.HealthAt is { } at ? $" · last answer {at.LocalDateTime:T}" : "");

        var s = _host.Watcher.Status;
        ClientRunning = s.State is WatcherState.WaitingForBattle or WatcherState.InBattle;
        var name = _host.Settings.Current.PlayerName;
        AccountName = string.IsNullOrEmpty(name) ? "Account not seen yet" : Services.Anonymizer.Name(name);
        var client = !_host.Settings.Current.AutoDetectBattles ? "Detection off"
            : s.State switch
            {
                WatcherState.InBattle => "In battle",
                WatcherState.WaitingForBattle => "Client running",
                WatcherState.GameNotRunning => "Client not running",
                WatcherState.GameNotFound => "Game folder not found",
                _ => "Starting",
            };
        ClientText = $"{client} · {RegionText}";
    }
}
