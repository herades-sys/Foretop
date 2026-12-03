using System.Net;
using Foretop.Core.Updates;

namespace Foretop.Tests;

public class UpdateCheckerTests
{
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "github_release_latest.json"));

    [Fact]
    public void Real_release_json_gives_version_assets_and_digests()
    {
        var r = UpdateChecker.ParseRelease(Fixture)!;
        Assert.Equal(new Version(1, 3, 0), r.Version);
        Assert.Equal("v1.3.0", r.Tag);
        Assert.Equal("Foretop-1.3.0-x64.msi", r.Msi!.Name);
        Assert.Equal("a736e3e9927b2efeaba58f3e1b4c4d67edcdefd6a35b01b48b673c99deb63a43", r.Msi.Sha256);
        Assert.StartsWith("https://github.com/herades-sys/Foretop/releases/download/v1.3.0/", r.Msi.Url);
        Assert.Equal("Foretop-1.3.0-portable-x64.zip", r.Zip!.Name);
        Assert.Contains("Sidebar can collapse", r.Notes);
        Assert.Equal("https://github.com/herades-sys/Foretop/releases/tag/v1.3.0", r.PageUrl);
    }

    [Theory]
    [InlineData("v1.3.0", "1.3.0")]
    [InlineData("1.3", "1.3.0")]
    [InlineData("v2.0.1+abc", "2.0.1")]
    [InlineData("1.4.0-beta", "1.4.0")]
    public void Versions_parse(string text, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseVersion(text));

    [Theory]
    [InlineData("1.3.1", "1.3.0", true)]
    [InlineData("1.3.0", "1.3.0+75685a9", false)] // the app's own informational version carries the commit
    [InlineData("1.2.9", "1.3.0", false)]
    [InlineData("2.0.0", "1.10.0", true)]
    public void Newer_is_by_number(string candidate, string current, bool newer) =>
        Assert.Equal(newer, UpdateChecker.IsNewer(Version.Parse(candidate), current));

    [Fact]
    public void Drafts_and_prereleases_are_ignored()
    {
        Assert.Null(UpdateChecker.ParseRelease("""{"tag_name":"v9.0.0","draft":true,"assets":[]}"""));
        Assert.Null(UpdateChecker.ParseRelease("""{"tag_name":"v9.0.0","prerelease":true,"assets":[]}"""));
        Assert.Null(UpdateChecker.ParseRelease("not json"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"tag_name\":\"v9.0.0\"}]")]
    [InlineData("\"rate limited\"")]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("{\"tag_name\":9}")]
    public void Valid_json_that_is_not_a_release_is_no_release(string json) => Assert.Null(UpdateChecker.ParseRelease(json));

    [Fact]
    public void Assets_of_an_unexpected_form_are_skipped_or_read_without_size()
    {
        var r = UpdateChecker.ParseRelease("""
            {"tag_name":"v9.0.0","draft":"no","assets":[1,"x",null,[],
              {"name":"Foretop-9.0.0-x64.msi","browser_download_url":"https://github.com/x/y.msi","size":"big","digest":7}]}
            """)!;
        Assert.Equal(new Version(9, 0, 0), r.Version);
        Assert.Equal(0, r.Msi!.Size);
        Assert.Null(r.Msi.Sha256);
        Assert.Null(r.Zip);
    }

    private sealed class Stub(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public Uri? Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Check_reports_available_up_to_date_and_private()
    {
        var ok = new Stub(HttpStatusCode.OK, Fixture);
        var checker = new UpdateChecker(new HttpClient(ok));
        Assert.Equal(UpdateCheckOutcome.Available, (await checker.CheckAsync("1.2.1")).Outcome);
        Assert.Equal("https://api.github.com/repos/herades-sys/Foretop/releases/latest", ok.Asked!.ToString());
        Assert.Equal(UpdateCheckOutcome.UpToDate, (await checker.CheckAsync("1.3.0")).Outcome);

        var hidden = new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.NotFound, "{}")));
        Assert.Equal(UpdateCheckOutcome.NotReachable, (await hidden.CheckAsync("1.3.0")).Outcome);
    }

    [Theory]
    [InlineData("https://github.com/herades-sys/Foretop/releases/download/v1.6.0/Foretop-1.6.0-x64.msi", "abc", false, null)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1/2", "abc", false, null)]
    [InlineData("https://github.com/x/y.msi", null, false, "no checksum")]
    [InlineData("https://github.com/x/y.msi", "", false, "no checksum")]
    [InlineData("http://github.com/x/y.msi", "abc", false, "not on GitHub")]
    [InlineData("https://github.com.evil.example/x.msi", "abc", false, "not on GitHub")]
    [InlineData("https://example.com/Foretop.msi", "abc", false, "not on GitHub")]
    [InlineData("file:///C:/temp/Foretop.msi", "abc", false, "local file")]
    [InlineData("file:///C:/temp/Foretop.msi", "abc", true, null)]
    [InlineData("not a url", "abc", false, "not valid")]
    public void Update_downloads_need_a_checksum_and_github(string url, string? sha, bool feed, string? refusal)
    {
        var asset = new ReleaseAsset("Foretop-9.9.9-x64.msi", url, 1, sha);
        if (refusal is null) Assert.NotNull(UpdateChecker.CheckDownload(asset, feed));
        else Assert.Contains(refusal, Assert.Throws<InvalidDataException>(() => UpdateChecker.CheckDownload(asset, feed)).Message);
    }

    [Fact]
    public async Task Only_an_answer_from_GitHub_counts_as_a_check()
    {
        // A failed check must not hide an update found earlier, nor count as "checked today".
        var ok = new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.OK, Fixture)));
        Assert.True((await ok.CheckAsync("1.2.1")).Answered);
        Assert.True((await ok.CheckAsync("1.3.0")).Answered);
        foreach (var code in new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway })
            Assert.False((await new UpdateChecker(new HttpClient(new Stub(code, "{}"))).CheckAsync("1.3.0")).Answered);
        Assert.False((await new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.OK, "[]"))).CheckAsync("1.3.0")).Answered);
    }

    [Theory]
    [InlineData("1.12.0", "1.11.3", false)]
    [InlineData("1.12.0", "1.12.0", true)]
    [InlineData("1.12.0", "1.12.1", true)]
    public void The_note_of_an_installation_tells_at_the_next_start_whether_it_worked(string target, string running, bool worked)
    {
        const string log = @"C:\Users\x\AppData\Local\Foretop\updates\Foretop-1.12.0-x64.install.log";
        var note = PendingInstall.Parse(new PendingInstall(Version.Parse(target), log).Serialize())!;
        Assert.Equal(Version.Parse(target), note.Version);
        Assert.Equal(log, note.LogFile);
        Assert.Equal(worked, note.Succeeded(running));
        var text = note.FailureText(running);
        Assert.Contains(target, text);
        Assert.Contains(running, text);
        Assert.Contains(log, text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no version here")]
    [InlineData("|only-a-log")]
    [InlineData("soon|C:\\x.log")]
    public void No_note_or_an_unreadable_one_is_no_installation(string? text) => Assert.Null(PendingInstall.Parse(text));

    /// <summary>A connection that delivers its first bytes and then stays open without sending anything.</summary>
    private sealed class SilentStream(byte[] first) : MemoryStream
    {
        private bool _sent;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (!_sent && first.Length > 0)
            {
                _sent = true;
                first.CopyTo(buffer);
                return first.Length;
            }
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
    }

    [Fact]
    public async Task A_download_that_goes_silent_is_given_up()
    {
        // Before, the download had no time limit at all and the Install button stayed disabled until a restart.
        var output = new MemoryStream();
        var ex = await Assert.ThrowsAsync<IOException>(() =>
            UpdateDownload.CopyAsync(new SilentStream([1, 2, 3]), output, TimeSpan.FromMilliseconds(200), null, CancellationToken.None));
        Assert.Contains("sent nothing", ex.Message);
        Assert.Equal(3, output.Length);
    }

    [Fact]
    public async Task A_download_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UpdateDownload.CopyAsync(new SilentStream([]), new MemoryStream(), TimeSpan.FromSeconds(30), null, cancel.Token));
    }

    [Fact]
    public async Task A_download_is_copied_whole_and_reports_its_progress()
    {
        var data = new byte[200_000];
        new Random(7).NextBytes(data);
        var output = new MemoryStream();
        long last = 0;
        var copied = await UpdateDownload.CopyAsync(new MemoryStream(data), output, TimeSpan.FromSeconds(30), done => last = done, CancellationToken.None);
        Assert.Equal(data.Length, copied);
        Assert.Equal(data.Length, last);
        Assert.Equal(data, output.ToArray());
    }
}
