using Foretop.Core.Settings;
using Xunit;

namespace Foretop.Tests;

public class SettingsTests : IDisposable
{
    private sealed class PlainProtector : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string? Unprotect(string protectedValue) => protectedValue;
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "foretop-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Hidden_live_columns_are_saved_and_read_back()
    {
        var store = new SettingsStore(FilePath, new PlainProtector());
        var s = store.Clone();
        s.HiddenLiveColumns = ["XP", "SHIP BTL"];
        store.Save(s);

        var again = new SettingsStore(FilePath, new PlainProtector());
        Assert.Equal(["XP", "SHIP BTL"], again.Current.HiddenLiveColumns);
    }

    [Fact]
    public void The_account_line_is_first_unless_the_file_says_otherwise()
    {
        // No settings file, and a file written before the choice existed (1.14.1 and earlier): the account line first.
        Assert.True(new AppSettings().LiveAccountLineFirst);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Region": "Eu", "HiddenLiveColumns": ["XP"] }""");
        var store = new SettingsStore(FilePath, new PlainProtector());
        Assert.True(store.Current.LiveAccountLineFirst);

        // Turned off, it stays off.
        var s = store.Clone();
        s.LiveAccountLineFirst = false;
        store.Save(s);
        var again = new SettingsStore(FilePath, new PlainProtector());
        Assert.False(again.Current.LiveAccountLineFirst);
        Assert.Equal(["XP"], again.Current.HiddenLiveColumns);

        // A file of 1.14.2, where it was off unless turned on, keeps what it says, either way.
        File.WriteAllText(FilePath, """{ "Region": "Eu", "LiveAccountLineFirst": false }""");
        Assert.False(new SettingsStore(FilePath, new PlainProtector()).Current.LiveAccountLineFirst);
        File.WriteAllText(FilePath, """{ "Region": "Eu", "LiveAccountLineFirst": true }""");
        Assert.True(new SettingsStore(FilePath, new PlainProtector()).Current.LiveAccountLineFirst);
    }

    [Fact]
    public void Settings_from_an_older_version_show_every_column()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Region": "Eu", "CompactMode": true }""");

        var store = new SettingsStore(FilePath, new PlainProtector());
        Assert.True(store.Current.CompactMode);
        Assert.Empty(store.Current.HiddenLiveColumns);
    }

    [Fact]
    public void A_file_that_is_not_settings_is_kept_and_defaults_are_used()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ this is not json");

        var store = new SettingsStore(FilePath, new PlainProtector());

        Assert.Equal(new AppSettings().Theme, store.Current.Theme);
        Assert.Contains("default settings", store.LoadNote);
        var copy = Assert.Single(Directory.GetFiles(_dir, "settings.json.broken-*"));
        Assert.Equal("{ this is not json", File.ReadAllText(copy));
    }

    [Fact]
    public void A_settings_file_another_program_holds_stops_the_start_with_a_readable_reason()
    {
        // Starting with defaults instead would overwrite the real settings (application ID included) at the next save.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "CompactMode": true }""");
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var ex = Assert.Throws<IOException>(() => new SettingsStore(FilePath, new PlainProtector()));
            Assert.Contains("settings file", ex.Message);
            Assert.Contains(FilePath, ex.Message);
        }
        Assert.Equal("""{ "CompactMode": true }""", File.ReadAllText(FilePath)); // untouched
        Assert.True(new SettingsStore(FilePath, new PlainProtector()).Current.CompactMode); // readable again once released
    }

    [Fact]
    public void Numbers_outside_their_range_are_brought_back_instead_of_breaking_the_start()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """
            { "Region": 99, "ApiRatePerSecond": 1e300, "PlayerCacheMinutes": -5, "ClanCacheHours": 2147483647,
              "AccountIdCacheDays": 2147483647, "StatsMinTier": 40, "WindowWidth": 1e300, "WindowHeight": -3,
              "Theme": null, "StatsView": null, "StatsMode": null, "HiddenLiveColumns": null }
            """);

        var s = new SettingsStore(FilePath, new PlainProtector()).Current;

        Assert.Equal(Core.Api.Region.Eu, s.Region);
        Assert.Equal(10, s.ApiRatePerSecond);
        Assert.Equal(0, s.PlayerCacheMinutes);
        Assert.Equal(24 * 30, s.ClanCacheHours);
        Assert.Equal(3650, s.AccountIdCacheDays);
        Assert.Equal(11, s.StatsMinTier);
        Assert.Equal(20_000, s.WindowWidth);
        Assert.Equal(0, s.WindowHeight);
        Assert.Equal("System", s.Theme);
        Assert.Equal("Filtered", s.StatsView);
        Assert.Equal("Random", s.StatsMode);
        Assert.Empty(s.HiddenLiveColumns);
        // The cache ages are used as time spans: these must not throw.
        _ = TimeSpan.FromHours(s.ClanCacheHours) + TimeSpan.FromDays(s.AccountIdCacheDays) + TimeSpan.FromMinutes(s.PlayerCacheMinutes);
    }

    [Fact]
    public void A_choice_that_cannot_be_written_still_applies_for_this_run_and_is_reported()
    {
        var store = new SettingsStore(FilePath, new PlainProtector());
        var first = store.Clone();
        first.CompactMode = true;
        store.Save(first);

        Exception? reported = null;
        AppSettings? announced = null;
        store.SaveFailed += ex => reported = ex;
        store.Changed += s => announced = s;
        var changed = store.Clone();
        changed.SidebarCollapsed = true;
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(store.TrySave(changed));

        Assert.NotNull(reported);
        Assert.Same(changed, announced);
        Assert.True(store.Current.SidebarCollapsed);
        Assert.False(new SettingsStore(FilePath, new PlainProtector()).Current.SidebarCollapsed); // the file kept the last saved state
        Assert.True(store.TrySave(changed)); // and the choice is written once the file is free again
        Assert.True(new SettingsStore(FilePath, new PlainProtector()).Current.SidebarCollapsed);
    }

    [Fact]
    public void A_new_installation_does_not_look_up_karma_until_it_is_turned_on()
    {
        // No settings file: nothing is sent to WoWS Karma (a third party) unasked.
        var store = new SettingsStore(FilePath, new PlainProtector());
        Assert.False(store.Current.ShowWowsKarma);

        var s = store.Clone();
        s.CompactMode = true; // any save: the choice "off" is written down and stays
        store.Save(s);
        Assert.False(new SettingsStore(FilePath, new PlainProtector()).Current.ShowWowsKarma);

        s = store.Clone();
        s.ShowWowsKarma = true;
        store.Save(s);
        Assert.True(new SettingsStore(FilePath, new PlainProtector()).Current.ShowWowsKarma);
    }

    [Theory]
    [InlineData("""{ "Region": "Eu", "CompactMode": true }""", true)] // written before the setting existed: it was on
    [InlineData("""{ "Region": "Eu", "ShowWowsKarma": true }""", true)]
    [InlineData("""{ "Region": "Eu", "ShowWowsKarma": false }""", false)] // turned off by the user: stays off
    public void An_existing_installation_keeps_its_karma_setting(string file, bool expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, file);

        Assert.Equal(expected, new SettingsStore(FilePath, new PlainProtector()).Current.ShowWowsKarma);
    }
}
