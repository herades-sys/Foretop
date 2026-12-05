using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Stats;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

/// <summary>What the text of a search is: the start of a player's name, or an account ID.</summary>
public enum SearchKind
{
    Username,
    AccountId,
}

/// <summary>Where a search looks: on every server, or on one.</summary>
public enum SearchServer
{
    All,
    Eu,
    Na,
    Asia,
}

/// <summary>A choice of the rating filter: players of this step of the six-step scale or a better one.</summary>
public sealed record RatingChoice(string Label, RatingStep? Min)
{
    public override string ToString() => Label; // what the drop-down shows for the chosen one
}

/// <summary>A player in the table of Player Search. The figures arrive while the row is on screen.</summary>
public sealed class PlayerSearchRow(Region region, string name, long? accountId, int order) : ObservableObject
{
    public Region Region { get; } = region;
    public string Name { get; } = name;
    public long? AccountId { get; private set; } = accountId;

    /// <summary>The place in the list as it was found; the order of the table until a column is sorted.</summary>
    public int Order { get; } = order;

    public string DisplayName => Anonymizer.Name(Name);
    public string Server => Regions.Short(Region);
    public string? ClanTag { get; private set; }
    public string? ClanTagText => Anonymizer.Clan(ClanTag) is { Length: > 0 } tag ? $"[{tag}]" : null;
    public bool Hidden { get; private set; }
    public DateTimeOffset? Created { get; private set; }
    public DateTimeOffset? LastBattle { get; private set; }
    public int? Battles { get; private set; }
    public double? WinRate { get; private set; }
    public double? AvgDamage { get; private set; }
    public double? Pr { get; private set; }

    /// <summary>The statistics of this player are still on their way.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Why the row has no figures (not found, the API did not answer); null when it has them or they are loading.</summary>
    public string? Note { get; private set; }

    /// <summary>"Met 3 times in your recorded battles, last 2 days ago" for a player from the recorded battles.</summary>
    public string? MetText { get; init; }

    private bool _isCompared;

    /// <summary>Ticked for the player comparison.</summary>
    public bool IsCompared
    {
        get => _isCompared;
        internal set => SetProperty(ref _isCompared, value);
    }

    public string CreatedText => Created?.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? Dash;
    public string BattlesText => Battles is int b ? b.ToString("N0", CultureInfo.CurrentCulture) : Dash;
    public string WinRateText => WinRate is null ? Dash : PlayerFigures.Percent(WinRate);
    public string AvgDamageText => AvgDamage is null ? Dash : PlayerFigures.Whole(AvgDamage);
    public string PrText => Pr is null ? Dash : PlayerFigures.Whole(Pr);
    public string LastBattleText => LastBattle is { } t ? LiveBattleViewModel.Ago(t, DateTimeOffset.UtcNow) : Dash;
    public double? WinRateRated => Battles >= RatingScale.MinBattles ? WinRate : null;
    /// <summary>The Personal Rating where it is over enough battles for a colour, like the win rate.</summary>
    public double? PrRated => Battles >= RatingScale.MinBattles ? Pr : null;
    public bool HasPr => PrRated is not null;

    /// <summary>What an empty cell says: "…" while the figures load, "—" when there are none.</summary>
    private string Dash => IsLoading ? "…" : "—";

    public string? Tip => Note ?? MetText;

    /// <summary>Takes what the statistics service knows about the player by now.</summary>
    public void Apply(PlayerSummary s)
    {
        AccountId ??= s.AccountId;
        ClanTag = s.ClanTag ?? ClanTag;
        Hidden = s.Hidden;
        Created = s.CreatedAt ?? Created;
        LastBattle = s.LastBattleAt ?? LastBattle;
        if (s.Overall is { } overall)
        {
            Battles = overall.Battles;
            WinRate = overall.WinRate;
            AvgDamage = overall.AvgDamage;
        }
        Pr = s.Pr ?? Pr;
        IsLoading = s.State is LoadState.Pending or LoadState.Resolving or LoadState.LoadingStats or LoadState.LoadingShips;
        Note = s.State is LoadState.Error or LoadState.NotFound ? s.StatusText : null;
        OnPropertyChanged(string.Empty); // every cell of the row
    }

