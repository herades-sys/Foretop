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
    public void Settings_from_an_older_version_show_every_column()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Region": "Eu", "CompactMode": true }""");

        var store = new SettingsStore(FilePath, new PlainProtector());
        Assert.True(store.Current.CompactMode);
        Assert.Empty(store.Current.HiddenLiveColumns);
    }
}
