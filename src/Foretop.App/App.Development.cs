using System.Windows;
using System.Windows.Threading;
using Foretop.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace Foretop.App;

/// <summary>
/// The switches for development and UI checks (--snapshot, --page, --soak, --update-feed and the rest; README,
/// "Developer switches"). They are compiled only into development builds: Debug, or any build made with
/// <c>-p:DevSwitches=true</c>. The released Foretop.exe does not contain them and ignores such arguments, so a
/// shortcut or a script cannot make it skip the single-instance guard or install from a local release file.
/// </summary>
internal static class DevSwitches
{
    /// <summary>The switches every build understands.</summary>
    private static readonly string[] Always =
        ["--minimized", "--data-dir", "--software", "--anonymize", Services.ShipDataExtraction.Switch];

#if FORETOP_DEV
    public const bool Compiled = true;
#else
    public const bool Compiled = false;
#endif

    /// <summary>True when the development switch is given and this build has the development switches.</summary>
    public static bool Has(string[] args, string name)
    {
#if FORETOP_DEV
        return args.Contains(name);
#else
        return false;
#endif
    }

    /// <summary>The value after a development switch; null when it is not given or this build has no such switches.</summary>
    public static string? Value(string[] args, string name)
    {
#if FORETOP_DEV
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
#else
        return null;
#endif
    }

    /// <summary>The switches on the command line that this build does not act on (for one line in the log).</summary>
    public static IReadOnlyList<string> Ignored(string[] args) =>
        Compiled ? [] : [.. args.Where(a => a.StartsWith("--", StringComparison.Ordinal) && !Always.Contains(a))];
}

