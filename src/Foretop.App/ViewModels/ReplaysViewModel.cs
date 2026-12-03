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

public sealed record ReplayRow(ReplayEntry Entry, string WhenText, string Map, string Ship, string Type, string SizeText);

/// <summary>One line of the team lists beside the minimap, refreshed while the replay plays.</summary>
public sealed partial class ReplayShipRow(SceneShip ship) : ObservableObject
{
    public SceneShip Ship { get; } = ship;
    public string Name => Services.Anonymizer.Name(Ship.Player.Name);
    public string ShipName => Ship.ShipName + (Ship.IsTestShip ? " (test ship)" : "");
    public bool IsSelf => Ship.IsSelf;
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

/// <summary>A chat line; Channel is "Team" or "All". Clicking it jumps to its time.</summary>
public sealed record ChatRow(float T, string TimeText, string Sender, string SenderLevel, string Channel, string Text, string? SenderShip);

public sealed record KillRow(string TimeText, string Killer, string KillerLevel, string Victim, string VictimLevel, string VictimShip);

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

    public ObservableCollection<ReplayRow> Replays { get; } = [];
    public ObservableCollection<ReplayShipRow> Allies { get; } = [];
    public ObservableCollection<ReplayShipRow> Enemies { get; } = [];
    public ObservableCollection<KillRow> Kills { get; } = [];
    public ObservableCollection<ChatRow> Chat { get; } = [];
    /// <summary>The last few lines, shown over the minimap like the in-game chat.</summary>
    public ObservableCollection<ChatRow> RecentChat { get; } = [];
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

    public bool HasScene => Scene is not null;

    /// <summary>The team lists beside the map: with a replay open, outside full view.</summary>
    public bool ShowTeams => HasScene && !IsFullView;

    partial void OnSceneChanged(ReplayScene? value)
    {
        OnPropertyChanged(nameof(HasScene));
        OnPropertyChanged(nameof(ShowTeams));
    }

    partial void OnIsFullViewChanged(bool value) => OnPropertyChanged(nameof(ShowTeams));

    partial void OnTimeChanged(double value)
    {
        UpdateTexts();
        if (!IsPlaying) RefreshLists(); // scrubbing
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded) return;
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        IsLoading = true;
        Message = null;
        if (Replays.Count == 0) ListEmptyText = "Reading the replays folder…";
        try
        {
            var list = await Task.Run(_host.Replays.List);
            Replays.Clear();
            foreach (var e in list) Replays.Add(Row(e));
            ListEmptyText = list.Count == 0 ? "No replays to show." : null;
            _loaded = true;
            Summary = _host.Replays.Folder is null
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
        }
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
            _openRow = fresh;
        }
        if (!_loaded) return;
        var selected = Selected?.Entry.Path;
        var rows = Replays.Select(r => Row(r.Entry)).ToList();
        Replays.Clear();
        foreach (var r in rows) Replays.Add(r);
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
            row = Row(row.Entry); // map and ship names as known now (the list may have been built before the game data)
            _openRow = row;
            Title = $"{row.Map} · {row.Type}";
            Subtitle = $"{Services.Anonymizer.Name(data.PlayerName)} in {row.Ship} · {row.WhenText} · {FormatTime(data.Duration)} recorded";
            Warning = data.Warnings.Count == 0 ? null : string.Join(" ", data.Warnings);
            Duration = Math.Max(1, data.Duration);
            Scene = scene;
            Time = 0;
            RefreshLists();
            UpdateTexts();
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

    private void RefreshLists()
    {
        if (Scene is not { } scene) return;
        var t = (float)Time;
        foreach (var r in Allies) r.Update(t);
        foreach (var r in Enemies) r.Update(t);
        var shown = scene.Kills.Where(k => k.T <= t).Reverse().ToList();
        if (shown.Count != Kills.Count)
        {
            Kills.Clear();
            foreach (var k in shown)
                Kills.Add(new KillRow(FormatClock(scene.ClockAt(k.T)) ?? FormatTime(k.T), k.Killer, Level(k.KillerRelation), k.Victim, Level(k.VictimRelation), k.VictimShip));
        }

        // Chat up to now, oldest first as in the game; the overlay keeps lines of the last 30 s (at most 6).
        var said = _allChat.Count(c => c.T <= t);
        if (said != Chat.Count)
        {
            Chat.Clear();
            foreach (var c in _allChat.Take(said)) Chat.Add(c);
        }
        var recent = _allChat.Take(said).Where(c => c.T > t - 30).TakeLast(6).ToList();
        if (!recent.SequenceEqual(RecentChat))
        {
            RecentChat.Clear();
            foreach (var c in recent) RecentChat.Add(c);
        }
    }

    private static string Level(int relation) => relation switch { 0 => "Self", 1 => "Ally", 2 => "Enemy", _ => "" };

    private void UpdateTexts()
    {
        var t = (float)Time;
        TimeText = $"{FormatTime(t)} / {FormatTime((float)Duration)}";
        ClockText = Scene?.ClockAt(t) is float c ? FormatClock(c)! : "";
    }

    private static string FormatTime(float s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    private static string? FormatClock(float? left) => left is float l ? FormatTime(l) : null;
}
