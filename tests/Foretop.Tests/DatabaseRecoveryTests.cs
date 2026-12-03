using Foretop.Core.Data;
using Microsoft.Data.Sqlite;

namespace Foretop.Tests;

public class DatabaseRecoveryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "foretop-dbrec-" + Guid.NewGuid().ToString("N"));

    public DatabaseRecoveryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } // test scratch folder only
    }

    [Fact]
    public void A_healthy_database_is_not_damaged()
    {
        var db = new Database(Path.Combine(_dir, "ok.db"));
        using (var c = db.Open()) { using var cmd = c.CreateCommand(); cmd.CommandText = "INSERT INTO kv(key, value, updated_at) VALUES ('a', 'b', 1);"; cmd.ExecuteNonQuery(); }
        SqliteConnection.ClearAllPools();
        Assert.Null(DatabaseRecovery.CheckFile(db.Path));
    }

    [Fact]
    public void A_garbage_file_is_damaged()
    {
        var path = Path.Combine(_dir, "bad.db");
        File.WriteAllBytes(path, Enumerable.Range(0, 8192).Select(i => (byte)(i * 31)).ToArray());
        Assert.NotNull(DatabaseRecovery.CheckFile(path));
    }

    [Fact]
    public void Files_are_moved_together_or_not_at_all()
    {
        var path = Path.Combine(_dir, "x.db");
        File.WriteAllText(path, "main");
        File.WriteAllText(path + "-wal", "wal");
        var archive = Path.Combine(_dir, "archive");

        using (new FileStream(path + "-wal", FileMode.Open, FileAccess.Read, FileShare.Read)) // another process holds the WAL
            Assert.ThrowsAny<IOException>(() => DatabaseRecovery.MoveTogether(path, archive));
        Assert.True(File.Exists(path));            // nothing moved
        Assert.True(File.Exists(path + "-wal"));

        DatabaseRecovery.MoveTogether(path, archive);
        Assert.False(File.Exists(path));
        Assert.Equal("wal", File.ReadAllText(Path.Combine(archive, "x.db-wal")));
        Assert.Equal("main", File.ReadAllText(Path.Combine(archive, "x.db")));
    }

    private static void Sql(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Number(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void A_database_of_a_newer_Foretop_is_not_opened_and_not_touched()
    {
        var path = Path.Combine(_dir, "newer.db");
        _ = new Database(path);
        SqliteConnection.ClearAllPools();
        Sql(path, $"PRAGMA user_version = {Database.SchemaVersion + 1};");

        var ex = Assert.Throws<DatabaseTooNewException>(() => new Database(path));
        SqliteConnection.ClearAllPools();

        Assert.Equal(Database.SchemaVersion + 1, ex.Found);
        Assert.Equal(Database.SchemaVersion, ex.Supported);
        Assert.Contains("newer version", ex.Message);
        Assert.Contains(path, ex.Message);
        Assert.Equal(Database.SchemaVersion + 1, Number(path, "PRAGMA user_version;"));
        Assert.Null(DatabaseRecovery.CheckFile(path)); // not damage: it must never be set aside as a broken file
        Assert.False(Directory.Exists(Path.Combine(_dir, Database.BackupFolder)));
    }

    [Fact]
    public void A_database_of_an_older_Foretop_is_copied_before_it_is_brought_up_to_date()
    {
        var path = Path.Combine(_dir, "older.db");
        _ = new Database(path);
        SqliteConnection.ClearAllPools();
        // Back to the format before the newest step, with a row to recognise the copy by.
        Sql(path, "INSERT INTO kv(key, value, updated_at) VALUES ('mine', 'kept', 1);");
        Sql(path, $"ALTER TABLE battles DROP COLUMN others_removed; PRAGMA user_version = {Database.SchemaVersion - 1};");

        var db = new Database(path);
        SqliteConnection.ClearAllPools();

        Assert.Null(db.MigrationBackupError);
        Assert.NotNull(db.MigrationBackup);
        Assert.StartsWith(Path.Combine(_dir, Database.BackupFolder), db.MigrationBackup);
        Assert.Equal(Database.SchemaVersion - 1, Number(db.MigrationBackup!, "PRAGMA user_version;"));
        Assert.Equal(1, Number(db.MigrationBackup!, "SELECT COUNT(*) FROM kv WHERE key = 'mine' AND value = 'kept';"));
        Assert.Equal(Database.SchemaVersion, Number(path, "PRAGMA user_version;"));
        Assert.Equal(1, Number(path, "SELECT COUNT(*) FROM kv WHERE key = 'mine';"));
        Assert.Equal(0, Number(path, "SELECT COUNT(*) FROM battles WHERE others_removed <> 0;")); // the new column is there

        // An ordinary start afterwards takes no further copy.
        var again = new Database(path);
        SqliteConnection.ClearAllPools();
        Assert.Null(again.MigrationBackup);

        // The copy holds other players' data: the privacy cleanup removes it after the retention time, not before.
        Assert.Equal(0, PrivacyCleanup.Run(again, DateTimeOffset.UtcNow.AddDays(PrivacyCleanup.RetentionDays - 1)).DatabaseCopies);
        Assert.True(File.Exists(db.MigrationBackup));
        Assert.Equal(1, PrivacyCleanup.Run(again, DateTimeOffset.UtcNow.AddDays(PrivacyCleanup.RetentionDays + 1)).DatabaseCopies);
        Assert.False(File.Exists(db.MigrationBackup));
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void A_new_database_needs_no_copy()
    {
        var db = new Database(Path.Combine(_dir, "new.db"));
        Assert.Null(db.MigrationBackup);
        Assert.Null(db.MigrationBackupError);
        Assert.False(Directory.Exists(Path.Combine(_dir, Database.BackupFolder)));
    }
}
