using System.IO;
using Microsoft.Data.Sqlite;
using POCTracker.Data;

namespace POCTracker.Services;

/// <summary>Copies the database, the form files and the key file into a dated folder.</summary>
public static class BackupService
{
    public static string CreateBackup(string? parentFolder = null)
    {
        AppPaths.Ensure();

        var parent = string.IsNullOrWhiteSpace(parentFolder) ? AppPaths.BackupsDir : parentFolder!;
        Directory.CreateDirectory(parent);

        var name = "POCTracker-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dest = Path.Combine(parent, name);
        Directory.CreateDirectory(dest);

        // Write the row before the copy, so the backup file holds the row too.
        Db.Log("Backup created", "system", "", dest);

        Db.Close();
        try
        {
            File.Copy(AppPaths.DbFile, Path.Combine(dest, "poc.db"), true);
            CopyForms(dest);
            if (File.Exists(AppPaths.KeyFile))
            {
                File.Copy(AppPaths.KeyFile, Path.Combine(dest, "poc.key"), true);
            }
        }
        finally
        {
            Db.Open(Db.KeyHex);
        }

        Db.SetSetting("LastBackup", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        return dest;
    }

    /// <summary>How many whole days have passed since the last backup. -1 means no backup yet.</summary>
    public static int DaysSinceBackup()
    {
        var text = Db.Setting("LastBackup", "");
        if (text.Length == 0) return -1;
        return DateTime.TryParse(text, out var at) ? Math.Max(0, (DateTime.Today - at.Date).Days) : -1;
    }

    /// <summary>
    /// Looks inside a backup folder and proves that its database opens.
    /// Returns one line for each thing it checked.
    /// </summary>
    public static (bool Ok, List<string> Lines) Check(string folder)
    {
        var lines = new List<string>();
        var ok = true;

        if (!Directory.Exists(folder))
        {
            return (false, new List<string> { "The folder does not exist: " + folder });
        }

        var dbFile = Path.Combine(folder, "poc.db");
        if (!File.Exists(dbFile))
        {
            return (false, new List<string> { "This folder has no poc.db file, so it is not a backup." });
        }

        var size = new FileInfo(dbFile).Length;
        lines.Add("Database file found (" + (size / 1024) + " KB).");

        var keyFile = Path.Combine(folder, "poc.key");
        if (File.Exists(keyFile))
        {
            lines.Add("Key file found. The passwords of that backup apply.");
        }
        else
        {
            ok = false;
            lines.Add("PROBLEM: the folder has no poc.key file, so the database cannot be opened.");
        }

        var forms = Path.Combine(folder, "forms");
        if (Directory.Exists(forms))
        {
            lines.Add("Form files: " + Directory.GetFiles(forms).Length + ".");
        }
        else
        {
            lines.Add("No forms folder in this backup.");
        }

        // Copy the file first, so a locked live database can never be touched.
        var temp = Path.Combine(Path.GetTempPath(), "poctracker-backup-check-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            File.Copy(dbFile, temp, true);
            SQLitePCL.Batteries_V2.Init();
            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = temp,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            using var conn = new SqliteConnection(csb.ToString());
            conn.Open();
            using (var key = conn.CreateCommand())
            {
                key.CommandText = "PRAGMA key = \"x'" + Db.KeyHex + "'\";";
                key.ExecuteNonQuery();
            }

            long Count(string table)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM " + table + ";";
                return Convert.ToInt64(cmd.ExecuteScalar());
            }

            var patients = Count("patients");
            var tests = Count("tests");
            lines.Add("The copy opens with the current password.");
            lines.Add("Rows inside: " + patients + " patient(s), " + tests + " test(s), " +
                      Count("audit_log") + " audit row(s).");
        }
        catch (Exception ex)
        {
            ok = false;
            lines.Add("PROBLEM: the copy did not open: " + ex.Message);
            lines.Add("The backup may be from another password, or the file is damaged.");
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* temp file */ }
        }

        Db.Log("Backup checked", "system", "", folder + " - " + (ok ? "ok" : "problems found"));
        return (ok, lines);
    }

    public static void Restore(string backupFolder)
    {
        var sourceDb = Path.Combine(backupFolder, "poc.db");
        if (!File.Exists(sourceDb))
        {
            throw new InvalidOperationException("This folder has no poc.db file. Pick the folder of a backup.");
        }

        var key = Db.KeyHex;
        Db.Close();

        File.Copy(sourceDb, AppPaths.DbFile, true);

        var sourceForms = Path.Combine(backupFolder, "forms");
        if (Directory.Exists(sourceForms))
        {
            Directory.CreateDirectory(AppPaths.FormsDir);
            foreach (var file in Directory.GetFiles(sourceForms))
            {
                File.Copy(file, Path.Combine(AppPaths.FormsDir, Path.GetFileName(file)), true);
            }
        }

        var sourceKey = Path.Combine(backupFolder, "poc.key");
        if (File.Exists(sourceKey))
        {
            File.Copy(sourceKey, AppPaths.KeyFile, true);
        }

        Db.Open(key);
        Db.Log("Backup restored", "system", "", backupFolder);
    }

    private static void CopyForms(string dest)
    {
        var target = Path.Combine(dest, "forms");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(AppPaths.FormsDir))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }
    }
}