#if FORETOP_DEV
public partial class App
{
    /// <summary>
    /// Development switches: --open &lt;replay|json&gt; shows a file, --page &lt;Live|Settings|…&gt; picks a page,
    /// --snapshot &lt;png&gt; [--wait &lt;s&gt;] renders the window to an image and exits.
    /// </summary>
    static partial void HandleDevArgs(string[] args, ShellViewModel shell, Window window)
    {
        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        // --diag: memory figures in the log every 30 s
        if (args.Contains("--diag") && ((App)Current)._host is { } diagHost)
        {
            var diag = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            diag.Tick += (_, _) =>
            {
                var gc = GC.GetGCMemoryInfo();
                var p = System.Diagnostics.Process.GetCurrentProcess();
                diagHost.Log.LogInformation(
                    "diag: managed heap {Heap} MB, committed {Committed} MB, working set {Ws} MB, private {Priv} MB, gen2 count {Gen2}",
                    GC.GetTotalMemory(false) / 1048576, gc.TotalCommittedBytes / 1048576, p.WorkingSet64 / 1048576,
                    p.PrivateMemorySize64 / 1048576, GC.CollectionCount(2));
            };
            diag.Start();
        }
        // --open-latest-history: shows the newest recorded battle (on the battle page under Battle History)
        if (args.Contains("--open-latest-history") && ((App)Current)._host?.History.List(1).FirstOrDefault() is { } latest)
            shell.OpenRecorded(latest);

        if (Arg("--open") is { } file && System.IO.File.Exists(file))
        {
            var json = file.EndsWith(".wowsreplay", StringComparison.OrdinalIgnoreCase)
                ? Core.Game.ReplayHeaderReader.ReadArenaJson(file)
                : System.IO.File.ReadAllText(file);
            // --as-live: the file is treated as the battle the game is in right now (the Dashboard's card of the
            // running battle, the mark on Live Battle). Like a real battle it is recorded in the history of the data folder.
            if (!Core.Game.ArenaInfoParser.TryParse(json, out var info, out _)) { }
            else if (args.Contains("--as-live")) shell.Live.OnBattleStarted(info!);
            else shell.Live.ShowBattle(info!, live: false);
        }

        // --hide-columns "XP,ACCOUNT LINE": Live Battle columns and row lines turned off for this run only ("" shows all);
        // --column-picker opens the Columns list, --filters-menu the Filters menu (shown where the toolbar has no room for its controls),
        // --info-panel the sources and colour key, --find "text" fills the find box
        if (Arg("--hide-columns") is { } hideColumns)
        {
            shell.Live.PersistColumns = false;
            shell.Live.SetHiddenColumns(hideColumns.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        }
        if (args.Contains("--account-first") || args.Contains("--ship-first")) // "Whole account first" on or off for this run only
        {
            shell.Live.PersistColumns = false;
            shell.Live.AccountLineFirst = !args.Contains("--ship-first");
        }
        if (args.Contains("--column-picker")) window.Dispatcher.BeginInvoke(() => shell.Live.IsColumnPickerOpen = true, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (args.Contains("--filters-menu")) window.Dispatcher.BeginInvoke(() => shell.Live.IsFiltersOpen = true, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (args.Contains("--info-panel")) window.Dispatcher.BeginInvoke(() => shell.Live.IsInfoOpen = true, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (Arg("--find") is { } find) shell.Live.FindText = find;

        // --analytics-sample: invented results (win or loss, damage, kills, replay facts) for the recorded battles that have
        // none, so the parts of Analytics that need recorded results can be looked at. Only into a separate --data-dir.
        if (args.Contains("--analytics-sample") && args.Contains("--data-dir") && ((App)Current)._host is { } sampleHost)
            AddSampleResults(sampleHost);

        if (Arg("--page") is { } page)
        {
            if (page.Equals("Statistics", StringComparison.OrdinalIgnoreCase)) page = nameof(Page.Analytics);
            if (Enum.TryParse<Page>(page, true, out var p)) shell.SelectedPage = p;
        }
        if (Arg("--profile") is { } name) shell.OpenProfile(name);
        // --profile-tab Overview|Ships|BestShips|Battles / --profile-range Last28Days|Stored: the tab and the chart range of a profile
        if (Enum.TryParse<ProfileTab>(Arg("--profile-tab"), true, out var profileTab)) shell.Profiles.Tab = profileTab;
        if (Enum.TryParse<HistoryRange>(Arg("--profile-range"), true, out var profileRange)) shell.Profiles.Range = profileRange;
        // --ship-filter 8,10,BB: pre-select profile ship filter chips (tiers as numbers, classes as DD/CA/BB/CV/SS)
        if (Arg("--ship-filter") is { } filter)
            foreach (var part in filter.Split(',', StringSplitOptions.TrimEntries))
                foreach (var chip in shell.Profiles.TierChips.Where(c => c.Value.ToString() == part).Concat(shell.Profiles.ClassChips.Where(c => c.Label == part)))
                    chip.IsChecked = true;
        // --analytics-source Recorded|Account, --analytics-tiers 8,10, --analytics-min 20, --analytics-class Battleship: Analytics filters
        if (Enum.TryParse<Core.Personal.AnalyticsSource>(Arg("--analytics-source"), true, out var src)) shell.Personal.Filters.Source = src;
        if (Arg("--analytics-tiers") is { } at)
            shell.Personal.Filters.SetTiers(at.Split(',').Select(t => int.Parse(t, System.Globalization.CultureInfo.InvariantCulture)));
        if (int.TryParse(Arg("--analytics-min"), out var amin) && shell.Personal.Filters.MinBattlesOptions.FirstOrDefault(o => o.Value == amin) is { } mo)
            shell.Personal.Filters.MinBattles = mo;
        if (Arg("--analytics-class") is { } acls)
            foreach (var chip in shell.Personal.Filters.ClassChips.Where(c => c.Tip.StartsWith(acls, StringComparison.OrdinalIgnoreCase))) chip.IsChecked = true;
        // --analytics-area Performance|Ships|Tiers|Overview|Comparison: the tab of Analytics; --analytics-part Summary|LastBattle|
        // Trends|Battles|Periods|BestShips|PerShip|CompareShips|Tiers|CompareTiers|PrTrend: the part of your own results;
        // --analytics-filters / --analytics-ships open the Filters menu / the ship list; --analytics-table shows the tables in place
        // of the bars (damage, win rate, compared ships); --analytics-compare-all ticks every ship of the comparison
        if (Enum.TryParse<AnalyticsArea>(Arg("--analytics-area"), true, out var analyticsArea)) shell.Analytics.Area = analyticsArea;
        if (Enum.TryParse<AnalyticsPart>(Arg("--analytics-part"), true, out var analyticsPart)) shell.Personal.Part = analyticsPart;
        if (args.Contains("--analytics-filters")) window.Dispatcher.BeginInvoke(() => shell.Personal.Filters.IsFiltersOpen = true, DispatcherPriority.ApplicationIdle);
        if (args.Contains("--analytics-ships")) window.Dispatcher.BeginInvoke(() => shell.Personal.Filters.IsShipPickerOpen = true, DispatcherPriority.ApplicationIdle);
        if (args.Contains("--analytics-table"))
            shell.Personal.DamagePerShip.ShowTable = shell.Personal.WinRatePerShip.ShowTable = shell.Personal.ShipCompare.ShowTable = true;
        if (args.Contains("--analytics-compare-all"))
        {
            var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; // once the results are loaded
            tick.Tick += (_, _) => { tick.Stop(); shell.Personal.ShipCompare.SelectAllCommand.Execute(null); };
            tick.Start();
        }
        // --player-search <text>: searches the text on Player Search (the start of a name; an account ID with
        // --player-search-id); --player-search-all on every server instead of the one in Settings. With an application
        // ID in the data folder this asks the Wargaming API.
        if (Arg("--player-search") is { } q)
        {
            shell.SelectedPage = Page.PlayerSearch;
            if (args.Contains("--player-search-id")) shell.PlayerSearch.Kind = SearchKind.AccountId;
            if (args.Contains("--player-search-all")) shell.PlayerSearch.Server = SearchServer.All;
            shell.PlayerSearch.Query = q;
            shell.PlayerSearch.SearchCommand.Execute(null);
        }
        // --compare-players <name>,<name>: puts these players of the Settings server side by side (Analytics, Player comparison; with
        // an application ID in the data folder this asks the Wargaming API); --compare-part Statistics|Charts|Ships
        if (Arg("--compare-players") is { } compared && ((App)Current)._host is { } compareHost)
            shell.Compare(compared.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(n => (n, compareHost.Region)).ToList());
        if (Enum.TryParse<ComparePart>(Arg("--compare-part"), true, out var comparePart)) shell.Comparison.Part = comparePart;
        // --dashboard-players MetMost|Viewed|Searched: the list the Dashboard's players card shows
        if (Enum.TryParse<DashboardPlayers>(Arg("--dashboard-players"), true, out var dashboardPlayers)) shell.Dashboard.PlayersShown = dashboardPlayers;
        // --player-filter <battles>,<win rate>: the two minimum filters of Player Search
        if (Arg("--player-filter") is { } playerFilter && playerFilter.Split(',') is { Length: 2 } minimums)
            (shell.PlayerSearch.MinBattlesText, shell.PlayerSearch.MinWinRateText) = (minimums[0], minimums[1]);
        // --clan <tag>: opens the clan with this tag on the Clans page; --clan-search <text> only types the search
        if (Arg("--clan") is { } clanTag && ((App)Current)._host is { } clanHost)
        {
            shell.SelectedPage = Page.Clans;
            _ = shell.Clans.OpenTagAsync(clanTag, clanHost.Region);
        }
        // --clan-sample: made-up clans in place of the Wargaming API for this run (nothing is stored): the search finds
        // them (--clan-sample-fail: the search fails), --clan-sample-open opens one with made-up members, --clan-sample-tracked
        // lists made-up tracked clans
        if (args.Contains("--clan-sample"))
        {
            shell.SelectedPage = Page.Clans;
            shell.Clans.SearchClans = args.Contains("--clan-sample-fail")
                ? (_, _, _) => Task.FromException<List<Core.Clans.ClanListing>>(
                    new Core.Api.WgApiException(Core.Api.WgErrorKind.Transient, "Request timed out (a made-up failure for a development picture)"))
                : (_, text, _) => Task.FromResult(SampleClanListings(text));
            // --clan-sample-loading: the made-up clan never arrives, for a picture of the page while a clan loads
            shell.Clans.LoadClan = args.Contains("--clan-sample-loading")
                ? (_, _, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => (Core.Clans.ClanView?)null, TaskScheduler.Default)
                : (region, id, _) => Task.FromResult<Core.Clans.ClanView?>(SampleClan(region, id));
            if (args.Contains("--clan-sample-tracked"))
                foreach (var listing in SampleClanListings("").Take(3))
                    shell.Clans.TrackedClans.Add(new Core.Clans.ClanRecord(Core.Api.Region.Eu, listing.ClanId, listing.Tag, listing.Name, true,
                        DateTimeOffset.Now.AddDays(-40), DateTimeOffset.Now.AddHours(-2)));
            if (args.Contains("--clan-sample-open")) _ = shell.Clans.LoadAsync(Core.Api.Region.Eu, 1001);
        }
        if (Arg("--clan-search") is { } cq) { shell.SelectedPage = Page.Clans; shell.Clans.Query = cq; }
        // --clans-list Results|Tracked: the tab while no clan is open; --clan-tab Members|Joined|Left|About: the tab of an open clan
        if (Enum.TryParse<ClanListTab>(Arg("--clans-list"), true, out var clansList)) shell.Clans.ListTab = clansList;
        if (Enum.TryParse<ClanTab>(Arg("--clan-tab"), true, out var clanTab))
        {
            // The tab goes back to Members when a clan opens; it is chosen once the made-up clan is on screen.
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) => { t.Stop(); shell.Clans.Tab = clanTab; };
            t.Start();
        }
        // --settings-section General|Appearance|Api|Interface|Data|Detection|About: the section Settings shows;
        // --settings-page N: the page of that section (from 1) where it has more than one
        if (Enum.TryParse<SettingsSection>(Arg("--settings-section"), true, out var settingsSection)) shell.Settings.Section = settingsSection;
        // --settings-checks: the detection check's lines from the game files alone (what Run check finds on this PC,
        // without its question to the Wargaming API), for pictures of that section
        if (args.Contains("--settings-checks"))
        {
            foreach (var c in Core.Game.GameDiagnostics.Run(null)) shell.Settings.Checks.Add(SettingsViewModel.Row(c.Name, c.Detail, c.Level));
            shell.Settings.Checks.Add(SettingsViewModel.Row("Wargaming API", "Not asked in a development picture.", Core.Game.CheckLevel.Info));
        }
        if (int.TryParse(Arg("--settings-page"), out var settingsPage) && settingsPage > 1)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (FindAll<Views.FitDeck>(window).FirstOrDefault(d => d.IsVisible && d.Parent is System.Windows.Controls.Grid { Name: "Sections" }) is { } deck)
                    deck.Page = settingsPage - 1;
            };
            t.Start();
        }
        // --soak <minutes>: long-session test. Cycles through the real workload (recorded battle roster shown as live and
        // refreshed against the API, page switches, Analytics filters, replay playback) and logs memory, handles and
        // threads every minute; quits at the end. Only for a separate --data-dir.
        if (int.TryParse(Arg("--soak"), out var soakMinutes) && args.Contains("--data-dir")) StartSoak(shell, soakMinutes);
        // --best-tiers 8,9 / --best-min 50: Best performing ships filter on the profile (a number not in the list = custom)
        if (Arg("--best-tiers") is { } bestTiers)
            foreach (var part in bestTiers.Split(',', StringSplitOptions.TrimEntries))
                foreach (var chip in shell.Profiles.BestTierChips.Where(c => c.Value.ToString() == part))
                    chip.IsChecked = true;
        if (int.TryParse(Arg("--best-min"), out var bestMin))
        {
            if (shell.Profiles.MinBattlesOptions.FirstOrDefault(o => o.Value == bestMin) is { } known) shell.Profiles.SelectedMinBattles = known;
            else
            {
                shell.Profiles.SelectedMinBattles = shell.Profiles.MinBattlesOptions.Last();
                shell.Profiles.CustomMinBattles = bestMin.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        // --font <family> / --text-scale <1.25>: view only, not saved
        if (Arg("--font") is { } font) Services.FontManager.Apply(font);
        if (double.TryParse(Arg("--text-scale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ts)) shell.UiScale = ts;
        // --stats-filter <min tier>: Live Battle statistics filter, for snapshots
        if (int.TryParse(Arg("--stats-filter"), out var minTier) && shell.Live.StatsFilterOptions.FirstOrDefault(o => o.MinTier == minTier) is { } opt)
        {
            shell.Live.PersistStatsFilter = false; // a development run must not change the saved choice
            shell.Live.SelectedStatsFilter = opt;
        }
        // --stats-mode <Random|Ranked|Coop|Operations|Battle>: Live Battle game mode, for snapshots
        if (Arg("--stats-mode") is { } modeArg
            && shell.Live.GameModeOptions.FirstOrDefault(o => string.Equals(o.Key, modeArg, StringComparison.OrdinalIgnoreCase)) is { } modeOpt)
        {
            shell.Live.PersistStatsFilter = false;
            shell.Live.SelectedGameMode = modeOpt;
        }
        // --enrich-now: read replay facts for own results at once (normally 15 s after start)
        if (args.Contains("--enrich-now")) _ = Task.Run(() => ((App)Current)._host!.Personal.RunAsync());
        if (args.Contains("--sidebar-collapsed")) shell.IsSidebarCollapsed = true; // view only, not saved
        // --replay <path|latest> [--replay-time <s>]: open a replay in the minimap player at a time.
        if (Arg("--replay") is { } replay)
        {
            shell.SelectedPage = Page.Replays;
            _ = OpenReplayAsync();
            async Task OpenReplayAsync()
            {
                await shell.Replays.EnsureLoadedAsync();
                var row = replay == "latest" ? shell.Replays.Replays.FirstOrDefault()
                    : shell.Replays.Replays.FirstOrDefault(r => r.Entry.Path.Equals(System.IO.Path.GetFullPath(replay), StringComparison.OrdinalIgnoreCase))
                      ?? shell.Replays.RowForFile(System.IO.Path.GetFullPath(replay)); // a file outside the replay folder
                if (row is null) return;
                await shell.Replays.OpenCommand.ExecuteAsync(row);
                if (double.TryParse(Arg("--replay-time"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var at))
                    shell.Replays.Time = at;
                if (args.Contains("--replay-play")) shell.Replays.PlayPauseCommand.Execute(null);
                // --replay-debug, --replay-full, --replay-zoom <zoom>[,x,z]: minimap view for snapshots (zoom on world x,z)
                if (args.Contains("--replay-debug")) shell.Replays.ShowDebug = true;
                // --render-minimap <WxH,WxH,…> <folder>: the minimap alone, laid out off screen at each size (any size, not
                // limited by the monitor), saved as minimap_<W>x<H>.png; checks the renderer at other resolutions.
                if (Arg("--render-minimap") is { } sizes && args.SkipWhile(a => a != "--render-minimap").Skip(2).FirstOrDefault() is { } outDir
                    && shell.Replays.Scene is { } scene)
                    foreach (var sz in sizes.Split(','))
                    {
                        var parts = sz.Split('x');
                        double cw = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), ch = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                        var canvas = new Views.ReplayCanvas { Scene = scene, Time = shell.Replays.Time, ShowDebug = shell.Replays.ShowDebug };
                        var host = new System.Windows.Controls.Border { Background = (System.Windows.Media.Brush)Current.FindResource("Panel"), Child = canvas };
                        host.Measure(new Size(cw, ch));
                        host.Arrange(new Rect(0, 0, cw, ch));
                        host.UpdateLayout();
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)cw, (int)ch, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        bmp.Render(host);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using var f = System.IO.File.Create(System.IO.Path.Combine(outDir, $"minimap_{sz}.png"));
                        enc.Save(f);
                    }
                if (args.Contains("--replay-full")) shell.Replays.IsFullView = true;
                // --replay-part <List|Map|Details>: the block a narrow window shows (the choice in the head of the page)
                if (Enum.TryParse<ViewModels.ReplayPart>(Arg("--replay-part"), true, out var part)) shell.Replays.Part = part;
                if (Arg("--replay-zoom") is { } rz)
                    _ = window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                    {
                        var p = rz.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                        FindAll<Views.ReplayCanvas>(window).FirstOrDefault()?.ZoomTo(p[0], p.Length > 2 ? p[1] : null, p.Length > 2 ? p[2] : null);
                    });
            }
        }
        // --window <width>x<height>: window size in DIPs (not maximised), for snapshots at other sizes.
        if (Arg("--window") is { } size && size.Split('x') is [var ws, var hs]
            && double.TryParse(ws, out var ww) && double.TryParse(hs, out var wh))
        {
            window.WindowState = WindowState.Normal;
            // Windows keeps a window within about the monitor's size. A test of a larger screen (2560x1440, 3440x1440
            // on a 1920x1080 monitor) raises that limit for this window, so the layout and the snapshot are real.
            var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window);
            int maxW = (int)Math.Ceiling(ww * scale.DpiScaleX) + 32, maxH = (int)Math.Ceiling(wh * scale.DpiScaleY) + 32;
            System.Windows.Interop.HwndSource.FromHwnd(handle)?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                const int WmGetMinMaxInfo = 0x0024;
                if (msg == WmGetMinMaxInfo)
                {
                    // MINMAXINFO: ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize (POINTs of two ints).
                    var curW = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 32);
                    var curH = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 36);
                    System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 32, Math.Max(curW, maxW));
                    System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 36, Math.Max(curH, maxH));
                }
                return IntPtr.Zero;
            });
            (window.Width, window.Height) = (ww, wh);
        }
        // --account <name>: use this account name, for testing Ship Statistics. The next settings change saves it, so
        // it is taken only together with --data-dir (never into the real settings).
        if (Arg("--account") is { } account && args.Contains("--data-dir") && ((App)Current)._host is { } host)
            host.Settings.Current.PlayerName = account;
        // Ship Intelligence: --ship <name> opens a ship, --compare-ships "A;B;C" fills the comparison,
        // --ships-section <Database|Armour|Statistics|Comparison|Equipment> picks the section, --ship-tab
        // <Overview|Armament|Armour|Equipment|Performance> the tab of the open ship, --armament-part <Guns|Shells|Defences>
        // the part a narrow window shows of the Armament tab, --shell <AP|HE|SAP> the shell. Applied once the data is loaded.
        if (Arg("--ship") is { } shipName || Arg("--compare-ships") is not null || Arg("--ships-section") is not null)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            var tries = 0;
            t.Tick += (_, _) =>
            {
                if (shell.Ships.StateKind != "Ready" && ++tries < 60) return;
                t.Stop();
                if (Arg("--compare-ships") is { } list)
                {
                    foreach (var n in list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (shell.Ships.TryOpenShip(n)) shell.Ships.AddCurrentToComparisonCommand.Execute(null);
                }
                if (Arg("--ship") is { } s) shell.Ships.TryOpenShip(s);
                if (Arg("--ship-tab") is { } tabName && Enum.TryParse<ShipTab>(tabName, true, out var shipTab)) shell.Ships.Tab = shipTab;
                if (Arg("--armament-part") is { } partName && Enum.TryParse<ArmamentPart>(partName, true, out var part)) shell.Ships.Part = part;
                if (Arg("--shell") is { } kind) shell.Ships.ShowShellCommand.Execute(shell.Ships.Shells.FirstOrDefault(x => x.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)));
                if (Arg("--ships-section") is { } sec && Enum.TryParse<ShipSection>(sec, true, out var section)) shell.Ships.Section = section;
                if (Arg("--armour-view") is { } view) shell.Ships.SetArmourViewCommand.Execute(view);
                // --armour-part <Model|Layers|Plate> / --equipment-part <Upgrades|Modules>: the part a narrow window shows;
                // --armour-table: the table of all plates instead of the selected plate.
                if (Arg("--armour-part") is { } armourPart && Enum.TryParse<ArmourPart>(armourPart, true, out var ap)) shell.Ships.ArmourPart = ap;
                if (Arg("--equipment-part") is { } equipPart && Enum.TryParse<EquipmentPart>(equipPart, true, out var ep)) shell.Ships.EquipPart = ep;
                if (args.Contains("--armour-table")) shell.Ships.ShowArmourTable = true;
                if (Arg("--plate") is { } plate && int.TryParse(plate, out var key)) shell.Ships.SelectedPlateKey = key;
                // --plate thickest: the thickest plate, once the model is read
                if (Arg("--plate") == "thickest")
                {
                    var whenRead = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    whenRead.Tick += (_, _) =>
                    {
                        whenRead.Stop();
                        if (shell.Ships.PlateMap is { Count: > 0 } plates) shell.Ships.SelectedPlateKey = plates.Values.MaxBy(p => p.Thickness)!.Key;
                    };
                    whenRead.Start();
                }
                if (args.Contains("--citadel-only"))
                {
                    var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    later.Tick += (_, _) => { later.Stop(); shell.Ships.CitadelOnlyCommand.Execute(null); };
                    later.Start();
                }
            };
            t.Start();
        }
        if (args.Contains("--compare")) shell.Live.ShowComparison = true;
        // --history-find "text": the find box of Battle History. --history-compare: once the list has loaded, the two
        // battles at its top are compared (the drawer opens)
        if (Arg("--history-find") is { } historyFind) shell.History.FindText = historyFind;
        if (args.Contains("--history-compare"))
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (shell.History.Battles.Count < 2) return;
                shell.History.MarkForCompareCommand.Execute(shell.History.Battles[0]);
                shell.History.CompareToCommand.Execute(shell.History.Battles[1]);
            };
            t.Start();
        }
        // --player-search-tick N: once the list of Player Search is there, the first N players are ticked for the comparison
        if (int.TryParse(Arg("--player-search-tick"), out var ticks) && ticks > 0)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                foreach (var row in shell.PlayerSearch.Pages.Items.Take(ticks)) shell.PlayerSearch.ToggleComparedCommand.Execute(row);
            };
            t.Start();
        }
        // --select-player N: after the statistics have loaded, selects the Nth row (1-based) of your team, or of the
        // enemy team with a negative number, which opens the player card
        if (Arg("--select-player") is { } pick && int.TryParse(pick, out var nth) && nth != 0)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                var live = shell.SelectedPage == Page.Battle ? shell.Battle : shell.Live;
                var rows = (nth > 0 ? live.FriendlyView : live.EnemyView).Cast<PlayerRowViewModel>().ToList();
                live.SelectedPlayer = rows.ElementAtOrDefault(Math.Abs(nth) - 1);
            };
            t.Start();
        }
        // --fail-rows: after the statistics have loaded, the third row of each team is shown as a failed lookup ("Failed · Retry")
        if (args.Contains("--fail-rows"))
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                foreach (var row in new[] { shell.Live.FriendlyRows.Skip(2).FirstOrDefault(), shell.Live.EnemyRows.Skip(2).FirstOrDefault() })
                    row?.Update(new Core.Stats.PlayerSummary
                    {
                        Name = row.Summary.Name, Relation = row.Summary.Relation, ShipId = row.Summary.ShipId,
                        State = Core.Stats.LoadState.Error, StatusText = "The Wargaming API did not answer in time",
                    });
            };
            t.Start();
        }
        if (Arg("--switch-theme") is { } switchTo)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) => { t.Stop(); ((App)Current).SwitchTheme(switchTo); };
            t.Start();
        }
        if (Arg("--scroll") is { } scroll && double.TryParse(scroll, out var offset))
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                // Scroll the first ScrollViewer of the current page, for screenshots of long pages.
                var sv = FindAll<System.Windows.Controls.ScrollViewer>(window)
                    .Where(x => x.IsVisible).OrderByDescending(x => x.ExtentHeight).FirstOrDefault();
                sv?.ScrollToVerticalOffset(offset);
            });

        if (Arg("--snapshot") is { } png)
        {
            var wait = double.TryParse(Arg("--wait"), out var w) ? w : 3;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(wait) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                window = Current.MainWindow; // may have been rebuilt (theme switch)
                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)(window.ActualWidth * dpi.DpiScaleX), (int)(window.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(window);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = System.IO.File.Create(png)) enc.Save(fs);
                Current.Shutdown();
            };
            timer.Start();
        }
    }

    /// <summary>
    /// --analytics-sample: an invented result for each recorded Random, Ranked or Co-op battle without one (the same
    /// battle always gets the same numbers). Map, ship and rating are added by Analytics itself as for real results.
    /// </summary>
    private static void AddSampleResults(AppHost host)
    {
        try
        {
            var name = host.Settings.Current.PlayerName;
            long account = !string.IsNullOrWhiteSpace(name) && host.Accounts.Get(host.Region, [name]).TryGetValue(name, out var a) && a.AccountId is long known ? known : 1;
            var have = host.Results.Store.Since(DateTimeOffset.MinValue, 100_000).Select(r => r.BattleKey).ToHashSet();
            var rows = new List<Core.Stats.BattleResult>();
            foreach (var rec in host.History.List(500))
            {
                if (have.Contains(rec.BattleKey) || Core.Stats.ResultModes.FromMatchGroup(rec.MatchGroup) is not { } mode) continue;
                if (!Core.Game.ArenaInfoParser.TryParse(rec.ArenaJson, out var info, out _) || info!.Self is not { } self) continue;
                var rnd = new Random(rec.BattleKey.Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7fffffff);
                var won = rnd.NextDouble() < 0.52;
                var draw = !won && rnd.NextDouble() < 0.03;
                var survived = rnd.NextDouble() < (won ? 0.55 : 0.3);
                var damage = (long)(20_000 + rnd.NextDouble() * 110_000);
                var kills = rnd.Next(0, 4);
                var baseXp = (int)(damage / 90 + kills * 150 + (won ? 400 : 0));
                var life = survived ? 1100 + rnd.NextDouble() * 100 : 180 + rnd.NextDouble() * 900;
                var result = new Core.Stats.StatTotals(1, won ? 1 : 0, won || draw ? 0 : 1, draw ? 1 : 0, damage, baseXp * 2, kills, survived ? 1 : 0, 0);
                var extras = new Core.Personal.PersonalExtras
                {
                    Replay = new Core.Personal.ReplayBattleFacts
                    {
                        BaseXp = baseXp, Damage = damage, Kills = kills, Survived = survived, LifeTime = life,
                        TeamPosition = rnd.Next(1, 13), TeamSize = 12, Duration = 1200,
                    },
                };
                rows.Add(new Core.Stats.BattleResult(rec.BattleKey, rec.Region, account, mode, self.ShipId, rec.When, rec.When.AddMinutes(20),
                    Core.Stats.ResultStatus.Ok, result, result, rec.When.AddMinutes(25), extras));
            }
            host.Results.Store.UpsertMany(rows);
            host.Log.LogInformation("--analytics-sample: {Count} invented results added", rows.Count);
        }
        catch (Exception ex) { host.Log.LogWarning(ex, "--analytics-sample failed"); }
    }

    private static void StartSoak(ShellViewModel shell, int minutes)
    {
        var host = ((App)Current)._host!;
        var log = host.Log;
        var started = DateTime.UtcNow;
        var step = 0;
        var arena = host.History.List(1).FirstOrDefault() is { } rec && Core.Game.ArenaInfoParser.TryParse(rec.ArenaJson, out var info, out _) ? info : null;
        var pages = new[] { Page.Live, Page.Dashboard, Page.History, Page.Analytics, Page.Profiles, Page.Replays, Page.Ships, Page.Analytics };
        var rnd = new Random(42);
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        log.LogInformation("Soak: {Minutes} min, roster {HasRoster}", minutes, arena is not null);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        timer.Tick += (_, _) =>
        {
            try
            {
                step++;
                if (DateTime.UtcNow - started > TimeSpan.FromMinutes(minutes))
                {
                    timer.Stop();
                    log.LogInformation("Soak: finished after {Steps} steps", step);
                    Current.Shutdown();
                    return;
                }
                shell.SelectedPage = pages[step % pages.Length];
                if (arena is not null && step % 15 == 1) shell.Live.ShowBattle(arena, live: true);   // every 5 min: roster + API
                if (arena is not null && step % 15 == 8) shell.Live.RefreshCommand.Execute(null);      // forced refresh
                if (shell.SelectedPage == Page.Analytics)
                {
                    var f = shell.Personal.Filters;
                    f.Source = rnd.Next(2) == 0 ? Core.Personal.AnalyticsSource.Account : Core.Personal.AnalyticsSource.Recorded;
                    f.SetTiers(rnd.Next(3) == 0 ? [] : Enumerable.Range(rnd.Next(1, 9), rnd.Next(1, 4)));
                }
                if (shell.SelectedPage == Page.Profiles && step % 24 == 4 && host.Settings.Current.PlayerName is { } me) shell.OpenProfile(me);
                if (shell.SelectedPage == Page.Replays && shell.Replays.Scene is null && shell.Replays.Replays.Count > 0)
                    shell.Replays.OpenCommand.Execute(shell.Replays.Replays[0]);
                if (shell.SelectedPage == Page.Replays && shell.Replays.Scene is not null && !shell.Replays.IsPlaying)
                {
                    shell.Replays.Speed = 40;
                    shell.Replays.PlayPauseCommand.Execute(null);
                }
                if (step % 3 == 0)
                {
                    proc.Refresh();
                    log.LogInformation("Soak {Step}: managed {Managed} MB, working set {Ws} MB, private {Priv} MB, handles {Handles}, threads {Threads}, gen2 {Gen2}, cpu {Cpu} s",
                        step, GC.GetTotalMemory(false) / 1048576, proc.WorkingSet64 / 1048576, proc.PrivateMemorySize64 / 1048576, proc.HandleCount,
                        proc.Threads.Count, GC.CollectionCount(2), (int)proc.TotalProcessorTime.TotalSeconds);
                }
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Soak step {Step} failed", step);
            }
        };
        timer.Start();
    }

    /// <summary>Made-up clans for --clan-sample: the search finds those whose tag or name contains the text.</summary>
    private static List<Core.Clans.ClanListing> SampleClanListings(string text) =>
        Enumerable.Range(0, 24)
            .Select(i => new Core.Clans.ClanListing(1001 + i, i == 0 ? "DEMO" : $"DEMO{i}", i == 0 ? "Demo Flotilla" : $"Demo Squadron {i}", 50 - i * 2,
                DateTimeOffset.Now.AddDays(-400 - i * 37)))
            .Where(c => text.Length == 0 || c.Tag.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || "sample".Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>A made-up clan for --clan-sample: members of every role with statistics, some hidden, recent joins and departures.</summary>
    private static Core.Clans.ClanView SampleClan(Core.Api.Region region, long clanId)
    {
        var now = DateTimeOffset.Now;
        var random = new Random(7);
        string[] roles = ["commander", "executive_officer", "executive_officer", "recruitment_officer", "commissioned_officer", "commissioned_officer", "officer", "officer"];
        var members = Enumerable.Range(1, 44).Select(i => new Core.Clans.ClanMember(900_000 + i, $"Sample_Sailor_{i:00}",
            i <= roles.Length ? roles[i - 1] : "private", i % 9 == 0 ? now.AddDays(-random.Next(1, 29)) : now.AddDays(-random.Next(40, 1500)))).ToList();
        var stats = members.ToDictionary(m => m.AccountId, m => m.AccountId % 11 == 0
            ? new Core.Clans.MemberStats(null, null, null, true)
            : new Core.Clans.MemberStats(random.Next(5, 22_000), 42 + random.NextDouble() * 24, now.AddDays(-random.Next(0, 90)), false));
        var left = Enumerable.Range(1, 6).Select(i => new Core.Clans.LeftMember(800_000 + i, $"Sample_Former_{i:00}", i == 1 ? "officer" : "private",
            now.AddDays(-300 - i * 20), now.AddDays(-i * 4 - 1), now.AddDays(-i * 4))).ToList();
        var listing = SampleClanListings("").FirstOrDefault(c => c.ClanId == clanId) ?? SampleClanListings("")[0];
        var info = new Core.Clans.ClanInfo(listing.ClanId, listing.Tag, listing.Name,
            "A made-up clan for development pictures; none of it comes from the Wargaming API.\n" +
            "Members are expected to play in the clan battles season and to keep their statistics visible.\n" +
            "Training on Tuesday and Thursday evenings, clan battles on Wednesday, Saturday and Sunday. Newcomers get a mentor for their first month.\n" +
            "Voice chat is required for clan battles and optional otherwise.\n" +
            "Ask any officer about joining; the recruitment officer answers within a day.",
            listing.CreatedAt, members.Count, members[0].Name, "Sample_Founder", "DEMOO", null, now.AddDays(-200), false);
        var record = new Core.Clans.ClanRecord(region, listing.ClanId, listing.Tag, listing.Name, true, now.AddDays(-60), now.AddHours(-3));
        return new Core.Clans.ClanView(region, info, members, stats, left, record);
    }

    private static IEnumerable<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var c in FindAll<T>(child)) yield return c;
        }
    }
}
#endif
