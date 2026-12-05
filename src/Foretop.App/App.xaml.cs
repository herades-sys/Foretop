using System.Windows;
using System.Windows.Threading;
using Foretop.App.Services;
using Foretop.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace Foretop.App;

public partial class App : Application
{
    private AppHost? _host;
    private Services.SingleInstance? _single;

    /// <summary>True once the main window has been shown. Until then an error ends the app instead of leaving it
    /// running without a window.</summary>
    private bool _windowShown;
    private bool _startupFailed;
    private readonly Services.UnhandledErrorGate _errors = new();

    /// <summary>
    /// False only for the Application the tests create to have the resources of App.xaml. WPF calls OnStartup of every
    /// Application once its dispatcher runs, and this one starts all of Foretop: the single-instance check (with a
    /// Foretop running on the PC it ended the tests' Application at once, and brought that Foretop's window to the
    /// front), the watcher, the timers and the main window. None of that belongs in a test.
    /// </summary>
    internal bool RunsStartup { get; init; } = true;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!RunsStartup) return;

        // Helper mode: read the game files into the ship-data cache, then exit (no window).
        if (e.Args.Contains(Services.ShipDataExtraction.Switch))
        {
            Shutdown(Services.ShipDataExtraction.RunHelper(e.Args));
            return;
        }
        DispatcherUnhandledException += OnUnhandled;
        try { Start(e); }
        catch (Exception ex) when (!_windowShown) { FailStartup(ex); }
    }

    /// <summary>Everything from the command line to the first window. An error in here ends the app
    /// (<see cref="FailStartup"/>): there is no window yet to carry on with.</summary>
    private void Start(StartupEventArgs e)
    {
        // --anonymize: hide player names and clan tags (for published screenshots)
        Services.Anonymizer.Enabled = e.Args.Contains("--anonymize");
        var dataAt = Array.IndexOf(e.Args, "--data-dir");
        if (dataAt >= 0 && dataAt + 1 < e.Args.Length) Services.AppPaths.UseDataDir(e.Args[dataAt + 1]);

        // Development runs (--snapshot, --soak with its own --data-dir) may run beside a normal instance; everything else
        // is single-instance. Development switches exist only in development builds (DevSwitches).
        if (!DevSwitches.Has(e.Args, "--snapshot") && !(DevSwitches.Has(e.Args, "--soak") && e.Args.Contains("--data-dir")))
        {
            _single = Services.SingleInstance.TryAcquire(() => Dispatcher.BeginInvoke(BringToFront));
            if (_single is null)
            {
                Shutdown();
                return;
            }
        }

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _host?.Log.LogError(args.Exception, "Unobserved background task exception");
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (!args.IsTerminating)
            {
                _host?.Log.LogCritical(args.ExceptionObject as Exception, "Unhandled exception");
                return;
            }
            // Foretop ends right after this handler: the background log writer would not get to the line. Write what is
            // still queued, then this entry, before returning.
            try { _host?.Loggers.Dispose(); }
            catch (Exception) { /* the entry below matters more than the queued lines */ }
            Services.FileLoggerProvider.WriteNow(Services.AppPaths.LogDir, LogLevel.Critical, "Foretop",
                "Unhandled exception, Foretop ends (" + Services.AppInfo.Version + ")", args.ExceptionObject as Exception);
        };

        // WPF formats bindings as en-US unless told otherwise; use the user's regional settings like the view models do.
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(
                System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag)));

        if (e.Args.Contains("--software"))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        var migratedFrom = Services.AppPaths.MigrateFromBroadside();
        _host = new AppHost();
        if (migratedFrom is not null)
        {
            _host.Log.LogInformation("Data moved from {Old} (the app was renamed from Broadside)", migratedFrom);
            if (_host.Settings.Current.StartWithWindows)
                Services.StartupRegistration.Apply(true, _host.Settings.Current.StartMinimized);
        }
        _host.Log.LogInformation("Foretop {Version} starting", Services.AppInfo.Version);
        if (DevSwitches.Ignored(e.Args) is { Count: > 0 } ignored)
            _host.Log.LogWarning("Ignored on the command line: {Switches} (development switches are not part of this build)",
                string.Join(" ", ignored));

        // --theme "<name>": this session only (not saved), for snapshots of each theme
        Services.ThemeManager.Apply(Services.ThemeManager.Resolve(
            DevSwitches.Value(e.Args, "--theme")
            ?? (DevSwitches.Has(e.Args, "--light") ? "Light" : _host.Settings.Current.Theme)));

        Services.FontManager.Apply(_host.Settings.Current.FontFamily);
        Services.FontManager.ApplyScale(_host.Settings.Current.TextScale); // the startup window and tooltips use it too
        Services.Anonymizer.Self = _host.Settings.Current.PlayerName;
        // Startup screen: shown first, while the main window is built behind it and the API and GitHub are checked.
        // Not for a minimised start (Windows sign-in) or development runs, unless asked for (--startup-screen,
        // --startup-snapshot <png> also saves it as an image once the checks are done).
        var startupShot = DevSwitches.Value(e.Args, "--startup-snapshot");
        var minimized = e.Args.Contains("--minimized") || _host.Settings.Current.StartMinimized;
        var devRun = DevSwitches.Has(e.Args, "--snapshot") || DevSwitches.Has(e.Args, "--soak");
        if (DevSwitches.Has(e.Args, "--startup-screen") || startupShot is not null || (!devRun && !minimized && _host.Settings.Current.ShowStartupScreen))
        {
            var splash = new Views.StartupWindow(new StartupViewModel(_host));
            var started = false;
            splash.ContentRendered += (_, _) =>
            {
                if (started) return;
                started = true;
                try { ContinueStartup(e.Args, splash, startupShot); }
                catch (Exception ex) when (!_windowShown) { FailStartup(ex); }
            };
            splash.Show();
        }
        else ContinueStartup(e.Args, null, null);
    }

    /// <summary>Builds the main window and starts the background work; with a startup screen, the window is shown once
    /// that screen's checks are done.</summary>
    private void ContinueStartup(string[] args, Views.StartupWindow? splash, string? startupShot)
    {
        if (_host is null) return;
        var shell = new ShellViewModel(_host);
        // Tracked clans are checked in the background; not in development snapshot runs (they may run beside the real one).
        var snapshotRun = DevSwitches.Has(args, "--snapshot");
        if (!snapshotRun) shell.Clans.StartTracking();
        var window = new MainWindow(_host) { DataContext = shell };
        MainWindow = window;
        if (args.Contains("--minimized") || _host.Settings.Current.StartMinimized)
            window.WindowState = WindowState.Minimized;
        window.ContentRendered += (_, _) =>
        {
            var started = System.Diagnostics.Process.GetCurrentProcess().StartTime;
            _host.Log.LogInformation("Window rendered {Ms} ms after process start", (int)(DateTime.Now - started).TotalMilliseconds);
        };
        if (splash is null)
        {
            window.Show();
            _windowShown = true;
        }

        // Own battle results; not in development snapshot runs, which may run beside the real instance.
        if (!snapshotRun)
        {
            CloseRankedFromBeforeDivisions();
            _host.Results.Attach(_host.Watcher);
            _host.Results.ResumeAsync().LogFailure(_host.Log, "Resuming own battle results");
            // Replay facts for counted battles: after start (also fills in older battles) and whenever results change.
            var enrich = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            enrich.Tick += (_, _) => { enrich.Stop(); Task.Run(() => _host.Personal.RunAsync()).LogFailure(_host.Log, "Reading replay facts"); };
            enrich.Start();
            _host.Results.Changed += () => Dispatcher.BeginInvoke(() => { enrich.Stop(); enrich.Start(); });
        }
        // Update check: not in development snapshot runs, unless they bring their own release file (--update-feed).
        var feed = DevSwitches.Value(args, "--update-feed");
        if (!snapshotRun || feed is not null) _host.Updates.Start(_host.Settings.Current.CheckForUpdates, feed);
        if (DevSwitches.Has(args, "--update-panel")) _host.Updates.IsPanelOpen = true;
        var checkUpdates = _host.Settings.Current.CheckForUpdates;
        _host.Settings.Changed += s =>
        {
            if (s.CheckForUpdates == checkUpdates) return;
            checkUpdates = s.CheckForUpdates;
            Dispatcher.BeginInvoke(() => _host.Updates.SetEnabled(checkUpdates));
        };

        var detect = _host.Settings.Current.AutoDetectBattles;
        if (detect) _host.Watcher.Start();
        var watcherSwitch = Task.CompletedTask;
        _host.Settings.Changed += s =>
        {
            // Every settings save comes through here (window size, sidebar, columns too): the watcher is touched only
            // when detection was switched. Stopping waits for its loop (up to 3 s), so that is done off the UI
            // thread, one switch after the other.
            if (s.AutoDetectBattles != detect)
            {
                var on = detect = s.AutoDetectBattles;
                var watcher = _host.Watcher;
                watcherSwitch = watcherSwitch.ContinueWith(_ => { if (on) watcher.Start(); else watcher.Stop(); }, TaskScheduler.Default);
                watcherSwitch.LogFailure(_host.Log, on ? "Starting battle detection" : "Stopping battle detection");
            }
            var theme = Services.ThemeManager.Resolve(s.Theme);
            if (theme != Services.ThemeManager.Current) Dispatcher.BeginInvoke(() => SwitchTheme(theme));
        };

        // Ship Intelligence data: read the game client once per build, in a helper process.
        StartShipData(_host);

        // Warm the ship catalogue and PR expected values in the background.
        _host.Ships.EnsureLoadedAsync(_host.Region, CancellationToken.None).LogFailure(_host.Log, "Loading the ship list");
        _host.Expected.GetAsync(CancellationToken.None).LogFailure(_host.Log, "Loading the expected values");

        // Housekeeping after start and once a day: drop cached API responses nobody has needed for 30 days (they are
        // refetched if needed), other players' data older than 90 days (privacy: GDPR right to erasure) and installers
        // of older Foretop versions.
        var host = _host;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    var removed = host.Cache.Prune(TimeSpan.FromDays(30));
                    host.Log.LogInformation("Cache: {Removed} old responses pruned, {Count} kept, {Kb} KB",
                        removed, host.Cache.Count(), host.Cache.SizeBytes() / 1024);
                }
                catch (Exception ex) { host.Log.LogWarning(ex, "Cache maintenance failed"); }
                try
                {
                    var p = Core.Data.PrivacyCleanup.RunIfClockPlausible(host.Database, out var waiting,
                        logArchiveDir: System.IO.Path.Combine(Services.AppPaths.ArchiveDir, "logs"),
                        ownAccount: host.Settings.Current.PlayerName is { Length: > 0 } own ? (host.Region, own) : null,
                        lists: host.PlayerLists);
                    if (p is null) host.Log.LogWarning("Privacy cleanup waits: {Reason}", waiting);
                    else
                    {
                        host.LastPrivacyCleanup = p;
                        host.Log.LogInformation(
                            "Privacy cleanup: other players removed from {Battles} battles; {Snapshots} snapshots, {Accounts} accounts, {Members} clan members, {Clans} clans, {Logs} log archives, {Copies} database copies, {Entries} viewed players and searches deleted",
                            p.BattlesCleared, p.Snapshots, p.Accounts, p.ClanMembers, p.Clans, p.LogArchives, p.DatabaseCopies, p.ListEntries);
                    }
                }
                catch (Exception ex) { host.Log.LogWarning(ex, "Privacy cleanup failed"); }
                try
                {
                    var u = Core.Updates.UpdateFolderCleanup.Run(System.IO.Path.Combine(Services.AppPaths.DataDir, "updates"));
                    if (u.Files > 0)
                        host.Log.LogInformation("Updates folder: {Files} old installer files removed ({Mb:0} MB), kept {Version}",
                            u.Files, u.Bytes / 1048576.0, u.Kept?.ToString(3) ?? "none");
                }
                catch (Exception ex) { host.Log.LogWarning(ex, "Updates folder cleanup failed"); }
                await Task.Delay(TimeSpan.FromDays(1));
            }
        });

        // After Updates.Start, so the screen's update check uses the same release source. Development arguments
        // (--page, --snapshot, ...) act on the main window, so behind the startup screen they wait until it is shown.
        if (splash is null) HandleDevArgs(args, shell, window);
        else splash.Run(() =>
        {
            try
            {
                window.Show();
                _windowShown = true;
            }
            catch (Exception ex)
            {
                FailStartup(ex);
                return;
            }
            window.Activate();
            HandleDevArgs(args, shell, window);
        }, startupShot);
    }

    /// <summary>Acts on the development switches (App.Development.cs). A build without them drops these calls.</summary>
    static partial void HandleDevArgs(string[] args, ShellViewModel shell, Window window);

    internal static void StartShipData(AppHost host) =>
        host.ShipData.EnsureAsync((root, file, progress, ct) =>
            Services.ShipDataExtraction.RunAsync(root, file, progress, host.Log, ct), CancellationToken.None)
            .LogFailure(host.Log, "Reading ship data from the game");

    /// <summary>
    /// Once after the update that counts ranked battles played in a division: a ranked battle still waiting for its
    /// result from the version before is closed without one (see the store's method for why). A failure is logged and
    /// tried again at the next start; it does not stop this one.
    /// </summary>
    private void CloseRankedFromBeforeDivisions()
    {
        try
        {
            var closed = _host!.Results.Store.CloseRankedFromBeforeDivisions(_host.Kv, DateTimeOffset.UtcNow);
            if (closed > 0)
                _host.Log.LogInformation("{Count} ranked battle(s) waiting for a result from before division battles were counted: closed without a result", closed);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _host!.Log.LogWarning(ex, "Ranked battles waiting from before the update could not be checked");
        }
    }

    /// <summary>Applies another palette and rebuilds the main window on the same view models.</summary>
    private void SwitchTheme(string theme)
    {
        if (_host is null || MainWindow is not MainWindow old) return;
        Services.ThemeManager.Apply(theme);
        Services.FontManager.Apply(_host.Settings.Current.FontFamily); // a theme may bring its own fonts
        var w = new MainWindow(_host)
        {
            DataContext = old.DataContext,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height,
        };
        MainWindow = w;
        w.Show();
        w.WindowState = old.WindowState;
        old.Close();
        _host.Log.LogInformation("Theme switched to {Theme}", theme);
    }

    private void BringToFront()
    {
        if (MainWindow is not { } w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Show();
        w.Activate();
    }

    /// <summary>
    /// Startup could not finish. The reason is written to the log before anything else (the logger may not exist yet,
    /// and its background writer would not get to it), shown with the place of the log, and the app ends with exit
    /// code 1, which also frees the single-instance lock. Without this the process stayed alive without a window and
    /// every later start only signalled it and exited.
    /// </summary>
    private void FailStartup(Exception ex)
    {
        if (_startupFailed) return;
        _startupFailed = true;
        var log = Services.FileLoggerProvider.WriteNow(Services.AppPaths.LogDir, LogLevel.Critical, "Foretop",
            "Startup failed (Foretop " + Services.AppInfo.Version + ")", ex);
        // The Windows message box, here and in OnUnhandled, not Views.MessageDialog: it needs nothing of the app
        // (themes, styles, a working UI thread) to be in order, and these two report that something of it is not.
        MessageBox.Show("Foretop could not start.\n\n" + ex.Message + "\n\n"
                        + (log is not null ? "Details are in the log:\n" + log
                            : "The details could not be written to the log folder:\n" + Services.AppPaths.LogDir),
            "Foretop", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_startupFailed)
        {
            e.Handled = true;
            return;
        }
        // Before the first window, with nothing on screen (no startup screen either), there is nothing to carry on with.
        if (!_windowShown && !Windows.OfType<Window>().Any(w => w.IsVisible))
        {
            e.Handled = true;
            FailStartup(e.Exception);
            return;
        }
        // Foretop carries on after an error on the UI thread. A step that fails again and again (a timer, drawing)
        // must not stack one box per failure or fill the log: the gate decides what this one gets.
        e.Handled = true;
        var decision = _errors.Next(e.Exception);
        if (decision.Action == Services.ErrorAction.Count) return;
        _host?.Log.LogError(e.Exception, "Unhandled UI exception");
        if (decision.NotLogged > 0)
            _host?.Log.LogWarning("The same error happened {Count} more times within a minute; those were not logged one by one", decision.NotLogged);
        if (decision.Action == Services.ErrorAction.LogOnly) return;

        var text = "Something went wrong:\n" + Services.FriendlyError.Of(e.Exception)
                   + "\n\nForetop keeps running. If it now behaves oddly, close it and start it again."
                   + "\n\nDetails are in the log folder:\n" + Services.AppPaths.LogDir;
        _errors.IsShowing = true;
        try
        {
            if (decision.Action == Services.ErrorAction.OfferExit)
            {
                if (MessageBox.Show(text + "\n\nThis is the third error within a minute. Close Foretop now?", "Foretop",
                        MessageBoxButton.YesNo, MessageBoxImage.Error, MessageBoxResult.No) == MessageBoxResult.Yes)
                    Shutdown(1);
            }
            else if (MessageBox.Show(text + "\n\nOpen the log folder?", "Foretop",
                         MessageBoxButton.YesNo, MessageBoxImage.Error, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Services.AppPaths.LogDir) { UseShellExecute = true }); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or InvalidOperationException)
                {
                    _host?.Log.LogWarning("The log folder could not be opened: {Error}", ex.Message);
                }
            }
        }
        finally { _errors.IsShowing = false; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Log.LogInformation("Foretop exiting");
        _host?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}
