using System.IO;
using System.Net.Http;
using Microsoft.Extensions.Logging;

namespace Foretop.App.Services;

/// <summary>What to do with an unexpected error on the UI thread.</summary>
public enum ErrorAction
{
    /// <summary>Log it and show the error box.</summary>
    Show,

    /// <summary>Log it and show the box that also offers to close Foretop: errors keep coming.</summary>
    OfferExit,

    /// <summary>Log it; no box (one is open, or this same error was shown a moment ago).</summary>
    LogOnly,

    /// <summary>Only count it: this error repeats so fast that logging every one would flood the log.</summary>
    Count,
}

/// <param name="Action">What to do with this error.</param>
/// <param name="NotLogged">Earlier errors of the same kind that were only counted; to be mentioned in the log now.</param>
public readonly record struct ErrorDecision(ErrorAction Action, int NotLogged);

/// <summary>
/// Keeps unexpected UI errors from piling up. A timer or a drawing step that fails again and again would otherwise
/// open one message box per failure, each on top of the last, and write a log entry per failure. The same error is
/// shown once a minute at most, logged <see cref="LoggedPerMinute"/> times a minute at most, no box opens while
/// another is open, and the third box within a minute offers to close Foretop.
/// </summary>
public sealed class UnhandledErrorGate(Func<DateTime>? clock = null)
{
    public const int LoggedPerMinute = 20;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);
    private readonly Dictionary<string, Seen> _seen = [];
    private readonly List<DateTime> _boxes = [];

    private sealed class Seen
    {
        public DateTime WindowStart;
        public int Logged;
        public int NotLogged;
    }

    /// <summary>True while an error box is open. Set by the caller around the box.</summary>
    public bool IsShowing { get; set; }

    public ErrorDecision Next(Exception error)
    {
        var now = _clock();
        if (_seen.Count > 100) // other kinds of errors from long ago
            foreach (var old in _seen.Where(p => now - p.Value.WindowStart >= Window).Select(p => p.Key).ToList()) _seen.Remove(old);

        var key = error.GetType().FullName + "|" + error.Message;
        var known = _seen.TryGetValue(key, out var seen);
        if (!known || now - seen!.WindowStart >= Window)
        {
            var notLogged = seen?.NotLogged ?? 0;
            _seen[key] = new Seen { WindowStart = now, Logged = 1 };
            if (IsShowing) return new ErrorDecision(ErrorAction.LogOnly, notLogged);
            _boxes.RemoveAll(t => now - t >= Window);
            _boxes.Add(now);
            return new ErrorDecision(_boxes.Count >= 3 ? ErrorAction.OfferExit : ErrorAction.Show, notLogged);
        }
        if (seen.Logged >= LoggedPerMinute)
        {
            seen.NotLogged++;
            return new ErrorDecision(ErrorAction.Count, 0);
        }
        seen.Logged++;
        return new ErrorDecision(ErrorAction.LogOnly, 0);
    }
}

/// <summary>
/// The sentence shown to the user for an error. Messages of .NET's network and file errors name sockets, error codes
/// and type names; this says what happened in plain words. Foretop's own errors (API, game data, replays) already
/// carry a sentence written for the user and are passed through. The full error always goes to the log.
/// </summary>
public static class FriendlyError
{
    public static string Of(Exception error)
    {
        // The reason is often inside: a task that failed, or a request error that wraps a socket error.
        var e = error is AggregateException { InnerExceptions.Count: 1 } a ? a.InnerExceptions[0] : error;
        return e switch
        {
            OperationCanceledException => "It took too long and was stopped.",
            TimeoutException => "There was no answer in time.",
            HttpRequestException { StatusCode: { } status } => $"The server answered with an error ({(int)status}).",
            HttpRequestException => "The server could not be reached. Check the internet connection.",
            System.Text.Json.JsonException => "The answer could not be read: it was not in the expected form.",
            Microsoft.Data.Sqlite.SqliteException s => $"Foretop's database could not be read or written (SQLite error {s.SqliteErrorCode}).",
            UnauthorizedAccessException => "Windows refused access to a file or folder. " + e.Message,
            FileNotFoundException or DirectoryNotFoundException => "A file or folder was not found. " + e.Message,
            _ => e.Message,
        };
    }
}

public static class BackgroundWork
{
    /// <summary>
    /// For work that is started and not awaited. An error in it is logged when it happens; without this it would
    /// surface only when the garbage collector finds the abandoned task, or never.
    /// </summary>
    public static void LogFailure(this Task task, ILogger log, string what) =>
        task.ContinueWith(t => log.LogError(t.Exception!.GetBaseException(), "{What} failed", what),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