    /// <summary>The load ended, whatever it brought: nothing more is on its way.</summary>
    public void EndLoading(string? note = null)
    {
        if (!IsLoading) return;
        IsLoading = false;
        Note ??= note;
        OnPropertyChanged(string.Empty);
    }

    public void StartLoading()
    {
        IsLoading = true;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The player as the kept lists (favourites) store it.</summary>
    public ListedPlayer ToListed(DateTimeOffset at) => new(Region, Name, AccountId, at)
    {
        ClanTag = ClanTag, Battles = Battles, WinRate = WinRate, Pr = Pr, Hidden = Hidden,
    };
}

/// <summary>
/// Player Search: players by the start of their name or by account ID, on one server or on all of them, in a table
/// with their statistics that can be filtered and sorted. A battle does not need to be running. Beside it: the
/// searches made and the profiles viewed last. Until a search is made, the table lists the players of your recent
/// recorded battles, with the figures recorded then.
/// </summary>
public sealed partial class PlayerSearchViewModel : ObservableObject
{
    /// <summary>How many players a search asks one server for; with every server searched, each is asked for fewer.</summary>
    public const int PerServer = 40;
    public const int PerServerOfAll = 20;

    private static readonly Regex NamePattern = new("^[A-Za-z0-9_]{3,24}$", RegexOptions.Compiled);
    private static readonly Regex IdPattern = new("^[0-9]{6,12}$", RegexOptions.Compiled);
    private static readonly Region[] AllServers = [Region.Eu, Region.Na, Region.Asia];

    private readonly AppHost _host;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private CancellationTokenSource? _cts;
    private int _generation;

    /// <summary>Every row of the search (or of the recent battles); the filters, the sort order and the page pick from these.</summary>
    private List<PlayerSearchRow> _all = [];
    private List<PlayerSearchRow> _listed = [];

    /// <summary>The rows of each running statistics load, by its session key and the player's name.</summary>
    private readonly Dictionary<string, Dictionary<string, PlayerSearchRow>> _sessions = [];

    public PlayerSearchViewModel(AppHost host)
    {
        _host = host;
        _selectedRating = Ratings[0];
        _server = Of(host.Region);
        Pages.Shown += UpdateTexts;

        HasApplicationId = () => _host.Api.HasApplicationId;
        FindNames = async (region, text, limit, ct) =>
            (await _host.Api.SearchNicknamesAsync(region, text, limit, ct)).Select(f => (f.Nickname, f.AccountId)).ToList();
        FindAccount = FindAccountAsync;
        LoadStatistics = (key, region, names, ct) => _host.Stats.LoadAsync(key, region,
            names.Select(n => new PlayerRequest(n, 1, 0, false)).ToList(), RequestPriority.Low, ct, withExtras: false);

        // Raised from background threads; a row belongs to the UI thread.
        _host.Stats.PlayerUpdated += (key, summary) =>
        {
            if (key.StartsWith(SessionPrefix, StringComparison.Ordinal)) _ui.BeginInvoke(() => Apply(key, summary));
        };
        _host.PlayerLists.Changed += () => _ui.BeginInvoke(LoadLists);
    }

    private const string SessionPrefix = "search:";

    // The Wargaming API behind the search; tests put their own answers here.
    internal Func<bool> HasApplicationId { get; set; }
    internal Func<Region, string, int, CancellationToken, Task<IReadOnlyList<(string Name, long AccountId)>>> FindNames { get; set; }
    internal Func<Region, long, CancellationToken, Task<string?>> FindAccount { get; set; }
    internal Func<string, Region, IReadOnlyList<string>, CancellationToken, Task> LoadStatistics { get; set; }

    /// <summary>Open this player's profile (name, server).</summary>
    public event Action<string, Region>? ProfileRequested;

    // ------------------------------------------------------------------ what to search

    [ObservableProperty] private SearchKind _kind;
    [ObservableProperty] private SearchServer _server;
    [ObservableProperty] private string _query = "";

