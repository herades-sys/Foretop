using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Charts;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>The tabs of an open profile.</summary>
public enum ProfileTab
{
    Overview,
    Ships,
    BestShips,
    Battles,
}

/// <summary>The time the day charts of a profile cover.</summary>
public enum HistoryRange
{
    Last28Days,
    Stored,
}

/// <summary>A figure in the strip at the top of a profile. <see cref="StepOut"/>: when it leaves a narrow window (0: never).</summary>
public sealed record ProfileTile(string Label, string Value, string? Sub, Brush? Accent, int StepOut, string Tip);

/// <summary>A class or a tier in a player's battles: its share as a bar (against the largest), battles and win rate.</summary>
public sealed record ShareRow(string Label, int Battles, double BarScale, string BattlesText, string WinRateText, double? WinRateRated, Brush Bar, string Tip);

/// <summary>"7 days" in a line: battles, win rate and damage between two looks at the player.</summary>
public sealed record RecentLine(string Label, string Text, string? WinRateText, double? WinRateRated, string Tip, int StepOut);

/// <summary>A choice of the fewest battles a ship needs to be listed; 0: every ship.</summary>
public sealed record ShipMinOption(int Value)
{
    public override string ToString() => Value == 0 ? "All ships" : $"{Value}+ battles";
}

/// <summary>
/// A day on which Foretop saw the player: the account's totals at the last look of that day, and what was played
/// since the day seen before (null for the first day, and where the totals went down, as after a reset).
/// </summary>
public sealed record SeenDay(DateTime Day, StatTotals Totals, StatTotals? Since, DateTime? Before);

public static class ProfileHistory
{
    /// <summary>
    /// The stored snapshots as days, oldest first. Wargaming publishes no history: a day exists only where Foretop
    /// looked (a battle with the player, or the profile opened), so "since" may cover more than one day.
    /// </summary>
    public static IReadOnlyList<SeenDay> Days(IEnumerable<PlayerSnapshot> snapshots)
    {
        var last = snapshots.Where(s => s.Totals.Battles > 0)
            .GroupBy(s => s.TakenAt.LocalDateTime.Date)
            .OrderBy(g => g.Key)
            .Select(g => (Day: g.Key, g.MaxBy(s => s.TakenAt)!.Totals))
            .ToList();
        var days = new List<SeenDay>(last.Count);
        for (var i = 0; i < last.Count; i++)
        {
            StatTotals? since = null;
            if (i > 0)
            {
                var played = last[i].Totals.Minus(last[i - 1].Totals);
                if (played.Battles > 0 && played.Wins >= 0 && played.Wins <= played.Battles && played.Damage >= 0) since = played;
            }
            days.Add(new SeenDay(last[i].Day, last[i].Totals, since, i > 0 ? last[i - 1].Day : null));
        }
        return days;
    }

    /// <summary>A day as a place on a chart's axis: one unit a day.</summary>
    public static double Axis(DateTime day) => (day.Date - new DateTime(2000, 1, 1)).TotalDays;
}

public sealed partial class ProfileViewModel
{
    // ------------------------------------------------------------------ tabs

    /// <summary>The tab on screen. It stays when another player is opened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOverview), nameof(ShowShips), nameof(ShowBestShips), nameof(ShowBattles))]
    private ProfileTab _tab;

    public bool ShowOverview => Tab == ProfileTab.Overview;
    public bool ShowShips => Tab == ProfileTab.Ships;
    public bool ShowBestShips => Tab == ProfileTab.BestShips;
    public bool ShowBattles => Tab == ProfileTab.Battles;

    // ------------------------------------------------------------------ the strip of figures

    [ObservableProperty] private IReadOnlyList<ProfileTile> _tiles = [];

    /// <summary>What Foretop saw of the player in the last 7 and 28 days.</summary>
    [ObservableProperty] private IReadOnlyList<RecentLine> _recentLines = [];

    private const string Official = "Official figure from the Wargaming API.";
    private const string Derived = "Worked out from official totals of the Wargaming API.";

