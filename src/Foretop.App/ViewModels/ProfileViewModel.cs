using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Threading;
using Foretop.App.Charts;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Stats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>A labelled number on the profile. Origin says where it comes from.</summary>
public sealed record StatCard(string Label, string Value, string? Sub, string Origin, Brush? Accent = null);

public sealed class ShipStatRow : ObservableObject
{
    public ShipStatRow(ShipPerformance p, ShipInfo? ship)
    {
        Perf = p;
        Ship = ship;
    }

    public ShipPerformance Perf { get; }
    public ShipInfo? Ship { get; }
    public string ShipName => Ship?.Name ?? $"Unlisted ship {Perf.ShipId}";
    public int Tier => Ship?.Tier ?? 0;
    public string TierText => Ship?.TierRoman ?? "?";
    public ShipClass ShipClass => Ship?.Class ?? ShipClass.Unknown;
    public string ClassShort => Ship?.ClassShort ?? "?";
    public System.Windows.Media.ImageSource? Icon =>
        Services.ShipIconCache.Instance?.Get(Ship?.ImageSmall, () => OnPropertyChanged(nameof(Icon)));
    public int Battles => Perf.Totals.Battles;
    public double? WinRate => Perf.Totals.WinRate;
    public double? WinRateRated => Battles >= RatingScale.MinBattles ? WinRate : null;
    public double? AvgDamage => Perf.Totals.AvgDamage;
    public double? AvgXp => Perf.Totals.AvgXp;
    public double? AvgFrags => Perf.Totals.AvgFrags;
    public double? Pr => Perf.Pr;
    public double? PrRated => Battles >= RatingScale.MinBattles ? Pr : null;
    public bool HasPr => PrRated is not null;
    public DateTime? LastBattle => Perf.LastBattle?.LocalDateTime;
    public string WinRateText => WinRate is double w ? w.ToString("0.0", CultureInfo.CurrentCulture) + "%" : "—";
    public string AvgDamageText => AvgDamage?.ToString("N0", CultureInfo.CurrentCulture) ?? "—";
    public string AvgXpText => AvgXp?.ToString("N0", CultureInfo.CurrentCulture) ?? "—";
    public string AvgFragsText => AvgFrags?.ToString("0.00", CultureInfo.CurrentCulture) ?? "—";
    public string PrText => Pr?.ToString("0", CultureInfo.CurrentCulture) ?? "—";
    public string LastBattleText => LastBattle?.ToString("d") ?? "—";
}

/// <summary>
/// A tier or class button above a player's ship list. None checked = no filter; checked ones are combined
/// (any checked tier and any checked class), like the ship carousel filters.
/// </summary>
public sealed partial class FilterChip(string label, int value, Action changed) : ObservableObject
{
    public string Label { get; } = label;
    public int Value { get; } = value;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isAvailable = true;
    [ObservableProperty] private string _tip = "";
    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>A minimum-battles choice for Best performing ships; Value null = custom.</summary>
public sealed record MinBattlesOption(int? Value)
{
    public override string ToString() => Value is int v ? $"{v}+ battles" : "Custom…";
}

public sealed record EncounterRow(long BattleId, DateTime When, string Battle, string Side, string Ship, string StatsAtTheTime);

public sealed partial class ProfileViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _searchCts;
    private bool _suppressSearch;

