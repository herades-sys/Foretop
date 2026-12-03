using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foretop.Core.Updates;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Foretop.App.Services;

/// <summary>
/// Looks for a newer Foretop on GitHub shortly after start and then once a day, and installs it on request:
/// checks the publisher's signature of the release (<see cref="UpdateSignature"/>), downloads the MSI, checks its
/// SHA-256, closes Foretop, runs the installer and starts the new version.
/// The portable version only offers the download page (an MSI would install a second copy).
/// <para>
/// A check that fails says nothing about releases: an update found earlier stays offered and the next hourly tick
/// tries again. The download can be cancelled and gives up when the server stays silent. The installer runs after
/// Foretop has closed, so the next start checks whether the version changed and says so when it did not
/// (<see cref="InstallNote"/>).
/// </para>
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    private const string LastCheckKey = "update.lastCheck";
    private const string SkipKey = "update.skip";
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly AppHost _host;
    private readonly UpdateChecker _checker;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _download;

    public UpdateService(AppHost host)
    {
        _host = host;
        _checker = new UpdateChecker(host.Http);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _timer.Tick += async (_, _) => await CheckIfDueAsync();
        var last = host.Kv.Get(LastCheckKey);
        LastChecked = last?.UpdatedAt;
        StatusText = last is null ? "Not checked yet." : last.Value.Value;
    }

    /// <summary>The newer release, if any (also when the user skipped it; see <see cref="ShowNotice"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotice), nameof(NoticeText), nameof(NotesPreview), nameof(InstallLabel))]
    private ReleaseInfo? _available;

    [ObservableProperty] private string _statusText = "";

    /// <summary>Outcome of this run's latest check; null before the first (the startup screen shows it).</summary>
    public UpdateCheckOutcome? LastOutcome { get; private set; }
    [ObservableProperty] private DateTimeOffset? _lastChecked;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private bool _isPanelOpen;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(InstallCommand))] private bool _isInstalling;
    /// <summary>True while the update file is being downloaded and checked: the part that can be cancelled.</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CancelDownloadCommand))] private bool _isDownloading;
    [ObservableProperty] private string? _progressText;
    /// <summary>Why the update started in the previous run is not installed; null when there is nothing to tell.</summary>
    [ObservableProperty] private string? _installNote;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNotice))] private string? _skipped;

    /// <summary>True when Foretop runs from the folder its installer put it in (only then can it update itself).</summary>
    public bool IsInstalledCopy { get; } = DetectInstalledCopy();

    public bool ShowNotice => Available is not null && Skipped != Available.Version.ToString(3);
    public string NoticeText => Available is null ? "" : $"Update {Available.Version.ToString(3)}";
    public string InstallLabel => IsInstalledCopy ? "Install and restart" : "Open download page";
    public string LastCheckedText => LastChecked is { } t ? "Last checked " + t.LocalDateTime.ToString("g") : "";
    partial void OnLastCheckedChanged(DateTimeOffset? value) => OnPropertyChanged(nameof(LastCheckedText));

    /// <summary>The release notes without the download/checksum block, for the update panel.</summary>
    public string NotesPreview
    {
        get
        {
            if (Available is null) return "";
            var notes = Available.Notes.Replace("\r", "");
            var cut = notes.IndexOf("### Download", StringComparison.OrdinalIgnoreCase);
            if (cut >= 0) notes = notes[..cut];
            notes = notes.Replace("**", "").Trim();
            // Join the changelog's wrapped lines (indented continuations) and show bullets as such.
            var lines = new List<string>();
            foreach (var line in notes.Split('\n'))
            {
                if (line.Length > 0 && char.IsWhiteSpace(line[0]) && lines.Count > 0 && lines[^1].Length > 0) lines[^1] += " " + line.Trim();
                else lines.Add(line.StartsWith("- ") ? "• " + line[2..].Trim() : line.Trim());
            }
            notes = string.Join("\n", lines).Trim();
            return notes.Length > 1500 ? notes[..1500].TrimEnd() + " …" : notes;
        }
    }

    public void Start(bool enabled, string? feedFile)
    {
        _checker.FeedFile = feedFile;
        Skipped = _host.Kv.Get(SkipKey)?.Value;
        ReportLastInstall();
        if (!enabled && feedFile is null) return;
        _timer.Start();
        // First check a little after start, so it never competes with a battle that is loading.
        var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(feedFile is null ? 20 : 1) };
        once.Tick += async (_, _) => { once.Stop(); await CheckIfDueAsync(force: feedFile is not null); };
        once.Start();
    }

    /// <summary>
    /// The previous run closed to install an update. Whether the installer did its work shows only now: when this is
    /// still the old version, say so and point at the installer's log, instead of offering the update again unexplained.
    /// </summary>
    private void ReportLastInstall()
    {
        if (PendingInstall.Parse(_host.Kv.Get(PendingInstall.Key)?.Value) is not { } pending) return;
        _host.Kv.Set(PendingInstall.Key, "");
        if (pending.Succeeded(AppInfo.Version))
        {
            _host.Log.LogInformation("Update to {Version} installed", pending.Version.ToString(3));
            return;
        }
        InstallNote = pending.FailureText(AppInfo.Version);
        _host.Log.LogWarning("Update to {Version} was not installed: this is still {Running}. Installer log: {Log}",
            pending.Version.ToString(3), AppInfo.Version, pending.LogFile);
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled) { _timer.Start(); _ = CheckIfDueAsync(); }
        else _timer.Stop();
    }

    private bool _checkedThisRun;

    private async Task CheckIfDueAsync(bool force = false)
    {
        // The first check of each run always asks GitHub: a release found before a restart is not kept, so skipping
        // it for the rest of the 24 h would hide the update notice. LastChecked moves only when GitHub answered, so
        // after a failed check (no network after sleep, rate limit) the next hourly tick asks again.
        if (!force && _checkedThisRun && LastChecked is { } last && DateTimeOffset.Now - last < Interval && Available is null) return;
        _checkedThisRun = true;
        await CheckAsync();
    }

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsChecking) return;
        IsChecking = true;
        StatusText = "Checking GitHub…";
        try
        {
            var result = await _checker.CheckAsync(AppInfo.Version);
            _checkedThisRun = true; // the startup screen's check counts as this run's first
            LastOutcome = result.Outcome;
            if (result.Answered)
            {
                Available = result.Outcome == UpdateCheckOutcome.Available ? result.Release : null;
                StatusText = result.Message;
                LastChecked = DateTimeOffset.Now;
                if (_checker.FeedFile is null) _host.Kv.Set(LastCheckKey, result.Message);
                // The update the user tried to install is offered again: open the panel, which says why.
                if (Available is not null && InstallNote is not null) IsPanelOpen = true;
            }
            else
            {
                // A failed check says nothing about releases: an update found earlier stays offered.
                StatusText = Available is { } known
                    ? $"{result.Message} Foretop {known.Version.ToString(3)}, found earlier, is still offered."
                    : result.Message;
            }
            _host.Log.LogInformation("Update check: {Outcome} ({Message})", result.Outcome, result.Message);
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    private void TogglePanel() => IsPanelOpen = !IsPanelOpen;

    [RelayCommand]
    private void OpenReleasePage()
    {
        var url = Available?.PageUrl is { Length: > 0 } u ? u : _checker.ReleasesPage;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    [RelayCommand]
    private void Skip()
    {
        if (Available is null) return;
        Skipped = Available.Version.ToString(3);
        _host.Kv.Set(SkipKey, Skipped);
        IsPanelOpen = false;
    }

    [RelayCommand]
    private void Later() => IsPanelOpen = false;

    /// <summary>The key updates are checked against; tests put their own in its place.</summary>
    internal string PublisherKey { get; set; } = UpdateSignature.PublisherKey;

    private bool CanInstall() => !IsInstalling;
    private bool CanCancelDownload() => IsDownloading;

    [RelayCommand(CanExecute = nameof(CanCancelDownload))]
    private void CancelDownload() => _download?.Cancel();

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (Available is not { } release) return;
        if (!IsInstalledCopy || release.Msi is null)
        {
            OpenReleasePage();
            return;
        }

        IsInstalling = true;
        InstallNote = null; // a new attempt: the note about the last one has been read
        using var download = _download = new CancellationTokenSource();
        try
        {
            IsDownloading = true;
            var msi = await FetchVerifiedAsync(release, release.Msi, download.Token);
            IsDownloading = false;
            if (!ConfirmClosing(release))
            {
                ProgressText = "The update is downloaded and checked. Choose “Install and restart” again after the battle.";
                return;
            }
            ProgressText = "Closing Foretop and installing…";
            RunInstallerAndExit(msi, release);
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Download cancelled.";
        }
        catch (UpdateSignatureException ex)
        {
            // Not a network problem: the release is not shown to be the publisher's. Nothing was run.
            _host.Log.LogWarning("Update {Version} refused: {Reason}", release.Version.ToString(3), ex.Message);
            ProgressText = "The update was not installed: " + ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _host.Log.LogWarning(ex, "Update download failed");
            ProgressText = "The update could not be downloaded: " + FriendlyError.Of(ex);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // PowerShell could not be started (blocked by policy, not installed): Foretop stays open.
            _host.Log.LogWarning(ex, "Update installer could not be started");
            ProgressText = "The installer could not be started: " + FriendlyError.Of(ex) + " Download the installer from the release page instead.";
        }
        finally
        {
            IsDownloading = false;
            IsInstalling = false;
            _download = null;
        }
    }

    /// <summary>
    /// Installing closes Foretop at once. During a battle that takes the team lists away for about a minute, so the
    /// user decides; the checked download is kept, and choosing Install again later does not download it again.
    /// </summary>
    private bool ConfirmClosing(ReleaseInfo release)
    {
        if (_host.Watcher.Status.State != Core.Game.WatcherState.InBattle) return true;
        return Views.MessageDialog.Show(
            $"A battle is running. Installing Foretop {release.Version.ToString(3)} closes Foretop now and starts it again when the installer has finished (about a minute).\n\nInstall now?",
            "Foretop", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    /// <summary>
    /// Everything that happens before Foretop closes. First, before anything is downloaded: is this installer (by name
    /// and SHA-256) released by Foretop's publisher? Then the download, which is checked against that same SHA-256.
    /// Throws <see cref="UpdateSignatureException"/> when the release is not shown to be the publisher's.
    /// </summary>
    /// <returns>The path of the downloaded installer.</returns>
    internal async Task<string> FetchVerifiedAsync(ReleaseInfo release, ReleaseAsset msi, CancellationToken ct)
    {
        ProgressText = "Checking the publisher's signature…";
        UpdateSignature.Check(PublisherKey, release.Version, msi, await _checker.ReadSignatureAsync(release, ct));
        return await DownloadAsync(msi, ct);
    }

    private static async Task<bool> MatchesAsync(string file, string? sha256, CancellationToken ct)
    {
        await using var check = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct)) == sha256;
    }

    private async Task<string> DownloadAsync(ReleaseAsset asset, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.DataDir, "updates");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, asset.Name);
        var partial = target + ".part";

        var source = UpdateChecker.CheckDownload(asset, allowLocalFile: _checker.FeedFile is not null); // throws when not allowed
        // Already here and matching GitHub's checksum (the installation was put off during a battle): no second download.
        if (File.Exists(target))
        {
            ProgressText = "Checking the download…";
            if (await MatchesAsync(target, asset.Sha256, ct)) return target;
        }
        if (source.IsFile)
        {
            File.Copy(source.LocalPath, partial, overwrite: true); // development feed (--update-feed)
        }
        else
        {
            using var http = HttpFactory.Create();
            // A 56 MB file on any connection: no limit on the whole download. ct cancels it, and a server that stays
            // silent for UpdateDownload.IdleLimit ends it (before, the Install button then stayed disabled until restart).
            http.Timeout = Timeout.InfiniteTimeSpan;
            ProgressText = "Connecting…";
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connect.CancelAfter(UpdateDownload.IdleLimit);
            HttpResponseMessage answer;
            try
            {
                answer = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, connect.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IOException($"GitHub did not answer for {UpdateDownload.IdleLimit.TotalSeconds:0} seconds.");
            }
            connect.CancelAfter(Timeout.InfiniteTimeSpan);
            using var resp = answer;
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? asset.Size;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(partial);
            var shown = DateTime.MinValue;
            await UpdateDownload.CopyAsync(input, output, UpdateDownload.IdleLimit, done =>
            {
                if (DateTime.UtcNow - shown <= TimeSpan.FromMilliseconds(200)) return;
                shown = DateTime.UtcNow;
                ProgressText = total > 0 ? $"Downloading… {100.0 * done / total:0} % of {total / 1048576.0:0} MB" : $"Downloading… {done / 1048576.0:0} MB";
            }, ct);
        }

        ProgressText = "Checking the download…";
        if (!await MatchesAsync(partial, asset.Sha256, ct))
            throw new InvalidDataException("the file does not match GitHub's checksum, so it was not installed.");
        File.Move(partial, target, overwrite: true);
        _host.Log.LogInformation("Update {File} downloaded and verified", asset.Name);
        return target;
    }

    /// <summary>
    /// A small script waits for this process to end, runs the MSI with a progress bar only, then starts the installed
    /// Foretop again. The script and the installer stay in %LOCALAPPDATA%\Foretop\updates until a newer version
    /// replaces them (<see cref="Core.Updates.UpdateFolderCleanup"/>, run at start and once a day).
    /// </summary>
    private void RunInstallerAndExit(string msi, ReleaseInfo release)
    {
        var exe = InstalledExecutable() ?? Environment.ProcessPath!;
        var log = Path.ChangeExtension(msi, ".install.log");
        var script = Path.Combine(Path.GetDirectoryName(msi)!, $"install-{release.Version.ToString(3)}.ps1");
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        File.WriteAllText(script, $"""
            # Foretop update to {release.Version.ToString(3)}: wait for Foretop to close, install, start it again.
            Wait-Process -Id {Environment.ProcessId} -Timeout 60 -ErrorAction SilentlyContinue
            $p = Start-Process msiexec.exe -ArgumentList '/i', {Q("\"" + msi + "\"")}, '/passive', '/norestart', '/l*v', {Q("\"" + log + "\"")} -Wait -PassThru
            Start-Process {Q(exe)}
            exit $p.ExitCode
            """, new UTF8Encoding(true));
        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        // For the next start: it compares its version with this one (ReportLastInstall).
        _host.Kv.Set(PendingInstall.Key, new PendingInstall(release.Version, log).Serialize());
        _host.Log.LogInformation("Installing update {Version}; Foretop closes now", release.Version);
        Application.Current.Shutdown();
    }

    private static string? InstalledExecutable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Foretop\Installer");
        return key?.GetValue("Executable") as string;
    }

    private static bool DetectInstalledCopy()
    {
        var installed = InstalledExecutable();
        return installed is not null && Environment.ProcessPath is { } me
            && string.Equals(Path.GetFullPath(installed), Path.GetFullPath(me), StringComparison.OrdinalIgnoreCase);
    }
}
