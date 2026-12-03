using Foretop.App.Services;
using Foretop.Core.Updates;

namespace Foretop.App.Tests;

[Collection("App")]
public class UpdateServiceTests(AppFixture app)
{
    /// <summary>A release file as GitHub would answer, for the development feed (no network in tests).</summary>
    private string Feed(string version)
    {
        var file = Path.Combine(app.DataDir, "feed-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        File.WriteAllText(file, $$"""
            {"tag_name":"v{{version}}","name":"Foretop {{version}}","body":"- A change","html_url":"https://github.com/herades-sys/Foretop/releases/tag/v{{version}}",
             "published_at":"2026-12-01T10:00:00Z","assets":[]}
            """);
        return file;
    }

    [Fact]
    public Task A_check_that_fails_keeps_the_update_found_before_and_does_not_count_as_checked() => app.OnUi(async () =>
    {
        var feed = Feed("99.0.0");
        var updates = new UpdateService(app.Host);
        updates.Start(enabled: false, feed);

        await updates.CheckAsync();
        Assert.Equal(new Version(99, 0, 0), updates.Available!.Version);
        Assert.True(updates.ShowNotice);
        var checkedAt = updates.LastChecked;
        Assert.NotNull(checkedAt);

        // The network is gone (here: the feed cannot be read). Before, the notice disappeared and no check ran for a day.
        File.Delete(feed);
        await updates.CheckAsync();
        Assert.Equal(UpdateCheckOutcome.Failed, updates.LastOutcome);
        Assert.Equal(new Version(99, 0, 0), updates.Available!.Version);
        Assert.True(updates.ShowNotice);
        Assert.Equal(checkedAt, updates.LastChecked);
        Assert.Contains("99.0.0", updates.StatusText);
        Assert.Contains("still offered", updates.StatusText);

        // An answer that says "nothing newer" does take the notice away.
        File.WriteAllText(feed, File.ReadAllText(Feed("0.0.1")));
        await updates.CheckAsync();
        Assert.Equal(UpdateCheckOutcome.UpToDate, updates.LastOutcome);
        Assert.Null(updates.Available);
        Assert.False(updates.ShowNotice);
    });

    [Fact]
    public Task A_check_that_fails_with_nothing_known_shows_only_the_reason() => app.OnUi(async () =>
    {
        var updates = new UpdateService(app.Host);
        updates.Start(enabled: false, Path.Combine(app.DataDir, "no-such-feed.json"));

        await updates.CheckAsync();

        Assert.Equal(UpdateCheckOutcome.Failed, updates.LastOutcome);
        Assert.Null(updates.Available);
        Assert.DoesNotContain("still offered", updates.StatusText);
    });

    [Fact]
    public Task After_an_installation_that_did_not_happen_the_next_start_says_so() => app.OnUi(async () =>
    {
        // The previous run closed to install 99.0.0; this run is still the old version.
        const string log = @"C:\Users\x\AppData\Local\Foretop\updates\Foretop-99.0.0-x64.install.log";
        app.Host.Kv.Set(PendingInstall.Key, new PendingInstall(new Version(99, 0, 0), log).Serialize());
        var updates = new UpdateService(app.Host);

        updates.Start(enabled: false, Feed("99.0.0"));

        Assert.Contains("99.0.0", updates.InstallNote);
        Assert.Contains(AppInfo.Version, updates.InstallNote);
        Assert.Contains(log, updates.InstallNote);
        Assert.Equal("", app.Host.Kv.Get(PendingInstall.Key)?.Value); // told once, not at every start
        Assert.False(updates.IsPanelOpen);

        // The same update is offered again: the panel opens by itself, with the reason in it.
        await updates.CheckAsync();
        Assert.True(updates.IsPanelOpen);

        var next = new UpdateService(app.Host);
        next.Start(enabled: false, feedFile: null);
        Assert.Null(next.InstallNote);
    });

    [Fact]
    public Task After_an_installation_that_worked_nothing_is_reported() => app.OnUi(() =>
    {
        app.Host.Kv.Set(PendingInstall.Key, new PendingInstall(Version.Parse(AppInfo.Version), @"C:\x\install.log").Serialize());
        var updates = new UpdateService(app.Host);

        updates.Start(enabled: false, feedFile: null);

        Assert.Null(updates.InstallNote);
        Assert.Equal("", app.Host.Kv.Get(PendingInstall.Key)?.Value);
    });

    [Fact]
    public Task Cancelling_is_offered_only_while_a_download_runs() => app.OnUi(() =>
    {
        var updates = new UpdateService(app.Host);
        Assert.False(updates.CancelDownloadCommand.CanExecute(null));
        Assert.True(updates.InstallCommand.CanExecute(null));
    });
}
