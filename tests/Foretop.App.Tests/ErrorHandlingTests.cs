using System.Net;
using System.Net.Http;
using Foretop.App.Services;
using Microsoft.Extensions.Logging;

namespace Foretop.App.Tests;

public class UnhandledErrorGateTests
{
    private DateTime _now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    private UnhandledErrorGate Gate() => new(() => _now);

    [Fact]
    public void An_error_is_shown_once_and_its_repeats_within_a_minute_are_only_logged()
    {
        var gate = Gate();

        Assert.Equal(new ErrorDecision(ErrorAction.Show, 0), gate.Next(new InvalidOperationException("drawing failed")));
        _now += TimeSpan.FromSeconds(1);
        Assert.Equal(ErrorAction.LogOnly, gate.Next(new InvalidOperationException("drawing failed")).Action);

        // Another error is not held back by the first.
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("something else")).Action);

        // After a minute the first one is shown again.
        _now += TimeSpan.FromSeconds(61);
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("drawing failed")).Action);
    }

    [Fact]
    public void No_second_box_opens_while_one_is_open()
    {
        var gate = Gate();
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("one")).Action);
        gate.IsShowing = true;

        Assert.Equal(ErrorAction.LogOnly, gate.Next(new InvalidOperationException("two")).Action);

        gate.IsShowing = false;
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("three")).Action);
    }

    [Fact]
    public void The_third_box_within_a_minute_offers_to_close_Foretop()
    {
        var gate = Gate();
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("one")).Action);
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("two")).Action);
        Assert.Equal(ErrorAction.OfferExit, gate.Next(new InvalidOperationException("three")).Action);

        // Errors far apart never get there.
        _now += TimeSpan.FromMinutes(5);
        Assert.Equal(ErrorAction.Show, gate.Next(new InvalidOperationException("four")).Action);
    }

    [Fact]
    public void An_error_that_repeats_very_fast_does_not_flood_the_log_and_the_count_is_reported_later()
    {
        var gate = Gate();
        var logged = 0;
        for (var i = 0; i < 500; i++)
            if (gate.Next(new InvalidOperationException("every frame")).Action != ErrorAction.Count) logged++;
        Assert.Equal(UnhandledErrorGate.LoggedPerMinute, logged);

        _now += TimeSpan.FromSeconds(61);
        var next = gate.Next(new InvalidOperationException("every frame"));
        Assert.Equal(ErrorAction.Show, next.Action);
        Assert.Equal(500 - UnhandledErrorGate.LoggedPerMinute, next.NotLogged);
    }
}

public class FriendlyErrorTests
{
    [Fact]
    public void Network_and_format_errors_are_said_in_plain_words()
    {
        Assert.Equal("The server could not be reached. Check the internet connection.",
            FriendlyError.Of(new HttpRequestException("No such host is known. (api.worldofwarships.eu:443)")));
        Assert.Equal("The server answered with an error (503).",
            FriendlyError.Of(new HttpRequestException("Response status code does not indicate success", null, HttpStatusCode.ServiceUnavailable)));
        Assert.Equal("It took too long and was stopped.", FriendlyError.Of(new TaskCanceledException()));
        Assert.DoesNotContain("LineNumber", FriendlyError.Of(new System.Text.Json.JsonException("'<' is an invalid start of a value. LineNumber: 0")));
    }

    [Fact]
    public void An_error_written_for_the_user_is_passed_on_as_it_is()
    {
        Assert.Equal("The application ID is not valid.", FriendlyError.Of(new InvalidOperationException("The application ID is not valid.")));
        // The one reason inside a failed task is what is shown, not "One or more errors occurred".
        Assert.Equal("The replay is damaged.", FriendlyError.Of(new AggregateException(new InvalidDataException("The replay is damaged."))));
    }
}

public class BackgroundWorkTests
{
    private sealed class Captured : ILogger
    {
        public readonly List<(LogLevel Level, string Text, Exception? Error)> Entries = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries) Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }

    [Fact]
    public async Task Work_nobody_awaits_has_its_error_logged()
    {
        var log = new Captured();
        var work = new TaskCompletionSource();

        work.Task.LogFailure(log, "Loading the ship list");
        work.SetException(new InvalidOperationException("no answer"));
        for (var i = 0; i < 100 && log.Entries.Count == 0; i++) await Task.Delay(20);

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("Loading the ship list failed", entry.Text);
        Assert.Equal("no answer", entry.Error!.Message);
    }

    [Fact]
    public async Task Work_that_succeeds_or_is_cancelled_logs_nothing()
    {
        var log = new Captured();

        Task.CompletedTask.LogFailure(log, "Done");
        Task.FromCanceled(new CancellationToken(true)).LogFailure(log, "Cancelled");
        await Task.Delay(100);

        Assert.Empty(log.Entries);
    }
}

public class DevSwitchesTests
{
    [Fact]
    public void A_build_without_development_switches_does_not_act_on_them_and_names_them()
    {
        string[] args = ["--data-dir", @"C:\x", "--minimized", "--snapshot", "out.png", "--update-feed", "feed.json"];

        // The tests run against either kind of build; the released one is built without the switches.
        Assert.Equal(DevSwitches.Compiled, DevSwitches.Has(args, "--snapshot"));
        Assert.Equal(DevSwitches.Compiled ? "feed.json" : null, DevSwitches.Value(args, "--update-feed"));
        Assert.Equal(DevSwitches.Compiled ? [] : new[] { "--snapshot", "--update-feed" }, DevSwitches.Ignored(args));
    }

    [Fact]
    public void The_switches_of_every_build_are_never_reported_as_ignored()
    {
        Assert.Empty(DevSwitches.Ignored(["--minimized", "--anonymize", "--software", "--data-dir", @"C:\x", ShipDataExtraction.Switch]));
    }
}

[Collection("App")]
public class FileLoggerWriterTests(AppFixture app)
{
    [Fact]
    public void A_log_entry_that_cannot_be_written_does_not_stop_the_ones_after_it()
    {
        var dir = Path.Combine(app.DataDir, "log-" + Guid.NewGuid().ToString("N")[..8]);
        var file = Path.Combine(dir, $"foretop-{DateTime.Now:yyyyMMdd}.log");
        using (var provider = new FileLoggerProvider(dir, LogLevel.Information))
        {
            var log = provider.CreateLogger("Test");
            // A folder where today's file belongs: Windows refuses the write with "access denied", which is not an
            // IOException. That used to end the writer for good.
            Directory.CreateDirectory(file);
            log.LogInformation("first");
            Thread.Sleep(500); // the writer runs on its own task
            Directory.Delete(file);
            log.LogInformation("second");
        }

        var lines = File.ReadAllLines(file);
        Assert.Equal(2, lines.Length);
        Assert.Contains("1 log entries before this one could not be written", lines[0]);
        Assert.Contains("second", lines[1]);
    }
}