    public ProfileViewModel(AppHost host)
    {
        _host = host;
        _searchTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, async (_, _) => await SearchAsync(),
            Dispatcher.CurrentDispatcher);
        _searchTimer.Stop();
        TierChips = Enumerable.Range(1, 11).Select(t => new FilterChip(ShipLabels.TierMark(t), t, ApplyShipFilter)).ToList();
        ClassChips = new (string Label, ShipClass Cls)[]
            {
                ("DD", ShipClass.Destroyer), ("CA", ShipClass.Cruiser), ("BB", ShipClass.Battleship),
                ("CV", ShipClass.AirCarrier), ("SS", ShipClass.Submarine),
            }
            .Select(c => new FilterChip(c.Label, (int)c.Cls, ApplyShipFilter)).ToList();
        BestTierChips = ShipRanking.Tiers.Select(t => new FilterChip(ShipLabels.Roman(t), t, OnBestFilterChanged)).ToList();
        MinBattlesOptions = [new(1), new(5), new(10), new(DefaultMinBattles), new(50), new(100), new(null)];
        _selectedMinBattles = MinBattlesOptions[3];
        Lists = new PlayerListsViewModel(host);
        Lists.ProfileRequested += (name, region) => OpenAsync(name, region: region).LogFailure(_host.Log, "Opening a player profile");
        // Both arrive in the background after the start; a profile opened before them has ships without name, tier and class.
        var ui = Dispatcher.CurrentDispatcher;
        host.Ships.Updated += () => ui.BeginInvoke(RefreshShipInfo);
        host.ShipData.Changed += () => ui.BeginInvoke(RefreshShipInfo);
    }

    /// <summary>
    /// The ship list or the game's ship data arrived: a profile on screen whose ships were not all known is built
    /// again from them (the ship table, the best ships, the shares by class and tier). A profile with every ship
    /// known stays as it is, with its page and selection.
    /// </summary>
    private void RefreshShipInfo()
    {
        if (Player is not { } p || !_allShips.Any(r => r.Ship is null)) return;
        BuildShips(p);
    }

    // ---- The page while no profile is open: your account, favourites, recently viewed ----

    /// <summary>Your account, your favourite players and the profiles viewed last.</summary>
    public PlayerListsViewModel Lists { get; }

    /// <summary>The page was brought to the front: the lists are read again ("2 min ago" moves on).</summary>
    public void OnShown() => Lists.Reload();

    /// <summary>The profile on screen is one of your favourites.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavouriteTip))]
    private bool _isFavourite;

    public string FavouriteTip => IsFavourite ? "Remove from favourites" : "Add to favourites";

    /// <summary>The star in the head of a profile: onto the favourites, or off them.</summary>
    [RelayCommand]
    private void ToggleFavourite()
    {
        if (Player is not { } p) return;
        _host.PlayerLists.SetFavourite(ListedPlayerRow.From(_region, p, DateTimeOffset.UtcNow), !IsFavourite);
        IsFavourite = _host.PlayerLists.IsFavourite(_region, p.Name);
    }

    /// <summary>Back from a profile to the lists.</summary>
    [RelayCommand]
    private void Close()
    {
        _loadCts?.Cancel();
        IsLoading = false;
        Player = null;
        Tab = ProfileTab.Overview;
        ShipFind = "";
        Title = "";
        DisplayName = "";
        ClanTag = null;
        Message = null;
        _suppressSearch = true;
        SearchText = "";
        _suppressSearch = false;
        ShowSuggestions = false;
        Lists.Reload();
    }

    // ---- Best performing ships: tier and minimum-battles filter (kept for the session, across players) ----

    private const int DefaultMinBattles = 20;
    private bool _resettingBest;
    private int _lastCustomMin = DefaultMinBattles;

    public IReadOnlyList<FilterChip> BestTierChips { get; }
    public IReadOnlyList<MinBattlesOption> MinBattlesOptions { get; }
    [ObservableProperty] private MinBattlesOption _selectedMinBattles;
    [ObservableProperty] private string _customMinBattles = DefaultMinBattles.ToString(CultureInfo.InvariantCulture);
    [ObservableProperty] private string _bestShipsTitle = $"Best performing ships (PR, {DefaultMinBattles}+ battles)";
    [ObservableProperty] private string _bestShipsSummary = "";
    [ObservableProperty] private string? _bestShipsEmpty;
    [ObservableProperty] private string? _customMinError;
    [ObservableProperty] private bool _isBestFilterActive;

    public bool IsCustomMin => SelectedMinBattles.Value is null;

    /// <summary>The "All tiers" chip: checked when no tier is chosen; checking it clears the tiers.</summary>
    public bool AllBestTiers
    {
        get => !BestTierChips.Any(c => c.IsChecked);
        set
        {
            if (value) ClearBestTiers();
            OnPropertyChanged();
        }
    }

    /// <summary>The minimum in force: the chosen option, or the last valid custom number.</summary>
    public int MinBattles => SelectedMinBattles.Value ?? _lastCustomMin;

    partial void OnSelectedMinBattlesChanged(MinBattlesOption value)
    {
        OnPropertyChanged(nameof(IsCustomMin));
        if (value.Value is null) ParseCustomMin();
        OnBestFilterChanged();
    }

    partial void OnCustomMinBattlesChanged(string value)
    {
        if (!IsCustomMin) return;
        ParseCustomMin();
        OnBestFilterChanged();
    }

    private void ParseCustomMin()
    {
        if (int.TryParse(CustomMinBattles.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) && n >= 1)
        {
            _lastCustomMin = n;
            CustomMinError = null;
        }
        else CustomMinError = $"Enter a whole number of 1 or more (using {_lastCustomMin:N0}).";
    }

    [RelayCommand]
    private void ClearBestTiers()
    {
        _resettingBest = true;
        foreach (var c in BestTierChips) c.IsChecked = false;
        _resettingBest = false;
        OnBestFilterChanged();
    }

    [RelayCommand]
    private void ResetBestFilter()
    {
        _resettingBest = true;
        foreach (var c in BestTierChips) c.IsChecked = false;
        SelectedMinBattles = MinBattlesOptions.First(o => o.Value == DefaultMinBattles);
        CustomMinBattles = DefaultMinBattles.ToString(CultureInfo.InvariantCulture);
        CustomMinError = null;
        _resettingBest = false;
        OnBestFilterChanged();
    }

    private void OnBestFilterChanged()
    {
        if (_resettingBest) return;
        OnPropertyChanged(nameof(AllBestTiers));
        BuildBestShips();
    }

    /// <summary>Ranks the player's ships by PR within the chosen tiers and minimum battles.</summary>
    private void BuildBestShips()
    {
        var tiers = BestTierChips.Where(c => c.IsChecked).Select(c => c.Value).ToHashSet();
        var min = MinBattles;
        var inv = CultureInfo.CurrentCulture;
        var result = ShipRanking.Rank(_allShips.Select(r => (r.Perf, r.Ship)), tiers, min);

        BestShips = result.Top
            .Select(r => new ChartBar($"{ShipLabels.Roman(r.Ship.Tier)} {r.Ship.Name}", r.Pr,
                $"PR {r.Pr.ToString("0", inv)} · {r.Battles:N0} battle{(r.Battles == 1 ? "" : "s")}", RatingBrushConverter.For(r.Pr, "pr")))
            .ToList();

        BestShipsTitle = $"Best performing ships (PR, {min:N0}+ battles)";
        IsBestFilterActive = tiers.Count > 0 || min != DefaultMinBattles;
        var filters = $"{ShipRanking.TierLabel(tiers)} · {min:N0}+ battles";
        var count = result.Matching == 0 ? "no ships match"
            : result.Matching > result.Top.Count ? $"top {result.Top.Count} of {result.Matching:N0} matching ships"
            : $"{result.Matching:N0} ship{(result.Matching == 1 ? "" : "s")} match{(result.Matching == 1 ? "es" : "")}";
        var left = new List<string>();
        if (result.WithoutPr > 0) left.Add($"{result.WithoutPr:N0} without a PR (no expected values)");
        if (result.UnknownShips > 0) left.Add($"{result.UnknownShips:N0} with an unknown tier");
        BestShipsSummary = $"{filters}: {count}" + (left.Count > 0 ? $". Not ranked: {string.Join(", ", left)}." : "");

        BestShipsEmpty = result.Top.Count > 0 ? null
            : _allShips.Count == 0 ? "No ship statistics for this player."
            : tiers.Count > 0 ? $"No ships in {ShipRanking.TierLabel(tiers)} with {min:N0}+ battles and a PR. Lower the minimum battles or choose other tiers."
            : $"No ships with {min:N0}+ battles and a PR. Lower the minimum battles.";

        foreach (var c in BestTierChips)
        {
            var ofTier = _allShips.Where(r => r.Tier == c.Value).ToList();
            var qualifying = ofTier.Count(r => r.Battles >= min && r.Pr is not null);
            c.IsAvailable = ofTier.Count > 0 || c.IsChecked;
            c.Tip = ofTier.Count == 0 ? $"Tier {c.Label}: no ships"
                : $"Tier {c.Label}: {qualifying:N0} of {ofTier.Count:N0} ship{(ofTier.Count == 1 ? "" : "s")} with {min:N0}+ battles and a PR";
        }
    }

    [RelayCommand]
    private void ClearShipFilter()
    {
        _resettingFilter = true;
        foreach (var c in TierChips.Concat(ClassChips)) c.IsChecked = false;
        ShipFind = "";
        ShipMin = ShipMinOptions[0];
        _resettingFilter = false;
        ApplyShipFilter();
    }

    /// <summary>
    /// Lists the ships matching the checked tiers and classes, the find box and the minimum battles, with their
    /// combined results.
    /// </summary>
    private void ApplyShipFilter()
    {
        if (_resettingFilter) return;
        var tiers = TierChips.Where(c => c.IsChecked).Select(c => c.Value).ToHashSet();
        var classes = ClassChips.Where(c => c.IsChecked).Select(c => (ShipClass)c.Value).ToHashSet();
        var find = ShipFind.Trim();
        var least = ShipMin.Value;
        var shown = _allShips.Where(r => (tiers.Count == 0 || tiers.Contains(r.Tier)) && (classes.Count == 0 || classes.Contains(r.ShipClass))
                                         && r.Battles >= least && (find.Length == 0 || r.ShipName.Contains(find, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _shownShips = shown;
        ListShips(firstPage: true);
        BuildShipDots(shown);

        IsShipFilterActive = tiers.Count + classes.Count > 0 || least > 0 || find.Length > 0;
        ShipCountText = IsShipFilterActive ? $"{shown.Count:N0} of {_allShips.Count:N0} ships" : $"{_allShips.Count:N0} ship{(_allShips.Count == 1 ? "" : "s")}";
        ShipsEmpty = shown.Count > 0 ? null : _allShips.Count == 0 ? "No ship statistics for this player." : "No ship matches the filters.";
        var battles = shown.Sum(r => r.Battles);
        var wins = shown.Sum(r => r.Perf.Totals.Wins);
        var damage = shown.Sum(r => (double)r.Perf.Totals.Damage);
        var inv = CultureInfo.CurrentCulture;
        ShipFilterSummary = shown.Count == 0
            ? (IsShipFilterActive ? "No ships match this filter." : "")
            : $"{shown.Count:N0} ship{(shown.Count == 1 ? "" : "s")} · {battles:N0} battles"
              + (battles > 0 ? $" · {(100.0 * wins / battles).ToString("0.0", inv)}% wins · {(damage / battles).ToString("N0", inv)} avg damage" : "")
              + (IsShipFilterActive ? $" (of {_allShips.Count:N0} ships)" : "");
    }

    /// <summary>Greys out chips with no ships for this player and puts the counts in their tooltips.</summary>
    private void UpdateChipCounts()
    {
        foreach (var c in TierChips)
        {
            var rows = _allShips.Where(r => r.Tier == c.Value).ToList();
            c.IsAvailable = rows.Count > 0 || c.IsChecked;
            c.Tip = $"Tier {c.Label}: {rows.Count:N0} ships, {rows.Sum(r => r.Battles):N0} battles";
        }
        foreach (var c in ClassChips)
        {
            var rows = _allShips.Where(r => r.ShipClass == (ShipClass)c.Value).ToList();
            c.IsAvailable = rows.Count > 0 || c.IsChecked;
            c.Tip = $"{ClassName((ShipClass)c.Value)}: {rows.Count:N0} ships, {rows.Sum(r => r.Battles):N0} battles";
        }
    }

    /// <summary>Raised when the user asks to open a recorded battle from the encounters list.</summary>
    public event Action<long>? BattleRequested;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _showSuggestions;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private PlayerSummary? _player;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string? _clanTag;
    [ObservableProperty] private IReadOnlyList<ChartBar> _mostPlayed = [];
    [ObservableProperty] private IReadOnlyList<ChartBar> _bestShips = [];
    [ObservableProperty] private IReadOnlyList<ShareRow> _classShares = [];
    [ObservableProperty] private IReadOnlyList<ShareRow> _tierShares = [];

    public ObservableCollection<string> Suggestions { get; } = [];
    public IReadOnlyList<FilterChip> TierChips { get; }
    public IReadOnlyList<FilterChip> ClassChips { get; }
    [ObservableProperty] private string _shipFilterSummary = "";
    [ObservableProperty] private bool _isShipFilterActive;
    private List<ShipStatRow> _allShips = [];
    private bool _resettingFilter;

    public bool HasPlayer => Player is not null;
    public bool HasEncounters => EncounterPages.Count > 0;

    partial void OnPlayerChanged(PlayerSummary? value) => OnPropertyChanged(nameof(HasPlayer));

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearch) return;
        _searchTimer.Stop();
        if (value.Trim().Length >= 3) _searchTimer.Start();
        else ShowSuggestions = false;
    }

    private async Task SearchAsync()
    {
        _searchTimer.Stop();
        var text = SearchText.Trim();
        if (text.Length < 3 || !_host.Api.HasApplicationId) return;
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        try
        {
            var found = await _host.Api.SearchNicknamesAsync(_host.Region, text, 10, _searchCts.Token);
            if (text != SearchText.Trim()) return;
            Suggestions.Clear();
            foreach (var f in found) Suggestions.Add(f.Nickname);
            ShowSuggestions = Suggestions.Count > 0;
        }
        catch (OperationCanceledException) { }
        catch (WgApiException ex) { _host.Log.LogInformation("Search failed: {Error}", ex.Message); }
    }

    [RelayCommand]
    private Task Search() => OpenAsync(SearchText.Trim());

    [RelayCommand]
    private Task PickSuggestion(string? name) => name is null ? Task.CompletedTask : OpenAsync(name);

    [RelayCommand]
    private Task Refresh() => Player is null ? Task.CompletedTask : OpenAsync(Player.Name, force: true, region: _region);

    /// <param name="region">The server to look the name up on; null = the one chosen in Settings. A player opened from a
    /// battle recorded on another server must be looked up there (the same name is another player elsewhere).</param>
    public async Task OpenAsync(string name, bool force = false, Region? region = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        _suppressSearch = true;
        SearchText = name;
        _suppressSearch = false;
        ShowSuggestions = false;
        _searchTimer.Stop();

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        if (!_host.Api.HasApplicationId)
        {
            Message = "Add a Wargaming application ID in Settings to load profiles.";
            return;
        }

        IsLoading = true;
        Message = null;
        try
        {
            var server = region ?? _host.Region;
            // Your own profile is asked for every time it opens: it changes with every battle you play, and the copy
            // in the cache would lack the battles since it was fetched.
            var own = server == _host.Region && string.Equals(name, _host.Settings.Current.PlayerName, StringComparison.OrdinalIgnoreCase);
            var result = await _host.Stats.LoadAsync("profile:" + name, server, [new PlayerRequest(name, 1, 0, false)],
                RequestPriority.Normal, ct, force || own);
            if (ct.IsCancellationRequested) return;
            var p = result[0];
            Show(p, server);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _host.Log.LogError(ex, "Profile load failed for {Name}", name);
            Message = "Could not load the profile: " + Services.FriendlyError.Of(ex);
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoading = false;
        }
    }

    internal void Show(PlayerSummary p, Region region)
    {
        if (p.State is LoadState.NotFound or LoadState.Error)
        {
            Player = null;
            Message = p.StatusText ?? "Player not found.";
            return;
        }

        // Another player starts on the Overview, without the ship name typed for the one before; a refresh stays where it is.
        if (Player is { } shown && (shown.AccountId != p.AccountId || _region != region))
        {
            Tab = ProfileTab.Overview;
            ShipFind = "";
        }
        Player = p;
        _region = region;
        ClanTag = Anonymizer.Clan(p.ClanTag) is { Length: > 0 } tag ? $"[{tag}]" : null;
        DisplayName = Anonymizer.Name(p.Name);
        Server = Regions.Short(region);
        Title = p.Name; // the shell's breadcrumb follows the title and shows the display name
        var parts = new List<string>();
        if (p.AccountId is long id && !Anonymizer.Enabled) parts.Add($"ID {id.ToString(CultureInfo.InvariantCulture)}");
        if (p.CreatedAt is { } c) parts.Add($"account created {c.LocalDateTime:d}");
        if (p.LastBattleAt is { } l) parts.Add($"last battle {l.LocalDateTime:g}");
        if (p.ServiceLevel is int lvl) parts.Add($"service record level {lvl}");
        if (p.StatsFetchedAt is { } f) parts.Add($"stats fetched {f.LocalDateTime:t}");
        Subtitle = string.Join("  ·  ", parts);
        Message = p.Hidden ? "This player has hidden their profile. Wargaming only shares the name and account dates." : NoBattlesNote(p);

        // The profile was on screen: it leads the recently viewed ones, and a favourite gets today's figures.
        _host.PlayerLists.AddViewed(ListedPlayerRow.From(region, p, DateTimeOffset.UtcNow));
        IsFavourite = _host.PlayerLists.IsFavourite(region, p.Name);

        BuildTiles(p);
        BuildShips(p);
        BuildHistory(p, region);
        BuildEncounters(p);
    }

    private Region _region;

    /// <summary>
    /// What the page says about an account Wargaming answered for, but without a Random battle: the figures, charts
    /// and ship lists are about Random battles, so they are all empty and the page has to say why. Null for an
    /// account with Random battles and for one whose statistics are not there (hidden).
    /// </summary>
    internal static string? NoBattlesNote(PlayerSummary p)
    {
        if (p.Hidden || p.Overall is not { Battles: 0 }) return null;
        return p.LastBattleAt is null
            ? "Wargaming has no battles on record for this account: 0 Random battles and no last battle. That is Wargaming's answer of just now, so there are no figures to show."
            : "This account has no Random battles, and this page shows Random battles: its figures, charts and ship lists stay empty.";
    }

    /// <summary>What the cards "By ship class" and "By tier" say while they have no line; null while they have.</summary>
    [ObservableProperty] private string? _sharesEmpty;

    /// <summary>The name as the page shows it (a picture for others shows "Player 1").</summary>
    [ObservableProperty] private string _displayName = "";

    /// <summary>"EU": the server the profile was looked up on.</summary>
    [ObservableProperty] private string _server = "";

    /// <summary>Same fallback as the tier filter elsewhere: the installed game knows ships the API list omits.</summary>
    /// <summary>
    /// A ship by its ID: from Wargaming's list of ships, or (a ship the list does not have yet) from the files of the
    /// installed game.
    /// </summary>
    internal static ShipInfo? ShipInfoOf(AppHost host, long shipId) =>
        host.Ships.Get(shipId) ?? (host.ShipData.FindById(shipId) is { Tier: > 0 } d
            ? new ShipInfo(shipId, d.DisplayName, d.Tier, ShipInfo.ParseClass(d.Species), d.Nation, false, false, null, null)
            : null);

    private void BuildShips(PlayerSummary p)
    {
        var rows = (p.Ships ?? []).Select(s => new ShipStatRow(s, ShipInfoOf(_host, s.ShipId))).ToList();
        _allShips = rows;
        UpdateChipCounts();
        ApplyShipFilter(); // the filter stays when switching players

        MostPlayed = rows.Where(r => r.Ship is not null).OrderByDescending(r => r.Battles).Take(10)
            .Select(r => new ChartBar($"{r.TierText} {r.ShipName}", r.Battles, $"{r.Battles:N0} · {r.WinRateText}", RatingBrushConverter.ForClass(r.ShipClass)))
            .ToList();

        BuildBestShips(); // tier and minimum-battles filter stay when switching players

        var total = rows.Sum(r => r.Battles);
        ClassShares = Shares(rows.GroupBy(r => r.ShipClass).Where(g => g.Key != ShipClass.Unknown)
            .Select(g => (ClassName(g.Key), g.Sum(r => r.Battles), g.Sum(r => r.Perf.Totals.Wins), RatingBrushConverter.ForClass(g.Key)))
            .OrderByDescending(x => x.Item2), total);
        TierShares = Shares(rows.Where(r => r.Tier > 0).GroupBy(r => r.Tier).OrderByDescending(g => g.Key)
            .Select(g => ("Tier " + g.First().TierText, g.Sum(r => r.Battles), g.Sum(r => r.Perf.Totals.Wins), RatingBrushConverter.Res("Accent"))), total);
        SharesEmpty = ClassShares.Count > 0 || TierShares.Count > 0 ? null
            : rows.Count == 0 ? "No ship has a Random battle."
            : "The ships' tiers and classes are not loaded yet.";
    }

    private int _encounterLoad;

    /// <summary>
    /// Recorded battles with this player. The search reads every stored roster, so it runs off the UI thread; only the
    /// newest request fills the list (profiles can be opened quickly one after another).
    /// </summary>
    private async void BuildEncounters(PlayerSummary p)
    {
        var mine = ++_encounterLoad;
        ShowEncounters([]);
        try
        {
            var name = p.Name;
            var rows = await Task.Run(() =>
            {
                var list = new List<(long Id, DateTime When, string Battle, string Side, long ShipId, string Stats)>();
                foreach (var b in _host.History.FindWithPlayer(name, 50))
                {
                    if (!ArenaInfoParser.TryParse(b.ArenaJson, out var info, out _)) continue;
                    var v = info!.Vehicles.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (v is null) continue;
                    var side = v.IsSelf ? "You" : v.IsFriendly ? "With you" : "Against you";
                    var then = BattleSummaryCodec.Deserialize(b.SummaryJson).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    var stats = then?.Overall is { } o ? $"{Pct(o.WinRate)} WR · PR {then.Pr?.ToString("0") ?? "—"}" : "—";
                    list.Add((b.Id, b.When.LocalDateTime, $"{BattleTypes.Label(info.BattleType, info.MatchGroup)} · {info.MapName}", side, v.ShipId, stats));
                }
                return list;
            });
            if (mine != _encounterLoad) return;
            ShowEncounters(rows.Select(r => new EncounterRow(r.Id, r.When, r.Battle, r.Side, _host.Ships.Get(r.ShipId)?.Name ?? "?", r.Stats)).ToList());
        }
        catch (Exception ex) when (ex is System.IO.IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            _host.Log.LogWarning("Encounters for {Name} not read: {Error}", p.Name, ex.Message);
        }
    }

    private void ShowEncounters(IReadOnlyList<EncounterRow> rows)
    {
        _encounters = rows;
        EncounterPages.Set(_encounterSort.Apply(rows), firstPage: true);
        OnPropertyChanged(nameof(HasEncounters));
        OnPropertyChanged(nameof(BattlesTabText));
    }

    [RelayCommand]
    private void OpenEncounter(EncounterRow? row)
    {
        if (row is not null) BattleRequested?.Invoke(row.BattleId);
    }

    [RelayCommand]
    private void OpenOfficial()
    {
        if (Player?.AccountId is long id) OpenUrl(Regions.ProfileUrl(_region, id, Player.Name));
    }

    [RelayCommand]
    private void OpenNumbers()
    {
        if (Player?.AccountId is long id) OpenUrl(Regions.WowsNumbersUrl(_region, id, Player.Name));
    }

    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private static string Pct(double? v) => v is double d ? d.ToString("0.0", CultureInfo.CurrentCulture) + "%" : "—";

    internal static string ClassName(ShipClass c) => ShipLabels.ClassPlural(c) ?? "Other";
}
