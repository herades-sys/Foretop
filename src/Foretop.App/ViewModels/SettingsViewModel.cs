using System.Diagnostics;
using System.IO;
using Foretop.App.Services;
using Foretop.Core.Api;
using Foretop.Core.Game;
using Foretop.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Foretop.App.ViewModels;

public sealed record RegionOption(Region Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One line of the detection check, ready for display.</summary>
public sealed record CheckRow(string Name, string Detail, string Symbol, string Level);

/// <summary>The sections of the Settings page; one is on screen at a time.</summary>
public enum SettingsSection
{
    General,
    Appearance,
    Api,
    Interface,
    Data,
    Detection,
    About,
}

/// <summary>A section in the list at the side of Settings (or in the choice above it in a narrow window).</summary>
public sealed record SettingsSectionOption(SettingsSection Value, string Label, string Note)
{
    public override string ToString() => Label;
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private AppSettings _draft;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        _draft = host.Settings.Clone();
        Load();
        // Without an application ID the statistics are what is missing: Settings opens where it is entered (the
        // "Add application ID" buttons of Live Battle and the Dashboard lead here).
        Section = IsEditingApplicationId ? SettingsSection.Api : SettingsSection.General;
        // The account name is also learned from live battles while this page exists: follow it unless it is being edited.
        host.Settings.Changed += current => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (PlayerName.Trim() == (_loadedPlayerName ?? "")) PlayerName = current.PlayerName ?? "";
            _loadedPlayerName = current.PlayerName;
        });
    }

    /// <summary>The account name as last loaded or learned; Save only replaces it when the field was edited.</summary>
    private string? _loadedPlayerName;

    /// <summary>The sections, in the order of the list at the side.</summary>
    public IReadOnlyList<SettingsSectionOption> Sections { get; } =
    [
        new(SettingsSection.General, "General", "Start-up, battle detection and the game"),
        new(SettingsSection.Appearance, "Appearance", "Theme, font and text size"),
        new(SettingsSection.Api, "API", "The Wargaming API, where the statistics come from"),
        new(SettingsSection.Interface, "Interface", "Live Battle and what it looks up"),
        new(SettingsSection.Data, "Data", "Cache, stored data and privacy"),
        new(SettingsSection.Detection, "Detection check", "Why a battle is or is not picked up"),
        new(SettingsSection.About, "About", "Version, updates and logs"),
    ];

    /// <summary>The section on screen. Values of the other sections stay as they are; Save saves all of them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionTitle), nameof(SectionNote))]
    private SettingsSection _section;

    private SettingsSectionOption SectionOption => Sections.FirstOrDefault(s => s.Value == Section) ?? Sections[0];

    /// <summary>The head of the section on screen ("GENERAL").</summary>
    public string SectionTitle => SectionOption.Label.ToUpperInvariant();

    /// <summary>What the section on screen is about, beside its head.</summary>
    public string SectionNote => SectionOption.Note;

    /// <summary>
    /// A picture taken with --anonymize must not show the account name: the field then shows the name as the other
    /// pages do ("You") and cannot be edited. Off in normal use.
    /// </summary>
    public bool HidesAccountName => Services.Anonymizer.Enabled;

    /// <summary>The account name as it is shown while <see cref="HidesAccountName"/> is on.</summary>
    public string AccountNameShown => Services.Anonymizer.Name(PlayerName);

    partial void OnPlayerNameChanged(string value) => OnPropertyChanged(nameof(AccountNameShown));

    public IReadOnlyList<RegionOption> RegionOptions { get; } =
        [new(Region.Eu, "Europe"), new(Region.Na, "North America"), new(Region.Asia, "Asia")];

    [ObservableProperty] private Region _region;
    [ObservableProperty] private string _applicationId = "";
    [ObservableProperty] private string _gameRoot = "";
    [ObservableProperty] private string _playerName = "";

    /// <summary>
    /// The game folder Foretop finds by itself. Looked for when Settings first shows it and off the UI thread: the
    /// search reads the registry and the disk, and this view model is built before the first window.
    /// </summary>
    public string DetectedRoot
    {
        get
        {
            if (_detectedRoot is null)
            {
                _detectedRoot = "searching…";
                FindDetectedRootAsync().LogFailure(_host.Log, "Looking for the game folder");
            }
            return _detectedRoot;
        }
    }
    private string? _detectedRoot;

    private async Task FindDetectedRootAsync()
    {
        string? found = null;
        try { found = await Task.Run(GameLocator.FindGameRoot); }
        finally
        {
            _detectedRoot = found ?? "not found";
            OnPropertyChanged(nameof(DetectedRoot));
        }
    }
    [ObservableProperty] private bool _autoDetectBattles;
    [ObservableProperty] private bool _switchToLiveOnBattle;
    [ObservableProperty] private bool _compactMode;
    [ObservableProperty] private string _theme = "System";

    public IReadOnlyList<string> ThemeOptions => Services.ThemeManager.Options;

    /// <summary>Installed fonts, read when Settings is first shown (not before the first window: it takes a while
    /// with many fonts). The saved font is picked in the list at that moment.</summary>
    public IReadOnlyList<Services.FontOption> FontOptions
    {
        get
        {
            if (_fontOptions is null)
            {
                _fontOptions = Services.FontManager.InstalledFonts();
                Font = _fontOptions.FirstOrDefault(f => string.Equals(f.Name, _draft.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? _fontOptions[0];
            }
            return _fontOptions;
        }
    }
    private IReadOnlyList<Services.FontOption>? _fontOptions;
    public IReadOnlyList<Services.ScaleOption> TextScaleOptions => Services.FontManager.TextScales;
    [ObservableProperty] private Services.FontOption? _font;
    [ObservableProperty] private Services.ScaleOption? _textScale;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _showStartupScreen;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _showBots;
    [ObservableProperty] private bool _showWowsKarma;
    [ObservableProperty] private bool _showClanLeagues;
    [ObservableProperty] private bool _checkForUpdates;
    public Services.UpdateService Updates => _host.Updates;
    [ObservableProperty] private double _apiRatePerSecond;
    [ObservableProperty] private int _playerCacheMinutes;
    [ObservableProperty] private int _clanCacheHours;
    [ObservableProperty] private string _testResult = "";
    /// <summary>The last application ID test failed: its result is shown in red.</summary>
    [ObservableProperty] private bool _testFailed;
    [ObservableProperty] private string _saveResult = "";
    [ObservableProperty] private bool _isTesting;

    /// <summary>
    /// A saved ID is hidden behind a "Saved" line; the input box only appears when there is no ID yet or after "Change".
    /// </summary>
    [ObservableProperty] private bool _isEditingApplicationId;

    [RelayCommand]
    private void EditApplicationId() => IsEditingApplicationId = true;

    public string DataFolder => AppPaths.DataDir;
    public string VersionText => $"Foretop {AppInfo.Version}";

    public System.Collections.ObjectModel.ObservableCollection<CheckRow> Checks { get; } = [];
    [ObservableProperty] private bool _isChecking;

    /// <summary>Runs the detection check (file system and process list) plus an API test, without saving anything.</summary>
    [RelayCommand]
    private async Task RunChecks()
    {
        IsChecking = true;
        try
        {
            await RunChecksCore();
        }
        finally
        {
            IsChecking = false;
        }
    }

    private async Task RunChecksCore()
    {
        Checks.Clear();
        var root = string.IsNullOrWhiteSpace(GameRoot) ? null : GameRoot.Trim();
        var results = await Task.Run(() => GameDiagnostics.Run(root));
        foreach (var c in results) Checks.Add(Row(c.Name, c.Detail, c.Level));

        if (string.IsNullOrWhiteSpace(ApplicationId))
            Checks.Add(Row("Wargaming API", "No application ID entered.", CheckLevel.Problem));
        else
        {
            var (ok, message) = await _host.Api.TestApplicationIdAsync(Region, ApplicationId.Trim(), CancellationToken.None);
            Checks.Add(Row("Wargaming API", $"{RegionOptions.First(r => r.Value == Region).Label}: {message}", ok ? CheckLevel.Ok : CheckLevel.Problem));
        }
        Checks.Add(Row("Watcher", _host.Watcher.Status.Message, CheckLevel.Info));
        IsChecking = false;
    }

    /// <summary>A line of the detection check with its symbol.</summary>
    internal static CheckRow Row(string name, string detail, CheckLevel level) => new(name, detail, level switch
    {
        CheckLevel.Ok => "✓",
        CheckLevel.Warning => "!",
        CheckLevel.Problem => "✗",
        _ => "i",
    }, level.ToString());
    public string CacheInfo => $"{_host.Cache.Count():N0} cached API responses · {_host.Ships.Count:N0} ships in catalogue";

    public string PrivacyCleanupInfo => _host.LastPrivacyCleanup is not { } p
        ? "The cleanup runs shortly after start and then once a day."
        : $"Last cleanup {p.At.LocalDateTime:g}: " + (p.Total == 0
            ? "nothing was old enough to remove."
            : string.Join("; ", new[]
              {
                  p.BattlesCleared > 0 ? $"other players removed from {p.BattlesCleared:N0} recorded battle{(p.BattlesCleared == 1 ? "" : "s")}" : null,
                  DeletedText(p),
              }.Where(s => s is not null)) + ".");

    private static string? DeletedText(Core.Data.PrivacyCleanupResult p)
    {
        var parts = new[]
        {
            p.Snapshots > 0 ? $"{p.Snapshots:N0} statistics snapshots" : null,
            p.Accounts > 0 ? $"{p.Accounts:N0} player names" : null,
            p.ClanMembers > 0 ? $"{p.ClanMembers:N0} clan members" : null,
            p.Clans > 0 ? $"{p.Clans:N0} clans" : null,
            p.LogArchives > 0 ? $"{p.LogArchives:N0} old log archives" : null,
            p.DatabaseCopies > 0 ? $"{p.DatabaseCopies:N0} old database cop{(p.DatabaseCopies == 1 ? "y" : "ies")}" : null,
            p.ListEntries > 0 ? $"{p.ListEntries:N0} old entr{(p.ListEntries == 1 ? "y" : "ies")} of the viewed players and searches" : null,
        }.Where(s => s is not null).ToList();
        return parts.Count == 0 ? null : "deleted " + string.Join(", ", parts);
    }

    private void Load()
    {
        Region = _draft.Region;
        ApplicationId = _host.Settings.GetApplicationId() ?? "";
        IsEditingApplicationId = string.IsNullOrWhiteSpace(ApplicationId);
        GameRoot = _draft.GameRoot ?? "";
        PlayerName = _draft.PlayerName ?? "";
        _loadedPlayerName = _draft.PlayerName;
        AutoDetectBattles = _draft.AutoDetectBattles;
        SwitchToLiveOnBattle = _draft.SwitchToLiveOnBattle;
        CompactMode = _draft.CompactMode;
        Theme = Services.ThemeManager.Options.Contains(_draft.Theme) ? _draft.Theme : "System";
        TextScale = TextScaleOptions.FirstOrDefault(o => Math.Abs(o.Value - _draft.TextScale) < 0.001) ?? TextScaleOptions[1];
        StartWithWindows = _draft.StartWithWindows;
        StartMinimized = _draft.StartMinimized;
        ShowStartupScreen = _draft.ShowStartupScreen;
        ShowBots = _draft.ShowBots;
        ShowWowsKarma = _draft.ShowWowsKarma;
        ShowClanLeagues = _draft.ShowClanLeagues;
        CheckForUpdates = _draft.CheckForUpdates;
        ApiRatePerSecond = _draft.ApiRatePerSecond;
        PlayerCacheMinutes = _draft.PlayerCacheMinutes;
        ClanCacheHours = _draft.ClanCacheHours;
    }

    [RelayCommand]
    private void Save()
    {
        var s = _host.Settings.Clone();
        s.Region = Region;
        _host.Settings.SetApplicationId(s, ApplicationId);
        s.GameRoot = string.IsNullOrWhiteSpace(GameRoot) ? null : GameRoot.Trim();
        if (PlayerName.Trim() != (_loadedPlayerName ?? "")) // edited here; otherwise keep the current (maybe learned) name
            s.PlayerName = string.IsNullOrWhiteSpace(PlayerName) ? null : PlayerName.Trim();
        s.AutoDetectBattles = AutoDetectBattles;
        s.SwitchToLiveOnBattle = SwitchToLiveOnBattle;
        s.CompactMode = CompactMode;
        s.Theme = Theme;
        if (_fontOptions is not null) s.FontFamily = Font?.Name; // the list was never shown: the saved font stays
        s.TextScale = TextScale?.Value ?? 1.0;
        s.StartWithWindows = StartWithWindows;
        s.StartMinimized = StartMinimized;
        s.ShowStartupScreen = ShowStartupScreen;
        s.ShowBots = ShowBots;
        s.ShowWowsKarma = ShowWowsKarma;
        s.ShowClanLeagues = ShowClanLeagues;
        s.CheckForUpdates = CheckForUpdates;
        s.ApiRatePerSecond = Math.Clamp(ApiRatePerSecond, 1, 10);
        s.PlayerCacheMinutes = Math.Clamp(PlayerCacheMinutes, 0, 7 * 24 * 60);
        s.ClanCacheHours = Math.Clamp(ClanCacheHours, 0, 24 * 30);

        try
        {
            _host.Settings.Save(s);
            StartupRegistration.Apply(s.StartWithWindows, s.StartMinimized);
            _draft = s;
            ApiRatePerSecond = s.ApiRatePerSecond;
            _host.Watcher.Poke();
            SaveResult = "Saved.";
            if (!string.IsNullOrWhiteSpace(ApplicationId)) IsEditingApplicationId = false;
            _host.Ships.EnsureLoadedAsync(s.Region, CancellationToken.None).LogFailure(_host.Log, "Loading the ship list");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveResult = "Could not save: " + FriendlyError.Of(ex);
        }
    }

    [RelayCommand]
    private async Task TestApplicationId()
    {
        if (string.IsNullOrWhiteSpace(ApplicationId))
        {
            TestFailed = false;
            TestResult = "Enter an application ID first.";
            return;
        }
        IsTesting = true;
        TestFailed = false;
        TestResult = "Testing…";
        var (ok, message) = await _host.Api.TestApplicationIdAsync(Region, ApplicationId.Trim(), CancellationToken.None);
        TestResult = (ok ? "✓ " : "✗ ") + message;
        TestFailed = !ok;
        IsTesting = false;
    }

    [RelayCommand]
    private void BrowseGameRoot()
    {
        var dlg = new OpenFolderDialog { Title = "Select the World of Warships folder" };
        if (dlg.ShowDialog() != true) return;
        GameRoot = dlg.FolderName;
        if (!GameLocator.LooksLikeGameRoot(GameRoot))
            SaveResult = "That folder does not look like a World of Warships install (no game_info.xml or bin + replays).";
    }

    [RelayCommand]
    private void OpenDeveloperPortal() =>
        Process.Start(new ProcessStartInfo("https://developers.wargaming.net/applications/") { UseShellExecute = true });

    [RelayCommand]
    private void OpenLogFolder() =>
        Process.Start(new ProcessStartInfo(AppPaths.LogDir) { UseShellExecute = true });

    [RelayCommand]
    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });

    [RelayCommand]
    private void InvalidateCache()
    {
        _host.Cache.Invalidate();
        SaveResult = "Cached statistics marked stale; they are fetched again on next use.";
        OnPropertyChanged(nameof(CacheInfo));
    }
}
