using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.Core.Game;
using Foretop.Core.Replays;
using Microsoft.Extensions.Logging;

namespace Foretop.App.ViewModels;

public sealed record ReplayRow(ReplayEntry Entry, string WhenText, string Map, string Ship, string Type, string SizeText)
{
    /// <summary>"5 Dec, 00:47": the date in the list, short.</summary>
    public string WhenShort => Entry.When.ToString("d MMM, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>The tooltip of a row in the list: everything its header says.</summary>
    public string Tip => $"{Map} · {Type}\n{Ship}\n{WhenText} · {SizeText}";
}

/// <summary>One line of the team lists beside the minimap, refreshed while the replay plays.</summary>
public sealed partial class ReplayShipRow(SceneShip ship) : ObservableObject
{
    public SceneShip Ship { get; } = ship;
    public string Name => Services.Anonymizer.Name(Ship.Player.Name);
    public string ShipName => Ship.ShipName + (Ship.IsTestShip ? " (test ship)" : "");
    public bool IsSelf => Ship.IsSelf;
    public bool IsEnemy => Ship.Relation == 2;
    public string Species => Ship.Species;

    [ObservableProperty] private double _healthFraction;
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private bool _isDead;
    [ObservableProperty] private bool _isHidden;

    public void Update(float t)
    {
        IsDead = Ship.IsDead(t);
        IsHidden = !IsDead && !Ship.VisibleAt(t);
        if (Ship.IsTestShip)
        {
            HealthFraction = 0;
            HealthText = IsDead ? "sunk" : "test ship"; // no hit points for ships in testing
            return;
        }
        var hp = Ship.HealthAt(t);
        HealthFraction = Ship.MaxHealth > 0 ? Math.Clamp(hp / Ship.MaxHealth, 0, 1) : 0;
        HealthText = IsDead ? "sunk" : Ship.MaxHealth > 0 ? hp.ToString("N0", CultureInfo.CurrentCulture) : "";
    }
}

/// <summary>The head of a team in the list of ships: "YOUR TEAM", "9 of 12 afloat".</summary>
public sealed record ShipGroupRow(string Title, bool IsEnemy, string CountText);

/// <summary>A chat line; Channel is "Team" or "All". Clicking it jumps to its time.</summary>
public sealed record ChatRow(float T, string TimeText, string Sender, string SenderLevel, string Channel, string Text, string? SenderShip);

public sealed record KillRow(string TimeText, string Killer, string KillerLevel, string Victim, string VictimLevel, string VictimShip);

/// <summary>
/// A capture point at the moment shown: who holds it (OwnerLevel "Ally", "Enemy" or ""), who is taking it and how far
/// (Progress 0…1 for InvaderLevel), and whether both teams are inside (the capture stops).
/// </summary>
public sealed record CaptureRow(string Label, string OwnerLevel, string InvaderLevel, double Progress, bool Contested, string Tip);

/// <summary>A ship sunk, as a mark on the timeline: Fraction of the replay, the killer's side, and whether you took part.</summary>
public sealed record TimelineMark(double Fraction, string Level, bool Own, string Tip);

/// <summary>The part of the page a window too narrow for all of them shows: the replay list, the map, or the battle details.</summary>
public enum ReplayPart { List, Map, Details }

/// <summary>Replay list and minimap player.</summary>
public sealed partial class ReplaysViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private bool _loaded;
    private double _lastListRefresh;

