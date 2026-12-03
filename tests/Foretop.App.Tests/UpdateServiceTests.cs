using System.Security.Cryptography;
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

    /// <summary>
    /// A release 99.0.0 as a development feed whose files are local: an installer (bytes only; it is never run here)
    /// and, when <paramref name="signer"/> is given, the signature file made with that key.
    /// </summary>
    private string SignedFeed(ECDsa? signer, out byte[] installer)
    {
        var dir = Path.Combine(app.DataDir, "release-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var msi = Path.Combine(dir, "Foretop-99.0.0-x64.msi");
        installer = RandomNumberGenerator.GetBytes(4096);
        File.WriteAllBytes(msi, installer);
        var sha = Convert.ToHexStringLower(SHA256.HashData(installer));
        var assets = $$"""{"name":"Foretop-99.0.0-x64.msi","browser_download_url":"{{new Uri(msi).AbsoluteUri}}","size":4096,"digest":"sha256:{{sha}}"}""";
        if (signer is not null)
        {
            var sig = msi + UpdateSignature.FileSuffix;
            File.WriteAllText(sig, Convert.ToBase64String(signer.SignData(UpdateSignature.Message("Foretop-99.0.0-x64.msi", sha), HashAlgorithmName.SHA256)) + "\n");
            assets += $$""",{"name":"Foretop-99.0.0-x64.msi.sig","browser_download_url":"{{new Uri(sig).AbsoluteUri}}","size":89}""";
        }
        var feed = Path.Combine(dir, "feed.json");
        File.WriteAllText(feed, $$"""{"tag_name":"v99.0.0","name":"Foretop 99.0.0","body":"- A change","assets":[{{assets}}]}""");
        return feed;
    }

    private static string PublicKey(ECDsa key)
    {
        var q = key.ExportParameters(false).Q;
        return Convert.ToBase64String([.. q.X!, .. q.Y!]);
    }

    private string DownloadedInstaller => Path.Combine(app.DataDir, "updates", "Foretop-99.0.0-x64.msi");

    /// <summary>No download left from another test: each one starts without the file.</summary>
    private void ForgetDownload()
    {
        if (File.Exists(DownloadedInstaller)) File.Delete(DownloadedInstaller);
    }

    [Fact]
    public Task An_update_signed_by_the_publisher_is_downloaded_and_checked() => app.OnUi(async () =>
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var updates = new UpdateService(app.Host) { PublisherKey = PublicKey(publisher) };
        updates.Start(enabled: false, SignedFeed(publisher, out var installer));
        await updates.CheckAsync();
        var release = updates.Available!;
        ForgetDownload();

        // Only the part before Foretop closes: the installer is not run in a test.
        var file = await updates.FetchVerifiedAsync(release, release.Msi!, CancellationToken.None);

        Assert.Equal(DownloadedInstaller, file);
        Assert.Equal(installer, File.ReadAllBytes(file));
    });

    [Fact]
    public Task An_update_without_the_publishers_signature_is_not_even_downloaded() => app.OnUi(async () =>
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var someoneElse = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        foreach (var signer in new[] { null, someoneElse })
        {
            var updates = new UpdateService(app.Host) { PublisherKey = PublicKey(publisher) };
            updates.Start(enabled: false, SignedFeed(signer, out _));
            await updates.CheckAsync();
            var release = updates.Available!;
            ForgetDownload();

            // GitHub's checksum matches in both cases: it says nothing about who published the file.
            var refused = await Assert.ThrowsAsync<UpdateSignatureException>(() => updates.FetchVerifiedAsync(release, release.Msi!, CancellationToken.None));

            Assert.Contains(signer is null ? "carries no signature" : "not that of Foretop's publisher", refused.Message);
            Assert.False(File.Exists(DownloadedInstaller));
            Assert.False(File.Exists(DownloadedInstaller + ".part"));
        }
    });

    [Fact]
    public Task A_build_without_a_publisher_key_installs_no_update() => app.OnUi(async () =>
    {
        using var anyone = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var updates = new UpdateService(app.Host) { PublisherKey = "" };
        updates.Start(enabled: false, SignedFeed(anyone, out _));
        await updates.CheckAsync();
        var release = updates.Available!;
        ForgetDownload();

        var refused = await Assert.ThrowsAsync<UpdateSignatureException>(() => updates.FetchVerifiedAsync(release, release.Msi!, CancellationToken.None));

        Assert.Contains("carries no publisher key", refused.Message);
        Assert.False(File.Exists(DownloadedInstaller));
    });

    [Fact]
    public Task Cancelling_is_offered_only_while_a_download_runs() => app.OnUi(() =>
    {
        var updates = new UpdateService(app.Host);
        Assert.False(updates.CancelDownloadCommand.CanExecute(null));
        Assert.True(updates.InstallCommand.CanExecute(null));
    });
}