    private void BuildTiles(PlayerSummary p)
    {
        var c = CultureInfo.CurrentCulture;
        var tiles = new List<ProfileTile>();
        if (p.Overall is { } o)
        {
            var rated = o.Battles >= RatingScale.MinBattles;
            tiles.Add(new("VICTORIES", o.Wins.ToString("N0", c), $"of {o.Battles.ToString("N0", c)} battles", null, 0,
                $"Random battles: {o.Battles.ToString("N0", c)} battles, {o.Wins.ToString("N0", c)} won. " + Official));
            tiles.Add(new("DEFEATS", o.Losses.ToString("N0", c),
                o.Battles > 0 ? $"{Pct(100.0 * o.Losses / o.Battles)}" + (o.Draws > 0 ? $" · {o.Draws.ToString("N0", c)} draws" : "") : null, null, 5,
                $"{o.Losses.ToString("N0", c)} lost, {o.Draws.ToString("N0", c)} drawn. " + Official));
            tiles.Add(new("WIN RATE", Pct(o.WinRate), "Random battles", RatingBrushConverter.For(rated ? o.WinRate : null, "wr"), 0,
                o.WinRate is double w ? $"{w.ToString("0.00", c)}% exactly. " + Derived : Derived));
            tiles.Add(new("AVG DAMAGE", o.AvgDamage?.ToString("N0", c) ?? "—",
                p.DamageRatio is double r ? $"{r.ToString("P0", c)} of expected" : "per battle", RatingBrushConverter.For(p.DamageRatio, "ratio"), 2,
                "Damage per battle; against the damage expected of the ships played (expected values: wows-numbers.com). " + Derived));
            tiles.Add(new("AVG EXPERIENCE", o.AvgXp?.ToString("N0", c) ?? "—", "per battle", null, 6, "Base experience per battle. " + Derived));
            tiles.Add(new("AVG FRAGS", o.AvgFrags?.ToString("0.00", c) ?? "—", "ships destroyed per battle", null, 4, Derived));
            tiles.Add(new("SURVIVAL", Pct(o.SurvivalRate), $"{o.Survived.ToString("N0", c)} battles survived", null, 7, Derived));
            tiles.Add(new("PLANES", o.AvgPlanes?.ToString("0.00", c) ?? "—", "destroyed per battle", null, 9, Derived));
            if (p.Ranked is { Battles: > 0 } ranked)
                tiles.Add(new("RANKED", ranked.Battles.ToString("N0", c), $"{Pct(ranked.WinRate)} · {ranked.AvgDamage?.ToString("N0", c) ?? "—"} dmg", null, 8,
                    "Ranked battles: battles, win rate and average damage. Official totals; the rates are worked out from them."));
            tiles.Add(new("PERSONAL RATING", p.Pr?.ToString("N0", c) ?? "—",
                rated && RatingScale.Step(p.Pr, RatingMetric.PersonalRating) is { } step ? RatingScale.Label(step) : null,
                RatingBrushConverter.For(rated ? p.Pr : null, "pr"), 0,
                "Personal Rating over the ships played, by the formula and expected values of wows-numbers.com (third party)."));
        }
        Tiles = tiles;

        var lines = new List<RecentLine>();
        void Recent(string label, RecentStats? recent, int stepOut)
        {
            if (recent is null)
            {
                lines.Add(new(label, "not seen long enough", null, null,
                    "Foretop has not seen this player long enough ago. Wargaming has no recent-statistics API, so this builds up over time.", stepOut));
                return;
            }
            var t = recent.Totals;
            var since = $"Since {recent.Since.LocalDateTime.ToString("d", c)} ({recent.Days} days), from Foretop's own snapshots of the account.";
            lines.Add(t.Battles > 0
                ? new(label, $"{t.Battles.ToString("N0", c)} battles · {t.AvgDamage?.ToString("N0", c) ?? "—"} dmg", Pct(t.WinRate), t.Battles >= 5 ? t.WinRate : null, since, stepOut)
                : new(label, "no battles", null, null, since, stepOut));
        }
        if (p.Overall is not null)
        {
            Recent("7 days", p.Recent7, 1);
            Recent("28 days", p.Recent28, 0);
        }
        RecentLines = lines;
    }

    // ------------------------------------------------------------------ the day charts

    /// <summary>The time the day charts cover: the last 28 days, or everything Foretop has stored.</summary>
    [ObservableProperty] private HistoryRange _range;

    partial void OnRangeChanged(HistoryRange value) => BuildCharts();

    [RelayCommand]
    private void SetRange(HistoryRange range) => Range = range;

    private IReadOnlyList<SeenDay> _days = [];

