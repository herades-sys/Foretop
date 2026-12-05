using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Charts;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>The part of the comparison a narrow window shows; a wide one shows the statistics beside one of the others.</summary>
public enum ComparePart
{
    Statistics,
    Charts,
    Ships,
}

/// <summary>A player in the comparison, with the colour of its column and its lines.</summary>
public sealed partial class ComparedPlayer(Region region, string name, Brush colour, int slot) : ObservableObject
{
    public Region Region { get; } = region;

    /// <summary>The name as typed until the statistics are there, then as Wargaming writes it.</summary>
    public string Name { get; internal set; } = name;

    public Brush Colour { get; } = colour;

    /// <summary>The place in the palette; a player keeps its colour when another one leaves.</summary>
    public int Slot { get; } = slot;

    public string DisplayName => Anonymizer.Name(Name);
    public string Server => Regions.Short(Region);
    public string? ClanTagText => Anonymizer.Clan(Summary?.ClanTag) is { Length: > 0 } tag ? $"[{tag}]" : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClanTagText), nameof(DisplayName), nameof(Tip))]
    private PlayerSummary? _summary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    private bool _isLoading = true;

    /// <summary>The days Foretop saw the player, for the day charts.</summary>
    public IReadOnlyList<SeenDay> Days { get; internal set; } = [];

    public bool Hidden => Summary?.Hidden == true;

    public string Tip => IsLoading ? $"{DisplayName} ({Server}): loading statistics"
        : Hidden ? $"{DisplayName} ({Server}): hidden profile, Wargaming shares no statistics"
        : $"{DisplayName} ({Server})";

    public bool Is(Region region, string name) => Region == region && string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A value of one player in a line of the comparison. <see cref="Best"/>: the best of the line.</summary>
public sealed record PlayerCompareCell(string Text, bool Best = false, Brush? Colour = null, string? Tip = null)
{
    public static PlayerCompareCell None { get; } = new("—");
    public static PlayerCompareCell Empty { get; } = new("");
}

/// <summary>A line of the statistics table: what it is and a value for each player, in their order.</summary>
public sealed record PlayerCompareRow(string Label, IReadOnlyList<PlayerCompareCell> Cells, string? Tip = null);

/// <summary>
/// A ship at least two of the compared players have played. <see cref="Cells"/> always has
/// <see cref="PlayerComparisonViewModel.MaxPlayers"/> entries (empty ones behind the last player), so a table can
/// bind its columns by their place.
/// </summary>
public sealed record CommonShipRow(string ShipName, int Tier, string TierText, ShipClass ShipClass, string ClassShort, int Battles, IReadOnlyList<PlayerCompareCell> Cells);

/// <summary>
/// The comparison of up to five players: their account statistics side by side with the best value of each line
/// marked, the win rate and the average damage over the days Foretop saw them, and the ships they have in common.
/// The players are kept for the session only.
/// </summary>
public sealed partial class PlayerComparisonViewModel : ObservableObject
{
    public const int MaxPlayers = 5;

    private static readonly string[] Palette = ["Accent", "RateYellow", "RateGreen", "RatePurple", "RateRed"];

    private readonly AppHost _host;
    private readonly Dictionary<ComparedPlayer, CancellationTokenSource> _loads = [];

