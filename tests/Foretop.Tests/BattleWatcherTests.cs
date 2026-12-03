using Foretop.Core.Game;
using Microsoft.Extensions.Logging;

namespace Foretop.Tests;

/// <summary>The watcher's look at the arena file, without a running game (the loop itself needs the game process).</summary>
public class BattleWatcherTests
{
    private const string Arena = """
        {"matchGroup":"pvp","mapDisplayName":"42_Neighbors","playerName":"Me","dateTime":"19.12.2026 17:47:18",
         "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"},{"shipId":2,"relation":2,"id":2,"name":"Enemy"}]}
        """;

    /// <summary>A game folder with a replays folder; returns the folder and the place of the arena file.</summary>
    private static (string Root, string ArenaFile) NewGameFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "foretop-tests", "watch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "replays"));
        return (root, Path.Combine(root, "replays", GameLocator.ArenaFileName));
    }

    /// <summary>The game was started five minutes ago: the arena file written now belongs to it.</summary>
    private static GameProcessInfo Game(string root) => new("", root, DateTime.Now.AddMinutes(-5));

    private sealed class ListLogger : ILogger<BattleWatcher>
    {
        public List<(LogLevel Level, string Text)> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public void A_running_battle_is_found_again_after_detection_was_switched_off_and_on()
    {
        var (root, arenaFile) = NewGameFolder();
        File.WriteAllText(arenaFile, Arena);
        using var watcher = new BattleWatcher(() => root);
        var started = 0;
        var ended = 0;
        watcher.BattleStarted += _ => started++;
        watcher.BattleEnded += () => ended++;

        watcher.CheckArenaFile(root, Game(root));
        watcher.CheckArenaFile(root, Game(root)); // the next tick: same battle, nothing new
        Assert.Equal(WatcherState.InBattle, watcher.Status.State);
        Assert.Equal(1, started);

        // Detection off: before, the battle stayed remembered, so switching it on again found "nothing new" and the
        // status stayed at "Stopped" until the next battle.
        watcher.Stop();
        Assert.Equal(WatcherState.Stopped, watcher.Status.State);
        Assert.Null(watcher.Current);
        Assert.Equal(0, ended); // the battle itself goes on

        watcher.CheckArenaFile(root, Game(root)); // what the loop does after detection is switched on again
        Assert.Equal(WatcherState.InBattle, watcher.Status.State);
        Assert.NotNull(watcher.Current);
        Assert.Equal(2, started);
    }

    [Fact]
    public void An_arena_file_that_cannot_be_read_is_reported_once_and_read_again_when_it_changes()
    {
        var (root, arenaFile) = NewGameFolder();
        File.WriteAllText(arenaFile, """{"matchGroup":"pvp"}"""); // no roster: never parses
        var log = new ListLogger();
        using var watcher = new BattleWatcher(() => root, log);
        var started = 0;
        watcher.BattleStarted += _ => started++;

        // Before, every tick read the file five times and wrote a warning (about 1,300 lines an hour).
        var sw = System.Diagnostics.Stopwatch.StartNew();
        watcher.CheckArenaFile(root, Game(root));
        var first = sw.Elapsed;
        sw.Restart();
        for (var i = 0; i < 5; i++) watcher.CheckArenaFile(root, Game(root));
        Assert.Single(log.Lines, l => l.Level == LogLevel.Warning);
        Assert.Contains("no vehicles array", log.Lines.Single(l => l.Level == LogLevel.Warning).Text);
        Assert.True(sw.Elapsed < first, $"five more ticks took {sw.Elapsed.TotalMilliseconds:0} ms, the first read {first.TotalMilliseconds:0} ms");
        Assert.Equal(0, started);

        // The game writes the roster: the file changed, so it is read at once.
        File.WriteAllText(arenaFile, Arena);
        watcher.CheckArenaFile(root, Game(root));
        Assert.Equal(1, started);
        Assert.Equal(WatcherState.InBattle, watcher.Status.State);
        Assert.Single(log.Lines, l => l.Level == LogLevel.Warning);
    }
}