    public ReplaysViewModel(AppHost host)
    {
        _host = host;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>Every replay in the folder, newest first.</summary>
    public ObservableCollection<ReplayRow> Replays { get; } = [];

    /// <summary>The replays the filter lets through, a page at a time (as many rows as the list is high).</summary>
    public PagedList<ReplayRow> Pages { get; } = new();

    public ObservableCollection<ReplayShipRow> Allies { get; } = [];
    public ObservableCollection<ReplayShipRow> Enemies { get; } = [];
    public ObservableCollection<KillRow> Kills { get; } = [];
    public ObservableCollection<ChatRow> Chat { get; } = [];

    /// <summary>The ships sunk up to now, newest first, a page at a time.</summary>
    public PagedList<KillRow> KillPages { get; } = new();

    /// <summary>The chat up to now, newest first, a page at a time.</summary>
    public PagedList<ChatRow> ChatPages { get; } = new();

    /// <summary>Both teams, each under its head (<see cref="ShipGroupRow"/>), a page at a time.</summary>
    public PagedList<object> ShipPages { get; } = new();

    /// <summary>The last few lines, shown over the minimap like the in-game chat.</summary>
    public ObservableCollection<ChatRow> RecentChat { get; } = [];

    /// <summary>The capture points at the moment shown (empty when the replay carries none).</summary>
    public ObservableCollection<CaptureRow> Captures { get; } = [];

    private List<ChatRow> _allChat = [];
    public IReadOnlyList<double> Speeds { get; } = [1, 2, 5, 10, 20, 40];

    [ObservableProperty] private ReplayRow? _selected;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isOpening;
    [ObservableProperty] private string? _message;
    /// <summary>What the empty list says in its place; null with replays in it.</summary>
    [ObservableProperty] private string? _listEmptyText;
    [ObservableProperty] private ReplayScene? _scene;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string? _warning;
    [ObservableProperty] private double _time;
    [ObservableProperty] private double _duration = 1;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _speed = 10;
    [ObservableProperty] private string _clockText = "";
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private bool _showTrails = true;
    [ObservableProperty] private bool _showNames = true;
    [ObservableProperty] private bool _showChat = true;
    [ObservableProperty] private string _chatSummary = "";
    [ObservableProperty] private bool _showDebug;
    [ObservableProperty] private bool _isFullView;

    /// <summary>Lists only the replays whose map, ship or battle type contains this text.</summary>
    [ObservableProperty] private string _filterText = "";

    /// <summary>The part a narrow window shows (a wide one shows them all).</summary>
    [ObservableProperty] private ReplayPart _part = ReplayPart.List;

    /// <summary>The path of the replay on the map; its row in the list is marked "Open".</summary>
    [ObservableProperty] private string? _openPath;

    // The battle card
    [ObservableProperty] private string _battleMap = "";
    [ObservableProperty] private string _battleType = "";
    [ObservableProperty] private string _battleWhen = "";
    [ObservableProperty] private string _yourShip = "";
    [ObservableProperty] private string _lengthText = "";
    [ObservableProperty] private string _resultText = "";
    [ObservableProperty] private string _buildText = "";
    [ObservableProperty] private string _killCountText = "";
    [ObservableProperty] private string _chatCountText = "";

    // Score and ships afloat at the moment shown
    [ObservableProperty] private bool _hasScore;
    [ObservableProperty] private string _allyScoreText = "";
    [ObservableProperty] private string _enemyScoreText = "";
    [ObservableProperty] private double _allyScoreFraction;
    [ObservableProperty] private double _enemyScoreFraction;
    [ObservableProperty] private string _scoreTip = "";
    [ObservableProperty] private string _allyAfloatText = "";
    [ObservableProperty] private string _enemyAfloatText = "";

    /// <summary>The ships sunk, as marks along the timeline.</summary>
    [ObservableProperty] private IReadOnlyList<TimelineMark> _marks = [];

    public bool HasScene => Scene is not null;

    /// <summary>No replay on the map, none being read and no error: the map says how to open one.</summary>
    public bool ShowNothingOpen => Scene is null && !IsOpening && Message is null;

    partial void OnIsOpeningChanged(bool value) => OnPropertyChanged(nameof(ShowNothingOpen));
    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(ShowNothingOpen));

    /// <summary>The team lists beside the map: with a replay open, outside full view.</summary>
    public bool ShowTeams => HasScene && !IsFullView;

    /// <summary>"3 of 4": how many of the map layers (trails, names, chat, debug) are on.</summary>
    public string ViewText => $"{new[] { ShowTrails, ShowNames, ShowChat, ShowDebug }.Count(x => x)} of 4";

    /// <summary>"Open Shards": the button of the empty map, for the replay selected in the list.</summary>
    public string OpenSelectedText => Selected is { } s ? "Open " + s.Map : "Open";

