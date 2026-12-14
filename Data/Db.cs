using System.IO;
using Microsoft.Data.Sqlite;

namespace POCTracker.Data;

/// <summary>One encrypted SQLite connection for the whole app.</summary>
public static class Db
{
    private static SqliteConnection? _conn;

    public static string KeyHex { get; private set; } = "";
    public static string CurrentUser { get; set; } = "";
    public static string CurrentRole { get; set; } = "Staff";
    public static bool IsOpen => _conn != null;

    /// <summary>A viewer can read every screen but cannot change data.</summary>
    public static bool CanEdit => !string.Equals(CurrentRole, "Viewer", StringComparison.OrdinalIgnoreCase);
    public static bool IsAdmin => string.Equals(CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase);

    private static SqliteConnection Conn =>
        _conn ?? throw new InvalidOperationException("The database is not open.");

    public static void Open(string keyHex)
    {
        Close();
        AppPaths.Ensure();
        SQLitePCL.Batteries_V2.Init();

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = AppPaths.DbFile,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        var conn = new SqliteConnection(csb.ToString());
        conn.Open();
        try
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA key = \"x'" + keyHex + "'\";";
                cmd.ExecuteNonQuery();
            }
            // The first read proves the key. A wrong key throws "file is not a database".
            using (var check = conn.CreateCommand())
            {
                check.CommandText = "SELECT count(*) FROM sqlite_master;";
                check.ExecuteScalar();
            }
            using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA foreign_keys = ON;";
                pragma.ExecuteNonQuery();
            }
        }
        catch (Exception ex)
        {
            conn.Dispose();
            throw new InvalidOperationException("The password does not open the database, or the file is damaged.", ex);
        }

        _conn = conn;
        KeyHex = keyHex;
        InitSchema();
        ImportPendingAudit();
    }

    public static void Close()
    {
        _conn?.Dispose();
        _conn = null;
    }

    private static void InitSchema()
    {
        Exec("""
            CREATE TABLE IF NOT EXISTS patients(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              patient_code TEXT NOT NULL UNIQUE,
              first_name TEXT, last_name TEXT, dob TEXT, sex TEXT,
              phone TEXT, address TEXT, race TEXT, ethnicity TEXT, notes TEXT,
              created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS kit_lots(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              test_type TEXT NOT NULL,
              lot_number TEXT NOT NULL,
              manufacturer TEXT,
              received_date TEXT,
              expiration_date TEXT NOT NULL,
              quantity_received INTEGER NOT NULL DEFAULT 0,
              quantity_left INTEGER NOT NULL DEFAULT 0,
              notes TEXT,
              created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS tests(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              patient_id INTEGER NOT NULL REFERENCES patients(id),
              test_type TEXT NOT NULL,
              kit_lot_id INTEGER REFERENCES kit_lots(id),
              collection_date TEXT NOT NULL,
              site TEXT, tester TEXT,
              result TEXT NOT NULL,
              confirmatory_result TEXT, confirmatory_date TEXT,
              linkage_note TEXT, notes TEXT,
              created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS forms(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              title TEXT NOT NULL,
              form_type TEXT NOT NULL,
              state TEXT,
              patient_id INTEGER,
              test_id INTEGER,
              file_name TEXT NOT NULL,
              file_path TEXT NOT NULL,
              uploaded_at TEXT NOT NULL,
              uploaded_by TEXT
            );

            CREATE TABLE IF NOT EXISTS mileage(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              trip_date TEXT NOT NULL,
              staff TEXT, purpose TEXT, site TEXT,
              start_odometer REAL, end_odometer REAL,
              miles REAL NOT NULL,
              notes TEXT
            );

            CREATE TABLE IF NOT EXISTS stock_movements(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              lot_id INTEGER NOT NULL REFERENCES kit_lots(id),
              movement_date TEXT NOT NULL,
              delta INTEGER NOT NULL,
              reason TEXT,
              username TEXT
            );

            CREATE TABLE IF NOT EXISTS users(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              username TEXT NOT NULL UNIQUE,
              password_hash TEXT NOT NULL,
              role TEXT NOT NULL DEFAULT 'Staff',
              created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS audit_log(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              ts TEXT NOT NULL,
              username TEXT,
              action TEXT NOT NULL,
              entity TEXT,
              entity_id TEXT,
              detail TEXT
            );

            CREATE TABLE IF NOT EXISTS settings(
              key TEXT PRIMARY KEY,
              value TEXT
            );

            CREATE INDEX IF NOT EXISTS ix_tests_date ON tests(collection_date);
            CREATE INDEX IF NOT EXISTS ix_tests_patient ON tests(patient_id);
            CREATE INDEX IF NOT EXISTS ix_mileage_date ON mileage(trip_date);
            CREATE INDEX IF NOT EXISTS ix_movements_lot ON stock_movements(lot_id);
            CREATE INDEX IF NOT EXISTS ix_audit_ts ON audit_log(ts);
            CREATE INDEX IF NOT EXISTS ix_audit_user ON audit_log(username);
            PRAGMA user_version = 1;
            """);

        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('OrgName','');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('StateName','');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('LowStockThreshold','5');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('ExpiryWarningDays','30');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('LastBackup','');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('BackupReminderDays','7');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('AutoLockMinutes','10');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('WindowWidth','1340');");
        Exec("INSERT OR IGNORE INTO settings(key, value) VALUES('WindowHeight','860');");
    }

    // ---------- helpers ----------

    public static int Exec(string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
        return cmd.ExecuteNonQuery();
    }

    public static long Insert(string sql, params (string Name, object? Value)[] args)
    {
        Exec(sql, args);
        return ScalarLong("SELECT last_insert_rowid();");
    }

    public static long ScalarLong(string sql, params (string Name, object? Value)[] args)
    {
        var v = ScalarRaw(sql, args);
        return v == null ? 0 : Convert.ToInt64(v);
    }

    public static double ScalarDouble(string sql, params (string Name, object? Value)[] args)
    {
        var v = ScalarRaw(sql, args);
        return v == null ? 0d : Convert.ToDouble(v);
    }

    public static string ScalarText(string sql, params (string Name, object? Value)[] args) =>
        ScalarRaw(sql, args)?.ToString() ?? "";

    private static object? ScalarRaw(string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
        var result = cmd.ExecuteScalar();
        return result == DBNull.Value ? null : result;
    }

    public static List<T> Query<T>(string sql, Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] args)
    {
        using var cmd = Conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(map(reader));
        return list;
    }

    public static string Str(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? "" : r.GetValue(i).ToString() ?? "";
    }

    public static long Lng(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i));
    }

    public static int Int(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));
    }

    public static double Dbl(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? 0d : Convert.ToDouble(r.GetValue(i));
    }

    // ---------- settings and audit ----------

    public static string Setting(string key, string fallback)
    {
        var value = ScalarRaw("SELECT value FROM settings WHERE key=@k;", ("k", key));
        return value?.ToString() ?? fallback;
    }

    public static void SetSetting(string key, string value) =>
        Exec("INSERT INTO settings(key,value) VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=@v;",
            ("k", key), ("v", value));

    public static int SettingInt(string key, int fallback) =>
        int.TryParse(Setting(key, fallback.ToString()), out var n) ? n : fallback;

    /// <summary>Reads a setting as a decimal. A short idle time can be set for a test.</summary>
    public static double SettingDouble(string key, double fallback) =>
        double.TryParse(Setting(key, fallback.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : fallback;

    public static void Log(string action, string entity = "", string entityId = "", string detail = "")
    {
        try
        {
            Exec("INSERT INTO audit_log(ts, username, action, entity, entity_id, detail) VALUES(@ts,@u,@a,@e,@i,@d);",
                ("ts", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                ("u", CurrentUser),
                ("a", action),
                ("e", entity),
                ("i", entityId),
                ("d", detail));
        }
        catch (Exception ex)
        {
            // The audit log must never stop a clinical action. Write the problem to a file
            // instead of dropping it, so a lost row can be seen.
            WriteAuditError(action, ex);
        }
    }

    /// <summary>
    /// Saves an audit line while the database is still locked (for example a refused sign in).
    /// The line goes into a small text file with no patient data, and it moves into
    /// audit_log at the next sign in that opens the database.
    /// </summary>
    public static void LogPending(string action, string username, string detail = "")
    {
        try
        {
            AppPaths.Ensure();
            var line = Clean(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")) + "\t" +
                       Clean(username) + "\t" + Clean(action) + "\t" + Clean(detail);
            File.AppendAllText(AppPaths.PendingAuditFile, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            WriteAuditError(action, ex);
        }
    }

    /// <summary>Copies the waiting sign-in lines into audit_log, then removes the file.</summary>
    private static void ImportPendingAudit()
    {
        var path = AppPaths.PendingAuditFile;
        if (!File.Exists(path)) return;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex)
        {
            WriteAuditError("Import pending audit", ex);
            return;
        }

        var stored = 0;
        var failed = false;
        foreach (var line in lines)
        {
            if (line.Trim().Length == 0) continue;
            var parts = line.Split('\t');
            if (parts.Length < 3)
            {
                failed = true;
                continue;
            }

            try
            {
                Exec("INSERT INTO audit_log(ts, username, action, entity, entity_id, detail) VALUES(@ts,@u,@a,'user',@u,@d);",
                    ("ts", parts[0]), ("u", parts[1]), ("a", parts[2]),
                    ("d", parts.Length > 3 ? parts[3] : ""));
                stored++;
            }
            catch (Exception ex)
            {
                failed = true;
                WriteAuditError("Import pending audit", ex);
            }
        }

        // Keep the file if a line did not go in, so the next start can try again.
        if (!failed)
        {
            try { File.Delete(path); }
            catch (Exception ex) { WriteAuditError("Delete pending audit file", ex); }
        }
    }

    private static string Clean(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static void WriteAuditError(string action, Exception ex)
    {
        try
        {
            AppPaths.Ensure();
            File.AppendAllText(AppPaths.AuditErrorFile,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + Clean(action) + "\t" +
                Clean(ex.GetType().Name + ": " + ex.Message) + Environment.NewLine);
        }
        catch
        {
            // Nothing else can be done here.
        }
    }
}
