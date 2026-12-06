using System.Text.Json;
using System.Text.Json.Serialization;
using Foretop.Core.Api;

namespace Foretop.Core.Settings;

public sealed class AppSettings
{
    public Region Region { get; set; } = Region.Eu;

    /// <summary>DPAPI-protected application ID (base64). Never stored in plain text.</summary>
    public string? ProtectedApplicationId { get; set; }

    /// <summary>Manual game folder; empty = detect automatically.</summary>
    public string? GameRoot { get; set; }

    public bool AutoDetectBattles { get; set; } = true;
    public bool SwitchToLiveOnBattle { get; set; } = true;
    public bool CompactMode { get; set; }
    /// <summary>Sidebar shows only the page icons.</summary>
    public bool SidebarCollapsed { get; set; }
    /// <summary>Interface font family; null = Foretop's default (Segoe UI).</summary>
    public string? FontFamily { get; set; }
    /// <summary>Size of the whole interface, 1 = 100 %.</summary>
    public double TextScale { get; set; } = 1.0;
    /// <summary>Look for a newer Foretop on GitHub after start and once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Live Battle statistics filter: minimum tier (0 = all tiers, 11 = tier XI only).</summary>
    public int StatsMinTier { get; set; }
    /// <summary>
    /// Not used since 1.14: a set filter always replaces the account statistics. Up to 1.13 this chose Overall,
    /// Filtered or Both; the value is kept so that the file stays as an earlier version wrote it.
    /// </summary>
    public string StatsView { get; set; } = "Filtered";
    /// <summary>Live Battle game mode: Random, Ranked, Coop, Operations or Battle (the battle's own mode).</summary>
    public string StatsMode { get; set; } = "Random";
    /// <summary>Keep the statistics filter for the next start; otherwise Foretop starts with all tiers.</summary>
    public bool RememberStatsFilter { get; set; } = true;
    public bool StartMinimized { get; set; }
    /// <summary>Show the startup screen (API and update checks) while Foretop opens.</summary>
    public bool ShowStartupScreen { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool ShowBots { get; set; } = true;
    /// <summary>
    /// Look up players' karma on WoWS Karma (wows-karma.com; sends the battle's account IDs there). Off until the user
    /// turns it on: a third party is not sent anything unasked. It was on by default up to 1.11.3; a settings file from
    /// then keeps it on (<see cref="SettingsStore"/>).
    /// </summary>
    public bool ShowWowsKarma { get; set; }
    /// <summary>
    /// Colour clan tags by the clan's league in Clan Battles. Asks Wargaming's clan site (clans.worldofwarships.eu,
    /// .com, .asia) for the clans of the players in the battle; only clan IDs are sent, and to Wargaming, where the
    /// statistics come from too, so it is on unless turned off.
    /// </summary>
    public bool ShowClanLeagues { get; set; } = true;
    /// <summary>
    /// Live Battle team table columns and row lines the user turned off: column headers ("XP", "KARMA") and the keys
    /// of <see cref="LiveColumns"/>. Player and ship always show. Files of 1.13 and earlier can name the four former
    /// ship columns; <see cref="LiveColumns.Migrate"/> reads them.
    /// </summary>
    public List<string> HiddenLiveColumns { get; set; } = [];
    /// <summary>
    /// Live Battle, with both lines of a row shown: the account line stands on top and is the large one, the line
    /// "in this ship" below it. Off: the ship line is on top. On unless turned off since 1.14.3; in 1.14.2 it was off
    /// unless turned on, and a file that names it keeps what it says.
    /// </summary>
    public bool LiveAccountLineFirst { get; set; } = true;

    /// <summary>The player's own nickname, learnt from the last live battle (shown in the sidebar).</summary>
    public string? PlayerName { get; set; }
    /// <summary>"System" (follow Windows), "Dark" or "Light".</summary>
    public string Theme { get; set; } = "System";

    /// <summary>Requests per second sent to the Wargaming API (limit for standalone apps is about 10).</summary>
    public double ApiRatePerSecond { get; set; } = 8;

    public int PlayerCacheMinutes { get; set; } = 60;
    public int ClanCacheHours { get; set; } = 24;
    public int AccountIdCacheDays { get; set; } = 30;

    public double WindowWidth { get; set; } = 1720;
    public double WindowHeight { get; set; } = 900;
}

public interface ISecretProtector
{
    string Protect(string plain);
    string? Unprotect(string protectedValue);
}

/// <summary>Loads and saves settings.json in the app data folder.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly ISecretProtector _protector;

    public SettingsStore(string path, ISecretProtector protector)
    {
        _path = path;
        _protector = protector;
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? Changed;

    public string? GetApplicationId() =>
        string.IsNullOrEmpty(Current.ProtectedApplicationId) ? null : _protector.Unprotect(Current.ProtectedApplicationId);

    public void SetApplicationId(AppSettings target, string? appId) =>
        target.ProtectedApplicationId = string.IsNullOrWhiteSpace(appId) ? null : _protector.Protect(appId.Trim());

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
        File.Move(tmp, _path, overwrite: true);
        Current = s;
        Changed?.Invoke(s);
    }

