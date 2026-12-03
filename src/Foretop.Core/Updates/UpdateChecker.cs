using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Foretop.Core.Updates;

/// <summary>A file of a release. Sha256 is GitHub's digest of the upload (lower-case hex), when it has one.</summary>
public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <param name="MsiSignature">The file with the publisher's signature of <paramref name="Msi"/> (<see cref="UpdateSignature"/>), when the release has one.</param>
public sealed record ReleaseInfo(Version Version, string Tag, string Title, string Notes, string PageUrl,
    DateTimeOffset? PublishedAt, ReleaseAsset? Msi, ReleaseAsset? Zip, ReleaseAsset? MsiSignature = null);

public enum UpdateCheckOutcome { UpToDate, Available, NotReachable, Failed }

public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, ReleaseInfo? Release, string Message)
{
    /// <summary>
    /// True when GitHub told which release is the latest. Only then does the check say anything about an update:
    /// a check that failed (no network, rate limit, unreadable answer) must leave an update found earlier in place
    /// and does not count as "checked".
    /// </summary>
    public bool Answered => Outcome is UpdateCheckOutcome.UpToDate or UpdateCheckOutcome.Available;
}

/// <summary>
/// Asks GitHub for the latest published release of Foretop (drafts and pre-releases are never "latest").
/// Unauthenticated: works only while the repository is public; GitHub allows 60 such requests an hour per IP.
/// </summary>
public sealed class UpdateChecker(HttpClient http, string repository = UpdateChecker.DefaultRepository)
{
    /// <summary>
    /// The rules for downloading an update: GitHub's checksum must be known (the file is checked against it), and the
    /// file must come from GitHub over https; a local file only with a development feed. Throws InvalidDataException
    /// with a readable reason otherwise.
    /// </summary>
    public static Uri CheckDownload(ReleaseAsset asset, bool allowLocalFile)
    {
        if (string.IsNullOrEmpty(asset.Sha256))
            throw new InvalidDataException("GitHub gives no checksum for this file, so it is not installed automatically. Download it from the release page instead.");
        return CheckSource(asset.Url, allowLocalFile);
    }

    /// <summary>Where a file of a release may come from: GitHub over https; a local file only with a development feed.</summary>
    private static Uri CheckSource(string url, bool allowLocalFile)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidDataException("the download address is not valid.");
        if (uri.IsFile)
            return allowLocalFile ? uri : throw new InvalidDataException("the download address is a local file, so it was not used.");
        var github = uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                     || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme != Uri.UriSchemeHttps || !github)
            throw new InvalidDataException("the download address is not on GitHub, so it was not used.");
        return uri;
    }

    public const string DefaultRepository = "herades-sys/Foretop";

    public string Repository { get; } = repository;
    public string ReleasesPage => $"https://github.com/{Repository}/releases";

    /// <summary>For development: read the release JSON from this file instead of GitHub.</summary>
    public string? FeedFile { get; set; }

    /// <summary>
    /// The text of the release's signature file for its installer (<see cref="UpdateSignature"/>); null when the release
    /// has none. Read from GitHub like the installer itself, but it needs no checksum: the signature is checked against
    /// the publisher's key. Throws InvalidDataException when the address is not allowed or the file is no signature
    /// file by its size, and HttpRequestException or IOException when it cannot be fetched.
    /// </summary>
    public async Task<string?> ReadSignatureAsync(ReleaseInfo release, CancellationToken ct = default)
    {
        if (release.MsiSignature is not { } asset) return null;
        var source = CheckSource(asset.Url, allowLocalFile: FeedFile is not null);
        var buffer = new byte[UpdateSignature.MaxFileSize + 1];
        int read;
        if (source.IsFile)
        {
            await using var file = File.OpenRead(source.LocalPath); // development feed
            read = await file.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        }
        else
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(UpdateDownload.IdleLimit);
            try
            {
                using var resp = await http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                resp.EnsureSuccessStatusCode();
                await using var body = await resp.Content.ReadAsStreamAsync(limit.Token);
                read = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IOException($"GitHub did not send the signature within {UpdateDownload.IdleLimit.TotalSeconds:0} seconds.");
            }
        }
        if (read > UpdateSignature.MaxFileSize)
            throw new InvalidDataException("the release's signature file is too large to be one.");
        return System.Text.Encoding.UTF8.GetString(buffer, 0, read);
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        string json;
        try
        {
            if (FeedFile is not null)
            {
                json = await File.ReadAllTextAsync(FeedFile, ct);
            }
            else
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                using var resp = await http.SendAsync(req, ct);
                if (resp.StatusCode == HttpStatusCode.NotFound)
                    return new(UpdateCheckOutcome.NotReachable, null,
                        "No public release found on GitHub (the repository is private or has no release yet).");
                if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                    return new(UpdateCheckOutcome.Failed, null, "GitHub limits update checks for a while; Foretop tries again later.");
                if (!resp.IsSuccessStatusCode)
                    return new(UpdateCheckOutcome.Failed, null, $"GitHub answered {(int)resp.StatusCode} {resp.ReasonPhrase}.");
                json = await resp.Content.ReadAsStringAsync(ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new(UpdateCheckOutcome.Failed, null, "GitHub could not be reached: " + ex.Message);
        }

        var release = ParseRelease(json);
        if (release is null) return new(UpdateCheckOutcome.Failed, null, "GitHub's answer could not be read.");
        return IsNewer(release.Version, currentVersion)
            ? new(UpdateCheckOutcome.Available, release, $"Foretop {release.Version.ToString(3)} is available.")
            : new(UpdateCheckOutcome.UpToDate, release, "Foretop is up to date.");
    }

    public static ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null; // valid JSON, but not a release (an array, a text)
            string S(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            var tag = S(r, "tag_name");
            if (ParseVersion(tag) is not { } version) return null;

            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var a in list.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    var digest = S(a, "digest");
                    assets.Add(new ReleaseAsset(S(a, "name"), S(a, "browser_download_url"),
                        a.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var size) ? size : 0,
                        digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null));
                }
            DateTimeOffset? published = DateTimeOffset.TryParse(S(r, "published_at"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var pub) ? pub : null;
            var title = S(r, "name");
            var msi = assets.FirstOrDefault(a => a.Name.EndsWith("-x64.msi", StringComparison.OrdinalIgnoreCase));
            return new ReleaseInfo(version, tag, title.Length > 0 ? title : "Foretop " + version.ToString(3), S(r, "body"), S(r, "html_url"),
                published,
                msi,
                assets.FirstOrDefault(a => a.Name.EndsWith("-portable-x64.zip", StringComparison.OrdinalIgnoreCase)),
                msi is null ? null : assets.FirstOrDefault(a => a.Name.Equals(msi.Name + UpdateSignature.FileSuffix, StringComparison.OrdinalIgnoreCase)));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v1.3.0", "1.3", "1.3.0+abc" or "1.3.0-beta" → 1.3.0 (build metadata and suffixes ignored).</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().TrimStart('v', 'V');
        var end = t.IndexOfAny(['+', '-', ' ']);
        if (end >= 0) t = t[..end];
        if (!Version.TryParse(t, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static bool IsNewer(Version candidate, string current) =>
        ParseVersion(current) is not { } now || candidate > now;
}
