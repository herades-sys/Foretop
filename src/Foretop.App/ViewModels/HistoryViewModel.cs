using System.Collections.ObjectModel;
using System.Globalization;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>A recorded battle with its two team summaries, prepared off the UI thread.</summary>
public sealed class HistoryRow
{
    public required BattleRecord Record { get; init; }
    public required ArenaInfo Arena { get; init; }
    public required TeamSummary Friendly { get; init; }
    public required TeamSummary Enemy { get; init; }
    public required double? Share { get; init; }
    public required string OwnShip { get; init; }
    public required double? AvgTier { get; init; }
    public required IReadOnlyList<PlayerSummary> Players { get; init; }

    /// <summary>Your ship's class ("BB") and tier ("X"); empty where the ship is not known.</summary>
    public string OwnClass { get; init; } = "";
    public string OwnTier { get; init; } = "";
    /// <summary>Your ship's class, for its colour; null where the ship is not known.</summary>
    public ShipClass? OwnShipClass { get; init; }

    public DateTime When => Record.When.LocalDateTime;
    public string WhenText => When.ToString("g");

    /// <summary>"Today, 20:41", "Yesterday, 18:25", "3 Dec, 21:17"; with the year for a battle of another year.</summary>
    public string WhenShort => ShortDate(When, DateTime.Now, CultureInfo.CurrentCulture);

    internal static string ShortDate(DateTime when, DateTime now, CultureInfo culture)
    {
        var time = when.ToString("t", culture);
        if (when.Date == now.Date) return "Today, " + time;
        if (when.Date == now.Date.AddDays(-1)) return "Yesterday, " + time;
        // The culture's own order of day and month, with the month's short name.
        var dayMonth = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
        return when.ToString(when.Year == now.Year ? dayMonth : dayMonth + " yyyy", culture) + ", " + time;
    }

    /// <summary>The game is in this battle right now (set when the page is filled).</summary>
    public bool IsRunning { get; set; }

    public int FriendlyCount => Arena.Vehicles.Count(v => v.IsFriendly);
    public int EnemyCount => Arena.Vehicles.Count(v => !v.IsFriendly);

    /// <summary>Statistics were recorded with the battle (a battle seen without an application ID, or imported, has none).</summary>
    public bool HasStatistics => Friendly.AvgWinRate is not null || Enemy.AvgWinRate is not null || Share is not null;

    /// <summary>The two shares of the strength estimate as whole per cent ("51", "49"); empty without an estimate.</summary>
    public string FriendlyStrength => Share is double s ? Math.Round(s * 100).ToString("0", CultureInfo.CurrentCulture) : "";
    public string EnemyStrength => Share is double s ? (100 - Math.Round(s * 100)).ToString("0", CultureInfo.CurrentCulture) : "";
    public string Type => BattleTypes.Label(Arena.BattleType, Arena.MatchGroup);
    public string Map => Arena.MapName;
    public string Source => Record.Source == "live" ? "Live" : "Replay";
    public double? FriendlyWr => Friendly.AvgWinRate;
    public double? EnemyWr => Enemy.AvgWinRate;
    public double? FriendlyPr => Friendly.AvgPr;
    public double? EnemyPr => Enemy.AvgPr;
    public string FriendlyWrText => Fmt(Friendly.AvgWinRate, "0.0", "%");
    public string EnemyWrText => Fmt(Enemy.AvgWinRate, "0.0", "%");
    public string FriendlyPrText => Fmt(Friendly.AvgPr, "0", "");
    public string EnemyPrText => Fmt(Enemy.AvgPr, "0", "");
    public string ShareText => Share is double s ? s.ToString("P0", CultureInfo.CurrentCulture) : "—";

    /// <summary>
    /// Your own result for this battle (counted from the API after the battle), joined fresh on every load because it
    /// arrives about 30 s after the battle while the row itself is cached.
    /// </summary>
    public BattleResult? Own { get; set; }

    /// <summary>Your PR in this battle: the wows-numbers formula on this one battle (Foretop's battle rating).</summary>
    public double? YourPr => Own is { Status: ResultStatus.Ok } own && PersonalRating.AppliesTo(own.Mode) ? own.Extras?.Rating : null;

    public string YourPrText => YourPr is double p ? p.ToString("0", CultureInfo.CurrentCulture)
        : Own?.Status == ResultStatus.Pending ? "…" : "—";

