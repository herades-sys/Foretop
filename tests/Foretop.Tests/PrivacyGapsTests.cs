using System.Globalization;
using System.Text;
using Foretop.Core.Api;
using Foretop.Core.Data;
using Foretop.Core.Stats;
using Microsoft.Data.Sqlite;

namespace Foretop.Tests;

/// <summary>
/// "Other players' data is removed after 90 days, yours stays": the places where that did not hold. Databases set
/// aside as damaged, deleted rows still readable in the file, and your own snapshots when Foretop never saw a live battle.
/// </summary>
public class PrivacyGapsTests : IDisposable
{
    private const long Me = 500100200;
    private const long Other = 600300400;
    private const long Namesake = 700500600;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "foretop-tests", "privacy-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly Database _db;

    /// <summary>"Now" for the cleanup: 100 days ahead, so rows written today are past the 90 days.</summary>
    private static readonly DateTimeOffset Later = DateTimeOffset.UtcNow.AddDays(100);

    public PrivacyGapsTests() => _db = new Database(Path.Combine(_dir, "foretop.db"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } // test scratch folder only
    }

    private static StatTotals Totals(int battles) => new(battles, battles / 2, 0, 0, 1000L * battles, 100L * battles, 1, 1, 0);

    [Fact]
    public void Your_own_snapshots_stay_when_only_the_nickname_in_Settings_says_which_account_is_yours()
    {
        // No battle result: Foretop was used for profiles and replays, never during a battle.
        var snaps = new SnapshotStore(_db);
        snaps.AddIfChanged(Region.Eu, Me, Totals(10));
        snaps.AddIfChanged(Region.Eu, Other, Totals(20));
        snaps.AddIfChanged(Region.Na, Namesake, Totals(30));
        var accounts = new AccountStore(_db);
        accounts.Put(Region.Eu, "My_Nick", Me, "My_Nick");
        accounts.Put(Region.Eu, "Other", Other, "Other");
        accounts.Put(Region.Na, "My_Nick", Namesake, "My_Nick"); // the same name on another server is somebody else

        var r = PrivacyCleanup.Run(_db, Later, ownAccount: (Region.Eu, " my_nick "));

        Assert.Equal(2, r.Snapshots);
        Assert.Equal(2, r.Accounts);
        Assert.Single(snaps.GetAll(Region.Eu, Me));
        Assert.Empty(snaps.GetAll(Region.Eu, Other));
        Assert.Empty(snaps.GetAll(Region.Na, Namesake));
        Assert.Equal(["My_Nick"], accounts.Get(Region.Eu, ["My_Nick", "Other"]).Keys); // kept: it is what links the name to the account
        Assert.Empty(accounts.Get(Region.Na, ["My_Nick"]));

        // Without a nickname in Settings nothing says the account is yours, as before.
        Assert.Equal(1, PrivacyCleanup.Run(_db, Later).Snapshots);
        Assert.Empty(snaps.GetAll(Region.Eu, Me));
    }

    /// <summary>A database as the start-up recovery sets it aside: archive\&lt;time&gt;\ with the database's files.</summary>
    private string SetAside(DateTime when, DateTime? written = null, string? extraFile = null)
    {
        var dir = Path.Combine(_dir, Database.BackupFolder, when.ToString(DatabaseRecovery.SetAsideFolderFormat, CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = Path.Combine(dir, "foretop.db" + suffix);
            File.WriteAllText(file, "other players' names");
            File.SetLastWriteTime(file, written ?? when.AddMinutes(-5));
        }
        if (extraFile is not null) File.WriteAllText(Path.Combine(dir, extraFile), "notes");
        return dir;
    }

    [Fact]
    public void A_database_set_aside_as_damaged_is_deleted_after_90_days_and_not_before()
    {
        var old = SetAside(DateTime.Now.AddDays(-120));
        var oldWithNotes = SetAside(DateTime.Now.AddDays(-100), extraFile: "what happened.txt");
        var recent = SetAside(DateTime.Now.AddDays(-89));
        var inUse = SetAside(DateTime.Now.AddDays(-150), written: DateTime.Now.AddDays(-2)); // somebody is recovering data from it
        // Not a folder the recovery made: never looked into.
        var foreign = Path.Combine(_dir, Database.BackupFolder, "my backups");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "foretop.db"), "mine");
        File.SetLastWriteTime(Path.Combine(foreign, "foretop.db"), DateTime.Now.AddDays(-400));

        // Before, these stayed for good, with every player name and roster that was in them.
        var r = PrivacyCleanup.Run(_db, DateTimeOffset.UtcNow);

        Assert.Equal(2, r.DatabaseCopies);
        Assert.False(Directory.Exists(old));
        Assert.Equal(["what happened.txt"], Directory.EnumerateFiles(oldWithNotes).Select(Path.GetFileName)); // only the database's own files go
        Assert.Equal(3, Directory.EnumerateFiles(recent).Count());
        Assert.Equal(3, Directory.EnumerateFiles(inUse).Count());
        Assert.True(File.Exists(Path.Combine(foreign, "foretop.db")));

        // The one from 89 days ago goes once it is past the 90 days.
        Assert.Equal(1, PrivacyCleanup.Run(_db, DateTimeOffset.UtcNow.AddDays(2)).DatabaseCopies);
        Assert.False(Directory.Exists(recent));
        Assert.True(File.Exists(_db.Path)); // the database in use is never among them
    }

    private bool FileHolds(string text)
    {
        // Everything into the main file, then look at the raw bytes of the file and of what is left of the write-ahead log.
        using (var c = _db.Open())
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        var needle = Encoding.UTF8.GetBytes(text);
        foreach (var path in new[] { _db.Path, _db.Path + "-wal" })
        {
            if (!File.Exists(path)) continue;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
            if (bytes.AsSpan().IndexOf(needle) >= 0) return true;
        }
        return false;
    }

    [Fact]
    public void A_deleted_player_name_is_no_longer_readable_in_the_database_file()
    {
        const string name = "Zz_Departed_Player_4711";
        var accounts = new AccountStore(_db);
        accounts.Put(Region.Eu, name, Other, name);
        var cache = new ApiCache(_db);
        cache.Put(Region.Eu, "note", name, null);
        Assert.True(FileHolds(name));

        // The row is deleted. Before, its bytes stayed in the page it was on until something else happened to be written there.
        Assert.Equal(1, PrivacyCleanup.Run(_db, Later).Accounts);
        Assert.Equal(1, cache.Prune(TimeSpan.FromSeconds(-1)));

        Assert.Empty(accounts.Get(Region.Eu, [name]));
        Assert.False(FileHolds(name));
        Assert.False(FileHolds(name.ToLowerInvariant())); // the key the name is stored under
    }
}