    public bool ByAccountId => Kind == SearchKind.AccountId;
    public string QueryHint => ByAccountId ? "Account ID" : "Player name, or how it starts";

    // The same two choices as drop-downs, for a window too narrow for the buttons.
    public IReadOnlyList<string> KindNames { get; } = ["Username", "Account ID"];
    public IReadOnlyList<string> ServerNames { get; } = ["All servers", "EU", "NA", "ASIA"];

    public int KindIndex
    {
        get => (int)Kind;
        set { if (value >= 0) Kind = (SearchKind)value; } // a drop-down that loses its list says -1
    }

    public int ServerIndex
    {
        get => (int)Server;
        set { if (value >= 0) Server = (SearchServer)value; }
    }

    partial void OnKindChanged(SearchKind value)
    {
        OnPropertyChanged(nameof(ByAccountId));
        OnPropertyChanged(nameof(QueryHint));
        OnPropertyChanged(nameof(KindIndex));
    }

    partial void OnServerChanged(SearchServer value) => OnPropertyChanged(nameof(ServerIndex));

    partial void OnQueryChanged(string value)
    {
        // An emptied box leads back to the players of the recent battles.
        if (value.Trim().Length == 0 && !IsRecent) ShowRecentAsync().LogFailure(_host.Log, "Listing the players of recent battles");
    }

    private static SearchServer Of(Region region) => region switch
    {
        Region.Na => SearchServer.Na,
        Region.Asia => SearchServer.Asia,
        _ => SearchServer.Eu,
    };

    private static Region? RegionOf(SearchServer server) => server switch
    {
        SearchServer.Eu => Region.Eu,
        SearchServer.Na => Region.Na,
        SearchServer.Asia => Region.Asia,
        _ => null,
    };

    // ------------------------------------------------------------------ the table

    /// <summary>The players the filters leave, in the chosen order, a page at a time.</summary>
    public PagedList<PlayerSearchRow> Pages { get; } = new();

    /// <summary>"RESULTS FOR “KRASNY”", or "FROM YOUR RECENT BATTLES" until a search is made.</summary>
    [ObservableProperty] private string _title = "FROM YOUR RECENT BATTLES";

    /// <summary>"40 players · more exist, refine the name".</summary>
    [ObservableProperty] private string _resultText = "";

    /// <summary>The table lists the players of the recent recorded battles, not the result of a search.</summary>
    [ObservableProperty] private bool _isRecent = true;

    [ObservableProperty] private bool _isSearching;

    /// <summary>A line above the table: a failed search, an invalid text, or a name that exists on several servers.</summary>
    [ObservableProperty] private string? _message;

    /// <summary>The message is an error (shown in red), not a hint.</summary>
    [ObservableProperty] private bool _messageIsError;

    /// <summary>What the empty table says in its place; null with rows in it.</summary>
    [ObservableProperty] private string? _emptyText;

    /// <summary>The search found more players than it asked for: the name should be typed further.</summary>
    private bool _moreExist;

    public bool HasRows => _listed.Count > 0;

    /// <summary>The table is empty because of the filters: it offers to clear them.</summary>
    public bool ShowClearFilters => _all.Count > 0 && _listed.Count == 0 && HasFilters;

    private void Say(string? message, bool error = false)
    {
        Message = message;
        MessageIsError = error && message is not null;
    }

    // ------------------------------------------------------------------ filters

    [ObservableProperty] private string _minBattlesText = "";
    [ObservableProperty] private string _minWinRateText = "";
    [ObservableProperty] private RatingChoice _selectedRating;
    [ObservableProperty] private bool _hideHidden;

    public IReadOnlyList<RatingChoice> Ratings { get; } =
    [
        new("Any rating", null),
        .. new[] { RatingStep.BelowAverage, RatingStep.Average, RatingStep.Strong, RatingStep.VeryStrong }
            .Select(step => new RatingChoice(RatingScale.Label(step) + " or better", step)),
        new(RatingScale.Label(RatingStep.Exceptional), RatingStep.Exceptional),
    ];

    /// <summary>What is wrong with a typed filter value; null when both can be read.</summary>
    [ObservableProperty] private string? _filterError;