    [ObservableProperty] private IReadOnlyList<ChartSeries> _winRateSeries = [];
    [ObservableProperty] private IReadOnlyList<ChartSeries> _damageSeries = [];
    [ObservableProperty] private IReadOnlyList<ChartColumn> _recentColumns = [];
    [ObservableProperty] private IReadOnlyList<ChartColumn> _battleColumns = [];
    [ObservableProperty] private double _axisFrom = double.NaN;
    [ObservableProperty] private double _axisTo = double.NaN;
    [ObservableProperty] private string? _axisFromLabel;
    [ObservableProperty] private string? _axisToLabel;
    [ObservableProperty] private double? _overallWinRate;
    [ObservableProperty] private string? _overallWinRateLabel;

    /// <summary>"seen on 14 days since 6 Nov 2026": where the day charts come from.</summary>
    [ObservableProperty] private string _historyNote = "";

    /// <summary>What a day chart says while it has too little to draw.</summary>
    [ObservableProperty] private string _historyEmpty = "";

    private void BuildHistory(PlayerSummary p, Region region)
    {
        try
        {
            _days = p.AccountId is long id ? ProfileHistory.Days(_host.Snapshots.GetAll(region, id)) : [];
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _host.Log.LogWarning(ex, "The stored history of {Name} could not be read", p.Name);
            _days = [];
        }
        BuildCharts();
    }

    private void BuildCharts()
    {
        var c = CultureInfo.CurrentCulture;
        var today = DateTime.Today;
        var from = Range == HistoryRange.Last28Days ? today.AddDays(-27) : _days.Count > 0 ? _days[0].Day : today;
        var shown = _days.Where(d => d.Day >= from).ToList();
        string Label(DateTime day) => day.ToString("d MMM", c);

        var accent = RatingBrushConverter.Res("Accent");
        WinRateSeries = shown.Count < 2 ? [] :
        [
            new ChartSeries("Win rate", accent, shown.Select(d => new ChartPoint(ProfileHistory.Axis(d.Day), d.Totals.WinRate ?? 0, Label(d.Day),
                $"{Label(d.Day)}: {(d.Totals.WinRate ?? 0).ToString("0.00", c)}% after {d.Totals.Battles.ToString("N0", c)} battles")).ToList()),
        ];
        var damage = shown.Where(d => d.Totals.AvgDamage is not null).ToList();
        DamageSeries = damage.Count < 2 ? [] :
        [
            new ChartSeries("Average damage", RatingBrushConverter.Res("RateGreen"), damage.Select(d => new ChartPoint(ProfileHistory.Axis(d.Day),
                d.Totals.AvgDamage!.Value, Label(d.Day), $"{Label(d.Day)}: {d.Totals.AvgDamage.Value.ToString("N0", c)} after {d.Totals.Battles.ToString("N0", c)} battles")).ToList()),
        ];

        var played = shown.Where(d => d.Since is not null).ToList();
        string Tip(SeenDay d) =>
            $"{Label(d.Day)}: {d.Since!.Battles.ToString("N0", c)} battle{(d.Since.Battles == 1 ? "" : "s")} since {Label(d.Before!.Value)}"
            + $" · {Pct(d.Since.WinRate)} · {d.Since.AvgDamage?.ToString("N0", c) ?? "—"} avg damage";
        RecentColumns = played.Select(d => new ChartColumn(ProfileHistory.Axis(d.Day), d.Since!.WinRate ?? 0,
            d.Since.Battles >= 5 ? RatingBrushConverter.For(d.Since.WinRate, "wr") : RatingBrushConverter.Res("TextFaint"), Tip(d))).ToList();
        BattleColumns = played.Select(d => new ChartColumn(ProfileHistory.Axis(d.Day), d.Since!.Battles, accent, Tip(d))).ToList();

        (AxisFrom, AxisTo) = (ProfileHistory.Axis(from), ProfileHistory.Axis(today));
        (AxisFromLabel, AxisToLabel) = (Label(from), Label(today));
        OverallWinRate = Player?.Overall?.WinRate;
        OverallWinRateLabel = OverallWinRate is double w ? $"overall {w.ToString("0.0", c)}%" : null;

        HistoryNote = _days.Count == 0 ? "not seen by Foretop before"
            : $"seen on {_days.Count.ToString("N0", c)} day{(_days.Count == 1 ? "" : "s")} since {_days[0].Day.ToString("d MMM yyyy", c)}";
        HistoryEmpty = Player is { Hidden: false, Overall.Battles: 0 } ? "No Random battles to chart."
            : _days.Count >= 2 && Range == HistoryRange.Last28Days
            ? "Seen on fewer than two days in the last 28. Stored history shows what there is."
            : "Wargaming publishes no history. This fills in as Foretop sees the player again: in a battle, or when you open the profile.";
    }

    // ------------------------------------------------------------------ class and tier