    public string YourPrTip => Own switch
    {
        null => "No own result for this battle: Foretop records it only for battles it detects live (not for replays).",
        { Status: ResultStatus.Pending } => "Waiting for Wargaming to count the battle (usually about 30 s after it ends).",
        { Status: ResultStatus.Ok } when YourPr is double p =>
            $"Your PR in this battle: {p:0} ({PersonalRating.BandLabel(PersonalRating.Band(p))}). The wows-numbers formula on this one "
            + "battle's damage, kills and result, with the expected values of that day (calculated by Foretop; one battle varies a lot).",
        { Status: ResultStatus.Ok } own when !PersonalRating.AppliesTo(own.Mode) =>
            "No PR: the rating is for Random battles only (the values it compares with are averages of Random battles).",
        { Status: ResultStatus.Ok } => "No PR: no expected values for this ship.",
        { Status: ResultStatus.Combined or ResultStatus.Merged } =>
            "No PR for this battle alone: Wargaming counted several battles at once (a battle left early), so they cannot be told apart.",
        { Status: ResultStatus.Unavailable, Extras.ResultNote: { } why } => "No PR, as the battle has no result: " + why + ".",
        { Status: ResultStatus.Unavailable } own when ResultModes.HasTotals(own.Mode) =>
            "No PR: the account totals could not be read at the start of this battle, so it has no result.",
        { Status: ResultStatus.Unavailable } => "No PR: the API keeps no totals for this battle type.",
        _ => "No PR: Wargaming never counted this battle.",
    };

    private static string Fmt(double? v, string f, string suffix) => v is double d ? d.ToString(f, CultureInfo.CurrentCulture) + suffix : "—";
}

public sealed record HistoryCompareLine(string Label, string A, string B);

/// <summary>A period the list can be narrowed to. <see cref="Days"/>: null every battle, 0 today, otherwise the last n days.</summary>
public sealed record HistoryPeriod(string Label, int? Days)
{
    public override string ToString() => Label; // what the drop-down shows for the chosen period
}

