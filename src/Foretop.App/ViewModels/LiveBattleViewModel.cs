using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Foretop.App.ViewModels;

/// <summary>One line of the team comparison. FriendlyAhead is null when higher is not simply better.</summary>
public sealed record ComparisonRow(string Label, string Origin, double? Friendly, double? Enemy, string FriendlyText, string EnemyText,
    string DiffText, bool? FriendlyAhead);

public sealed record SortOption(string Label, string? Property, bool Descending)
{
    public override string ToString() => Label;
}

/// <summary>A statistics column of the team tables the user can show or hide. Key = the column header.</summary>
public sealed partial class LiveColumnChoice(string key, string label, string tip) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public string Tip { get; } = tip;
    [ObservableProperty] private bool _isShown = true;
}

public sealed partial class LiveBattleViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Dispatcher _ui;
    private readonly Dictionary<string, PlayerRowViewModel> _rowsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _refreshTimer;
    private CancellationTokenSource? _loadCts;
    private string? _sessionKey;
    private ArenaInfo? _arena;
    private bool _isLive;
    private bool _dirty;

    public LiveBattleViewModel(AppHost host)
    {
        _host = host;
        _ui = Dispatcher.CurrentDispatcher;

        FriendlyView = MakeView(FriendlyRows);
        EnemyView = MakeView(EnemyRows);
        _selectedSort = SortOptions[0];
        var st = host.Settings.Current;
        _rememberStatsFilter = st.RememberStatsFilter;
        _selectedStatsFilter = StatsFilterOptions.FirstOrDefault(o => st.RememberStatsFilter && o.MinTier == st.StatsMinTier) ?? StatsFilterOptions[0];
        _statsViewMode = Enum.TryParse<StatsView>(st.StatsView, out var sv) ? sv : StatsView.Filtered;
        _selectedGameMode = GameModeOptions.FirstOrDefault(o => o.Key == st.StatsMode) ?? GameModeOptions[1];
        ApplySort();

        ColumnChoices =
        [
            new("BATTLES", "Battles", "Number of battles"),
            new("WR", "Win rate", "Win rate"),
            new("DMG", "Average damage", "Average damage per battle"),
            new("XP", "Average experience", "Average base experience per battle (not shown in compact mode)"),
            new("PR", "Personal Rating", "Personal Rating (third-party; Random battles only)"),
            new("KARMA", "Karma", "In-game karma from WoWS Karma (when the lookup is on in Settings)"),
            new("SHIP BTL", "Battles in this ship", "The player's battles in the ship of this battle"),
            new("SHIP WR", "Win rate in this ship", "The player's win rate in the ship of this battle"),
            new("SHIP DMG", "Damage in this ship", "The player's average damage in the ship of this battle"),
            new("SHIP PR", "PR in this ship", "Personal Rating in the ship of this battle (Random battles only)"),
            new("7 DAYS", "Last 7 days", "Win rate over the last 7 days (needs earlier statistics saved by Foretop)"),
        ];
        var hidden = new HashSet<string>(st.HiddenLiveColumns ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var c in ColumnChoices)
        {
            c.IsShown = !hidden.Contains(c.Key);
            c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveColumnChoice.IsShown)) OnColumnChoiceChanged(); };
        }
        _hiddenColumns = HiddenKeys();

        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => FlushUpdates(), _ui);

        host.Stats.PlayerUpdated += OnPlayerUpdated;
        host.Watcher.BattleStarted += info => _ui.BeginInvoke(() => OnBattleStarted(info));
        host.Watcher.BattleEnded += () => _ui.BeginInvoke(OnBattleEnded);
        host.Ships.Updated += () => _ui.BeginInvoke(RefreshShipInfo);
        host.ShipData.Changed += () => _ui.BeginInvoke(RefreshShipInfo); // test ships and ships the API omits
        // Every settings save comes through here (window size, sidebar, columns too): the tables are redone only when
        // something they show has changed.
        var (compact, karma) = (st.CompactMode, st.ShowWowsKarma);
        host.Settings.Changed += s => _ui.BeginInvoke(() =>
        {
            UpdateNotice();
            if (s.CompactMode == compact && s.ShowWowsKarma == karma) return;
            (compact, karma) = (s.CompactMode, s.ShowWowsKarma);
            OnPropertyChanged(nameof(CompactMode));
            OnPropertyChanged(nameof(ShowKarma));
            FriendlyView.Refresh();
            EnemyView.Refresh();
        });
        UpdateNotice();
    }

    // ------------------------------------------------------------------ the running battle

    /// <summary>The battle the game is in right now; null between battles. Another roster may be on screen meanwhile.</summary>
    private ArenaInfo? _running;

    internal void OnBattleStarted(ArenaInfo info)
    {
        _running = info;
        ShowBattle(info, live: true);
    }

    internal void OnBattleEnded()
    {
        _running = null;
        if (_isLive) IsInBattle = false;
        OnPropertyChanged(nameof(CanReturnToLive));
    }

    /// <summary>True while a battle is running and another roster (a recorded battle, a file) is on screen.</summary>
    public bool CanReturnToLive => _running is { } r && !(_isLive && _arena?.BattleKey == r.BattleKey);

    /// <summary>Shows the running battle again. Statistics loaded for it before come from the cache.</summary>
    [RelayCommand]
    private void BackToLiveBattle()
    {
        if (CanReturnToLive) ShowBattle(_running!, live: true);
    }

    /// <summary>Raised when a new battle is shown, so the shell can switch to this page.</summary>
    public event Action<bool>? BattleShown;

    /// <summary>Raised after a battle was written to the history.</summary>
    public event Action? HistoryChanged;

    /// <summary>Raised when the user wants a player's in-app profile.</summary>
    /// <summary>A player's profile, on the server of the battle shown.</summary>
    public event Action<string, Region>? ProfileRequested;

    public ObservableCollection<ComparisonRow> ComparisonRows { get; } = [];
    public ObservableCollection<ComparisonRow> CompositionRows { get; } = [];

    [ObservableProperty] private bool _showComparison;

    public ObservableCollection<PlayerRowViewModel> FriendlyRows { get; } = [];
    public ObservableCollection<PlayerRowViewModel> EnemyRows { get; } = [];
    public ListCollectionView FriendlyView { get; }
    public ListCollectionView EnemyView { get; }

    public IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new("Class & tier", null, false),
        new("Win rate", nameof(PlayerRowViewModel.WinRate), true),
        new("Personal Rating", nameof(PlayerRowViewModel.Pr), true),
        new("Avg damage", nameof(PlayerRowViewModel.AvgDamage), true),
        new("Battles", nameof(PlayerRowViewModel.Battles), true),
        new("Ship win rate", nameof(PlayerRowViewModel.ShipWinRate), true),
        new("Ship avg damage", nameof(PlayerRowViewModel.ShipAvgDamage), true),
        new("Recent win rate", nameof(PlayerRowViewModel.RecentWinRate), true),
    ];

    public IReadOnlyList<string> TierOptions { get; } = ["All tiers", "XI", "X", "IX", "VIII", "VII", "VI", "V", "IV", "III", "II", "I"];

    [ObservableProperty] private SortOption _selectedSort;
    [ObservableProperty] private string _selectedTier = "All tiers";
    [ObservableProperty] private bool _showDD = true;
    [ObservableProperty] private bool _showCA = true;
    [ObservableProperty] private bool _showBB = true;
    [ObservableProperty] private bool _showCV = true;
    [ObservableProperty] private bool _showSS = true;

    [ObservableProperty] private bool _hasBattle;
    [ObservableProperty] private bool _isInBattle;
    [ObservableProperty] private string _title = "Waiting for a battle";
    [ObservableProperty] private string _subtitle = "Battles are detected automatically while World of Warships runs. You can also open a replay.";
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private TeamSummary? _friendlySummary;
    [ObservableProperty] private TeamSummary? _enemySummary;
    [ObservableProperty] private double? _friendlyShare;
    /// <summary>Any player with 7-day results (from earlier local snapshots); the column is hidden otherwise.</summary>
    [ObservableProperty] private bool _hasRecentData;
    [ObservableProperty] private string _comparisonText = "";

    public bool CompactMode => _host.Settings.Current.CompactMode;

    /// <summary>KARMA column shown (WoWS Karma lookup on in Settings).</summary>
    public bool ShowKarma => _host.Settings.Current.ShowWowsKarma;

    // ------------------------------------------------------------------ game mode

    /// <summary>"Battle's mode" (follows the battle type), Random, Ranked, Co-op, Operations.</summary>
    public IReadOnlyList<GameModeOption> GameModeOptions { get; } =
        [new(null, "Battle's mode"), .. GameModes.All.Select(m => new GameModeOption(m, GameModes.Label(m)))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveGameMode), nameof(IsRandomMode), nameof(TableBadge), nameof(TableBadgeTip))]
    private GameModeOption _selectedGameMode;

    /// <summary>The mode the columns show: the picked one, or for "Battle's mode" the one of the battle on screen.</summary>
    public GameMode EffectiveGameMode => SelectedGameMode.Mode ?? (_arena is { } a ? GameModes.ForBattle(a.BattleType) : GameMode.Random);

    /// <summary>PR, ship PR and 7 days exist for Random only; the tables leave those columns out in other modes.</summary>
    public bool IsRandomMode => EffectiveGameMode == GameMode.Random;

    partial void OnSelectedGameModeChanged(GameModeOption value) => ApplyStatsFilter();

    // ------------------------------------------------------------------ statistics filter

    /// <summary>All tiers, Tier V+ … X+, Tier XI only.</summary>
    public IReadOnlyList<StatsFilterOption> StatsFilterOptions { get; } =
        [new(0, TierFilter.Label(0)), .. TierFilter.Levels.Select(t => new StatsFilterOption(t, TierFilter.Label(t)))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatsMinTier), nameof(IsStatsFilterActive), nameof(TableBadge), nameof(TableBadgeTip), nameof(ShowBothLines))]
    private StatsFilterOption _selectedStatsFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TableBadge), nameof(TableBadgeTip), nameof(ShowBothLines))]
    private StatsView _statsViewMode;

    public bool ShowBothLines => IsStatsFilterActive && StatsViewMode == StatsView.Both;

    [ObservableProperty] private bool _rememberStatsFilter;

    public int StatsMinTier => SelectedStatsFilter.MinTier;
    public bool IsStatsFilterActive => StatsMinTier > 0;

    /// <summary>What the stat columns show, on each team table: "ALL TIERS", "TIER VI+", "ALL TIERS / TIER VI+".</summary>
    public string TableBadge => (IsRandomMode ? "" : GameModes.Badge(EffectiveGameMode) + " · ")
        + (!IsStatsFilterActive || StatsViewMode == StatsView.Overall ? TierFilter.Badge(0)
        : StatsViewMode == StatsView.Filtered ? TierFilter.Badge(StatsMinTier)
        : TierFilter.Badge(0) + " / " + TierFilter.Badge(StatsMinTier));

    public string TableBadgeTip => (IsRandomMode ? "" : ModeTip + " ") + (!IsStatsFilterActive
        ? IsRandomMode ? "Battles, win rate, damage, XP and PR over all of the player's Random battles (official account totals)." : ""
        : StatsViewMode switch
        {
            StatsView.Overall => $"Overall statistics shown; the {TierFilter.Label(StatsMinTier)} filter is set but switched to Overall. Hover a player for both.",
            StatsView.Filtered => $"Battles, win rate, damage, XP and PR over the player's {TierFilter.Label(StatsMinTier)} ships only: the official per-ship totals added up and recalculated by Foretop. Team averages and the strength estimate use them too. 7-day values are not available per tier.",
            _ => $"First line: overall. Second line: {TierFilter.Label(StatsMinTier)} only (calculated by Foretop from the official per-ship totals).",
        });

    private string ModeTip => EffectiveGameMode switch
    {
        GameMode.Operations => "Operations statistics (official totals of solo, division and hard division): battles, win rate and XP; the API reports no damage or kills there. No PR outside Random battles.",
        _ => $"{GameModes.Label(EffectiveGameMode)} statistics (official account and per-ship totals). PR and the last 7 days exist for Random battles only.",
    };

    partial void OnSelectedStatsFilterChanged(StatsFilterOption value) => ApplyStatsFilter();
    partial void OnStatsViewModeChanged(StatsView value) => ApplyStatsFilter();
    partial void OnRememberStatsFilterChanged(bool value) => SaveStatsFilter();

    private void ApplyStatsFilter()
    {
        foreach (var r in FriendlyRows.Concat(EnemyRows)) r.SetStatsFilter(StatsMinTier, StatsViewMode, EffectiveGameMode);
        UpdateTeamSummaries();
        ApplySort();
        SaveStatsFilter();
    }

    /// <summary>False in development runs (--stats-filter), which must not change the saved choice.</summary>
    public bool PersistStatsFilter { get; set; } = true;

    private void SaveStatsFilter()
    {
        if (!PersistStatsFilter) return;
        var cur = _host.Settings.Current;
        var tier = RememberStatsFilter ? StatsMinTier : 0;
        var view = StatsViewMode.ToString();
        var mode = SelectedGameMode.Key;
        if (cur.RememberStatsFilter == RememberStatsFilter && cur.StatsMinTier == tier && cur.StatsView == view && cur.StatsMode == mode) return;
        var s = _host.Settings.Clone();
        s.RememberStatsFilter = RememberStatsFilter;
        s.StatsMinTier = tier;
        s.StatsView = view;
        s.StatsMode = mode;
        _host.Settings.TrySave(s); // the choice still applies for this run when the file cannot be written
    }

    // ------------------------------------------------------------------ columns

    /// <summary>The statistics columns of the team tables, each with a show/hide tick (Columns button, header right-click).</summary>
    public IReadOnlyList<LiveColumnChoice> ColumnChoices { get; }

    /// <summary>Headers of the columns the user turned off; the team tables leave them out.</summary>
    [ObservableProperty] private IReadOnlyList<string> _hiddenColumns;

    [ObservableProperty] private bool _isColumnPickerOpen;

    public string ColumnButtonText
    {
        get
        {
            var shown = ColumnChoices.Count(c => c.IsShown);
            return shown == ColumnChoices.Count ? "Columns" : $"Columns ({shown}/{ColumnChoices.Count})";
        }
    }

    /// <summary>False in development runs (--hide-columns), which must not change the saved choice.</summary>
    public bool PersistColumns { get; set; } = true;

    private bool _settingColumns;

    private List<string> HiddenKeys() => ColumnChoices.Where(c => !c.IsShown).Select(c => c.Key).ToList();

    /// <summary>Show exactly the columns not listed (development runs and the Show all button).</summary>
    public void SetHiddenColumns(IEnumerable<string> keys)
    {
        var set = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        _settingColumns = true;
        try { foreach (var c in ColumnChoices) c.IsShown = !set.Contains(c.Key); }
        finally { _settingColumns = false; }
        OnColumnChoiceChanged();
    }

    [RelayCommand]
    private void ShowAllColumns() => SetHiddenColumns([]);

    private void OnColumnChoiceChanged()
    {
        if (_settingColumns) return;
        var keys = HiddenKeys();
        HiddenColumns = keys;
        OnPropertyChanged(nameof(ColumnButtonText));
        if (!PersistColumns) return;
        var cur = _host.Settings.Current.HiddenLiveColumns ?? [];
        if (cur.Count == keys.Count && cur.All(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase))) return;
        var s = _host.Settings.Clone();
        s.HiddenLiveColumns = keys;
        _host.Settings.TrySave(s); // the choice still applies for this run when the file cannot be written
    }

    partial void OnSelectedSortChanged(SortOption value) => ApplySort();
    partial void OnSelectedTierChanged(string value) => RefreshFilter();
    partial void OnShowDDChanged(bool value) => RefreshFilter();
    partial void OnShowCAChanged(bool value) => RefreshFilter();
    partial void OnShowBBChanged(bool value) => RefreshFilter();
    partial void OnShowCVChanged(bool value) => RefreshFilter();
    partial void OnShowSSChanged(bool value) => RefreshFilter();

    // ------------------------------------------------------------------ battle lifecycle

    public void ShowBattle(ArenaInfo info, bool live) => ShowBattle(info, live, stored: null);

    /// <summary>Re-opens a recorded battle with the statistics saved at the time (no API calls).</summary>
    public void ShowStored(Core.Data.BattleRecord record)
    {
        if (!ArenaInfoParser.TryParse(record.ArenaJson, out var info, out _)) return;
        ShowBattle(info!, live: false, stored: record);
    }

    /// <param name="save">False for "Refresh" on a recorded battle: show current statistics without replacing the
    /// statistics recorded at the time.</param>
    /// <summary>The title again once the game's map names are known (they load in the background after start).</summary>
    public void RefreshNames()
    {
        if (_arena is { } info) Title = $"{BattleTypes.Label(info.BattleType, info.MatchGroup)} · {info.MapName}";
    }

    /// <summary>The recorded battle shown with current statistics after Refresh (Refresh again must not save either).</summary>
    private Core.Data.BattleRecord? _viewingRecorded;

    private void ShowBattle(ArenaInfo info, bool live, Core.Data.BattleRecord? stored, bool save = true, Region? region = null)
    {
        _viewingRecorded = null;
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        _arena = info;
        _isLive = live;
        _stored = stored;
        _sessionKey = info.BattleKey + (live ? "" : stored is null ? ":file" : ":history");
        var battleRegion = stored?.Region ?? region ?? _host.Region;
        var saved = BattleSummaryCodec.Deserialize(stored?.SummaryJson)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        _rowsByName.Clear();
        FriendlyRows.Clear();
        EnemyRows.Clear();

        var showBots = _host.Settings.Current.ShowBots;
        foreach (var v in info.Vehicles)
        {
            if (v.IsBot && !showBots) continue;
            var summary = saved.TryGetValue(v.Name, out var old)
                ? old
                : new PlayerSummary { Name = v.Name, Relation = v.Relation, ShipId = v.ShipId, IsBot = v.IsBot };
            var row = new PlayerRowViewModel(summary, _host.Ships.Get(v.ShipId), battleRegion, _host.ShipData.FindById(v.ShipId));
            row.SetStatsFilter(StatsMinTier, StatsViewMode, EffectiveGameMode);
            _rowsByName[v.Name] = row;
            (v.IsFriendly ? FriendlyRows : EnemyRows).Add(row);
        }

        ApplySort();
        HasBattle = true;
        IsInBattle = live;
        Title = $"{BattleTypes.Label(info.BattleType, info.MatchGroup)} · {info.MapName}";
        Subtitle = string.Join("  ·  ", new[]
        {
            live ? "Live" : stored is null ? "From file" : $"From history · stats as of {stored.DetectedAt.LocalDateTime:g}",
            stored is { OthersRemoved: true } ? $"other players removed after {Core.Data.PrivacyCleanup.RetentionDays} days (privacy)" : null,
            info.StartedAt?.ToString("g"),
            info.PlayersPerTeam > 0 ? $"{info.PlayersPerTeam} vs {info.PlayersPerTeam}" : null,
            Regions.Label(battleRegion),
            info.ClientVersion is null ? null : "client " + info.ClientVersion.Replace(", ", "."),
        }.Where(s => !string.IsNullOrEmpty(s)));

        OnPropertyChanged(nameof(EffectiveGameMode));
        OnPropertyChanged(nameof(IsRandomMode));
        OnPropertyChanged(nameof(TableBadge));
        OnPropertyChanged(nameof(TableBadgeTip));
        OnPropertyChanged(nameof(CanReturnToLive));
        UpdateTeamSummaries();
        UpdateNotice();
        BattleShown?.Invoke(live);

        if (stored is null)
        {
            _ = LoadAsync(info, battleRegion, live, forceRefresh: false, ct, save);
            if (live && !string.IsNullOrEmpty(info.PlayerName) && info.PlayerName != _host.Settings.Current.PlayerName)
            {
                var s = _host.Settings.Clone();
                s.PlayerName = info.PlayerName;
                _host.Settings.TrySave(s);
            }
        }
        else
        {
            ProgressText = "Recorded battle with the statistics from that time. Refresh loads current statistics.";
            if (info.Vehicles.Any(v => _host.Ships.Get(v.ShipId) is null))
                _host.Ships.EnsureLoadedAsync(battleRegion, ct).LogFailure(_host.Log, "Loading the ship list");
        }
    }

    private Core.Data.BattleRecord? _stored;

    /// <summary>
    /// Loads the statistics of a battle that was not opened from History (both callers make sure of that). Whether to
    /// save is decided by the arguments alone: the view may show another battle by the time the load ends or is
    /// cancelled, and reading the current view's state here lost the live battle when a recorded one was opened meanwhile.
    /// </summary>
    private async Task LoadAsync(ArenaInfo info, Region region, bool live, bool forceRefresh, CancellationToken ct, bool save = true)
    {
        var key = _sessionKey!;
        try
        {
            if (info.Vehicles.Any(v => _host.Ships.Get(v.ShipId) is null))
                _host.Ships.EnsureLoadedAsync(region, ct).LogFailure(_host.Log, "Loading the ship list");

            if (!_host.Api.HasApplicationId)
            {
                // Without an application ID there are no statistics, but the battle itself is still recorded.
                if (live && save) SaveHistory(info, region, null, "live");
                return;
            }

            ProgressText = "Loading statistics…";
            var sw = Stopwatch.StartNew();
            var requests = info.Vehicles.Select(v => new PlayerRequest(v.Name, v.Relation, v.ShipId, v.IsBot)).ToList();
            // On a worker thread: with every answer cached the load has no real wait in it, and its hundred database
            // reads and 24 unpacked answers would all run here on the UI thread. Updates come back through PlayerUpdated.
            var result = await Task.Run(() => _host.Stats.LoadAsync(key, region, requests, RequestPriority.High, ct, forceRefresh), ct);
            if (ct.IsCancellationRequested)
            {
                if (live && save) SaveHistory(info, region, null, "live"); // roster at least
                return;
            }

            ProgressText = $"Loaded in {sw.Elapsed.TotalSeconds:0.0} s";
            if (save) SaveHistory(info, region, result, live ? "live" : "file");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Another battle was opened during the load: keep the live battle's roster (statistics stay unknown).
            if (live && save) SaveHistory(info, region, null, "live");
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Loading battle {Key} failed", key);
            ProgressText = "Loading failed: " + FriendlyError.Of(ex);
        }
    }

    private void OnPlayerUpdated(string sessionKey, PlayerSummary summary)
    {
        _ui.BeginInvoke(() =>
        {
            if (sessionKey != _sessionKey || !_rowsByName.TryGetValue(summary.Name, out var row)) return;
            row.Update(summary);
            _dirty = true;
            if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
        });
    }

    private void FlushUpdates()
    {
        _refreshTimer.Stop();
        if (!_dirty) return;
        _dirty = false;
        FriendlyView.Refresh();
        EnemyView.Refresh();
        UpdateTeamSummaries();
        var loading = _rowsByName.Values.Count(r => r.IsLoading);
        if (loading > 0) ProgressText = $"Loading statistics… {_rowsByName.Count - loading}/{_rowsByName.Count}";
    }

    private void RefreshShipInfo()
    {
        foreach (var row in _rowsByName.Values)
        {
            if (row.Ship is null) row.SetShip(_host.Ships.Get(row.Summary.ShipId));
            if (row.GameShip is null) row.SetGameShip(_host.ShipData.FindById(row.Summary.ShipId));
        }
        FriendlyView.Refresh();
        EnemyView.Refresh();
    }

    private void UpdateTeamSummaries()
    {
        // Team averages and the strength estimate follow the statistics the columns show.
        // In another game mode the averages are that mode's; the strength estimate stays on Random-battle PR (it needs PR).
        var project = StatsMinTier > 0 && StatsViewMode != StatsView.Overall;
        var mode = EffectiveGameMode;
        PlayerSummary Shown(PlayerSummary p, GameMode m) => project ? TierFilter.Project(GameModes.Project(p, m), StatsMinTier) : GameModes.Project(p, m);
        FriendlySummary = TeamSummary.From(FriendlyRows.Select(r => Shown(r.Summary, mode)).ToList());
        EnemySummary = TeamSummary.From(EnemyRows.Select(r => Shown(r.Summary, mode)).ToList());
        HasRecentData = FriendlyRows.Concat(EnemyRows).Any(r => Shown(r.Summary, mode).Recent7 is { Totals.Battles: > 0 });
        FriendlyShare = mode == GameMode.Random
            ? TeamComparison.FriendlyShare(FriendlySummary, EnemySummary)
            : TeamComparison.FriendlyShare(TeamSummary.From(FriendlyRows.Select(r => Shown(r.Summary, GameMode.Random)).ToList()),
                                           TeamSummary.From(EnemyRows.Select(r => Shown(r.Summary, GameMode.Random)).ToList()));
        ComparisonText = FriendlyShare is double s
            ? $"Estimated strength (average PR): {s:P0} vs {1 - s:P0} — an indication from past stats, not a prediction"
            : "Strength estimate needs PR for at least 3 players per team";
        BuildComparison(FriendlySummary, EnemySummary);
    }

    private void BuildComparison(TeamSummary f, TeamSummary e)
    {
        ComparisonRows.Clear();
        void Add(string label, string origin, double? a, double? b, Func<double, string> fmt, bool higherBetter = true,
            Func<double, string>? diffFmt = null)
        {
            var diff = "";
            bool? ahead = null;
            if (a is double x && b is double y)
            {
                var d = x - y;
                diff = (d > 0 ? "+" : d < 0 ? "−" : "±") + (diffFmt ?? fmt)(Math.Abs(d));
                if (Math.Abs(d) > 1e-9 && higherBetter) ahead = d > 0;
            }
            ComparisonRows.Add(new ComparisonRow(label, origin, a, b, a is double av ? fmt(av) : "—", b is double bv ? fmt(bv) : "—",
                diff, ahead));
        }

        static string Pct(double v) => v.ToString("0.0") + "%";
        static string Pts(double v) => v.ToString("0.0") + " pts";
        static string N0(double v) => v.ToString("N0");
        Add("Average win rate", "derived", f.AvgWinRate, e.AvgWinRate, Pct, diffFmt: Pts);
        Add("Average Personal Rating", "third-party", f.AvgPr, e.AvgPr, N0);
        Add("Average damage", "derived", f.AvgDamage, e.AvgDamage, N0);
        Add("Damage vs. expected", "third-party", f.AvgDamageRatio * 100, e.AvgDamageRatio * 100, v => v.ToString("0") + "%",
            diffFmt: v => v.ToString("0") + " pts");
        Add("Average experience", "derived", f.AvgXp, e.AvgXp, N0);
        Add("Average frags", "derived", f.AvgFrags, e.AvgFrags, v => v.ToString("0.00"));
        Add("Average survival", "derived", f.AvgSurvival, e.AvgSurvival, Pct, diffFmt: Pts);
        Add("Win rate in current ship", "derived", f.AvgShipWinRate, e.AvgShipWinRate, Pct, diffFmt: Pts);
        Add("Average battles per player", "official", f.AvgBattles, e.AvgBattles, N0);
        Add("Total battles", "official", f.TotalBattles, e.TotalBattles, N0);
        Add("Average account age", "official", f.AvgAccountAgeYears, e.AvgAccountAgeYears, v => v.ToString("0.0") + " y");
        Add("Players with public stats", "official", f.WithStats, e.WithStats, N0, higherBetter: false);
        Add("Hidden profiles", "official", f.Hidden, e.Hidden, N0, higherBetter: false);

        CompositionRows.Clear();
        foreach (var (cls, label) in new[]
                 {
                     (ShipClass.AirCarrier, "Aircraft carriers"), (ShipClass.Battleship, "Battleships"),
                     (ShipClass.Cruiser, "Cruisers"), (ShipClass.Destroyer, "Destroyers"), (ShipClass.Submarine, "Submarines"),
                 })
        {
            double a = FriendlyRows.Count(r => r.ShipClass == cls), b = EnemyRows.Count(r => r.ShipClass == cls);
            if (a == 0 && b == 0) continue;
            CompositionRows.Add(new ComparisonRow(label, "", a, b, a.ToString("0"), b.ToString("0"),
                a == b ? "" : (a > b ? "+" : "−") + Math.Abs(a - b), null));
        }

        static double? AvgTier(IEnumerable<PlayerRowViewModel> rows)
        {
            var t = rows.Where(r => r.Tier > 0).Select(r => (double)r.Tier).ToList();
            return t.Count > 0 ? t.Average() : null;
        }

        var ft = AvgTier(FriendlyRows);
        var et = AvgTier(EnemyRows);
        CompositionRows.Add(new ComparisonRow("Average tier", "", ft, et, ft?.ToString("0.0") ?? "—", et?.ToString("0.0") ?? "—",
            ft is double tx && et is double ty && Math.Abs(tx - ty) > 0.01 ? (tx > ty ? "+" : "−") + Math.Abs(tx - ty).ToString("0.0") : "",
            null));
    }

    private void UpdateNotice()
    {
        Notice = _host.Settings.LoadNote is not null && !_host.Api.HasApplicationId
            ? "The settings file could not be read, so Foretop started with default settings (details are in the log). Enter your application ID again in Settings."
            : !_host.Api.HasApplicationId
            ? "No Wargaming application ID set — statistics cannot load. Add one in Settings (free at developers.wargaming.net)."
            : _host.DatabaseArchivedTo is { } dir
                ? $"The local database could not be read, so it was moved to {dir} and a new one started. Cached statistics and battle history start fresh."
                : null;
    }

    /// <param name="players">Null records the roster only (statistics unknown); an existing summary is kept.</param>
    private void SaveHistory(ArenaInfo info, Region region, IReadOnlyList<PlayerSummary>? players, string source)
    {
        try
        {
            _host.History.Upsert(info.BattleKey, region, info.StartedAt, info.MatchGroup, info.MapName, info.PlayerName,
                info.RawJson, players is null ? null : BattleSummaryCodec.Serialize(players), source);
            HistoryChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Saving battle history failed");
        }
    }

    // ------------------------------------------------------------------ sorting & filtering

    private ListCollectionView MakeView(ObservableCollection<PlayerRowViewModel> rows)
    {
        var view = (ListCollectionView)CollectionViewSource.GetDefaultView(rows);
        view.Filter = o => o is PlayerRowViewModel r && PassesFilter(r);
        return view;
    }

    private bool PassesFilter(PlayerRowViewModel r)
    {
        if (r.Ship is null && r.GameShip is null) return true; // class and tier unknown: never hidden by a filter
        var classOk = r.ShipClass switch
        {
            ShipClass.Destroyer => ShowDD,
            ShipClass.Cruiser => ShowCA,
            ShipClass.Battleship => ShowBB,
            ShipClass.AirCarrier => ShowCV,
            ShipClass.Submarine => ShowSS,
            _ => true,
        };
        return classOk && (SelectedTier == "All tiers" || r.TierText == SelectedTier || (SelectedTier == "XI" && r.Tier == 11));
    }

    private void RefreshFilter()
    {
        FriendlyView.Refresh();
        EnemyView.Refresh();
    }

    /// <summary>
    /// Re-applies the chosen sort. WPF's DataGrid clears a view's sort descriptions when it attaches to it,
    /// so the table calls this once it has loaded.
    /// </summary>
    public void ReapplySort() => ApplySort();

    private void ApplySort()
    {
        foreach (var view in new[] { FriendlyView, EnemyView })
        {
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                if (SelectedSort.Property is null)
                {
                    view.SortDescriptions.Add(new SortDescription(nameof(PlayerRowViewModel.ClassOrder), ListSortDirection.Ascending));
                    view.SortDescriptions.Add(new SortDescription(nameof(PlayerRowViewModel.Tier), ListSortDirection.Descending));
                    view.SortDescriptions.Add(new SortDescription(nameof(PlayerRowViewModel.ShipName), ListSortDirection.Ascending));
                }
                else
                {
                    view.SortDescriptions.Add(new SortDescription(SelectedSort.Property,
                        SelectedSort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending));
                }
            }
        }
    }

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void OpenFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open a replay or tempArenaInfo.json",
            Filter = "Replays and arena files|*.wowsreplay;*.json|All files|*.*",
        };
        var root = _host.Settings.Current.GameRoot ?? GameLocator.FindGameRoot();
        if (root is not null && Directory.Exists(Path.Combine(root, "replays"))) dlg.InitialDirectory = Path.Combine(root, "replays");
        if (dlg.ShowDialog() != true) return;

        try
        {
            var json = dlg.FileName.EndsWith(".wowsreplay", StringComparison.OrdinalIgnoreCase)
                ? ReplayHeaderReader.ReadArenaJson(dlg.FileName)
                : File.ReadAllText(dlg.FileName);
            if (!ArenaInfoParser.TryParse(json, out var info, out var error))
            {
                Views.MessageDialog.Show("This file has no usable roster: " + error, "Foretop", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ShowBattle(info!, live: false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Views.MessageDialog.Show("Could not read the file: " + FriendlyError.Of(ex), "Foretop", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        if (_arena is null) return;
        if (_stored is not null || _viewingRecorded is not null)
        {
            // Keep the recorded snapshot as it is; show the same roster again with current statistics (never saved),
            // on the server the battle was recorded on.
            var recorded = _stored ?? _viewingRecorded!;
            ShowBattle(_arena, live: false, stored: null, save: false, region: recorded.Region);
            _viewingRecorded = recorded;
            return;
        }
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        _ = LoadAsync(_arena, _host.Region, _isLive, forceRefresh: true, _loadCts.Token);
    }

    [RelayCommand]
    private void OpenProfile(PlayerRowViewModel? row)
    {
        if (row is { IsBot: false }) ProfileRequested?.Invoke(row.Summary.Name, row.Region); // real name (also with --anonymize), battle's server
    }

    [RelayCommand]
    private void OpenOfficialProfile(PlayerRowViewModel? row)
    {
        if (row?.AccountId is long id) OpenUrl(Regions.ProfileUrl(row.Region, id, row.Summary.Name));
    }

    [RelayCommand]
    private void OpenWowsNumbers(PlayerRowViewModel? row)
    {
        if (row?.AccountId is long id) OpenUrl(Regions.WowsNumbersUrl(row.Region, id, row.Summary.Name));
    }

    /// <summary>(clan tag, server): the Clans page should open this clan.</summary>
    public event Action<string, Region>? ClanRequested;

    [RelayCommand]
    private void OpenClan(PlayerRowViewModel? row)
    {
        if (row?.Summary.ClanTag is { Length: > 0 } tag) ClanRequested?.Invoke(tag, row.Region);
    }

    [RelayCommand]
    private void OpenWowsKarma(PlayerRowViewModel? row)
    {
        if (row?.AccountId is long id) OpenUrl(Core.Karma.WowsKarmaClient.ProfileUrl(row.Region, id, row.Summary.Name));
    }

    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