    private static IReadOnlyList<ShareRow> Shares(IEnumerable<(string Label, int Battles, int Wins, Brush Bar)> groups, int total)
    {
        var c = CultureInfo.CurrentCulture;
        var list = groups.Where(g => g.Battles > 0).ToList();
        var most = Math.Max(1, list.Count == 0 ? 1 : list.Max(g => g.Battles));
        return list.Select(g =>
        {
            double? wr = 100.0 * g.Wins / g.Battles;
            var share = 100.0 * g.Battles / Math.Max(1, total);
            return new ShareRow(g.Label, g.Battles, Math.Max(0.02, (double)g.Battles / most),
                $"{g.Battles.ToString("N0", c)} · {share.ToString("0", c)}%", Pct(wr), g.Battles >= RatingScale.MinBattles ? wr : null, g.Bar,
                $"{g.Label}: {g.Battles.ToString("N0", c)} battles, {share.ToString("0.0", c)}% of the player's Random battles, {Pct(wr)} won");
        }).ToList();
    }

    // ------------------------------------------------------------------ the ship table

    public PagedList<ShipStatRow> ShipPages { get; } = new();

    private List<ShipStatRow> _shownShips = [];

    private readonly TableSort<ShipStatRow> _shipSort = new("Battles", true, ShipColumn, key => key != "ShipName");

    public string ShipSortKey => _shipSort.Key;
    public bool ShipSortDescending => _shipSort.Descending;

    /// <summary>The ship table is sorted another way: the view marks the column.</summary>
    public event Action? ShipSortChanged;

    /// <summary>A click on a column header of the ship table; it sorts every ship listed, not the page in view.</summary>
    public void SortShipsBy(string key)
    {
        if (!_shipSort.Toggle(key)) return;
        ListShips(firstPage: true);
        ShipSortChanged?.Invoke();
    }

    private static Func<ShipStatRow, IComparable?>? ShipColumn(string key) => key switch
    {
        "ShipName" => r => r.ShipName,
        "Tier" => r => r.Tier,
        "Battles" => r => r.Battles,
        "WinRate" => r => r.WinRate,
        "AvgDamage" => r => r.AvgDamage,
        "AvgXp" => r => r.AvgXp,
        "AvgFrags" => r => r.AvgFrags,
        "Pr" => r => r.Pr,
        "LastBattle" => r => r.LastBattle,
        _ => null,
    };

    private void ListShips(bool firstPage) => ShipPages.Set(_shipSort.Apply(_shownShips), firstPage);

    /// <summary>Only ships whose name contains this are listed.</summary>
    [ObservableProperty] private string _shipFind = "";

    partial void OnShipFindChanged(string value) => ApplyShipFilter();

    public IReadOnlyList<ShipMinOption> ShipMinOptions { get; } = [new(0), new(5), new(10), new(20), new(50), new(100)];

    /// <summary>The fewest battles a ship needs to be listed.</summary>
    [ObservableProperty] private ShipMinOption _shipMin = new(0);

    partial void OnShipMinChanged(ShipMinOption value) => ApplyShipFilter();

    /// <summary>The filters of the ship table are open as a menu (a narrow window folds them into one button).</summary>
    [ObservableProperty] private bool _isShipFiltersOpen;

    /// <summary>"43 of 187 ships".</summary>
    [ObservableProperty] private string _shipCountText = "";

    /// <summary>What the ship table says where it lists nothing.</summary>
    [ObservableProperty] private string? _shipsEmpty;

    /// <summary>A ship needs this many battles for a dot in the chart of battles and win rate.</summary>
    public const int DotMinBattles = 5;

    /// <summary>The ships listed, as dots: battles against win rate, in the colour of the class.</summary>
    [ObservableProperty] private IReadOnlyList<ChartDot> _shipDots = [];

    private void BuildShipDots(IEnumerable<ShipStatRow> shown) =>
        ShipDots = shown.Where(r => r.Battles >= DotMinBattles && r.WinRate is not null && r.Ship is not null)
            .Select(r => new ChartDot(r.Battles, r.WinRate!.Value, RatingBrushConverter.ForClass(r.ShipClass),
                $"{r.TierText} {r.ShipName} · {r.Battles.ToString("N0", CultureInfo.CurrentCulture)} battles · {r.WinRateText}"))
            .ToList();

    /// <summary>Opens a ship in Ship Intelligence by its name; false where the ship data has no such ship. Set by the shell.</summary>
    internal Func<string, bool>? ShipOpener { get; set; }