/// <summary>What an import of replay files did.</summary>
public sealed record ImportResult(int Imported, int AlreadyThere, IReadOnlyList<string> Failed);

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _dirty = true;

    /// <summary>Every recorded battle, newest first; the filters, the sort order and the page pick from these.</summary>
    private List<HistoryRow> _all = [];
    private List<HistoryRow> _listed = [];

    public HistoryViewModel(AppHost host)
    {
        _host = host;
        _selectedPeriod = Periods[0];
        AskReplayFiles = PickReplayFiles;
    }

    /// <summary>Raised with a battle id to show it on the Live Battle page.</summary>
    public event Action<BattleRecord>? OpenRequested;

    /// <summary>Raised after battles were imported or one was deleted here (with its id): the other pages read the history again.</summary>
    public event Action<long?>? HistoryChanged;

    /// <summary>The rows of the page on screen.</summary>
    public ObservableCollection<HistoryRow> Battles { get; } = [];
    public ObservableCollection<HistoryCompareLine> CompareLines { get; } = [];

    // ------------------------------------------------------------------ filters

    public const string AllTypes = "All battle types";

    /// <summary>"All battle types" and the battle types the history has.</summary>
    [ObservableProperty] private IReadOnlyList<string> _typeChoices = [AllTypes];
    [ObservableProperty] private string _selectedType = AllTypes;

    public IReadOnlyList<HistoryPeriod> Periods { get; } =
        [new("All time", null), new("Today", 0), new("Last 7 days", 7), new("Last 30 days", 30), new("Last 90 days", 90)];
    [ObservableProperty] private HistoryPeriod _selectedPeriod;

    /// <summary>The find box: only battles whose map, own ship or battle type contains this text stay.</summary>
    [ObservableProperty] private string _findText = "";
    [ObservableProperty] private bool _withStatisticsOnly;

    /// <summary>Any filter is set (the empty list offers to clear them).</summary>
    public bool HasFilters => FindText.Trim().Length > 0 || SelectedType != AllTypes || SelectedPeriod.Days is not null || WithStatisticsOnly;

    /// <summary>The choices are being replaced after a reload: the selection is put back, and the page in view stays.</summary>
    private bool _restoringType;

    partial void OnSelectedTypeChanged(string value)
    {
        if (value is null) SelectedType = AllTypes; // the list of choices was replaced under the selection
        else if (!_restoringType) Refill(firstPage: true);
    }

    partial void OnSelectedPeriodChanged(HistoryPeriod value)
    {
        if (value is null) SelectedPeriod = Periods[0];
        else Refill(firstPage: true);
    }

    partial void OnFindTextChanged(string value) => Refill(firstPage: true);
    partial void OnWithStatisticsOnlyChanged(bool value) => Refill(firstPage: true);

    [RelayCommand]
    private void ClearFilters()
    {
        (FindText, SelectedType, SelectedPeriod, WithStatisticsOnly) = ("", AllTypes, Periods[0], false);
    }

    internal static bool Matches(HistoryRow r, string find, string type, HistoryPeriod period, bool statisticsOnly, DateTime now)
    {
        if (statisticsOnly && !r.HasStatistics) return false;
        if (type != AllTypes && r.Type != type) return false;
        if (period.Days is { } days && r.When < (days == 0 ? now.Date : now.AddDays(-days))) return false;
        find = find.Trim();
        return find.Length == 0 || Has(r.Map) || Has(r.OwnShip) || Has(r.Type);

        bool Has(string? text) => text is not null && text.Contains(find, StringComparison.CurrentCultureIgnoreCase);
    }

    // ------------------------------------------------------------------ sort order (over every page, not the one on screen)

    /// <summary>The column the list is sorted by, as the table names it ("When", "Map", "FriendlyWr").</summary>
    public string SortKey { get; private set; } = "When";
    public bool SortDescending { get; private set; } = true;

    /// <summary>A click on a column header: that column ascending, the same column again the other way round.</summary>
    public void SortBy(string key)
    {
        if (Sorter(key) is null) return;
        (SortKey, SortDescending) = (key, key == SortKey && !SortDescending);
        Refill(firstPage: true);
    }

    private static Func<HistoryRow, IComparable?>? Sorter(string key) => key switch
    {
        "When" => r => r.When,
        "Type" => r => r.Type,
        "Map" => r => r.Map,
        "OwnShip" => r => r.OwnShip,
        "Teams" => r => r.FriendlyCount + r.EnemyCount,
        "YourPr" => r => r.YourPr,
        "FriendlyWr" => r => r.FriendlyWr,
        "EnemyWr" => r => r.EnemyWr,
        "FriendlyPr" => r => r.FriendlyPr,
        "EnemyPr" => r => r.EnemyPr,
        "Share" => r => r.Share,
        "Source" => r => r.Source,
        _ => null,
    };

    /// <summary>The rows in the sort order; battles without a value in the sorted column come last either way.</summary>
    internal static List<HistoryRow> Sorted(IEnumerable<HistoryRow> rows, string key, bool descending)
    {
        var by = Sorter(key) ?? Sorter("When")!;
        var keyed = rows.Select(r => (Row: r, Key: by(r))).ToList();
        var with = keyed.Where(x => x.Key is not null);
        var ordered = descending
            ? with.OrderByDescending(x => x.Key, Comparer<IComparable?>.Create(Compare)).ThenByDescending(x => x.Row.When)
            : with.OrderBy(x => x.Key, Comparer<IComparable?>.Create(Compare)).ThenByDescending(x => x.Row.When);
        return ordered.Concat(keyed.Where(x => x.Key is null).OrderByDescending(x => x.Row.When)).Select(x => x.Row).ToList();

        static int Compare(IComparable? a, IComparable? b) =>
            a is string s && b is string t ? string.Compare(s, t, StringComparison.CurrentCultureIgnoreCase) : a!.CompareTo(b);
    }

    // ------------------------------------------------------------------ pages

    /// <summary>How many rows the table has room for; set by the view, so a page is as long as the window is high.</summary>
    [ObservableProperty] private int _pageSize = 18;

    /// <summary>The page on screen, from 0.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand), nameof(PreviousPageCommand))]
    private int _pageIndex;

    public int PageCount => Math.Max(1, (_listed.Count + Math.Max(1, PageSize) - 1) / Math.Max(1, PageSize));

    /// <summary>"1–18 of 96".</summary>
    [ObservableProperty] private string _rangeText = "";
    /// <summary>"96 of 412 battles" while a filter is set; empty without one.</summary>
    [ObservableProperty] private string _countText = "";

    partial void OnPageSizeChanged(int oldValue, int newValue)
    {
        // The battle at the top of the page stays on the page when the window is resized.
        var index = PageIndex * Math.Max(1, oldValue) / Math.Max(1, newValue);
        if (index != PageIndex) PageIndex = index; // shows the page
        else ShowPage();
    }

    partial void OnPageIndexChanged(int value) => ShowPage();

    private bool CanGoNext() => PageIndex < PageCount - 1;
    private bool CanGoPrevious() => PageIndex > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextPage() => PageIndex++;

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousPage() => PageIndex--;

    /// <summary>The game is in this battle right now (its key); its row carries the "Live" mark.</summary>
    public string? RunningKey { get; private set; }

    public void SetRunning(string? battleKey)
    {
        if (RunningKey == battleKey) return;
        RunningKey = battleKey;
        ShowPage();
    }

    /// <summary>Filters and sorts the whole history again and shows a page of it.</summary>
    private void Refill(bool firstPage)
    {
        var now = DateTime.Now;
        _listed = Sorted(_all.Where(r => Matches(r, FindText, SelectedType, SelectedPeriod, WithStatisticsOnly, now)), SortKey, SortDescending);
        OnPropertyChanged(nameof(HasFilters));
        var index = firstPage ? 0 : Math.Clamp(PageIndex, 0, PageCount - 1);
        if (index != PageIndex) PageIndex = index; // shows the page
        else ShowPage();
    }

    private void ShowPage()
    {
        var size = Math.Max(1, PageSize);
        if (PageIndex > PageCount - 1)
        {
            PageIndex = PageCount - 1; // comes back here
            return;
        }
        var page = _listed.Skip(PageIndex * size).Take(size).ToList();
        if (!page.SequenceEqual(Battles) || page.Any(r => r.IsRunning != (r.Record.BattleKey == RunningKey)))
        {
            Battles.Clear();
            foreach (var r in page)
            {
                r.IsRunning = RunningKey is not null && r.Record.BattleKey == RunningKey;
                Battles.Add(r);
            }
        }
        OnPropertyChanged(nameof(PageCount));
        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
        var c = CultureInfo.CurrentCulture;
        RangeText = _listed.Count == 0 ? "" : $"{(PageIndex * size + 1).ToString("N0", c)}–{(PageIndex * size + page.Count).ToString("N0", c)} of {_listed.Count.ToString("N0", c)}";
        CountText = HasFilters ? $"{_listed.Count.ToString("N0", c)} of {_all.Count.ToString("N0", c)} battles" : "";
        if (!IsLoading && !LoadFailed)
            EmptyText = _all.Count == 0 ? "No battles recorded yet." : _listed.Count == 0 ? "No battle matches the filters." : null;
        OnPropertyChanged(nameof(ShowClearFilters));
        OnPropertyChanged(nameof(HasRows));
    }

    /// <summary>The filters leave battles to list.</summary>
    public bool HasRows => _listed.Count > 0;

    /// <summary>The list is empty because of the filters: the empty table offers to clear them.</summary>
    public bool ShowClearFilters => _all.Count > 0 && _listed.Count == 0 && HasFilters && !IsLoading;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summary = "";
    /// <summary>The summary line is an error message (shown in red).</summary>
    [ObservableProperty] private bool _loadFailed;
    /// <summary>What the empty table says in its place (loading, nothing recorded, not loaded); null with rows in it.</summary>
    [ObservableProperty] private string? _emptyText;
    [ObservableProperty] private string _compareHint = "Select two battles (Ctrl+click) to compare them.";
    [ObservableProperty] private HistoryRow? _selected;

    public void MarkDirty() => _dirty = true;

    /// <summary>Reloads when something was recorded since the last visit.</summary>
    public async Task EnsureLoadedAsync()
    {
        if (!_dirty || IsLoading) return;
        _dirty = false;
        IsLoading = true;
        LoadFailed = false;
        if (Battles.Count == 0) EmptyText = "Loading recorded battles…";
        try
        {
            var rows = await Task.Run(() => LoadRows(_host));
            _all = rows;
            var types = rows.Select(r => r.Type).Distinct().OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
            string[] choices = [AllTypes, .. types];
            if (!choices.SequenceEqual(TypeChoices))
            {
                var chosen = SelectedType;
                _restoringType = true; // the drop-down drops its selection with its list; the page in view stays
                try
                {
                    TypeChoices = choices;
                    SelectedType = types.Contains(chosen) ? chosen : AllTypes;
                }
                finally
                {
                    _restoringType = false;
                }
            }
            IsLoading = false; // the page says what an empty list means
            Refill(firstPage: false);
            Summary = rows.Count == 0
                ? "No battles recorded yet. Battles are saved automatically when detected, and when you open a replay."
                : $"{rows.Count:N0} battle{(rows.Count == 1 ? "" : "s")} · {rows.Count(r => r.HasStatistics):N0} with statistics · "
                  + $"{rows.Count(r => r.Record.Source == "live"):N0} live, {rows.Count(r => r.Record.Source != "live"):N0} from replays";
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Loading battle history failed");
            _dirty = true; // the next visit, or Reload, tries again
            LoadFailed = true;
            EmptyText = Battles.Count == 0 ? "The history could not be loaded." : null;
            Summary = "Could not load the history: " + Services.FriendlyError.Of(ex) + " Details are in the log (Settings → About → Open log folder).";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static readonly object CacheGate = new();

    /// <summary>Forget parsed rows (e.g. after the ship catalogue changed, so ship names are filled in again).</summary>
    internal static void ClearRowCache()
    {
        lock (CacheGate) RowCache.Clear();
    }

    private static readonly Dictionary<long, (long Version, HistoryRow? Row)> RowCache = [];

    /// <summary>
    /// All recorded battles as rows, newest first. Only battles that are new or changed since the last call are
    /// read and parsed again, so revisiting History or Statistics stays fast as the history grows.
    /// </summary>
    internal static List<HistoryRow> LoadRows(AppHost host)
    {
        lock (CacheGate)
        {
            var index = host.History.Index();
            foreach (var gone in RowCache.Keys.Where(k => !index.ContainsKey(k)).ToList()) RowCache.Remove(gone);
            var stale = index.Where(kv => !RowCache.TryGetValue(kv.Key, out var c) || c.Version != kv.Value).Select(kv => kv.Key).ToList();
            foreach (var chunk in stale.Chunk(200))
                foreach (var rec in host.History.Get(chunk))
                    RowCache[rec.Id] = (index[rec.Id], BuildRow(host, rec));
            var rows = RowCache.Values.Select(v => v.Row).OfType<HistoryRow>().OrderByDescending(r => r.Record.When).ToList();
            var own = host.Results.Store.AllByKey();
            foreach (var r in rows) r.Own = own.GetValueOrDefault(r.Record.BattleKey);
            return rows;
        }
    }

    private static HistoryRow? BuildRow(AppHost host, BattleRecord rec)
    {
        {
            if (!ArenaInfoParser.TryParse(rec.ArenaJson, out var arena, out _)) return null;
            var players = BattleSummaryCodec.Deserialize(rec.SummaryJson);
            var f = TeamSummary.From(players.Where(p => p.IsFriendly).ToList());
            var e = TeamSummary.From(players.Where(p => !p.IsFriendly).ToList());
            var tiers = arena!.Vehicles.Select(v => host.Ships.Get(v.ShipId)?.Tier ?? 0).Where(t => t > 0).ToList();
            return new HistoryRow
            {
                Record = rec,
                Arena = arena,
                Friendly = f,
                Enemy = e,
                Share = TeamComparison.FriendlyShare(f, e),
                OwnShip = arena.Self is { } self ? host.Ships.Get(self.ShipId)?.Name ?? "?" : "—",
                OwnClass = (arena.Self is { } s1 ? host.Ships.Get(s1.ShipId)?.ClassShort : null) ?? "",
                OwnTier = (arena.Self is { } s2 ? host.Ships.Get(s2.ShipId)?.TierRoman : null) ?? "",
                OwnShipClass = arena.Self is { } s3 ? host.Ships.Get(s3.ShipId)?.Class : null,
                AvgTier = tiers.Count > 0 ? tiers.Average() : null,
                Players = players,
            };
        }
    }

    /// <summary>Two battles are being compared: the panel with the comparison is open.</summary>
    [ObservableProperty] private bool _showCompare;

    /// <summary>The battle chosen with "Compare with another battle"; the second one may be on another page.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompareWithText))]
    private HistoryRow? _compareWith;

    /// <summary>"Compare with Shards, Today, 20:41": the menu entry on the other rows; null while no battle is marked.</summary>
    public string? CompareWithText => CompareWith is { } r ? $"Compare with {r.Map}, {r.WhenShort}" : null;

    [RelayCommand]
    private void MarkForCompare(HistoryRow? row) => CompareWith = row ?? Selected;

    /// <summary>The comparison on screen was asked for from the menu: it stays while single battles are selected.</summary>
    private bool _comparePinned;

    [RelayCommand]
    private void CompareTo(HistoryRow? row)
    {
        row ??= Selected;
        if (row is null || CompareWith is not { } marked || ReferenceEquals(row, marked)) return;
        SetSelection([marked, row]);
        _comparePinned = true;
        CompareWith = null;
    }

    [RelayCommand]
    private void CloseCompare()
    {
        _comparePinned = false;
        CompareLines.Clear();
        ShowCompare = false;
        CompareHint = "Select two battles (Ctrl+click) to compare them.";
    }

    /// <summary>Called by the view with the grid's current selection.</summary>
    public void SetSelection(IReadOnlyList<HistoryRow> rows)
    {
        if (rows.Count < 2 && _comparePinned) return;
        _comparePinned = false;
        CompareLines.Clear();
        ShowCompare = rows.Count == 2;
        if (rows.Count != 2)
        {
            CompareHint = rows.Count < 2 ? "Select two battles (Ctrl+click) to compare them." : "Select exactly two battles to compare.";
            return;
        }
        var (a, b) = (rows[0].When <= rows[1].When ? rows[0] : rows[1], rows[0].When <= rows[1].When ? rows[1] : rows[0]);
        CompareHint = $"{a.WhenText}  vs  {b.WhenText}";
        void L(string label, string x, string y) => CompareLines.Add(new HistoryCompareLine(label, x, y));
        L("Battle", $"{a.Type} · {a.Map}", $"{b.Type} · {b.Map}");
        L("Your ship", a.OwnShip, b.OwnShip);
        L("Average tier", a.AvgTier?.ToString("0.0") ?? "—", b.AvgTier?.ToString("0.0") ?? "—");
        L("Friendly avg win rate", a.FriendlyWrText, b.FriendlyWrText);
        L("Enemy avg win rate", a.EnemyWrText, b.EnemyWrText);
        L("Friendly avg PR", a.FriendlyPrText, b.FriendlyPrText);
        L("Enemy avg PR", a.EnemyPrText, b.EnemyPrText);
        L("Friendly avg damage", a.Friendly.AvgDamage?.ToString("N0") ?? "—", b.Friendly.AvgDamage?.ToString("N0") ?? "—");
        L("Enemy avg damage", a.Enemy.AvgDamage?.ToString("N0") ?? "—", b.Enemy.AvgDamage?.ToString("N0") ?? "—");
        L("Strength (friendly share)", a.ShareText, b.ShareText);
        L("Your PR in the battle", a.YourPrText, b.YourPrText);
        L("Hidden profiles", $"{a.Friendly.Hidden} / {a.Enemy.Hidden}", $"{b.Friendly.Hidden} / {b.Enemy.Hidden}");
        var common = a.Players.Where(p => !p.IsBot && p.Relation != 0)
            .Select(p => p.Name).Intersect(b.Players.Where(p => !p.IsBot).Select(p => p.Name), StringComparer.OrdinalIgnoreCase)
            .Select(Services.Anonymizer.Name).ToList(); // the names as the pages show them (--anonymize)
        L("Players in both battles", common.Count == 0 ? "none" : string.Join(", ", common.Take(6)) + (common.Count > 6 ? $" +{common.Count - 6}" : ""), "");
    }

    [RelayCommand]
    private void Open(HistoryRow? row)
    {
        row ??= Selected;
        if (row is not null) OpenRequested?.Invoke(row.Record);
    }

    [RelayCommand]
    private async Task Reload()
    {
        _dirty = true;
        await EnsureLoadedAsync();
    }

    // ------------------------------------------------------------------ delete

    /// <summary>Asks before a battle is deleted (yes/no, No by default); tests answer in its place.</summary>
    internal Func<string, bool> ConfirmDelete { get; set; } = text =>
        Views.MessageDialog.Show(text, "Delete this battle?", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;

    /// <summary>Tells something (a result, a refusal); tests read it in place of the window.</summary>
    internal Action<string> Tell { get; set; } = text =>
        Views.MessageDialog.Show(text, "Foretop", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

    /// <summary>
    /// Deletes a recorded battle from the history, after asking. Only the roster and the statistics recorded with it
    /// go; your own result of the battle and the replay file stay.
    /// </summary>
    [RelayCommand]
    private async Task Delete(HistoryRow? row)
    {
        row ??= Selected;
        if (row is null) return;
        if (RunningKey is not null && row.Record.BattleKey == RunningKey)
        {
            Tell("This battle is still running, so Foretop would record it again. It can be deleted once it has ended.");
            return;
        }
        if (!ConfirmDelete(LiveBattleViewModel.DeleteQuestion(string.Join(", ", new[] { row.Map, row.Type, row.WhenText }.Where(s => !string.IsNullOrEmpty(s))))))
            return;
        try
        {
            _host.History.Delete(row.Record.Id);
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Deleting battle {Id} failed", row.Record.Id);
            Tell("The battle could not be deleted: " + Services.FriendlyError.Of(ex));
            return;
        }
        if (ReferenceEquals(CompareWith, row)) CompareWith = null;
        CloseCompare(); // it may have shown the battle that is gone
        HistoryChanged?.Invoke(row.Record.Id);
        await Reload();
    }

    // ------------------------------------------------------------------ export

    /// <summary>Asks where to save a file (the suggested name comes in); null: cancelled. Tests answer in its place.</summary>
    internal Func<string, string?> AskSavePath { get; set; } = name =>
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = "CSV file (*.csv)|*.csv" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    };

    /// <summary>Saves the battles the filters list (every page of them) as a CSV file, one line per battle.</summary>
    [RelayCommand]
    private void ExportAll()
    {
        if (_listed.Count == 0)
        {
            Tell(_all.Count == 0 ? "There are no battles to export yet." : "No battle matches the filters, so there is nothing to export.");
            return;
        }
        Save($"foretop-battles-{DateTime.Now:yyyyMMdd}.csv", BattlesCsv(_listed));
    }

    /// <summary>Saves one battle's roster as a CSV file: one line per player with the statistics recorded with the battle.</summary>
    [RelayCommand]
    private void ExportBattle(HistoryRow? row)
    {
        row ??= Selected;
        if (row is null) return;
        var name = string.Concat(row.Map.Where(c => char.IsLetterOrDigit(c) || c == ' ')).Trim().Replace(' ', '-');
        var recorded = row.Players.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // Everybody in the roster, also where no statistics were recorded for them.
        var players = row.Arena.Vehicles.Select(v => new PlayerRowViewModel(
            recorded.GetValueOrDefault(v.Name) ?? new PlayerSummary { Name = v.Name, Relation = v.Relation, ShipId = v.ShipId, IsBot = v.IsBot },
            _host.Ships.Get(v.ShipId), row.Record.Region, _host.ShipData.FindById(v.ShipId)));
        Save($"foretop-roster-{name}-{row.When:yyyyMMdd-HHmm}.csv",
            LiveBattleViewModel.RosterCsv(players.OrderBy(p => p.IsFriendly ? 0 : 1)));
    }

    private void Save(string suggestedName, string text)
    {
        if (AskSavePath(suggestedName) is not { } path) return;
        try
        {
            System.IO.File.WriteAllText(path, text, new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Tell("The file could not be saved (is it open in another program?): " + Services.FriendlyError.Of(ex));
        }
    }

    /// <summary>One line per battle, invariant number format, empty cells for values that are not known.</summary>
    public static string BattlesCsv(IEnumerable<HistoryRow> rows)
    {
        var ci = CultureInfo.InvariantCulture;
        static string Q(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        string N(double? v, string f = "0.##") => v?.ToString(f, ci) ?? "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("date,time,battle_type,game_mode,map,server,source,your_ship,ship_tier,ship_class,players_friendly,players_enemy,"
            + "friendly_avg_win_rate,enemy_avg_win_rate,friendly_avg_pr,enemy_avg_pr,friendly_strength_percent,"
            + "your_result,your_damage,your_xp,your_frags,your_pr");
        foreach (var r in rows)
        {
            var own = r.Own is { Status: ResultStatus.Ok, Result: { Battles: 1 } t } ? t : null;
            sb.AppendLine(string.Join(",",
                r.When.ToString("yyyy-MM-dd", ci), r.When.ToString("HH:mm", ci), Q(r.Type), Q(BattleTypes.ScenarioLabel(r.Arena.ScenarioName)), Q(r.Map),
                r.Record.Region.ToString().ToUpperInvariant(), r.Source.ToLowerInvariant(), Q(r.OwnShip), Q(r.OwnTier), r.OwnClass,
                r.FriendlyCount.ToString(ci), r.EnemyCount.ToString(ci),
                N(r.FriendlyWr), N(r.EnemyWr), N(r.FriendlyPr, "0"), N(r.EnemyPr, "0"), N(r.Share * 100, "0"),
                own is null ? "" : own.Wins == 1 ? "victory" : own.Losses == 1 ? "defeat" : "draw",
                own is null ? "" : own.Damage.ToString(ci), own is null ? "" : own.Xp.ToString(ci), own is null ? "" : own.Frags.ToString(ci),
                N(r.YourPr, "0")));
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ import

    /// <summary>Asks for replay files to import; null: cancelled. Tests answer in its place.</summary>
    internal Func<IReadOnlyList<string>?> AskReplayFiles { get; set; }

    private IReadOnlyList<string>? PickReplayFiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import replays", Filter = "Replays (*.wowsreplay)|*.wowsreplay", Multiselect = true,
        };
        var root = _host.Settings.Current.GameRoot ?? GameLocator.FindGameRoot();
        if (root is not null && System.IO.Directory.Exists(System.IO.Path.Combine(root, "replays")))
            dlg.InitialDirectory = System.IO.Path.Combine(root, "replays");
        return dlg.ShowDialog() == true ? dlg.FileNames : null;
    }

    /// <summary>"Importing 12 of 40…" while replay files are read; null otherwise.</summary>
    [ObservableProperty] private string? _importText;

    /// <summary>
    /// Adds the battles of replay files to the history: the roster of each, without statistics (looking up every player
    /// of many battles at once is not what an import is for; a battle opened later shows today's statistics with
    /// Refresh). A battle that is in the history already is left as it is.
    /// </summary>
    [RelayCommand]
    private async Task ImportReplays()
    {
        if (ImportText is not null) return;
        if (AskReplayFiles() is not { Count: > 0 } files) return;
        ImportResult result;
        try
        {
            ImportText = $"Importing {files.Count:N0} replay{(files.Count == 1 ? "" : "s")}…";
            var progress = new Progress<int>(n => ImportText = $"Importing {n:N0} of {files.Count:N0}…");
            result = await Task.Run(() => Import(_host, files, _host.Region, progress));
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Importing replays failed");
            Tell("The replays could not be imported: " + Services.FriendlyError.Of(ex));
            return;
        }
        finally
        {
            ImportText = null;
        }
        if (result.Imported > 0)
        {
            HistoryChanged?.Invoke(null);
            await Reload();
        }
        Tell(ImportSummary(result));
    }

    /// <summary>Reads each replay's roster and records the battles that are not in the history yet.</summary>
    internal static ImportResult Import(AppHost host, IReadOnlyList<string> files, Core.Api.Region region, IProgress<int>? progress = null)
    {
        int imported = 0, there = 0, done = 0;
        var failed = new List<string>();
        foreach (var file in files)
        {
            progress?.Report(++done);
            var name = System.IO.Path.GetFileName(file);
            try
            {
                var json = ReplayHeaderReader.ReadArenaJson(file);
                if (!ArenaInfoParser.TryParse(json, out var info, out var error))
                {
                    failed.Add($"{name}: no usable roster ({error})");
                    continue;
                }
                if (host.History.GetByKey(info!.BattleKey) is not null)
                {
                    there++;
                    continue;
                }
                host.History.Upsert(info.BattleKey, region, info.StartedAt, info.MatchGroup, info.MapName, info.PlayerName, info.RawJson, null, "file");
                imported++;
            }
            catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
            {
                failed.Add($"{name}: {Services.FriendlyError.Of(ex)}");
            }
        }
        return new ImportResult(imported, there, failed);
    }

    internal static string ImportSummary(ImportResult r)
    {
        static string Battles(int n) => n == 1 ? "1 battle" : $"{n:N0} battles";
        var lines = new List<string>
        {
            r.Imported == 0 ? "No battle was imported." : $"{Battles(r.Imported)} imported, with the roster and without statistics. "
                + "Open a battle and press Refresh to see its players with today's statistics.",
        };
        if (r.AlreadyThere > 0) lines.Add($"{Battles(r.AlreadyThere)} {(r.AlreadyThere == 1 ? "was" : "were")} in the history already and {(r.AlreadyThere == 1 ? "was" : "were")} left as {(r.AlreadyThere == 1 ? "it is" : "they are")}.");
        if (r.Failed.Count > 0)
        {
            lines.Add($"{r.Failed.Count:N0} file{(r.Failed.Count == 1 ? "" : "s")} could not be read:");
            lines.AddRange(r.Failed.Take(8).Select(f => "  " + f));
            if (r.Failed.Count > 8) lines.Add($"  and {r.Failed.Count - 8:N0} more");
        }
        if (r.Imported > 0)
            lines.Add($"Battles older than {PrivacyCleanup.RetentionDays} days keep only your own ship: Foretop removes other players from them (privacy).");
        return string.Join(Environment.NewLine + Environment.NewLine, lines.Take(1))
            + string.Concat(lines.Skip(1).Select(l => (l.StartsWith("  ") ? Environment.NewLine : Environment.NewLine + Environment.NewLine) + l));
    }
}