    public bool HasFilters => MinBattlesText.Trim().Length > 0 || MinWinRateText.Trim().Length > 0 || SelectedRating?.Min is not null || HideHidden;

    partial void OnMinBattlesTextChanged(string value) => Refill(firstPage: true);
    partial void OnMinWinRateTextChanged(string value) => Refill(firstPage: true);
    partial void OnHideHiddenChanged(bool value) => Refill(firstPage: true);

    partial void OnSelectedRatingChanged(RatingChoice value)
    {
        if (value is null) SelectedRating = Ratings[0]; // comes back here
        else Refill(firstPage: true);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        MinBattlesText = "";
        MinWinRateText = "";
        SelectedRating = Ratings[0];
        HideHidden = false;
    }

    /// <summary>A whole number of battles as typed ("1 000", "1.000" or "1,000" in the culture's way); null: no number.</summary>
    internal static int? ParseBattles(string text, CultureInfo culture) =>
        int.TryParse(text.Trim(), NumberStyles.Integer | NumberStyles.AllowThousands, culture, out var n) && n >= 0 ? n : null;

    /// <summary>A win rate in percent as typed, with the culture's decimal sign or a point; null: no number from 0 to 100.</summary>
    internal static double? ParsePercent(string text, CultureInfo culture)
    {
        var t = text.Trim().TrimEnd('%').Trim();
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        var ok = double.TryParse(t, style, culture, out var v) || double.TryParse(t, style, CultureInfo.InvariantCulture, out v);
        return ok && v is >= 0 and <= 100 ? v : null;
    }

    /// <summary>
    /// Whether the filters leave this player in the table. A figure that is not known (hidden profile, not loaded yet)
    /// does not reach a minimum.
    /// </summary>
    internal static bool Matches(PlayerSearchRow row, int? minBattles, double? minWinRate, RatingStep? minRating, bool hideHidden)
    {
        if (hideHidden && row.Hidden) return false;
        if (minBattles is int battles && !(row.Battles >= battles)) return false;
        if (minWinRate is double winRate && !(row.WinRate >= winRate)) return false;
        if (minRating is { } step && !(RatingScale.Step(row.Pr, RatingMetric.PersonalRating) >= step)) return false;
        return true;
    }

    // ------------------------------------------------------------------ sort order (over every page, not the one on screen)

    /// <summary>The column the table is sorted by, as the table names it; "Order": as found.</summary>
    public string SortKey { get; private set; } = "Order";
    public bool SortDescending { get; private set; }

    /// <summary>A click on a column header: that column ascending, the same column again the other way round.</summary>
    public void SortBy(string key)
    {
        if (Sorter(key) is null) return;
        (SortKey, SortDescending) = (key, key == SortKey && !SortDescending);
        Refill(firstPage: true);
    }

    private static Func<PlayerSearchRow, IComparable?>? Sorter(string key) => key switch
    {
        "Order" => r => r.Order,
        "Name" => r => r.Name,
        "Server" => r => r.Server,
        "Created" => r => r.Created,
        "Battles" => r => r.Battles,
        "WinRate" => r => r.WinRate,
        "AvgDamage" => r => r.AvgDamage,
        "Pr" => r => r.Pr,
        "LastBattle" => r => r.LastBattle,
        _ => null,
    };

    /// <summary>Filters and sorts every row again and shows a page of them.</summary>
    private void Refill(bool firstPage)
    {
        var culture = CultureInfo.CurrentCulture;
        var minBattles = ParseBattles(MinBattlesText, culture);
        var minWinRate = ParsePercent(MinWinRateText, culture);
        FilterError = MinBattlesText.Trim().Length > 0 && minBattles is null ? "Minimum battles: a whole number, such as 1000."
            : MinWinRateText.Trim().Length > 0 && minWinRate is null ? "Minimum win rate: a number from 0 to 100, such as 52."
            : null;
        _listed = RowSort.By(_all.Where(r => Matches(r, minBattles, minWinRate, SelectedRating?.Min, HideHidden)),
            Sorter(SortKey) ?? Sorter("Order")!, SortDescending, asListed: r => r.Order);
        OnPropertyChanged(nameof(HasFilters));
        Pages.Set(_listed, firstPage);
    }

