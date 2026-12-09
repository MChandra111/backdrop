using Microsoft.Data.Sqlite;

namespace Backdrop.Host;

/// <summary>Seconds an app was in the foreground today.</summary>
internal sealed record AppUsage(string Exe, string DisplayName, double Seconds);

/// <summary>
/// Usage history in SQLite at %LOCALAPPDATA%\Backdrop\usage.db (local, not roaming: it's
/// per-machine history). One row per closed foreground segment. Never throws to callers.
/// All access is on the UI thread, so one long-lived connection is enough.
/// Self-healing: a damaged file is repaired (tables rebuilt from raw rows) or, failing that, set aside as
/// usage.db.corrupt-* and replaced by an empty one, so a bad file never disables usage for good.
/// </summary>
internal sealed class UsageStore : IDisposable
{
    private const int RetentionDays = 90;

    private const int SqliteCorrupt = 11; // SQLITE_CORRUPT: "database disk image is malformed"

    private SqliteConnection? _db;
    private bool _recoveredThisRun; // runtime recovery is tried once; after that, errors are just logged

    public UsageStore()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Backdrop");
        FilePath = Path.Combine(dir, "usage.db");
        try
        {
            Directory.CreateDirectory(dir);
            Open();
            if (!Healthy() && !Repair())
            {
                Reset();
            }

            CreateSchema(); // also recreates ix_segments_end after a rebuild
            int pruned = Execute("DELETE FROM segments WHERE end_utc < $cutoff;",
                ("$cutoff", DateTimeOffset.UtcNow.AddDays(-RetentionDays).ToUnixTimeMilliseconds()));
            Log.Info($"Usage store opened ({FilePath}); pruned {pruned} old segment(s).");
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Opening usage.db failed; usage history disabled for this run", ex);
            _db?.Dispose();
            _db = null;
        }
    }

    private void Open()
    {
        _db = new SqliteConnection($"Data Source={FilePath}");
        _db.Open();
    }

    private void CreateSchema()
    {
        // WAL: a crash mid-write can't corrupt earlier rows, and writes don't block reads.
        Execute("""
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS segments(
                    exe TEXT NOT NULL, start_utc INTEGER NOT NULL, end_utc INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_segments_end ON segments(end_utc);
                CREATE TABLE IF NOT EXISTS apps(
                    exe TEXT PRIMARY KEY, display_name TEXT NOT NULL, last_seen_utc INTEGER NOT NULL);
                """);
    }

    /// <summary>PRAGMA integrity_check (a few ms at our size). Not quick_check: that one skips
    /// comparing indexes with their tables, which is exactly the damage seen so far.</summary>
    private bool Healthy()
    {
        try
        {
            using var cmd = _db!.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            string result = cmd.ExecuteScalar() as string ?? "";
            if (result == "ok")
            {
                return true;
            }

            Log.Error($"usage.db failed its check: {result}");
            return false;
        }
        catch (SqliteException ex)
        {
            Log.Error("usage.db check failed", ex);
            return false;
        }
    }

    /// <summary>
    /// Rebuilds both tables from their raw rows, read with NOT INDEXED so a broken index can't get
    /// in the way. The damage seen so far: the apps index out of step with its table, which let the
    /// same exe be saved twice — so REINDEX alone fails (UNIQUE) and so does deleting the duplicate
    /// (the delete has to touch the broken index). Copying into fresh tables keeps all history.
    /// </summary>
    private bool Repair()
    {
        try
        {
            using var cmd = _db!.CreateCommand();
            cmd.CommandText = """
                BEGIN;
                DROP TABLE IF EXISTS apps_new;
                DROP TABLE IF EXISTS segments_new;
                CREATE TABLE apps_new(
                    exe TEXT PRIMARY KEY, display_name TEXT NOT NULL, last_seen_utc INTEGER NOT NULL);
                INSERT INTO apps_new SELECT exe, display_name, MAX(last_seen_utc) FROM apps NOT INDEXED GROUP BY exe;
                CREATE TABLE segments_new(
                    exe TEXT NOT NULL, start_utc INTEGER NOT NULL, end_utc INTEGER NOT NULL);
                INSERT INTO segments_new SELECT exe, start_utc, end_utc FROM segments NOT INDEXED;
                DROP TABLE apps;
                DROP TABLE segments;
                ALTER TABLE apps_new RENAME TO apps;
                ALTER TABLE segments_new RENAME TO segments;
                COMMIT;
                """;
            cmd.ExecuteNonQuery();
        }
        catch (SqliteException ex)
        {
            Log.Error("usage.db rebuild failed", ex);
            try
            {
                using var rollback = _db!.CreateCommand();
                rollback.CommandText = "ROLLBACK;";
                rollback.ExecuteNonQuery();
            }
            catch (SqliteException)
            {
                // No transaction open (BEGIN itself failed): nothing to undo.
            }

            return false;
        }

        bool ok = Healthy();
        Log.Info(ok ? "usage.db repaired (tables rebuilt); history kept." : "usage.db still damaged after rebuild.");
        return ok;
    }

    /// <summary>Beyond repair: set the file (and its WAL/SHM side files) aside, never delete it, and
    /// start an empty one. Usage history before this point is lost from the widget and the limits.</summary>
    private void Reset()
    {
        _db?.Dispose();
        _db = null;
        SqliteConnection.ClearAllPools(); // Microsoft.Data.Sqlite pools handles; release the file
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            string from = FilePath + suffix;
            if (File.Exists(from))
            {
                File.Move(from, $"{FilePath}.corrupt-{stamp}{suffix}");
            }
        }

        Log.Error($"usage.db could not be repaired; moved aside as usage.db.corrupt-{stamp} and started empty.");
        Open();
    }

    /// <summary>A corruption error at runtime: repair (or reset) once per run.</summary>
    private void OnError(string what, SqliteException ex)
    {
        Log.Error(what, ex);
        if (ex.SqliteErrorCode != SqliteCorrupt || _recoveredThisRun || _db is null)
        {
            return;
        }

        _recoveredThisRun = true;
        try
        {
            if (!Repair())
            {
                Reset();
            }

            CreateSchema(); // the rebuild drops ix_segments_end; recreate it
        }
        catch (Exception rex) when (rex is SqliteException or IOException or UnauthorizedAccessException)
        {
            Log.Error("usage.db recovery failed; usage history disabled for this run", rex);
            _db?.Dispose();
            _db = null;
        }
    }

    public string FilePath { get; }

    /// <summary>Records one closed foreground segment (times in UTC).</summary>
    public void AddSegment(AppInfo app, DateTimeOffset start, DateTimeOffset end)
    {
        long now = end.ToUnixTimeMilliseconds();
        Execute("""
            INSERT INTO segments(exe, start_utc, end_utc) VALUES($exe, $start, $end);
            INSERT INTO apps(exe, display_name, last_seen_utc) VALUES($exe, $name, $end)
                ON CONFLICT(exe) DO UPDATE SET display_name = $name, last_seen_utc = $end;
            """,
            ("$exe", app.Exe), ("$name", app.DisplayName), ("$start", start.ToUnixTimeMilliseconds()), ("$end", now));
    }

    /// <summary>Per-app foreground seconds in [from, to), segments clipped to the range.</summary>
    public List<AppUsage> Totals(DateTimeOffset from, DateTimeOffset to)
    {
        var result = new List<AppUsage>();
        if (_db is null)
        {
            return result;
        }

        try
        {
            using var cmd = _db.CreateCommand();
            // Multi-argument MIN/MAX are SQLite scalar functions: clip each segment to the range.
            cmd.CommandText = """
                SELECT s.exe, COALESCE(a.display_name, s.exe),
                       SUM(MIN(s.end_utc, $to) - MAX(s.start_utc, $from)) / 1000.0
                FROM segments s LEFT JOIN apps a ON a.exe = s.exe
                WHERE s.end_utc > $from AND s.start_utc < $to
                GROUP BY s.exe;
                """;
            cmd.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$to", to.ToUnixTimeMilliseconds());
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new AppUsage(reader.GetString(0), reader.GetString(1), reader.GetDouble(2)));
            }
        }
        catch (SqliteException ex)
        {
            OnError("Reading usage totals failed", ex);
        }

        return result;
    }

    /// <summary>Apps seen recently, most recent first (for the rule editor's app picker).</summary>
    public List<(string Exe, string DisplayName)> KnownApps(int max = 50)
    {
        var result = new List<(string, string)>();
        if (_db is null)
        {
            return result;
        }

        try
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT exe, display_name FROM apps ORDER BY last_seen_utc DESC LIMIT $max;";
            cmd.Parameters.AddWithValue("$max", max);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add((reader.GetString(0), reader.GetString(1)));
            }
        }
        catch (SqliteException ex)
        {
            OnError("Reading known apps failed", ex);
        }

        return result;
    }

    public void Dispose()
    {
        // Fold the WAL back into usage.db on exit, so the file stands alone while Backdrop isn't
        // running. A leftover -wal from one run beside a usage.db from another is how the index
        // got out of step before (dev runs launched from the packaged Claude app see a redirected
        // AppData copy of some of these files).
        Execute("PRAGMA wal_checkpoint(TRUNCATE);");
        _db?.Dispose();
    }

    private int Execute(string sql, params (string Name, object Value)[] args)
    {
        if (_db is null)
        {
            return 0;
        }

        try
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in args)
            {
                cmd.Parameters.AddWithValue(name, value);
            }

            return cmd.ExecuteNonQuery();
        }
        catch (SqliteException ex)
        {
            OnError("usage.db write failed", ex);
            return 0;
        }
    }
}
