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
using Foretop.Core.Settings;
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

/// <summary>A team's averages as the strip above the team tables shows them.</summary>
public sealed record TeamStrip(string Pr, string WinRate, string Damage, string Battles, string? Note, string Tip,
    bool PrAhead = false, bool WinRateAhead = false, bool DamageAhead = false)
{
    public static TeamStrip Empty { get; } = new("—", "—", "—", "—", null, "");
}

/// <summary>One step of the colour key: its colour, its name and where it lies for win rate and Personal Rating.</summary>
public sealed record ColourKeyRow(System.Windows.Media.Brush Brush, string Label, string WinRate, string Pr);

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

    /// <param name="recordedPage">True for the battle page under Battle History (see <see cref="IsRecordedPage"/>).</param>
    public LiveBattleViewModel(AppHost host, bool recordedPage = false)
    {
        _host = host;
        IsRecordedPage = recordedPage;
        _ui = Dispatcher.CurrentDispatcher;

        FriendlyView = MakeView(FriendlyRows);
        EnemyView = MakeView(EnemyRows);
        _selectedSort = SortOptions[0];
        var st = host.Settings.Current;
        _rememberStatsFilter = st.RememberStatsFilter;
        _selectedStatsFilter = StatsFilterOptions.FirstOrDefault(o => st.RememberStatsFilter && o.MinTier == st.StatsMinTier) ?? StatsFilterOptions[0];
        _selectedGameMode = GameModeOptions.FirstOrDefault(o => o.Key == st.StatsMode) ?? GameModeOptions[1];
        ApplySort();

        ColumnChoices =
        [
            new("BATTLES", "Battles", "Number of battles"),
            new("WR", "Win rate", "Win rate"),
            new("DMG", "Average damage", "Average damage per battle"),
            new("XP", "Average experience", "Average base experience per battle (not shown in compact mode)"),
            new("PR", "Personal Rating", "Personal Rating (third-party; Random battles only)"),
            new("KARMA", "Karma", "In-game karma from WoWS Karma (when the lookup is on in Settings); one value per player"),
            new("7 DAYS", "Last 7 days", "Win rate of the account over the last 7 days (needs earlier statistics saved by Foretop)"),
        ];
        LineChoices =
        [
            new(ShipLineKey, "In this ship", "One line of every cell: the player's statistics in the ship of this battle"),
            new(AccountLineKey, "Whole account", "The other line: the player's statistics over all ships, or over the tiers of the statistics filter"),
        ];
        var hidden = LiveColumns.Migrate(st.HiddenLiveColumns);
        foreach (var c in ColumnChoices.Concat(LineChoices))
        {
            c.IsShown = !hidden.Contains(c.Key);
            c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveColumnChoice.IsShown)) OnColumnChoiceChanged(c); };
        }
        if (!LineChoices.Any(c => c.IsShown)) LineChoices[0].IsShown = true; // never a table without values
        _hiddenColumns = HiddenKeys();
        _accountLineFirst = st.LiveAccountLineFirst;

        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => FlushUpdates(), _ui);

        host.Stats.PlayerUpdated += OnPlayerUpdated;
        host.Watcher.BattleStarted += info => _ui.BeginInvoke(() => OnBattleStarted(info));
        host.Watcher.BattleEnded += () => _ui.BeginInvoke(OnBattleEnded);
        host.Watcher.StatusChanged += _ => _ui.BeginInvoke(UpdateWaiting);
        host.Ships.Updated += () => _ui.BeginInvoke(RefreshShipInfo);
        host.ShipData.Changed += () => _ui.BeginInvoke(RefreshShipInfo); // test ships and ships the API omits
        // Every settings save comes through here (window size, sidebar, columns too): the tables are redone only when
        // something they show has changed.
        var (compact, karma) = (st.CompactMode, st.ShowWowsKarma);
        host.Settings.Changed += s => _ui.BeginInvoke(() =>
        {
            UpdateNotice();
            UpdateWaiting();
            ApplySavedChoices(s);
            if (s.CompactMode == compact && s.ShowWowsKarma == karma) return;
            (compact, karma) = (s.CompactMode, s.ShowWowsKarma);
            OnPropertyChanged(nameof(CompactMode));
            OnPropertyChanged(nameof(ShowKarma));
            FriendlyView.Refresh();
            EnemyView.Refresh();
        });
        UpdateNotice();
        UpdateWaiting();
    }

    // ------------------------------------------------------------------ the running battle

    /// <summary>The battle the game is in right now; null between battles. Another roster may be on screen meanwhile.</summary>
    private ArenaInfo? _running;

    /// <summary>The game is in a battle, whatever roster this page shows: the mark on the page's navigation entry.</summary>
    public bool HasRunningBattle => _running is not null;

    /// <summary>The battle the game is in right now, for the Dashboard's card; null between battles.</summary>
    public ArenaInfo? RunningBattle => _running;

    /// <summary>
    /// This is the battle page under Battle History, not Live Battle: it shows recorded battles only. A battle that
    /// starts goes to the Live Battle page and leaves the one open here alone.
    /// </summary>
    public bool IsRecordedPage { get; }

    public string PageTitle => IsRecordedPage ? "Battle" : "Live Battle";

    /// <summary>Between battles on Live Battle: what the game is doing.</summary>
    public bool ShowWaiting => !HasBattle && !IsRecordedPage;

    /// <summary>The battle page with nothing on it (the battle was deleted).</summary>
    public bool ShowNoBattle => !HasBattle && IsRecordedPage;

    partial void OnHasBattleChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowWaiting));
        OnPropertyChanged(nameof(ShowNoBattle));
    }

    internal void OnBattleStarted(ArenaInfo info)
    {
        _running = info;
        OnPropertyChanged(nameof(HasRunningBattle));
        if (IsRecordedPage)
        {
            OnPropertyChanged(nameof(CanReturnToLive));
            return;
        }
        ShowBattle(info, live: true);
    }

    internal void OnBattleEnded()
    {
        _running = null;
        if (_isLive) IsInBattle = false;
        OnPropertyChanged(nameof(CanReturnToLive));
        OnPropertyChanged(nameof(HasRunningBattle));
        UpdateWaiting();
    }

    // ------------------------------------------------------------------ between battles

    /// <summary>Raised when a button of this page asks for another page (Settings).</summary>
    public event Action<Page>? PageRequested;

    /// <summary>What the page says while no roster is shown; it follows what the game is doing.</summary>
    [ObservableProperty] private string _waitingTitle = "";
    [ObservableProperty] private string _waitingText = "";

    /// <summary>The button under the waiting text; null for none. It opens Settings, where both things are set.</summary>
    [ObservableProperty] private string? _waitingAction;

    /// <summary>"Shards · Random Battle · 18 min ago · 51 : 49" for the newest recorded battle; null with an empty history.</summary>
    [ObservableProperty] private string? _lastBattleText;

    private Core.Data.BattleRecord? _lastBattle;

    /// <summary>Title, text and button of the waiting state. The account is the one in Settings (set there, or taken
    /// from the last battle seen), so the text does not claim the game is signed in with it.</summary>
    internal static (string Title, string Text, string? Action) Waiting(bool detect, WatcherState state, string? account) =>
        !detect
            ? ("Battle detection is off",
               "Foretop is not watching the game, so a battle does not appear here by itself. Switch detection on in Settings, or open a replay.",
               "Open settings")
            : state switch
            {
                WatcherState.GameNotFound =>
                    ("Game folder not found",
                     "Foretop could not find World of Warships on this PC, so it cannot see a battle start. Choose the folder the game is installed in.",
                     "Choose the game folder"),
                WatcherState.GameNotRunning =>
                    ("The game is not running",
                     "Start World of Warships and enter a battle. Both teams appear here the moment the battle finishes loading.",
                     null),
                WatcherState.WaitingForBattle or WatcherState.InBattle =>
                    ("Waiting for a battle",
                     (string.IsNullOrEmpty(account) ? "The game is running. " : $"The game is running. Your account: {account}. ")
                     + "Both teams appear here the moment the next battle finishes loading.",
                     null),
                _ => ("Looking for the game", "Foretop is checking whether World of Warships is running.", null),
            };

    /// <summary>"just now", "18 min ago", "3 h ago", "2 days ago", and the date for anything older than a week.</summary>
    internal static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var t = now - when;
        if (t < TimeSpan.FromMinutes(1)) return "just now"; // also a clock that was set back
        if (t < TimeSpan.FromHours(1)) return $"{(int)t.TotalMinutes} min ago";
        if (t < TimeSpan.FromDays(1)) return $"{(int)t.TotalHours} h ago";
        if (t < TimeSpan.FromDays(7)) return (int)t.TotalDays == 1 ? "yesterday" : $"{(int)t.TotalDays} days ago";
        return when.LocalDateTime.ToString("d");
    }

    /// <summary>The waiting state again: the game's status, the settings or the history may have changed.</summary>
    internal void UpdateWaiting()
    {
        var st = _host.Settings.Current;
        var account = string.IsNullOrEmpty(st.PlayerName) ? null : Anonymizer.Name(st.PlayerName);
        (WaitingTitle, WaitingText, WaitingAction) = Waiting(st.AutoDetectBattles, _host.Watcher.Status.State, account);
    }

    /// <summary>The page was brought to the front: the newest recorded battle is read again and "18 min ago" counted afresh.</summary>
    public void OnShown()
    {
        UpdateWaiting();
        if (HasBattle) return; // the line is not on screen
        try
        {
            _lastBattle = _host.History.List(1).FirstOrDefault();
            LastBattleText = _lastBattle is { } last ? LastBattleLine(last, DateTimeOffset.Now) : null;
        }
        catch (Exception ex)
        {
            _host.Log.LogWarning(ex, "Reading the last recorded battle failed");
            (_lastBattle, LastBattleText) = (null, null);
        }
    }

    /// <summary>Map, battle type, how long ago and the strength estimate of a recorded battle, as far as each is known.</summary>
    internal static string? LastBattleLine(Core.Data.BattleRecord record, DateTimeOffset now)
    {
        if (!ArenaInfoParser.TryParse(record.ArenaJson, out var arena, out _)) return null;
        var players = BattleSummaryCodec.Deserialize(record.SummaryJson);
        var share = TeamComparison.FriendlyShare(TeamSummary.From(players.Where(p => p.IsFriendly).ToList()),
            TeamSummary.From(players.Where(p => !p.IsFriendly).ToList()));
        var friendly = share is double s ? (int)Math.Round(s * 100) : (int?)null;
        return string.Join("  ·  ", new[]
        {
            arena!.MapName,
            BattleTypes.Label(arena.BattleType, arena.MatchGroup),
            Ago(record.When, now),
            friendly is int f ? $"{f} : {100 - f}" : null,
        }.Where(x => !string.IsNullOrEmpty(x)));
    }

    /// <summary>Raised when a recorded battle is to be opened: it has a page of its own under Battle History.</summary>
    public event Action<Core.Data.BattleRecord>? RecordedRequested;

    [RelayCommand]
    private void OpenLastBattle()
    {
        if (_lastBattle is { } record) RecordedRequested?.Invoke(record);
    }

    [RelayCommand]
    private void OpenHistory() => PageRequested?.Invoke(Page.History);

    [RelayCommand]
    private void OpenSettings() => PageRequested?.Invoke(Page.Settings);

    /// <summary>True while a battle is running and another roster (a recorded battle, a file) is on screen.</summary>
    public bool CanReturnToLive => _running is { } r && (IsRecordedPage || !(_isLive && _arena?.BattleKey == r.BattleKey));

    /// <summary>Shows the running battle again. Statistics loaded for it before come from the cache.</summary>
    [RelayCommand]
    private void BackToLiveBattle()
    {
        if (!CanReturnToLive) return;
        if (IsRecordedPage) PageRequested?.Invoke(Page.Live); // the running battle is on its own page
        else ShowBattle(_running!, live: true);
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
        new("Player name", nameof(PlayerRowViewModel.Name), false),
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
    [ObservableProperty] private string? _notice;

    /// <summary>The button beside the notice (it opens Settings); null when the notice is not about the application ID.</summary>
    [ObservableProperty] private string? _noticeAction;
    [ObservableProperty] private string _progressText = "";

    // The battle header, one line: map, where the roster comes from, battle type, tiers and team size, the rest.
    [ObservableProperty] private string _mapName = "";
    /// <summary>"Live", "From file", "From history".</summary>
    [ObservableProperty] private string _sourceText = "";
    [ObservableProperty] private string _battleTypeText = "";
    /// <summary>"Tiers VIII–X · 12 v 12".</summary>
    [ObservableProperty] private string _lineupText = "";
    /// <summary>Date, server, client version and, for a recorded battle, when its statistics are from.</summary>
    [ObservableProperty] private string _detailsText = "";

    /// <summary>The game mode ("Domination"); null where the battle's files name none Foretop knows.</summary>
    [ObservableProperty] private string? _scenarioText;

    /// <summary>The server of the battle on screen, short ("EU").</summary>
    [ObservableProperty] private string _regionChipText = "";

    /// <summary>Statistics are being fetched: the bar under the strip shows how many players are done.</summary>
    [ObservableProperty] private bool _isLoadingStats;
    [ObservableProperty] private double _loadFraction;
    [ObservableProperty] private string _loadingText = "";
    private bool _loadRunning;

    /// <summary>The statistics of the battle on screen could not be loaded (the reason is in <see cref="ProgressText"/>).</summary>
    [ObservableProperty] private bool _loadFailed;

    private void UpdateLoadProgress()
    {
        var total = _rowsByName.Count;
        var done = _rowsByName.Values.Count(r => !r.IsLoading && r.State != LoadState.Pending);
        IsLoadingStats = _loadRunning && total > 0 && done < total;
        LoadFraction = total > 0 ? (double)done / total : 0;
        LoadingText = IsLoadingStats ? $"{done} of {total} players" : "";
    }

    /// <summary>The panel behind the info button: where the numbers come from and what the colours mean.</summary>
    [ObservableProperty] private bool _isInfoOpen;

    private IReadOnlyList<ColourKeyRow>? _colourKey;

    /// <summary>The six colour steps with their ranges, from the one scale every page uses.</summary>
    public IReadOnlyList<ColourKeyRow> ColourKey => _colourKey ??= Enum.GetValues<RatingStep>().Select(step => new ColourKeyRow(
        RatingBrushConverter.Res(RatingBrushConverter.Key(step)), RatingScale.Label(step),
        Range(step, RatingMetric.WinRate, " %"), Range(step, RatingMetric.PersonalRating, ""))).ToList();

    private static string Range(RatingStep step, RatingMetric metric, string unit)
    {
        var t = RatingScale.Thresholds(metric);
        var i = (int)step;
        return i == 0 ? $"under {t[0]:0}{unit}" : i == t.Count ? $"{t[^1]:0}{unit} and more" : $"{t[i - 1]:0}–{t[i]:0}{unit}";
    }

    /// <summary>The find box above the tables: only rows whose player, clan tag or ship contains this text stay.</summary>
    [ObservableProperty] private string _findText = "";

    partial void OnFindTextChanged(string value)
    {
        FriendlyView.Refresh();
        EnemyView.Refresh();
    }

    // The strip above the tables: each team's averages around the strength estimate.
    [ObservableProperty] private TeamStrip _friendlyStrip = TeamStrip.Empty;
    [ObservableProperty] private TeamStrip _enemyStrip = TeamStrip.Empty;
    /// <summary>The two shares of the strength estimate as whole per cent ("51", "49"); "–" without an estimate.</summary>
    [ObservableProperty] private string _friendlyStrengthText = "–";
    [ObservableProperty] private string _enemyStrengthText = "–";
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
    [NotifyPropertyChangedFor(nameof(EffectiveGameMode), nameof(IsRandomMode), nameof(TableBadgeTip))]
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
    [NotifyPropertyChangedFor(nameof(StatsMinTier), nameof(IsStatsFilterActive), nameof(TableBadgeTip), nameof(AccountLineLabel))]
    private StatsFilterOption _selectedStatsFilter;

    [ObservableProperty] private bool _rememberStatsFilter;

    public int StatsMinTier => SelectedStatsFilter.MinTier;
    public bool IsStatsFilterActive => StatsMinTier > 0;

    /// <summary>What the lines of a cell count, as the tooltip of their labels.</summary>
    public string TableBadgeTip => (IsRandomMode ? "" : ModeTip + " ") + (!IsStatsFilterActive
        ? IsRandomMode ? "Battles, win rate, damage, XP and PR over all of the player's Random battles (official account totals)." : ""
        : $"Account line: battles, win rate, damage, XP and PR over the player's {TierFilter.Label(StatsMinTier)} ships only, in place of the whole account: the official per-ship totals added up and recalculated by Foretop. Team averages and the strength estimate use them too. Hover a player for the whole account. 7-day values are not available per tier.");

    private string ModeTip => EffectiveGameMode switch
    {
        GameMode.Operations => "Operations statistics (official totals of solo, division and hard division): battles, win rate and XP; the API reports no damage or kills there. No PR outside Random battles.",
        _ => $"{GameModes.Label(EffectiveGameMode)} statistics (official account and per-ship totals). PR and the last 7 days exist for Random battles only.",
    };

    partial void OnSelectedStatsFilterChanged(StatsFilterOption value) => ApplyStatsFilter();
    partial void OnRememberStatsFilterChanged(bool value) => SaveStatsFilter();

    private void ApplyStatsFilter()
    {
        foreach (var r in FriendlyRows.Concat(EnemyRows)) r.SetStatsFilter(StatsMinTier, EffectiveGameMode);
        UpdateTeamSummaries();
        ApplySort();
        SaveStatsFilter();
        FiltersChanged();
    }

    // ------------------------------------------------------------------ the Filters menu

    /// <summary>The Filters menu of the toolbar is open (narrower windows fold class, tier, mode and statistics into it).</summary>
    [ObservableProperty] private bool _isFiltersOpen;

    /// <summary>What is set, on the Filters button: "Random · Tier X+ · all classes".</summary>
    public string FiltersSummary
    {
        get
        {
            var classes = new[] { (ShowDD, "DD"), (ShowCA, "CA"), (ShowBB, "BB"), (ShowCV, "CV"), (ShowSS, "SS") };
            var shown = classes.Where(c => c.Item1).Select(c => c.Item2).ToList();
            return string.Join(" · ", new[]
            {
                SelectedGameMode.Label,
                SelectedStatsFilter.Label,
                shown.Count == classes.Length ? "all classes" : shown.Count == 0 ? "no class" : string.Join(" ", shown),
                SelectedTier == TierOptions[0] ? null : "ship tier " + SelectedTier,
            }.Where(s => s is not null));
        }
    }

    /// <summary>Rows are hidden or statistics narrowed: the Filters button is marked.</summary>
    public bool IsFiltered => IsStatsFilterActive || SelectedTier != TierOptions[0] || !(ShowDD && ShowCA && ShowBB && ShowCV && ShowSS);

    private void FiltersChanged()
    {
        OnPropertyChanged(nameof(FiltersSummary));
        OnPropertyChanged(nameof(IsFiltered));
    }

    /// <summary>Every class and ship tier shown again, statistics over all tiers. The game mode stays.</summary>
    [RelayCommand]
    private void ResetFilters()
    {
        ShowDD = ShowCA = ShowBB = ShowCV = ShowSS = true;
        SelectedTier = TierOptions[0];
        SelectedStatsFilter = StatsFilterOptions[0];
    }

    /// <summary>False in development runs (--stats-filter), which must not change the saved choice.</summary>
    public bool PersistStatsFilter { get; set; } = true;

    private bool _applyingSaved;

    /// <summary>
    /// The other battle page (Live Battle, or the battle page under Battle History) saved its columns or its
    /// statistics filter: this one follows, so both show a battle the same way. Nothing is saved from here.
    /// </summary>
    private void ApplySavedChoices(AppSettings s)
    {
        if (_applyingSaved) return;
        _applyingSaved = true;
        try
        {
            if (PersistColumns)
            {
                var saved = LiveColumns.Migrate(s.HiddenLiveColumns);
                var mine = HiddenKeys();
                if (saved.Count != mine.Count || !mine.All(saved.Contains)) SetHiddenColumns(saved);
                if (AccountLineFirst != s.LiveAccountLineFirst) AccountLineFirst = s.LiveAccountLineFirst;
            }
            if (!PersistStatsFilter) return;
            if (RememberStatsFilter != s.RememberStatsFilter) RememberStatsFilter = s.RememberStatsFilter;
            if (s.RememberStatsFilter && StatsFilterOptions.FirstOrDefault(o => o.MinTier == s.StatsMinTier) is { } filter && filter != SelectedStatsFilter)
                SelectedStatsFilter = filter;
            if (GameModeOptions.FirstOrDefault(o => o.Key == s.StatsMode) is { } mode && mode != SelectedGameMode) SelectedGameMode = mode;
        }
        finally
        {
            _applyingSaved = false;
        }
    }

    private void SaveStatsFilter()
    {
        if (!PersistStatsFilter || _applyingSaved) return;
        var cur = _host.Settings.Current;
        var tier = RememberStatsFilter ? StatsMinTier : 0;
        var mode = SelectedGameMode.Key;
        if (cur.RememberStatsFilter == RememberStatsFilter && cur.StatsMinTier == tier && cur.StatsMode == mode) return;
        var s = _host.Settings.Clone();
        s.RememberStatsFilter = RememberStatsFilter;
        s.StatsMinTier = tier;
        s.StatsMode = mode;
        _host.Settings.TrySave(s); // the choice still applies for this run when the file cannot be written
    }

    // ------------------------------------------------------------------ columns

    /// <summary>The statistics columns of the team tables, each with a show/hide tick (Columns button, header right-click).</summary>
    public IReadOnlyList<LiveColumnChoice> ColumnChoices { get; }

    /// <summary>
    /// The lines of every cell: in this ship, and the whole account. At least one is always ticked; turning the last
    /// one off turns the other on.
    /// </summary>
    public IReadOnlyList<LiveColumnChoice> LineChoices { get; }

    /// <summary>Saved with the hidden columns (<see cref="Core.Settings.AppSettings.HiddenLiveColumns"/>) when the line is off.</summary>
    public const string ShipLineKey = LiveColumns.ShipLine, AccountLineKey = LiveColumns.AccountLine;

    public bool ShowShipLine => LineChoices[0].IsShown;
    public bool ShowAccountLine => LineChoices[1].IsShown;

    /// <summary>Both lines are ticked: only then does their order matter.</summary>
    public bool BothLinesShown => ShowShipLine && ShowAccountLine;

    /// <summary>
    /// With both lines shown, the account line stands on top and is the large one, and the ship line is the small one
    /// below it; off, it is the other way round. On unless turned off. Saved
    /// (<see cref="Core.Settings.AppSettings.LiveAccountLineFirst"/>) and shared by both battle pages.
    /// </summary>
    [ObservableProperty] private bool _accountLineFirst;

    partial void OnAccountLineFirstChanged(bool value)
    {
        if (!PersistColumns || _applyingSaved || _host.Settings.Current.LiveAccountLineFirst == value) return;
        var s = _host.Settings.Clone();
        s.LiveAccountLineFirst = value;
        _host.Settings.TrySave(s); // the choice still applies for this run when the file cannot be written
    }

    /// <summary>Headers of the columns the user turned off; the team tables leave them out.</summary>
    [ObservableProperty] private IReadOnlyList<string> _hiddenColumns;

    [ObservableProperty] private bool _isColumnPickerOpen;

    /// <summary>"Columns 5/7": how many of the statistics are ticked.</summary>
    public string ColumnButtonText => $"Columns {ColumnChoices.Count(c => c.IsShown)}/{ColumnChoices.Count}";

    /// <summary>Ticked columns the window has no room for right now ("DMG, KARMA"); empty when all are on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColumnButtonTip), nameof(HasColumnsLeftOut))]
    private string _columnsLeftOut = "";

    public bool HasColumnsLeftOut => ColumnsLeftOut.Length > 0;

    public string ColumnButtonTip => "Choose which statistics and lines the team tables show (also: right-click a column header)"
        + (HasColumnsLeftOut ? $"\nNo room right now for: {ColumnsLeftOut}. The values are in each row's tooltip." : "");

    /// <summary>Told by the team tables after each fit: the columns that had to step out for lack of width.</summary>
    internal void SetColumnsLeftOut(IReadOnlyList<string> headers) => ColumnsLeftOut = string.Join(", ", headers);

    /// <summary>
    /// What the account line of a cell is called: "ACCT", or the statistics filter ("VIII+", "XI") while one is set,
    /// because the line then counts only the ships of that filter.
    /// </summary>
    public string AccountLineLabel => IsStatsFilterActive ? TierFilter.Badge(StatsMinTier).Replace("TIER ", "") : "ACCT";

    /// <summary>False in development runs (--hide-columns), which must not change the saved choice.</summary>
    public bool PersistColumns { get; set; } = true;

    private bool _settingColumns;

    private List<string> HiddenKeys() => ColumnChoices.Concat(LineChoices).Where(c => !c.IsShown).Select(c => c.Key).ToList();

    /// <summary>Show exactly the columns and lines not listed (development runs and the Show all button).</summary>
    public void SetHiddenColumns(IEnumerable<string> keys)
    {
        var set = LiveColumns.Migrate(keys);
        if (LineChoices.All(c => set.Contains(c.Key))) set.Remove(ShipLineKey);
        _settingColumns = true;
        try { foreach (var c in ColumnChoices.Concat(LineChoices)) c.IsShown = !set.Contains(c.Key); }
        finally { _settingColumns = false; }
        OnColumnChoiceChanged(null);
    }

    [RelayCommand]
    private void ShowAllColumns() => SetHiddenColumns([]);

    private void OnColumnChoiceChanged(LiveColumnChoice? changed)
    {
        if (_settingColumns) return;
        // The last line was unticked: the other one takes its place.
        if (changed is { IsShown: false } && LineChoices.Contains(changed) && !LineChoices.Any(c => c.IsShown))
        {
            _settingColumns = true;
            try { LineChoices.First(c => c != changed).IsShown = true; }
            finally { _settingColumns = false; }
        }
        var keys = HiddenKeys();
        HiddenColumns = keys;
        OnPropertyChanged(nameof(ColumnButtonText));
        OnPropertyChanged(nameof(ShowShipLine));
        OnPropertyChanged(nameof(ShowAccountLine));
        OnPropertyChanged(nameof(BothLinesShown));
        if (!PersistColumns || _applyingSaved) return;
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
    /// <summary>The map's name again once the game's map names are known (they load in the background after start).</summary>
    public void RefreshNames()
    {
        if (_arena is { } info) MapName = info.MapName;
    }

    /// <summary>"Tiers VIII–X · 12 v 12": the tiers of the ships in the battle (known once the ship list is) and the team size.</summary>
    private void UpdateLineup()
    {
        var tiers = _rowsByName.Values.Select(r => r.Tier).Where(t => t > 0).ToList();
        var players = _arena is { PlayersPerTeam: > 0 } a ? $"{a.PlayersPerTeam} v {a.PlayersPerTeam}" : null;
        var range = tiers.Count == 0 ? null
            : tiers.Min() == tiers.Max() ? "Tier " + ShipLabels.TierMark(tiers.Min())
            : $"Tiers {ShipLabels.TierMark(tiers.Min())}–{ShipLabels.TierMark(tiers.Max())}";
        LineupText = string.Join(" · ", new[] { range, players }.Where(s => s is not null));
    }

    /// <summary>The recorded battle shown with current statistics after Refresh (Refresh again must not save either).</summary>
    private Core.Data.BattleRecord? _viewingRecorded;

    private void ShowBattle(ArenaInfo info, bool live, Core.Data.BattleRecord? stored, bool save = true, Region? region = null)
    {
        _viewingRecorded = null;
        OnPropertyChanged(nameof(IsCurrentOverRecorded));
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        _arena = info;
        _isLive = live;
        _stored = stored;
        _saveLoads = save;
        _loaded = null;
        _retried.Clear();
        _sessionKey = info.BattleKey + (live ? "" : stored is null ? ":file" : ":history");
        var battleRegion = stored?.Region ?? region ?? _host.Region;
        var saved = BattleSummaryCodec.Deserialize(stored?.SummaryJson)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        SelectedPlayer = null;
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
            var row = new PlayerRowViewModel(summary, _host.Ships.Get(v.ShipId), battleRegion, _host.ShipData.FindById(v.ShipId))
            {
                RetryAllowed = stored is null, // a recorded battle keeps the statistics of its time, failures included
            };
            row.SetStatsFilter(StatsMinTier, EffectiveGameMode);
            _rowsByName[v.Name] = row;
            (v.IsFriendly ? FriendlyRows : EnemyRows).Add(row);
        }

        ApplySort();
        _loadRunning = false;
        LoadFailed = false;
        UpdateLoadProgress();
        HasBattle = true;
        IsInBattle = live;
        MapName = info.MapName;
        SourceText = live ? "Live"
            : stored is null ? IsRecordedPage ? "Today's statistics" : "From file"
            : !IsRecordedPage ? "From history"
            : stored.Source == "live" ? "Live recording" : "From a replay";
        BattleTypeText = BattleTypes.Label(info.BattleType, info.MatchGroup);
        ScenarioText = BattleTypes.ScenarioLabel(info.ScenarioName);
        RegionChipText = Regions.Short(battleRegion);
        var self = _rowsByName.Values.FirstOrDefault(r => r.IsSelf);
        DetailsText = string.Join("  ·  ", new[]
        {
            info.StartedAt?.ToString("g"),
            self is null ? null : $"{self.Name} in {self.ShipNameShown}",
            stored is null ? null : $"statistics as captured {stored.DetectedAt.LocalDateTime:g}",
            stored is null && IsRecordedPage ? "not saved: the recorded statistics stay as they are" : null,
            stored is { OthersRemoved: true } ? $"other players removed after {Core.Data.PrivacyCleanup.RetentionDays} days (privacy)" : null,
            Regions.Label(battleRegion),
            info.ClientVersion is null ? null : "client " + info.ClientVersion.Replace(", ", "."),
        }.Where(s => !string.IsNullOrEmpty(s)));
        UpdateLineup();

        OnPropertyChanged(nameof(EffectiveGameMode));
        OnPropertyChanged(nameof(IsRandomMode));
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
            _loadRunning = true;
            if (key == _sessionKey)
            {
                LoadFailed = false;
                _retried.Clear(); // this load asks for everyone again
            }
            UpdateLoadProgress();
            var sw = Stopwatch.StartNew();
            var requests = info.Vehicles.Select(v => new PlayerRequest(v.Name, v.Relation, v.ShipId, v.IsBot)).ToList();
            // On a worker thread: with every answer cached the load has no real wait in it, and its hundred database
            // reads and 24 unpacked answers would all run here on the UI thread. Updates come back through PlayerUpdated.
            // Your own statistics change with every battle you play: for the battle running now they are asked for
            // again (two requests), while the other players come from the cache. A battle opened from a file is not
            // the next battle after your last one, so it takes the cache for everyone.
            var result = await Task.Run(() => _host.Stats.LoadAsync(key, region, requests, RequestPriority.High, ct, forceRefresh, ownFresh: live), ct);
            if (ct.IsCancellationRequested)
            {
                if (live && save) SaveHistory(info, region, null, "live"); // roster at least
                return;
            }

            ProgressText = $"Loaded in {sw.Elapsed.TotalSeconds:0.0} s";
            if (key == _sessionKey) _loaded = result;
            if (save) SaveHistory(info, region, key == _sessionKey ? WithRetried(result) : result, live ? "live" : "file");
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
            if (key == _sessionKey) LoadFailed = true;
        }
        finally
        {
            // Only the load of the battle still on screen ends the bar; an older one was replaced by its successor's.
            if (key == _sessionKey && !ct.IsCancellationRequested)
            {
                _loadRunning = false;
                UpdateLoadProgress();
            }
        }
    }

    // ------------------------------------------------------------------ the player card

    /// <summary>The row selected in either team table; the card beside the tables is about this player. Null: no card.</summary>
    [ObservableProperty] private PlayerRowViewModel? _selectedPlayer;

    /// <summary>What the card shows; built anew whenever the selected row changes (statistics arrive, a filter is set).</summary>
    [ObservableProperty] private PlayerCard? _card;

    partial void OnSelectedPlayerChanged(PlayerRowViewModel? oldValue, PlayerRowViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnSelectedRowChanged;
        if (newValue is not null) newValue.PropertyChanged += OnSelectedRowChanged;
        UpdateCard();
    }

    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e) => UpdateCard();

    private void UpdateCard() =>
        Card = SelectedPlayer is { } row ? new PlayerCard(row, _rowsByName.Values, _host.Ships.Get, AccountLineLabel) : null;

    [RelayCommand]
    private void ClosePlayerCard() => SelectedPlayer = null;

    [RelayCommand]
    private void CopyName(PlayerRowViewModel? row)
    {
        if (row is null) return;
        try
        {
            Clipboard.SetText(row.Name);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            _host.Log.LogWarning(ex, "The clipboard could not be written"); // another program holds it: nothing is lost
        }
    }

    // ------------------------------------------------------------------ one player again

    /// <summary>The last finished load of the battle on screen; null until one has finished.</summary>
    private IReadOnlyList<PlayerSummary>? _loaded;

    /// <summary>Players loaded again by themselves after a failed lookup, by name, since the last load of everyone.</summary>
    private readonly Dictionary<string, PlayerSummary> _retried = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads of the battle on screen are written to the history (not for current statistics shown over a recorded battle).</summary>
    private bool _saveLoads;

    /// <summary>The roster with the players that were loaded again in the place of their failed lookup.</summary>
    private IReadOnlyList<PlayerSummary> WithRetried(IReadOnlyList<PlayerSummary> players) =>
        _retried.Count == 0 ? players : [.. players.Select(p => _retried.GetValueOrDefault(p.Name) ?? p)];

    /// <summary>Asks for one player's statistics again after a failed lookup ("Failed · Retry" beside the name). The other
    /// rows stay as they are; what is cached is not asked for again.</summary>
    [RelayCommand]
    private void RetryPlayer(PlayerRowViewModel? row)
    {
        if (row is not { CanRetry: true } || _arena is null || _sessionKey is null || _loadCts is null) return;
        _ = RetryAsync(row, _arena, _sessionKey, _loadCts.Token);
    }

    private async Task RetryAsync(PlayerRowViewModel row, ArenaInfo info, string key, CancellationToken ct)
    {
        var s = row.Summary;
        try
        {
            IReadOnlyList<PlayerRequest> request = [new(s.Name, s.Relation, s.ShipId, s.IsBot)];
            // The row follows through PlayerUpdated, as in the load of everyone.
            var result = await Task.Run(() => _host.Stats.LoadAsync(key, row.Region, request, RequestPriority.High, ct), ct);
            if (ct.IsCancellationRequested || key != _sessionKey || result.Count == 0 || result[0].State == LoadState.Error) return;
            _retried[result[0].Name] = result[0];
            // While everyone is still loading, that load saves the roster (with this player) when it ends.
            if (_saveLoads && _loaded is { } loaded) SaveHistory(info, row.Region, WithRetried(loaded), _isLive ? "live" : "file");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Another battle was opened: its own load takes over.
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Loading {Player} again failed", s.Name);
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
        UpdateLoadProgress();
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
        UpdateLineup();
    }

    private void UpdateTeamSummaries()
    {
        // Team averages and the strength estimate follow the statistics the columns show.
        // In another game mode the averages are that mode's; the strength estimate stays on Random-battle PR (it needs PR).
        var project = IsStatsFilterActive;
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
        FriendlyStrengthText = FriendlyShare is double fs ? Math.Round(fs * 100).ToString("0") : "–";
        EnemyStrengthText = FriendlyShare is double es ? (100 - Math.Round(es * 100)).ToString("0") : "–";
        FriendlyStrip = Strip(FriendlySummary, EnemySummary);
        EnemyStrip = Strip(EnemySummary, FriendlySummary);
        BuildComparison(FriendlySummary, EnemySummary);
    }

    /// <summary>A team's averages for the strip; a value higher than the other team's is marked.</summary>
    private static TeamStrip Strip(TeamSummary s, TeamSummary other)
    {
        var c = System.Globalization.CultureInfo.CurrentCulture;
        var notes = new List<string>();
        if (s.Hidden > 0) notes.Add($"{s.Hidden} hidden");
        if (s.Bots > 0) notes.Add($"{s.Bots} bots");
        return new TeamStrip(
            s.AvgPr is double pr ? pr.ToString("N0", c) : "—",
            s.AvgWinRate is double wr ? wr.ToString("0.0", c) + "%" : "—",
            s.AvgDamage is double d ? d.ToString("N0", c) : "—",
            s.AvgBattles is double b ? b.ToString("N0", c) : "—",
            notes.Count > 0 ? string.Join(", ", notes) : null,
            $"Averages over {s.WithStats} of {s.Players} players with public statistics (derived from official API values). PR average over {s.PrCount} players (third-party).",
            PrAhead: s.AvgPr > other.AvgPr, WinRateAhead: s.AvgWinRate > other.AvgWinRate, DamageAhead: s.AvgDamage > other.AvgDamage);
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
        NoticeAction = _host.Api.HasApplicationId ? null : "Add application ID";
        Notice = _host.Settings.LoadNote is not null && !_host.Api.HasApplicationId
            ? "The settings file could not be read, so Foretop started with default settings (details are in the log). Enter your application ID again in Settings."
            : !_host.Api.HasApplicationId
            ? HasBattle && _stored is null
                ? "Ships and players are shown. Their statistics need a Wargaming application ID (free at developers.wargaming.net)."
                : "No Wargaming application ID set — statistics cannot load. Add one in Settings (free at developers.wargaming.net)."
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
        var find = FindText.Trim();
        if (find.Length > 0 && !Contains(r.Name) && !Contains(r.ClanTag) && !Contains(r.ShipName)) return false;
        bool Contains(string? text) => text is not null && text.Contains(find, StringComparison.CurrentCultureIgnoreCase);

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
        FiltersChanged();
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

    /// <summary>Saves the roster on screen as a CSV file: one line per player with the values the tables show.</summary>
    [RelayCommand]
    private void Export()
    {
        if (!HasBattle) return;
        var name = string.Concat(MapName.Where(c => char.IsLetterOrDigit(c) || c == ' ')).Trim().Replace(' ', '-');
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"foretop-roster-{name}-{_arena?.StartedAt ?? DateTime.Now:yyyyMMdd-HHmm}.csv",
            Filter = "CSV file (*.csv)|*.csv",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, RosterCsv(FriendlyRows.Concat(EnemyRows)), new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Views.MessageDialog.Show("The file could not be saved (is it open in another program?): " + FriendlyError.Of(ex), "Foretop",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// One line per player, invariant number format, empty cells for values that are not known. The account columns
    /// are the ones the tables show: with a statistics filter or another mode set, those values.
    /// </summary>
    public static string RosterCsv(IEnumerable<PlayerRowViewModel> rows)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        static string Q(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        string N(double? v, string f = "0.##") => v?.ToString(f, ci) ?? "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("team,player,clan,ship,tier,class,ship_battles,ship_win_rate,ship_avg_damage,ship_pr,battles,win_rate,avg_damage,pr,karma,state");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(",",
                r.IsFriendly ? "friendly" : "enemy", Q(r.Name), Q(r.ClanTag?.Trim('[', ']')), Q(r.ShipNameShown), r.Tier > 0 ? r.Tier.ToString(ci) : "", r.ClassShort,
                N(r.ShipBattles), N(r.ShipWinRate), N(r.ShipAvgDamage, "0"), N(r.ShipPr, "0"),
                N(r.Battles), N(r.WinRate), N(r.AvgDamage, "0"), N(r.Pr, "0"), N(r.Karma), Q(r.StateText)));
        }
        return sb.ToString();
    }

    /// <summary>Today's statistics are shown over a recorded battle (after Refresh); the recorded ones are one click away.</summary>
    public bool IsCurrentOverRecorded => _viewingRecorded is not null;

    public string RefreshTip => IsRecordedPage
        ? "Show this roster with today's statistics. The statistics recorded with the battle stay as they are."
        : "Fetch fresh statistics, ignoring the cache";

    /// <summary>Back from today's statistics to the ones recorded with the battle.</summary>
    [RelayCommand]
    private void ShowRecordedStatistics()
    {
        if (_viewingRecorded is { } record) ShowStored(record);
    }

    // ------------------------------------------------------------------ deleting a recorded battle

    /// <summary>Asks before a recorded battle is deleted (a yes/no question, No by default); tests answer in its place.</summary>
    internal Func<string, bool> ConfirmDelete { get; set; } = text =>
        Views.MessageDialog.Show(text, "Delete this battle?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Raised after the battle on this page was deleted from the history.</summary>
    public event Action? BattleDeleted;

    /// <summary>
    /// Deletes the recorded battle on this page from the history, after asking. Only the roster and the statistics
    /// recorded with it go; your own result of the battle and the replay file stay.
    /// </summary>
    [RelayCommand]
    private void DeleteBattle()
    {
        if ((_stored ?? _viewingRecorded) is not { } record) return;
        if (_running?.BattleKey == record.BattleKey)
        {
            Views.MessageDialog.Show("This battle is still running, so Foretop would record it again. It can be deleted once it has ended.",
                "Foretop", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var what = string.Join(", ", new[] { MapName, BattleTypeText, record.When.LocalDateTime.ToString("g") }.Where(s => !string.IsNullOrEmpty(s)));
        if (!ConfirmDelete(DeleteQuestion(what))) return;
        try
        {
            _host.History.Delete(record.Id);
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Deleting battle {Id} failed", record.Id);
            Views.MessageDialog.Show("The battle could not be deleted: " + FriendlyError.Of(ex), "Foretop", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        CloseBattle();
        HistoryChanged?.Invoke();
        BattleDeleted?.Invoke();
    }

    /// <summary>What is asked before a recorded battle is deleted, here and in the list of Battle History.</summary>
    internal static string DeleteQuestion(string battle) =>
        $"Delete this battle from the history?{Environment.NewLine}{Environment.NewLine}{battle}{Environment.NewLine}{Environment.NewLine}"
        + "Its roster and the statistics recorded with it are removed for good; this cannot be undone. "
        + "Your own result of the battle (where Foretop has one) stays in Your results and Analytics, and the replay file is not touched.";

    /// <summary>The recorded battle on this page was deleted elsewhere (in the list of Battle History): the page is empty.</summary>
    internal bool CloseIfShowing(long recordId)
    {
        if ((_stored ?? _viewingRecorded)?.Id != recordId) return false;
        CloseBattle();
        return true;
    }

    /// <summary>Takes the battle off the page.</summary>
    private void CloseBattle()
    {
        _loadCts?.Cancel();
        (_arena, _stored, _viewingRecorded, _sessionKey, _loaded) = (null, null, null, null, null);
        _retried.Clear();
        SelectedPlayer = null;
        _rowsByName.Clear();
        FriendlyRows.Clear();
        EnemyRows.Clear();
        _loadRunning = false;
        UpdateLoadProgress();
        ShowComparison = false;
        HasBattle = false;
        IsInBattle = false;
        MapName = "";
        UpdateTeamSummaries();
        UpdateNotice();
        OnPropertyChanged(nameof(IsCurrentOverRecorded));
        OnPropertyChanged(nameof(CanReturnToLive));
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
            OnPropertyChanged(nameof(IsCurrentOverRecorded));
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

    /// <summary>Raised when a player of the battle is to be put beside others (Analytics, Player comparison).</summary>
    public event Action<string, Region>? CompareRequested;

    [RelayCommand]
    private void ComparePlayer(PlayerRowViewModel? row)
    {
        if (row is { IsBot: false }) CompareRequested?.Invoke(row.Summary.Name, row.Region);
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