    [RelayCommand]
    private void OpenShip(ShipStatRow? row)
    {
        if (row?.Ship is null || ShipOpener is null) return;
        if (!ShipOpener(row.ShipName))
            Message = $"Ship Intelligence has no data for {row.ShipName}. It reads the ships from the installed game (Settings → General → Game folder).";
    }

    // ------------------------------------------------------------------ battles together

    public PagedList<EncounterRow> EncounterPages { get; } = new();

    private IReadOnlyList<EncounterRow> _encounters = [];

    private readonly TableSort<EncounterRow> _encounterSort = new("When", true, EncounterColumn, key => key == "When");

    public string EncounterSortKey => _encounterSort.Key;
    public bool EncounterSortDescending => _encounterSort.Descending;

    /// <summary>A click on a column header of the battles together; it sorts every battle, not the page in view.</summary>
    public void SortEncountersBy(string key)
    {
        if (_encounterSort.Toggle(key)) EncounterPages.Set(_encounterSort.Apply(_encounters), firstPage: true);
    }

    private static Func<EncounterRow, IComparable?>? EncounterColumn(string key) => key switch
    {
        "When" => r => r.When,
        "Battle" => r => r.Battle,
        "Side" => r => r.Side,
        "Ship" => r => r.Ship,
        _ => null,
    };

    /// <summary>"Battles together (12)".</summary>
    public string BattlesTabText => EncounterPages.Count > 0 ? $"Battles together ({EncounterPages.Count.ToString("N0", CultureInfo.CurrentCulture)})" : "Battles together";

    // ------------------------------------------------------------------ export, copy

    /// <summary>Asks where to save a file (the suggested name comes in); null: cancelled. Tests answer in its place.</summary>
    internal Func<string, string?> AskSavePath { get; set; } = name =>
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = "CSV file (*.csv)|*.csv" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    };

    /// <summary>Writes to the clipboard; tests take its place.</summary>
    internal Action<string> Copy { get; set; } = Clipboard.SetText;

    /// <summary>Saves the ships the Ships tab lists (every page of them) as a CSV file, one line per ship.</summary>
    [RelayCommand]
    private void Export()
    {
        if (Player is not { } p) return;
        if (_shownShips.Count == 0)
        {
            Message = _allShips.Count == 0 ? "This player has no ship statistics to export." : "No ship matches the filters of the Ships tab, so there is nothing to export.";
            return;
        }
        var name = string.Concat(p.Name.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'));
        if (AskSavePath($"foretop-ships-{name}-{DateTime.Now:yyyyMMdd}.csv") is not { } path) return;
        try
        {
            System.IO.File.WriteAllText(path, ShipsCsv(_shipSort.Apply(_shownShips)), new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Message = "The file could not be saved (is it open in another program?): " + Services.FriendlyError.Of(ex);
        }
    }

    /// <summary>One line per ship, invariant number format, empty cells for values that are not known.</summary>
    public static string ShipsCsv(IEnumerable<ShipStatRow> ships)
    {
        var ci = CultureInfo.InvariantCulture;
        static string Q(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        string N(double? v, string f = "0.##") => v?.ToString(f, ci) ?? "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("ship,tier,class,battles,win_rate,avg_damage,avg_xp,avg_frags,pr,last_battle");
        foreach (var r in ships)
            sb.AppendLine(string.Join(",", Q(r.ShipName), r.Tier > 0 ? r.Tier.ToString(ci) : "", r.Ship is null ? "" : r.ShipClass.ToString(),
                r.Battles.ToString(ci), N(r.WinRate), N(r.AvgDamage, "0"), N(r.AvgXp, "0"), N(r.AvgFrags), N(r.Pr, "0"),
                r.LastBattle?.ToString("yyyy-MM-dd", ci) ?? ""));
        return sb.ToString();
    }

    /// <summary>Raised when the player on screen is to be put beside others (Analytics, Player comparison).</summary>
    public event Action<string, Region>? CompareRequested;

    [RelayCommand]
    private void Compare()
    {
        if (Player is { } p) CompareRequested?.Invoke(p.Name, _region);
    }

    [RelayCommand]
    private void CopyName() => ToClipboard(Player?.Name);

    [RelayCommand]
    private void CopyAccountId() => ToClipboard(Player?.AccountId?.ToString(CultureInfo.InvariantCulture));

    private void ToClipboard(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            Copy(text);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            _host.Log.LogWarning(ex, "The clipboard could not be written"); // another program holds it: nothing is lost
        }
    }
}