    /// <summary>The filter hides every replay: the list says so and offers to clear it.</summary>
    public bool IsFilteredEmpty => Replays.Count > 0 && Pages.Count == 0;

    partial void OnSceneChanged(ReplayScene? value)
    {
        OnPropertyChanged(nameof(HasScene));
        OnPropertyChanged(nameof(ShowTeams));
        OnPropertyChanged(nameof(ShowNothingOpen));
        if (value is null && Part == ReplayPart.Details) Part = ReplayPart.List;
    }

    partial void OnIsFullViewChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowTeams));
        // The list is not on the page in full view: a narrow window shows the map instead.
        if (value && Part == ReplayPart.List) Part = ReplayPart.Map;
    }

    partial void OnPartChanged(ReplayPart value)
    {
        // Nothing to show there: the details need a replay, the list is away in full view.
        if (value == ReplayPart.Details && Scene is null) Part = ReplayPart.Map;
        else if (value == ReplayPart.List && IsFullView) IsFullView = false;
    }

    partial void OnSelectedChanged(ReplayRow? value) => OnPropertyChanged(nameof(OpenSelectedText));
    partial void OnShowTrailsChanged(bool value) => OnPropertyChanged(nameof(ViewText));
    partial void OnShowNamesChanged(bool value) => OnPropertyChanged(nameof(ViewText));
    partial void OnShowChatChanged(bool value) => OnPropertyChanged(nameof(ViewText));
    partial void OnShowDebugChanged(bool value) => OnPropertyChanged(nameof(ViewText));
    partial void OnFilterTextChanged(string value) => ApplyFilter(firstPage: true);

    partial void OnTimeChanged(double value)
    {
        UpdateTexts();
        RefreshScore();
        if (!IsPlaying) RefreshLists(); // scrubbing
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded) return;
        await ReloadAsync();
    }

    /// <summary>Stands in for the replay folder in the tests, which have no game installation; null in the app.</summary>
    internal Func<IReadOnlyList<ReplayEntry>>? Lister { get; set; }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        IsLoading = true;
        Message = null;
        if (Replays.Count == 0) ListEmptyText = "Reading the replays folder…";
        try
        {
            var list = Lister is { } stub ? stub() : await Task.Run(_host.Replays.List);
            Replays.Clear();
            foreach (var e in list) Replays.Add(Row(e));
            ListEmptyText = list.Count == 0 ? "No replays to show." : null;
            _loaded = true;
            Summary = Lister is not null ? $"{list.Count} replay{(list.Count == 1 ? "" : "s")}"
                : _host.Replays.Folder is null
                ? "No game installation found, so there is no replays folder to read."
                : list.Count == 0
                    ? $"No replays in {_host.Replays.Folder}. The game saves them when replays are switched on in its settings."
                    : $"{list.Count} replay{(list.Count == 1 ? "" : "s")} in {_host.Replays.Folder}";
            if (Scene is null && Replays.Count > 0) Selected = Replays[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Summary = "The replays folder could not be read: " + Services.FriendlyError.Of(ex);
            ListEmptyText = Replays.Count == 0 ? "The folder could not be read." : null;
        }
        finally
        {
            IsLoading = false;
            ApplyFilter(firstPage: true);
        }
    }

    /// <summary>The list with the filter applied, from its first page (a new filter) or on the page in view.</summary>
    private void ApplyFilter(bool firstPage)
    {
        var words = FilterText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = words.Length == 0 ? Replays.ToList()
            : Replays.Where(r => words.All(w => r.Map.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                                               || r.Ship.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                                               || r.Type.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        Pages.Set(rows, firstPage);
        OnPropertyChanged(nameof(IsFilteredEmpty));
    }

    [RelayCommand]
    private void ClearFilter() => FilterText = "";

    /// <summary>Shows the page of the list that holds the selected replay (after a reload or a jump from elsewhere).</summary>
    public void ShowSelectedPage()
    {
        if (Selected is not { } s) return;
        var index = Pages.Items.ToList().IndexOf(s);
        if (index >= 0) Pages.PageIndex = index / Math.Max(1, Pages.PageSize);
    }

    private ReplayRow? _openRow;

    /// <summary>Rebuilds the list rows with the current map and ship names (game data loaded after the list).</summary>
    public void RefreshNames()
    {
        if (_openRow is { } open && Scene is not null)
        {
            var fresh = Row(open.Entry);
            Title = $"{fresh.Map} · {fresh.Type}";
            Subtitle = Subtitle.Replace(open.Ship, fresh.Ship);
            BattleMap = fresh.Map;
            YourShip = fresh.Ship;
            _openRow = fresh;
        }
        if (!_loaded) return;
        var selected = Selected?.Entry.Path;
        var rows = Replays.Select(r => Row(r.Entry)).ToList();
        Replays.Clear();
        foreach (var r in rows) Replays.Add(r);
        ApplyFilter(firstPage: false);
        Selected = Replays.FirstOrDefault(r => r.Entry.Path == selected);
    }

    /// <summary>A replay outside the game's replay folder (the --replay switch with a path), or null if it is not one.</summary>
    public ReplayRow? RowForFile(string path) => ReplayLibrary.ReadEntry(path) is { } e ? Row(e) : null;

    private ReplayRow Row(ReplayEntry e)
    {
        var ship = ShipName(e.PlayerVehicle);
        var type = BattleTypes.Label(BattleTypes.FromMatchGroup(e.MatchGroup), e.MatchGroup);
        return new ReplayRow(e, e.When.ToString("g", CultureInfo.CurrentCulture), BattleTypes.PrettyMapName(e.MapDisplayName), ship, type,
            (e.SizeBytes / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture) + " MB");
    }

    /// <summary>"PFSB599-Black-Jean-Bart" → the game's display name, found by the index part (PFSB599).</summary>
    private string ShipName(string vehicle)
    {
        var index = vehicle.Split('-', '_')[0];
        var data = _host.ShipData.Data?.Ships.FirstOrDefault(s => s.Name.StartsWith(index + "_", StringComparison.OrdinalIgnoreCase));
        return data?.DisplayName ?? vehicle.Replace('-', ' ');
    }

    private int _openRequest;
    private CancellationTokenSource? _opening;

    /// <summary>Stands in for reading the replay in the tests, which have no game installation; null in the app.</summary>
    internal Func<string, Task<(ReplayData Data, MapAssets Map)>>? Opener { get; set; }

    [RelayCommand]
    private async Task OpenAsync(ReplayRow? row)
    {
        row ??= Selected;
        if (row is null) return;
        // Opens can overlap (a double-click or Enter on another replay while one is still being read), and a short
        // replay overtakes a long one: only the replay asked for last is shown, whichever finishes first.
        var mine = ++_openRequest;
        // The replay asked for before is not read to its end for nothing: reading takes seconds and much memory.
        _opening?.Cancel();
        var reading = _opening = new CancellationTokenSource();
        Pause();
        IsOpening = true;
        Message = null;
        // A narrow window shows the map while the replay is read: its progress and its outcome are there.
        if (Part == ReplayPart.List) Part = ReplayPart.Map;
        try
        {
            var (data, map) = Opener is { } stub ? await stub(row.Entry.Path) : await _host.Replays.OpenAsync(row.Entry.Path, reading.Token);
            if (mine != _openRequest) return;
            var scene = ReplayScene.Build(data, map, id => _host.ShipData.FindById(id) is { } s ? (s.DisplayName, s.Species, s.IsTestShip) : null);
            Allies.Clear();
            Enemies.Clear();
            foreach (var s in scene.Ships.Where(s => s.Relation != 2).OrderByDescending(s => s.IsSelf).ThenBy(s => ClassOrder(s.Species)).ThenBy(s => s.ShipName))
                Allies.Add(new ReplayShipRow(s));
            foreach (var s in scene.Ships.Where(s => s.Relation == 2).OrderBy(s => ClassOrder(s.Species)).ThenBy(s => s.ShipName))
                Enemies.Add(new ReplayShipRow(s));
            _allChat = data.Chat.Select(c => ChatLine(c, scene)).ToList();
            ChatSummary = _allChat.Count == 0 ? "No chat in this replay." : "No messages yet.";
            Chat.Clear();
            RecentChat.Clear();
            Kills.Clear();
            row = Row(row.Entry); // map and ship names as known now (the list may have been built before the game data)
            _openRow = row;
            OpenPath = row.Entry.Path;
            Title = $"{row.Map} · {row.Type}";
            Subtitle = $"{Services.Anonymizer.Name(data.PlayerName)} in {row.Ship} · {row.WhenText} · {FormatTime(data.Duration)} recorded";
            Warning = data.Warnings.Count == 0 ? null : string.Join(" ", data.Warnings);
            FillBattleCard(data, row);
            Duration = Math.Max(1, data.Duration);
            Marks = TimelineMarks(scene, Duration);
            Scene = scene;
            Time = 0;
            RefreshLists(rebuild: true);
            UpdateTexts();
            RefreshScore();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (mine == _openRequest) Message = "This replay could not be opened: " + Services.FriendlyError.Of(ex);
        }
        catch (OperationCanceledException)
        {
            // Given up for the replay asked for after this one: nothing to show and nothing to report.
        }
        catch (Exception ex)
        {
            // Anything else from a damaged or unusual file: a message on the page, not the crash dialog.
            _host.Log.LogError(ex, "Replay {Path} could not be opened", row.Entry.Path);
            if (mine == _openRequest) Message = "This replay could not be opened: " + Services.FriendlyError.Of(ex);
        }
        finally
        {
            if (mine == _openRequest) IsOpening = false; // else the replay asked for after this one is still being read
            if (ReferenceEquals(_opening, reading)) _opening = null;
            reading.Dispose();
        }
    }

    /// <summary>The battle card: map, type and mode, date, own ship, length and outcome, game build.</summary>
    private void FillBattleCard(ReplayData data, ReplayRow row)
    {
        BattleMap = row.Map;
        BattleType = string.Join(" · ", new[] { row.Type, BattleTypes.ScenarioLabel(data.Scenario) }.Where(s => !string.IsNullOrEmpty(s)));
        BattleWhen = row.WhenShort;
        YourShip = row.Ship;
        // The outcome only as the game named it in the replay (its battle result); nothing where the recording stops before.
        ResultText = data.WinnerTeam is not int winner || data.SelfTeam < 0 ? "Not in the replay"
            : winner == data.SelfTeam ? "Victory"
            : winner >= 0 ? "Defeat"
            : "No winner named";
        LengthText = FormatTime(data.ResultAt ?? data.Duration);
        var build = data.ClientVersion?.Split(',').Select(p => p.Trim()).LastOrDefault();
        BuildText = string.IsNullOrEmpty(build) ? "—" : build;
    }

    private static IReadOnlyList<TimelineMark> TimelineMarks(ReplayScene scene, double duration) =>
        scene.Kills.Select(k =>
        {
            var own = k.KillerRelation == 0 || k.VictimRelation == 0;
            var level = k.KillerRelation is 0 or 1 ? "Ally" : k.KillerRelation == 2 ? "Enemy" : "";
            var tip = $"{FormatClock(scene.ClockAt(k.T)) ?? FormatTime(k.T)}  {k.Killer} sank {k.Victim}{(k.VictimShip.Length > 0 ? " (" + k.VictimShip + ")" : "")}";
            return new TimelineMark(Math.Clamp(k.T / duration, 0, 1), level, own, tip);
        }).ToList();

    private static ChatRow ChatLine(ReplayChat c, ReplayScene scene)
    {
        var ship = c.Sender is { } p ? scene.Ships.FirstOrDefault(s => s.Player == p) : null;
        return new ChatRow(c.T, FormatClock(scene.ClockAt(c.T)) ?? FormatTime(c.T),
            c.Sender is { } named ? Services.Anonymizer.Name(named.Name) : "Unknown player", c.Sender is { } pl ? Level(pl.Relation) : "",
            c.IsTeam ? "Team" : "All", c.Text, ship?.ShipName);
    }

    /// <summary>Jumps to a chat line (a little before it, so its context plays).</summary>
    public void JumpTo(float t)
    {
        if (Scene is null) return;
        Time = Math.Clamp(t - 3, 0, Duration);
        RefreshLists();
    }

    private static int ClassOrder(string species) => species switch
    {
        "AirCarrier" => 0, "Battleship" => 1, "Cruiser" => 2, "Destroyer" => 3, "Submarine" => 4, _ => 5,
    };

    [RelayCommand]
    private void PlayPause()
    {
        if (Scene is null) return;
        if (IsPlaying) { Pause(); return; }
        if (Time >= Duration - 0.5) Time = 0;
        IsPlaying = true;
        _clock.Restart();
        _timer.Start();
    }

    /// <summary>Leaving the page (or a battle switching to Live Battle) pauses playback.</summary>
    public void OnHidden()
    {
        if (IsPlaying) Pause();
    }

    private void Pause()
    {
        IsPlaying = false;
        _timer.Stop();
        RefreshLists();
    }

    [RelayCommand]
    private void SetSpeed(double speed) => Speed = speed;

    [RelayCommand]
    private void Skip(string seconds)
    {
        if (Scene is null || !double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) return;
        Time = Math.Clamp(Time + s, 0, Duration);
        RefreshLists();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (_host.Replays.Folder is { } f && Directory.Exists(f)) Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
    }

    [RelayCommand]
    private void ToggleFullView()
    {
        if (Scene is not null || IsFullView) IsFullView = !IsFullView;
    }

    private void Tick()
    {
        var dt = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        var next = Time + dt * Speed;
        if (next >= Duration)
        {
            Time = Duration;
            Pause();
            return;
        }
        Time = next;
        _lastListRefresh += dt;
        if (_lastListRefresh > 0.25)
        {
            _lastListRefresh = 0;
            RefreshLists();
        }
    }

    private void RefreshLists(bool rebuild = false)
    {
        if (Scene is not { } scene) return;
        var t = (float)Time;
        foreach (var r in Allies) r.Update(t);
        foreach (var r in Enemies) r.Update(t);
        var shown = scene.Kills.Where(k => k.T <= t).Reverse().ToList();
        if (rebuild || shown.Count != Kills.Count)
        {
            Kills.Clear();
            foreach (var k in shown)
                Kills.Add(new KillRow(FormatClock(scene.ClockAt(k.T)) ?? FormatTime(k.T), k.Killer, Level(k.KillerRelation), k.Victim, Level(k.VictimRelation), k.VictimShip));
            KillPages.Set(Kills.ToList(), firstPage: true); // the newest on top: the first page
            KillCountText = scene.Kills.Count == 0 ? "none in this replay" : Kills.Count == 0 ? "none yet" : $"{Kills.Count} so far";
        }

        // Chat up to now: the newest first in the list; the overlay keeps lines of the last 30 s (at most 6), oldest first as in the game.
        var said = _allChat.Count(c => c.T <= t);
        if (rebuild || said != Chat.Count)
        {
            Chat.Clear();
            foreach (var c in _allChat.Take(said)) Chat.Add(c);
            ChatPages.Set(Chat.Reverse().ToList(), firstPage: true);
            ChatCountText = _allChat.Count == 0 ? "none in this replay" : $"{said} of {_allChat.Count}";
        }
        var recent = _allChat.Take(said).Where(c => c.T > t - 30).TakeLast(6).ToList();
        if (!recent.SequenceEqual(RecentChat))
        {
            RecentChat.Clear();
            foreach (var c in recent) RecentChat.Add(c);
        }

        // Ships afloat, in the team heads of the ship list and beside the score.
        var alliesAfloat = Allies.Count(r => !r.IsDead);
        var enemiesAfloat = Enemies.Count(r => !r.IsDead);
        AllyAfloatText = $"{alliesAfloat}/{Allies.Count}";
        EnemyAfloatText = $"{enemiesAfloat}/{Enemies.Count}";
        var heads = (Ally: new ShipGroupRow("YOUR TEAM", false, $"{alliesAfloat} of {Allies.Count} afloat"),
                     Enemy: new ShipGroupRow("ENEMY TEAM", true, $"{enemiesAfloat} of {Enemies.Count} afloat"));
        if (rebuild || !ShipPages.Items.OfType<ShipGroupRow>().SequenceEqual([heads.Ally, heads.Enemy]))
        {
            var rows = new List<object> { heads.Ally };
            rows.AddRange(Allies);
            rows.Add(heads.Enemy);
            rows.AddRange(Enemies);
            ShipPages.Set(rows, firstPage: rebuild);
        }
    }

    /// <summary>
    /// The score of both teams and the state of every capture point at the moment shown, as the replay's battle state
    /// has them. Without a score in the replay (another battle type, an older recording) the score line stays away.
    /// </summary>
    private void RefreshScore()
    {
        if (Scene is not { } scene)
        {
            HasScore = false;
            if (Captures.Count > 0) Captures.Clear();
            return;
        }
        var data = scene.Data;
        var t = (float)Time;
        var self = data.SelfTeam;
        var enemyTeam = data.Scores.Select(s => s.Team).Concat(data.Zones.SelectMany(z => z.Owners.Select(o => o.Team)))
            .Where(team => team >= 0 && team != self).Distinct().ToList() is [var only] ? only : -1;
        int? ally = self >= 0 ? data.ScoreAt(self, t) : null;
        int? enemy = enemyTeam >= 0 ? data.ScoreAt(enemyTeam, t) : null;
        HasScore = ally is not null && enemy is not null;
        if (HasScore)
        {
            var c = CultureInfo.CurrentCulture;
            var win = data.WinScore ?? 0;
            AllyScoreText = ally!.Value.ToString("N0", c);
            EnemyScoreText = enemy!.Value.ToString("N0", c);
            AllyScoreFraction = win > 0 ? Math.Clamp(ally.Value / (double)win, 0, 1) : 0;
            EnemyScoreFraction = win > 0 ? Math.Clamp(enemy.Value / (double)win, 0, 1) : 0;
            ScoreTip = (win > 0 ? $"Team points at this moment; {win.ToString("N0", c)} win the battle. " : "Team points at this moment. ")
                + "Read from the battle state in the replay: points for capture points held, ships sunk and ships lost.";
        }

        string Side(int team) => team < 0 || self < 0 ? "" : team == self ? "Ally" : "Enemy";
        var rows = data.Zones.Where(z => z.Label.Length > 0 && t >= z.From && t <= z.To).OrderBy(z => z.Label, StringComparer.Ordinal).Select(z =>
        {
            var owner = Side(z.OwnerAt(t));
            var capture = z.CaptureAt(t);
            var invader = capture is { HasInvaders: true } cs ? Side(cs.InvaderTeam) : "";
            var progress = invader.Length > 0 ? Math.Round(capture!.Value.Progress, 2) : 0;
            var contested = invader.Length > 0 && capture!.Value.BothInside;
            var held = owner switch { "Ally" => "held by your team", "Enemy" => "held by the enemy", _ => "held by nobody" };
            var taking = invader.Length == 0 ? "" : $"; {(invader == "Ally" ? "your team" : "the enemy")} is taking it ({progress:P0}){(contested ? ", stopped: both teams inside" : "")}";
            return new CaptureRow(z.Label, owner, invader, progress, contested, $"Capture point {z.Label}: {held}{taking}");
        }).ToList();
        if (!rows.SequenceEqual(Captures))
        {
            Captures.Clear();
            foreach (var r in rows) Captures.Add(r);
        }
    }

    private static string Level(int relation) => relation switch { 0 => "Self", 1 => "Ally", 2 => "Enemy", _ => "" };

    private void UpdateTexts()
    {
        var t = (float)Time;
        TimeText = $"{FormatTime(t)} / {FormatTime((float)Duration)}";
        ClockText = Scene?.ClockAt(t) is float c ? FormatClock(c)! : Scene is null ? "" : FormatTime(t);
    }

    private static string FormatTime(float s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    private static string FormatTime(double s) => FormatTime((float)s);

    private static string? FormatClock(float? left) => left is float l ? FormatTime(l) : null;
}
