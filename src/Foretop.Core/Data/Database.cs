using Microsoft.Data.Sqlite;

namespace Foretop.Core.Data;

/// <summary>
/// The database was written by a newer Foretop than this one. It is not opened: this version does not know what the
/// newer tables and columns mean, and writing to them could spoil data the newer version relies on. The file is not
/// damaged and is left as it is.
/// </summary>
public sealed class DatabaseTooNewException(string path, int found, int supported) : IOException(
    $"Foretop's database was written by a newer version of Foretop (data format {found}; this version knows up to {supported}). "
    + $"Install the newer Foretop again, or move the file away to start with an empty database: {path}")
{
    public int Found { get; } = found;
    public int Supported { get; } = supported;
}

/// <summary>Owns the SQLite file and its schema. Connections are pooled by Microsoft.Data.Sqlite.</summary>
public sealed class Database
{
    internal const int SchemaVersion = 8;

    /// <summary>Folder (beside the database) for the copy taken before the database is brought to a newer format.</summary>
    public const string BackupFolder = "archive";
    private const string BackupPrefix = "before-format-";
    private readonly string _connectionString;

    public Database(string path)
    {
        Path = path;
        var dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
        }.ToString();
        Migrate();
    }

    public string Path { get; }

    /// <summary>The copy of the database taken before it was brought to this version's format; null when there was
    /// nothing to bring up to date (the usual start, or a new database).</summary>
    public string? MigrationBackup { get; private set; }

    /// <summary>Why no copy could be taken before the format change (the change itself still ran); null otherwise.</summary>
    public string? MigrationBackupError { get; private set; }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        // secure_delete: what is deleted or replaced is overwritten with zeros in the database file instead of staying
        // readable in its free pages (other players' data removed by the privacy cleanup or pruned from the cache).
        // A setting of the connection, not of the file: no change to the data format.
        cmd.CommandText = "PRAGMA busy_timeout = 3000; PRAGMA secure_delete = ON;";
        cmd.ExecuteNonQuery();
        return c;
    }

    private void Migrate()
    {
        using var c = Open();
        Exec(c, "PRAGMA journal_mode = WAL;");
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"), System.Globalization.CultureInfo.InvariantCulture);
        if (version > SchemaVersion) throw new DatabaseTooNewException(Path, version, SchemaVersion);
        if (version == SchemaVersion) return;
        if (version > 0) BackupBeforeMigration(c, version);

        using var tx = c.BeginTransaction();
        if (version < 1)
        {
            Exec(c, """
                CREATE TABLE IF NOT EXISTS kv (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL,
                    updated_at INTEGER NOT NULL
                );
                CREATE TABLE IF NOT EXISTS api_cache (
                    region TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    key TEXT NOT NULL,
                    json TEXT,
                    fetched_at INTEGER NOT NULL,
                    PRIMARY KEY (region, kind, key)
                );
                CREATE TABLE IF NOT EXISTS accounts (
                    region TEXT NOT NULL,
                    name_key TEXT NOT NULL,
                    account_id INTEGER,
                    nickname TEXT NOT NULL,
                    resolved_at INTEGER NOT NULL,
                    PRIMARY KEY (region, name_key)
                );
                CREATE TABLE IF NOT EXISTS ships (
                    ship_id INTEGER PRIMARY KEY,
                    name TEXT NOT NULL,
                    tier INTEGER NOT NULL,
                    type TEXT NOT NULL,
                    nation TEXT NOT NULL,
                    is_premium INTEGER NOT NULL,
                    is_special INTEGER NOT NULL,
                    image_small TEXT,
                    image_contour TEXT
                );
                CREATE TABLE IF NOT EXISTS player_snapshots (
                    region TEXT NOT NULL,
                    account_id INTEGER NOT NULL,
                    taken_at INTEGER NOT NULL,
                    battles INTEGER NOT NULL,
                    wins INTEGER NOT NULL,
                    damage INTEGER NOT NULL,
                    xp INTEGER NOT NULL,
                    frags INTEGER NOT NULL,
                    survived INTEGER NOT NULL,
                    planes INTEGER NOT NULL,
                    PRIMARY KEY (region, account_id, taken_at)
                );
                CREATE TABLE IF NOT EXISTS battles (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    battle_key TEXT NOT NULL UNIQUE,
                    region TEXT NOT NULL,
                    started_at INTEGER,
                    detected_at INTEGER NOT NULL,
                    match_group TEXT NOT NULL,
                    map TEXT,
                    player_name TEXT,
                    arena_json TEXT NOT NULL,
                    summary_json TEXT
                );
                CREATE INDEX IF NOT EXISTS ix_battles_detected ON battles(detected_at DESC);
                """);
        }
        if (version < 2)
        {
            Exec(c, "ALTER TABLE battles ADD COLUMN source TEXT NOT NULL DEFAULT 'live';");
        }
        if (version < 3)
        {
            Exec(c, "ALTER TABLE api_cache ADD COLUMN zjson BLOB;");
            Exec(c, "ALTER TABLE battles ADD COLUMN summary_z BLOB;");
        }
        if (version < 4)
        {
            // Own results per battle: account totals of the battle's mode at the start (baseline) and the difference
            // once the API counts the battle. Values are NULL until then.
            Exec(c, """
                CREATE TABLE IF NOT EXISTS battle_results (
                    battle_key TEXT PRIMARY KEY,
                    region TEXT NOT NULL,
                    account_id INTEGER NOT NULL,
                    mode TEXT NOT NULL,
                    ship_id INTEGER NOT NULL,
                    started_at INTEGER NOT NULL,
                    ended_at INTEGER,
                    status TEXT NOT NULL,
                    baseline_json TEXT,
                    battles INTEGER, wins INTEGER, losses INTEGER, draws INTEGER,
                    damage INTEGER, xp INTEGER, frags INTEGER, survived INTEGER, planes INTEGER,
                    resolved_at INTEGER
                );
                CREATE INDEX IF NOT EXISTS ix_results_started ON battle_results(started_at DESC);
                """);
        }
        if (version < 5)
        {
            // Personal analytics: per-battle extras (ship combat difference, replay facts, battle rating, map, tier).
            Exec(c, "ALTER TABLE battle_results ADD COLUMN extra_json TEXT;");
        }
        if (version < 6)
        {
            // History, Dashboard and Profile list battles newest first by start (or detection) time, and the result
            // poller looks up pending results: both scanned and sorted the whole table before.
            Exec(c, """
                CREATE INDEX IF NOT EXISTS ix_battles_when ON battles(COALESCE(started_at, detected_at) DESC);
                CREATE INDEX IF NOT EXISTS ix_results_status ON battle_results(status, started_at);
                CREATE INDEX IF NOT EXISTS ix_results_account ON battle_results(region, account_id, started_at);
                """);
        }
        if (version < 7)
        {
            // Clan search: the member lists Foretop has seen, to tell who left (the API only lists current members).
            // left_seen: the first check at which the member was gone; they left between last_seen and left_seen.
            Exec(c, """
                CREATE TABLE IF NOT EXISTS clans (
                    region TEXT NOT NULL,
                    clan_id INTEGER NOT NULL,
                    tag TEXT NOT NULL,
                    name TEXT NOT NULL,
                    tracked INTEGER NOT NULL DEFAULT 0,
                    first_checked INTEGER NOT NULL,
                    last_checked INTEGER NOT NULL,
                    PRIMARY KEY (region, clan_id)
                );
                CREATE TABLE IF NOT EXISTS clan_members (
                    region TEXT NOT NULL,
                    clan_id INTEGER NOT NULL,
                    account_id INTEGER NOT NULL,
                    name TEXT NOT NULL,
                    role TEXT NOT NULL,
                    joined_at INTEGER,
                    first_seen INTEGER NOT NULL,
                    last_seen INTEGER NOT NULL,
                    left_seen INTEGER,
                    PRIMARY KEY (region, clan_id, account_id)
                );
                """);
        }
        if (version < 8)
        {
            // Privacy cleanup: recorded battles older than 90 days keep only your own entry (see PrivacyCleanup).
            Exec(c, "ALTER TABLE battles ADD COLUMN others_removed INTEGER NOT NULL DEFAULT 0;");
        }
        Exec(c, $"PRAGMA user_version = {SchemaVersion};");
        tx.Commit();
    }

    /// <summary>
    /// A complete copy of the existing database (VACUUM INTO: consistent, includes what is still in the -wal file),
    /// kept as archive\before-format-&lt;new&gt;\, so the older Foretop can be used again with its own data. One copy
    /// per format; it holds other players' data, so <see cref="PrivacyCleanup"/> removes it after the retention time.
    /// A failure here (disk full, folder not writable) does not stop the start; it is reported for the log.
    /// </summary>
    private void BackupBeforeMigration(SqliteConnection c, int from)
    {
        try
        {
            var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, BackupFolder,
                BackupPrefix + SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(Path)
                + "-format-" + from.ToString(System.Globalization.CultureInfo.InvariantCulture) + System.IO.Path.GetExtension(Path));
            if (File.Exists(file)) File.Delete(file); // left by an earlier attempt of the same change; VACUUM INTO needs a free name
            using var cmd = c.CreateCommand();
            cmd.CommandText = "VACUUM INTO $file;";
            cmd.Parameters.AddWithValue("$file", file);
            cmd.ExecuteNonQuery();
            MigrationBackup = file;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            MigrationBackupError = ex.Message;
        }
    }

    /// <summary>Copies taken before a format change whose file is older than <paramref name="before"/>; returns how many were deleted.</summary>
    internal int DeleteMigrationBackups(DateTimeOffset before)
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, BackupFolder);
        if (!Directory.Exists(root)) return 0;
        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(root, BackupPrefix + "*"))
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (File.GetLastWriteTimeUtc(file) >= before.UtcDateTime) continue;
                try { File.Delete(file); removed++; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        return removed;
    }

    /// <summary>
    /// Damaged databases the start-up recovery set aside (archive\&lt;date_time&gt;\, see <see cref="DatabaseRecovery"/>):
    /// they hold other players' data like the live one, and nothing else ever removed them. Deletes those set aside
    /// before <paramref name="before"/> and not written since; returns how many databases went. Only the database's
    /// own files (with -wal and -shm) are deleted, and the folder when nothing else is left in it.
    /// </summary>
    internal int DeleteSetAsideDatabases(DateTimeOffset before)
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, BackupFolder);
        if (!Directory.Exists(root)) return 0;
        var name = System.IO.Path.GetFileName(Path);
        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            // The folder name is the local time the database was set aside; other folders are not looked into.
            if (!DateTime.TryParseExact(System.IO.Path.GetFileName(dir), DatabaseRecovery.SetAsideFolderFormat,
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var setAside)
                || setAside.ToUniversalTime() >= before.UtcDateTime) continue;
            var files = new[] { "", "-wal", "-shm" }.Select(s => System.IO.Path.Combine(dir, name + s)).Where(File.Exists).ToList();
            // Written after that time: somebody is working with it (a recovery attempt). It is left alone.
            if (files.Count == 0 || files.Any(f => File.GetLastWriteTimeUtc(f) >= before.UtcDateTime)) continue;
            var deleted = 0;
            foreach (var file in files)
            {
                try { File.Delete(file); deleted++; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (deleted > 0) removed++;
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    internal static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    internal static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}
