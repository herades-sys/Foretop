namespace Foretop.Core.Updates;

/// <summary>
/// What Foretop notes down just before it closes to install an update, so that the next start can tell whether the
/// installer did its work. The installer runs after Foretop has closed, so nothing else reports its failure: without
/// this the old version simply started again and offered the same update, with no explanation.
/// </summary>
/// <param name="Version">The version being installed.</param>
/// <param name="LogFile">The installer's log.</param>
public sealed record PendingInstall(Version Version, string LogFile)
{
    /// <summary>The settings-store key the note is kept under; an empty value means "none".</summary>
    public const string Key = "update.installing";

    public string Serialize() => Version.ToString(3) + "|" + LogFile;

    public static PendingInstall? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cut = text.IndexOf('|');
        if (cut <= 0 || UpdateChecker.ParseVersion(text[..cut]) is not { } version) return null;
        return new PendingInstall(version, text[(cut + 1)..]);
    }

    /// <summary>True when the running version is the noted one or newer, so the installer did its work.</summary>
    public bool Succeeded(string runningVersion) => !UpdateChecker.IsNewer(Version, runningVersion);

    /// <summary>What to tell the user when the running version is still the old one.</summary>
    public string FailureText(string runningVersion) =>
        $"The update to {Version.ToString(3)} was not installed: this is still Foretop {runningVersion}. " +
        "The installer may have been cancelled or stopped by Windows; you can try again. " +
        (LogFile.Length > 0 ? "The installer's log: " + LogFile : "The installer wrote no log.");
}

public static class UpdateDownload
{
    /// <summary>How long a download may deliver nothing before it is given up.</summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/>. A connection that stays open but delivers nothing
    /// for <paramref name="idleLimit"/> ends in an <see cref="IOException"/> instead of waiting for ever (the download
    /// has no overall time limit: the file is large and connections differ). Cancelling <paramref name="ct"/> ends in
    /// <see cref="OperationCanceledException"/> as usual.
    /// </summary>
    /// <param name="progress">Called with the bytes copied so far, after each piece.</param>
    public static async Task<long> CopyAsync(Stream input, Stream output, TimeSpan idleLimit, Action<long>? progress, CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[81920];
        long done = 0;
        while (true)
        {
            idle.CancelAfter(idleLimit);
            int n;
            try
            {
                n = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IOException($"the server sent nothing for {idleLimit.TotalSeconds:0} seconds.");
            }
            if (n == 0) return done;
            idle.CancelAfter(Timeout.InfiniteTimeSpan); // writing to disk is not the server's silence
            await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            progress?.Invoke(done);
        }
    }
}