    /// <summary>A page went on screen: the texts around the table follow.</summary>
    private void UpdateTexts()
    {
        var c = CultureInfo.CurrentCulture;
        var loading = _all.Count(r => r.IsLoading);
        var parts = new List<string>
        {
            HasFilters ? $"{_listed.Count.ToString("N0", c)} of {_all.Count.ToString("N0", c)} players"
                : _all.Count == 1 ? "1 player" : $"{_all.Count.ToString("N0", c)} players",
        };
        if (_all.Count(r => r.IsCompared) is > 0 and var ticked) parts.Add($"{ticked.ToString("N0", c)} selected");
        if (IsRecent) parts.Add("figures as recorded with the battle");
        if (_moreExist) parts.Add("more exist, type more of the name");
        if (loading > 0) parts.Add($"loading statistics, {(_all.Count - loading).ToString("N0", c)} of {_all.Count.ToString("N0", c)} done");
        ResultText = _all.Count == 0 ? "" : string.Join(" · ", parts);
        if (!IsSearching)
        {
            EmptyText = _listed.Count > 0 ? null
                : _all.Count > 0 ? "No player matches the filters."
                : IsRecent ? "Type a player name and press Enter. The players of your recorded battles are listed here once Foretop has recorded one."
                : _nothingFound;
        }
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowClearFilters));
    }

    /// <summary>What the empty table says after a search that found nobody.</summary>
    private string? _nothingFound;

    private void SetRows(List<PlayerSearchRow> rows)
    {
        _all = rows;
        (SortKey, SortDescending) = ("Order", false);
        Refill(firstPage: true);
        SortChanged?.Invoke();
        ComparedChanged(); // other rows: no player is ticked
    }

    /// <summary>The table went back to the order as found (a new search): the view takes the arrow out of its header.</summary>
    public event Action? SortChanged;

    /// <summary>Figures arrived in rows that are on screen: the view makes the columns as wide as they need now.</summary>
    public event Action? FiguresChanged;

    // ------------------------------------------------------------------ searching

    [RelayCommand]
    private async Task SearchAsync()
    {
        var text = Query.Trim();
        if (text.Length == 0)
        {
            await ShowRecentAsync();
            return;
        }
        long id = 0;
        if (ByAccountId)
        {
            if (!IdPattern.IsMatch(text) || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id))
            {
                Say("Account IDs are numbers with 6 to 12 digits.", error: true);
                return;
            }
        }
        else if (!NamePattern.IsMatch(text))
        {
            // Anything else would only bring an error back from the API.
            Say("Player names have 3 to 24 letters (A–Z), digits and underscores. Type at least the first three.", error: true);
            return;
        }
        if (!HasApplicationId())
        {
            Say("Add a Wargaming application ID in Settings to search players.", error: true);
            return;
        }

        _cts?.Cancel();
        var mine = _cts = new CancellationTokenSource();
        var ct = mine.Token;
        var generation = ++_generation;
        var chosen = RegionOf(Server);
        var servers = chosen is { } one ? [one] : AllServers;
        var perServer = servers.Length == 1 ? PerServer : PerServerOfAll;
        var byId = ByAccountId;
        _host.PlayerLists.AddSearch(new SearchEntry(text, byId, chosen, DateTimeOffset.UtcNow));

        _sessions.Clear();
        _moreExist = false;
        IsRecent = false;
        IsSearching = true;
        Say(null);
        Title = byId ? $"ACCOUNT ID {text}" : $"RESULTS FOR “{text.ToUpperInvariant()}”";
        EmptyText = "Searching…";
        SetRows([]);
        try
        {
            var answers = await Task.WhenAll(servers.Select(async region =>
            {
                try
                {
                    IReadOnlyList<(string Name, long AccountId)> found = byId
                        ? await FindAccount(region, id, ct) is { } name ? [(name, id)] : []
                        : await FindNames(region, text, perServer, ct);
                    return (Region: region, Found: found, Error: (string?)null);
                }
                catch (WgApiException ex)
                {
                    _host.Log.LogInformation("Player search on {Region} failed: {Error}", region, ex.Message);
                    return (Region: region, Found: (IReadOnlyList<(string Name, long AccountId)>)[], Error: ex.Message);
                }
            }));
            if (generation != _generation) return;

            var rows = new List<PlayerSearchRow>();
            foreach (var answer in answers)
                foreach (var (name, accountId) in answer.Found)
                    rows.Add(new PlayerSearchRow(answer.Region, name, accountId, rows.Count));
            _moreExist = !byId && answers.Any(a => a.Found.Count >= perServer);

            var failed = answers.Where(a => a.Error is not null).ToList();
            var where = servers.Length == 1 ? Regions.Label(servers[0]) : "any server";
            _nothingFound = byId ? $"No account {text} on {where}." : $"No player on {where} starts with “{text}”.";
            if (failed.Count > 0)
            {
                // The servers that answered are listed; the others are named with what went wrong.
                Say(string.Join("  ", failed.Select(a => $"{Regions.Label(a.Region)}: {a.Error}")), error: true);
                if (failed.Count == answers.Length) _nothingFound = "The search did not get through. See the message above.";
            }
            else Say(SeveralServersNote(rows));

            IsSearching = false;
            foreach (var row in rows) row.StartLoading();
            SetRows(rows);
            foreach (var group in rows.GroupBy(r => r.Region))
                LoadStatisticsOf($"{SessionPrefix}{generation}:{group.Key}", group.Key, group.ToList(), ct)
                    .LogFailure(_host.Log, "Loading the statistics of the players found");
        }
        catch (OperationCanceledException)
        {
            // A newer search took over.
        }
        finally
        {
            if (generation == _generation) IsSearching = false; // an older, cancelled search must not hide the newer one's progress
        }
    }

    /// <summary>The note for a name that the search found on more than one server; null when no name was.</summary>
    internal static string? SeveralServersNote(IReadOnlyList<PlayerSearchRow> rows)
    {
        var shared = rows.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(r => r.Region).Distinct().Count() > 1).Select(g => g.First().DisplayName).ToList();
        return shared.Count switch
        {
            0 => null,
            1 => $"“{shared[0]}” exists on more than one server. These are separate accounts; the Server column tells them apart.",
            _ => $"{shared.Count} names exist on more than one server. These are separate accounts; the Server column tells them apart.",
        };
    }

    /// <summary>The player with this account ID on that server; null when there is none.</summary>
    private async Task<string?> FindAccountAsync(Region region, long id, CancellationToken ct)
    {
        var raw = await _host.Api.GetAccountInfoRawAsync(region, [id], RequestPriority.Normal, ct);
        return raw.TryGetValue(id, out var el) && el is { ValueKind: System.Text.Json.JsonValueKind.Object } e
               && e.TryGetProperty("nickname", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String
            ? n.GetString()
            : null;
    }

    private async Task LoadStatisticsOf(string key, Region region, List<PlayerSearchRow> rows, CancellationToken ct)
    {
        _sessions[key] = rows.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        string? failure = null;
        try
        {
            await LoadStatistics(key, region, rows.Select(r => r.Name).ToList(), ct);
        }
        catch (OperationCanceledException)
        {
            return; // a newer search took over; its rows replaced these
        }
        catch (Exception ex) when (ex is WgApiException or System.Text.Json.JsonException or System.Net.Http.HttpRequestException)
        {
            _host.Log.LogWarning(ex, "Statistics of the players found on {Region} not loaded", region);
            failure = ex.Message;
        }
        // The last changes are on their way through the dispatcher: the rows are closed after them.
        await _ui.InvokeAsync(() =>
        {
            if (!_sessions.Remove(key)) return;
            foreach (var row in rows) row.EndLoading(failure ?? "No statistics were loaded for this player.");
            Refill(firstPage: false);
            FiguresChanged?.Invoke();
        }, DispatcherPriority.Background);
    }

    /// <summary>A player of a running statistics load changed.</summary>
    internal void Apply(string key, PlayerSummary summary)
    {
        if (!_sessions.TryGetValue(key, out var rows) || !rows.TryGetValue(summary.Name, out var row)) return;
        row.Apply(summary);
        Refill(firstPage: false); // a filter or the sort order may place the row elsewhere now
        FiguresChanged?.Invoke();
    }

    // ------------------------------------------------------------------ the players of the recent recorded battles

    /// <summary>How many of the newest recorded battles the list before a search takes its players from.</summary>
    private const int RecentBattles = 30;

    public void OnShown()
    {
        LoadLists();
        if (IsRecent) ShowRecentAsync().LogFailure(_host.Log, "Listing the players of recent battles");
    }

    private async Task ShowRecentAsync()
    {
        _cts?.Cancel();
        var generation = ++_generation;
        _sessions.Clear();
        _moreExist = false;
        IsSearching = false;
        IsRecent = true;
        Title = "FROM YOUR RECENT BATTLES";
        Say(null);
        List<PlayerSearchRow> rows;
        try
        {
            var now = DateTimeOffset.UtcNow;
            rows = await Task.Run(() => RecentRows(HistoryViewModel.LoadRows(_host).Take(RecentBattles), now));
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or System.Text.Json.JsonException)
        {
            _host.Log.LogWarning(ex, "Players of the recent battles not listed");
            if (generation == _generation) Say("The players of your recorded battles could not be listed: " + ex.Message, error: true);
            return;
        }
        if (generation == _generation) SetRows(rows);
    }

    /// <summary>
    /// The other players of these battles, the one met last first, each once per server, with the figures recorded in
    /// the newest battle they were in.
    /// </summary>
    internal static List<PlayerSearchRow> RecentRows(IEnumerable<HistoryRow> battles, DateTimeOffset now)
    {
        var met = new Dictionary<(Region, string), (HistoryRow Battle, int Times)>();
        var summaries = new Dictionary<long, Dictionary<string, PlayerSummary>>();
        var order = new List<(Region Region, string Name)>();
        foreach (var battle in battles.OrderByDescending(b => b.When))
        {
            foreach (var vehicle in battle.Arena.Vehicles.Where(v => !v.IsBot && !v.IsSelf))
            {
                var key = (battle.Record.Region, vehicle.Name.ToLowerInvariant());
                if (met.TryGetValue(key, out var seen)) met[key] = (seen.Battle, seen.Times + 1);
                else
                {
                    met[key] = (battle, 1);
                    order.Add((battle.Record.Region, vehicle.Name));
                }
            }
        }
        var rows = new List<PlayerSearchRow>();
        foreach (var (region, name) in order)
        {
            var (battle, times) = met[(region, name.ToLowerInvariant())];
            if (!summaries.TryGetValue(battle.Record.Id, out var byName))
            {
                summaries[battle.Record.Id] = byName = new Dictionary<string, PlayerSummary>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in BattleSummaryCodec.Deserialize(battle.Record.SummaryJson)) byName[p.Name] = p;
            }
            var when = new DateTimeOffset(battle.When);
            var row = new PlayerSearchRow(region, name, null, rows.Count)
            {
                MetText = $"Met {(times == 1 ? "once" : times + " times")} in your recent recorded battles, last {LiveBattleViewModel.Ago(when, now)}",
            };
            if (byName.TryGetValue(name, out var summary)) row.Apply(summary with { State = LoadState.Ready, StatusText = null });
            rows.Add(row);
        }
        return rows;
    }

    // ------------------------------------------------------------------ picking players for the comparison

    /// <summary>Raised with the ticked players when they are to be compared (Analytics, Player comparison).</summary>
    public event Action<IReadOnlyList<(string Name, Region Region)>>? CompareRequested;

    /// <summary>How many players of the table are ticked.</summary>
    public int ComparedCount => _all.Count(r => r.IsCompared);

    public string CompareText => ComparedCount == 1 ? "Compare 1 player" : $"Compare {ComparedCount} players";

    /// <summary>The tick in front of a player: at most as many as the comparison holds.</summary>
    [RelayCommand]
    private void ToggleCompared(PlayerSearchRow? row)
    {
        if (row is null) return;
        if (!row.IsCompared && ComparedCount >= PlayerComparisonViewModel.MaxPlayers)
        {
            Message = $"Up to {PlayerComparisonViewModel.MaxPlayers} players can be compared.";
            return;
        }
        row.IsCompared = !row.IsCompared;
        ComparedChanged();
    }

    private void ComparedChanged()
    {
        OnPropertyChanged(nameof(ComparedCount));
        OnPropertyChanged(nameof(CompareText));
        CompareCommand.NotifyCanExecuteChanged();
        UpdateTexts();
    }

    private bool CanCompare => ComparedCount > 0;

    /// <summary>Sends the ticked players to the comparison; the ticks are taken off, the players are over there now.</summary>
    [RelayCommand(CanExecute = nameof(CanCompare))]
    private void Compare()
    {
        var picked = _all.Where(r => r.IsCompared).ToList();
        if (picked.Count == 0) return;
        foreach (var row in picked) row.IsCompared = false;
        ComparedChanged();
        CompareRequested?.Invoke(picked.Select(r => (r.Name, r.Region)).ToList());
    }

    // ------------------------------------------------------------------ opening a profile, favourites

    [RelayCommand]
    private void Open(object? item)
    {
        switch (item)
        {
            case PlayerSearchRow row:
                ProfileRequested?.Invoke(row.Name, row.Region);
                break;
            case ListedPlayerRow listed:
                ProfileRequested?.Invoke(listed.Player.Name, listed.Player.Region);
                break;
        }
    }

    public bool IsFavourite(PlayerSearchRow row) => _host.PlayerLists.IsFavourite(row.Region, row.Name);

    /// <summary>Puts the player of a table row on the favourites, or takes them off.</summary>
    [RelayCommand]
    private void ToggleFavourite(object? item)
    {
        switch (item)
        {
            case PlayerSearchRow row:
                _host.PlayerLists.SetFavourite(row.ToListed(DateTimeOffset.UtcNow), !IsFavourite(row));
                break;
            case ListedPlayerRow listed:
                _host.PlayerLists.SetFavourite(listed.Player with { At = DateTimeOffset.UtcNow }, !listed.IsFavourite);
                break;
        }
    }

    // ------------------------------------------------------------------ search history, recently viewed

    /// <summary>How many entries the two lists beside the table take at most; they show as many of them as fit.</summary>
    private const int SideListLength = 20;

    public ObservableCollection<SearchEntryRow> SearchHistory { get; } = [];
    public ObservableCollection<ListedPlayerRow> Viewed { get; } = [];

    public bool HasSearchHistory => SearchHistory.Count > 0;
    public bool HasViewed => Viewed.Count > 0;

    private void LoadLists()
    {
        try
        {
            var lists = _host.PlayerLists;
            var now = DateTimeOffset.UtcNow;
            var favourites = lists.Favourites();
            SearchHistory.Clear();
            foreach (var entry in lists.Searches().Take(SideListLength)) SearchHistory.Add(new SearchEntryRow(entry));
            Viewed.Clear();
            foreach (var player in lists.Viewed().Take(SideListLength))
                Viewed.Add(new ListedPlayerRow(player, favourites.Any(f => f.Is(player.Region, player.Name)), now));
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _host.Log.LogWarning(ex, "Search history and viewed players not read");
        }
        OnPropertyChanged(nameof(HasSearchHistory));
        OnPropertyChanged(nameof(HasViewed));
    }

    /// <summary>Makes a search of the history again, as it was made: its text, its kind and its server.</summary>
    [RelayCommand]
    private Task RepeatSearch(SearchEntryRow? row)
    {
        if (row is null) return Task.CompletedTask;
        Kind = row.Entry.ByAccountId ? SearchKind.AccountId : SearchKind.Username;
        Server = row.Entry.Region is { } region ? Of(region) : SearchServer.All;
        Query = row.Entry.Text;
        return SearchAsync();
    }

    [RelayCommand]
    private void ClearSearchHistory() => _host.PlayerLists.ClearSearches();
}
