using System.IO;

namespace POCTracker.Data;

/// <summary>
/// All files live in one folder: %LOCALAPPDATA%\POCTracker.
/// The POCTRACKER_DATA_DIR variable can point the app at another folder (used by the self-test).
/// </summary>
public static class AppPaths
{
    /// <summary>Set by --data on the command line. Empty means the default folder.</summary>
    public static string? OverrideRoot { get; set; }

    public static string Root
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(OverrideRoot)) return OverrideRoot!;
            var custom = Environment.GetEnvironmentVariable("POCTRACKER_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(custom)) return custom!;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "POCTracker");
        }
    }

    public static string DbFile => Path.Combine(Root, "poc.db");
    public static string FormsDir => Path.Combine(Root, "forms");
    public static string BackupsDir => Path.Combine(Root, "backups");
    public static string KeyFile => Path.Combine(Root, "poc.key");

    /// <summary>Sign-in tries that happen before the database is open. Moved into audit_log at the next sign in.</summary>
    public static string PendingAuditFile => Path.Combine(Root, "audit-pending.log");

    /// <summary>Errors from the audit write go here, so a lost audit row is not silent.</summary>
    public static string AuditErrorFile => Path.Combine(Root, "audit-errors.log");

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(FormsDir);
        Directory.CreateDirectory(BackupsDir);
    }
}