    /// <summary>
    /// Saves a choice made outside the Settings page (window size, sidebar, columns, filters). When the file cannot be
    /// written the choice still applies for this run, the failure is reported through <see cref="SaveFailed"/> and
    /// false is returned; the Settings page itself uses <see cref="Save"/> and shows the error.
    /// </summary>
    public bool TrySave(AppSettings s)
    {
        try
        {
            Save(s);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Current = s;
            SaveFailed?.Invoke(ex);
            Changed?.Invoke(s);
            return false;
        }
    }

    /// <summary>Raised when <see cref="TrySave"/> could not write the file (for the log).</summary>
    public event Action<Exception>? SaveFailed;

    /// <summary>Set when settings.json could not be understood and defaults are used instead: what happened, for the log.</summary>
    public string? LoadNote { get; private set; }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(Current, Json), Json)!;

    private AppSettings Load()
    {
        if (!File.Exists(_path)) return new AppSettings();
        var text = ReadWithRetry();
        try
        {
            var loaded = Normalize(JsonSerializer.Deserialize<AppSettings>(text, Json) ?? new AppSettings());
            KeepEarlierDefaults(loaded, text);
            return loaded;
        }
        catch (JsonException ex)
        {
            // Unreadable settings: keep the file for inspection, start with defaults.
            var copy = _path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try
            {
                File.Copy(_path, copy, overwrite: true);
                LoadNote = $"The settings file could not be understood ({ex.Message}); it was kept as {copy} and Foretop started with default settings.";
            }
            catch (Exception io) when (io is IOException or UnauthorizedAccessException)
            {
                LoadNote = $"The settings file could not be understood ({ex.Message}) and no copy could be kept ({io.Message}); Foretop started with default settings.";
            }
        }
        return new AppSettings();
    }

    /// <summary>
    /// A setting whose default changed keeps, for an existing installation, the value it has been running with. The
    /// karma lookup was on unless turned off; a settings file that does not name it (written before the setting
    /// existed) therefore means "on". Only an installation without a settings file starts with it off.
    /// </summary>
    private static void KeepEarlierDefaults(AppSettings s, string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && !doc.RootElement.TryGetProperty(nameof(AppSettings.ShowWowsKarma), out _))
            s.ShowWowsKarma = true;
    }

    /// <summary>
    /// Another program (a virus scanner, a sync tool) can hold the file for a moment: try a few times. A file that stays
    /// unreadable stops the start with a clear message. Starting with defaults instead would overwrite the user's
    /// settings, the application ID included, at the next save.
    /// </summary>
    private string ReadWithRetry()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllText(_path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 3)
                    throw new IOException($"Foretop's settings file is in use or cannot be read ({_path}). Close programs that may have it open and start Foretop again.", ex);
                Thread.Sleep(150 * (attempt + 1));
            }
        }
    }

    /// <summary>
    /// Brings values of a hand-edited or damaged file back into the ranges the Settings page allows, so that one bad
    /// number cannot stop the app from starting (an infinite window width, a cache age too large for a time span).
    /// </summary>
    internal static AppSettings Normalize(AppSettings s)
    {
        var d = new AppSettings();
        if (!Enum.IsDefined(s.Region)) s.Region = d.Region;
        s.ApiRatePerSecond = double.IsFinite(s.ApiRatePerSecond) ? Math.Clamp(s.ApiRatePerSecond, 1, 10) : d.ApiRatePerSecond;
        s.PlayerCacheMinutes = Math.Clamp(s.PlayerCacheMinutes, 0, 7 * 24 * 60);
        s.ClanCacheHours = Math.Clamp(s.ClanCacheHours, 0, 24 * 30);
        s.AccountIdCacheDays = Math.Clamp(s.AccountIdCacheDays, 0, 3650);
        s.StatsMinTier = Math.Clamp(s.StatsMinTier, 0, 11);
        if (!double.IsFinite(s.TextScale)) s.TextScale = d.TextScale;
        s.WindowWidth = double.IsFinite(s.WindowWidth) ? Math.Clamp(s.WindowWidth, 0, 20_000) : d.WindowWidth;
        s.WindowHeight = double.IsFinite(s.WindowHeight) ? Math.Clamp(s.WindowHeight, 0, 20_000) : d.WindowHeight;
        s.StatsView ??= d.StatsView;
        s.StatsMode ??= d.StatsMode;
        s.Theme ??= d.Theme;
        s.HiddenLiveColumns ??= [];
        s.HiddenLiveColumns.RemoveAll(c => c is null);
        return s;
    }
}