    public PlayerComparisonViewModel(AppHost host)
    {
        _host = host;
        _server = host.Region;
        HasApplicationId = () => _host.Api.HasApplicationId;
        Load = async (name, region, ct) =>
            (await _host.Stats.LoadAsync("compare:" + name, region, [new PlayerRequest(name, 1, 0, false)], RequestPriority.Normal, ct))[0];
        History = (region, account) => ProfileHistory.Days(_host.Snapshots.GetAll(region, account));
        RowPages.Shown += () => HasMoreLines = RowPages.PageCount > 1;
        Players.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPlayers));
            OnPropertyChanged(nameof(TabText));
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(CanAdd));
            AddCommand.NotifyCanExecuteChanged();
            ClearCommand.NotifyCanExecuteChanged();
        };
    }

    // What reaches the network and the database; tests put their own in.
    internal Func<bool> HasApplicationId { get; set; }
    internal Func<string, Region, CancellationToken, Task<PlayerSummary>> Load { get; set; }
    internal Func<Region, long, IReadOnlyList<SeenDay>> History { get; set; }

    public ObservableCollection<ComparedPlayer> Players { get; } = [];

    public bool HasPlayers => Players.Count > 0;
    public bool CanAdd => Players.Count < MaxPlayers;

    /// <summary>"Player comparison (3)": the tab of the Analytics page.</summary>
    public string TabText => Players.Count > 0 ? $"Player comparison ({Players.Count})" : "Player comparison";

    public string CountText => Players.Count == 0 ? $"Up to {MaxPlayers} players" : $"{Players.Count} of {MaxPlayers} players";

    /// <summary>The name typed into "Add a player by name".</summary>
    [ObservableProperty] private string _addText = "";

    /// <summary>The server the typed name is looked up on.</summary>
    [ObservableProperty] private Region _server;

    /// <summary>Why a player was not added, or could not be loaded.</summary>
    [ObservableProperty] private string? _message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsShips))]
    private ComparePart _part;

    /// <summary>Beside the statistics: the ships in common in place of the day charts.</summary>
    public bool ShowsShips => Part == ComparePart.Ships;

    [RelayCommand]
    private void DismissMessage() => Message = null;

    // ------------------------------------------------------------------ players

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task AddAsync() => AddAsync(AddText, Server);

    /// <summary>Adds a player from another page (a profile, a player card, the table of Player Search).</summary>
    public void Add(string name, Region region) => AddAsync(name, region).LogFailure(_host.Log, "Adding a player to the comparison");

    public async Task AddAsync(string name, Region region)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        if (Players.FirstOrDefault(p => p.Is(region, name)) is { } there)
        {
            Message = $"{there.DisplayName} ({there.Server}) is already in the comparison.";
            return;
        }
        if (Players.Count >= MaxPlayers)
        {
            Message = $"Up to {MaxPlayers} players can be compared. Remove one to add another.";
            return;
        }
        if (!HasApplicationId())
        {
            Message = "Add a Wargaming application ID in Settings to compare players.";
            return;
        }

        var slot = Enumerable.Range(0, MaxPlayers).First(i => Players.All(p => p.Slot != i));
        var player = new ComparedPlayer(region, name, RatingBrushConverter.Res(Palette[slot]), slot);
        var cts = new CancellationTokenSource();
        _loads[player] = cts;
        Players.Add(player);
        if (string.Equals(AddText.Trim(), name, StringComparison.OrdinalIgnoreCase)) AddText = "";
        Message = null;
        Rebuild();

        try
        {
            var summary = await Load(name, region, cts.Token);
            if (cts.IsCancellationRequested || !Players.Contains(player)) return;
            if (summary.State is LoadState.NotFound or LoadState.Error)
            {
                Players.Remove(player);
                Message = summary.StatusText ?? $"{Anonymizer.Name(name)} was not found on {Regions.Short(region)}.";
                return;
            }
            // The same account may have been typed in another spelling while this one was on its way.
            if (Players.Any(p => !ReferenceEquals(p, player) && p.Is(region, summary.Name)))
            {
                Players.Remove(player);
                Message = $"{Anonymizer.Name(summary.Name)} ({Regions.Short(region)}) is already in the comparison.";
                return;
            }
            player.Name = summary.Name;
            player.Days = ReadHistory(region, summary);
            player.Summary = summary;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Loading {Name} for the comparison failed", name);
            Players.Remove(player);
            Message = $"Could not load {Anonymizer.Name(name)}: " + FriendlyError.Of(ex);
        }
        finally
        {
            player.IsLoading = false;
            _loads.Remove(player);
            cts.Dispose();
            Rebuild();
        }
    }

    private IReadOnlyList<SeenDay> ReadHistory(Region region, PlayerSummary summary)
    {
        if (summary.AccountId is not long account) return [];
        try
        {
            return History(region, account);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _host.Log.LogWarning(ex, "The stored history of {Name} could not be read", summary.Name);
            return [];
        }
    }

    [RelayCommand]
    private void Remove(ComparedPlayer? player)
    {
        if (player is null || !Players.Remove(player)) return;
        if (_loads.TryGetValue(player, out var cts)) cts.Cancel();
        Message = null;
        Rebuild();
    }

    [RelayCommand(CanExecute = nameof(HasPlayers))]
    private void Clear()
    {
        foreach (var cts in _loads.Values) cts.Cancel();
        Players.Clear();
        Message = null;
        Rebuild();
    }

    // ------------------------------------------------------------------ statistics side by side

    /// <summary>Every line of the table.</summary>
    [ObservableProperty] private IReadOnlyList<PlayerCompareRow> _rows = [];

    /// <summary>The lines a window has room for; a short one turns pages.</summary>
    public PagedList<PlayerCompareRow> RowPages { get; } = new() { PageSize = 10 };

    /// <summary>The table has more lines than fit: it shows the arrows to turn its pages.</summary>
    [ObservableProperty] private bool _hasMoreLines;

    partial void OnRowsChanged(IReadOnlyList<PlayerCompareRow> value) => RowPages.Set(value, firstPage: false);

    // ------------------------------------------------------------------ day charts

    [ObservableProperty] private IReadOnlyList<ChartSeries> _winRateSeries = [];
    [ObservableProperty] private IReadOnlyList<ChartSeries> _damageSeries = [];

    /// <summary>What a day chart says while no player has two days to draw a line between.</summary>
    public string HistoryEmpty => "Wargaming publishes no history. The lines fill in as Foretop sees these players again: in a battle, or when a profile is opened.";

    // ------------------------------------------------------------------ ships in common

    public PagedList<CommonShipRow> ShipPages { get; } = new();

    /// <summary>What the table of ships says where it lists none.</summary>
    [ObservableProperty] private string? _shipsEmpty;

    [ObservableProperty] private string _shipsText = "";

    private void Rebuild()
    {
        BuildRows();
        BuildCharts();
        BuildShips();
    }

    private static string Pct(double? v, string format = "0.0") => v is double x ? x.ToString(format, CultureInfo.CurrentCulture) + "%" : "—";

    private void BuildRows()
    {
        var c = CultureInfo.CurrentCulture;
        var players = Players.ToList();
        if (players.Count == 0)
        {
            Rows = [];
            return;
        }

        // A line: each player's value, how it reads, and its colour; the largest value of at least two is marked.
        PlayerCompareRow Line(string label, Func<PlayerSummary, double?> value, Func<double, string> text, Func<PlayerSummary, double, Brush?>? colour = null, string? tip = null)
        {
            var values = players.Select(p => p.Summary is { } s ? value(s) : null).ToList();
            var best = values.Count(v => v is not null) >= 2 ? values.Max() : null;
            var cells = players.Select((p, i) => p.IsLoading ? new PlayerCompareCell("…", Tip: "Loading")
                : values[i] is double v ? new PlayerCompareCell(text(v), best is double b && v >= b, p.Summary is { } s ? colour?.Invoke(s, v) : null)
                : p.Hidden ? new PlayerCompareCell("—", Tip: "Hidden profile") : PlayerCompareCell.None).ToList();
            return new PlayerCompareRow(label, cells, tip);
        }

        static bool Rated(PlayerSummary s) => s.Overall is { } o && o.Battles >= RatingScale.MinBattles;
        const string recent = "Between two looks of Foretop at the player about four weeks apart. Wargaming has no recent-statistics API, so this builds up over time.";

        Rows =
        [
            Line("Win rate", s => s.Overall?.WinRate, v => Pct(v), (s, v) => Rated(s) ? RatingBrushConverter.For(v, "wr") : null, "Random battles"),
            Line("Total battles", s => s.Overall?.Battles, v => v.ToString("N0", c), tip: "Random battles"),
            Line("Avg damage", s => s.Overall?.AvgDamage, v => v.ToString("N0", c)),
            Line("Personal Rating", s => s.Pr, v => v.ToString("N0", c), (s, v) => Rated(s) ? RatingBrushConverter.For(v, "pr") : null,
                "By the formula and expected values of wows-numbers.com (third party)"),
            Line("Avg experience", s => s.Overall?.AvgXp, v => v.ToString("N0", c), tip: "Base experience per battle"),
            Line("Frags per battle", s => s.Overall?.AvgFrags, v => v.ToString("0.00", c)),
            Line("Survival rate", s => s.Overall?.SurvivalRate, v => Pct(v, "0")),
            Line("Battles (28 days)", s => s.Recent28?.Totals.Battles, v => v.ToString("N0", c), tip: recent),
            Line("Win rate (28 days)", s => s.Recent28 is { Totals.Battles: > 0 } r ? r.Totals.WinRate : null, v => Pct(v), tip: recent),
            Line("Avg dmg (28 days)", s => s.Recent28 is { Totals.Battles: > 0 } r ? r.Totals.AvgDamage : null, v => v.ToString("N0", c), tip: recent),
        ];
    }

    private void BuildCharts()
    {
        var c = CultureInfo.CurrentCulture;
        var from = DateTime.Today.AddDays(-27);
        string Label(DateTime day) => day.ToString("d MMM", c);
        var winRate = new List<ChartSeries>();
        var damage = new List<ChartSeries>();
        foreach (var p in Players)
        {
            var days = p.Days.Where(d => d.Day >= from).ToList();
            if (days.Count < 2) continue;
            winRate.Add(new ChartSeries(p.DisplayName, p.Colour, days.Select(d => new ChartPoint(ProfileHistory.Axis(d.Day), d.Totals.WinRate ?? 0, Label(d.Day),
                $"{p.DisplayName}, {Label(d.Day)}: {Pct(d.Totals.WinRate, "0.00")} after {d.Totals.Battles.ToString("N0", c)} battles")).ToList()));
            var withDamage = days.Where(d => d.Totals.AvgDamage is not null).ToList();
            if (withDamage.Count < 2) continue;
            damage.Add(new ChartSeries(p.DisplayName, p.Colour, withDamage.Select(d => new ChartPoint(ProfileHistory.Axis(d.Day), d.Totals.AvgDamage!.Value, Label(d.Day),
                $"{p.DisplayName}, {Label(d.Day)}: {d.Totals.AvgDamage.Value.ToString("N0", c)} after {d.Totals.Battles.ToString("N0", c)} battles")).ToList()));
        }
        WinRateSeries = winRate;
        DamageSeries = damage;
    }

    private void BuildShips()
    {
        var c = CultureInfo.CurrentCulture;
        var players = Players.ToList();
        var played = players.Select(p => (p.Summary?.Ships ?? []).Where(s => s.Totals.Battles > 0).ToDictionary(s => s.ShipId)).ToList();
        var rows = new List<CommonShipRow>();
        foreach (var id in played.SelectMany(d => d.Keys).GroupBy(id => id).Where(g => g.Count() >= 2).Select(g => g.Key))
        {
            if (ProfileViewModel.ShipInfoOf(_host, id) is not { } ship) continue;
            var of = played.Select(d => d.GetValueOrDefault(id)).ToList();
            // The best win rate counts among those who know the ship: a win rate over three battles says little.
            var rated = of.Where(s => s is not null && s.Totals.Battles >= RatingScale.MinBattles).Select(s => s!.Totals.WinRate).ToList();
            var best = rated.Count >= 2 ? rated.Max() : null;
            var cells = of.Select(s => s is null ? PlayerCompareCell.None
                : new PlayerCompareCell($"{Pct(s.Totals.WinRate)} · {s.Totals.Battles.ToString("N0", c)}",
                    best is double b && s.Totals.Battles >= RatingScale.MinBattles && s.Totals.WinRate >= b,
                    s.Totals.Battles >= RatingScale.MinBattles ? RatingBrushConverter.For(s.Totals.WinRate, "wr") : null,
                    $"{s.Totals.Battles.ToString("N0", c)} battles · {Pct(s.Totals.WinRate)} won · {s.Totals.AvgDamage?.ToString("N0", c) ?? "—"} average damage"
                    + (s.Pr is double pr ? $" · PR {pr.ToString("N0", c)}" : ""))).ToList();
            while (cells.Count < MaxPlayers) cells.Add(PlayerCompareCell.Empty);
            rows.Add(new CommonShipRow(ship.Name, ship.Tier, ship.TierRoman, ship.Class, ship.ClassShort, of.Sum(s => s?.Totals.Battles ?? 0), cells));
        }
        var listed = rows.OrderByDescending(r => r.Battles).ThenBy(r => r.ShipName, StringComparer.CurrentCultureIgnoreCase).ToList();
        ShipPages.Set(listed, firstPage: true);
        var loaded = players.Count(p => p.Summary is { Hidden: false });
        ShipsEmpty = listed.Count > 0 ? null
            : loaded < 2 ? "Ships in common need two players with open statistics."
            : "These players have no ship in common.";
        ShipsText = listed.Count == 0 ? "" : $"{listed.Count.ToString("N0", c)} ship{(listed.Count == 1 ? "" : "s")} at least two of them have played";
    }
}
