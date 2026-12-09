using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using POCTracker.Data;
using POCTracker.Security;
using POCTracker.Services;

namespace POCTracker.Views;

public partial class SettingsView : UserControl
{
    private const int AuditPage = 300;
    private int _auditOffset;

    public SettingsView()
    {
        InitializeComponent();

        OrgBox.Text = Db.Setting("OrgName", "");
        StateBox.Text = Db.Setting("StateName", "");
        LowStockBox.Text = Db.Setting("LowStockThreshold", "5");
        ExpiryDaysBox.Text = Db.Setting("ExpiryWarningDays", "30");
        ReminderDaysBox.Text = Db.Setting("BackupReminderDays", "7");
        AutoLockBox.Text = Db.Setting("AutoLockMinutes", "10");

        NewUserRoleBox.ItemsSource = new[] { "Staff", "Viewer", "Admin" };
        NewUserRoleBox.SelectedIndex = 0;

        UsersCard.Visibility = Db.IsAdmin ? Visibility.Visible : Visibility.Collapsed;

        // A viewer can read every value, but cannot write a password, a backup or an export.
        var canEdit = Db.CanEdit;
        SaveSettingsButton.IsEnabled = canEdit;
        ChangePasswordButton.IsEnabled = canEdit;
        BackupButton.IsEnabled = canEdit;
        RestoreButton.IsEnabled = canEdit;
        ExportAllButton.IsEnabled = canEdit;
        AuditPdfButton.IsEnabled = canEdit;
        AuditCsvButton.IsEnabled = canEdit;

        if (Db.IsAdmin) RefreshUsers();

        UpdateBackupText();
        LoadAudit();

        Db.Log("Viewed settings");
    }

    private void UpdateBackupText()
    {
        var last = Db.Setting("LastBackup", "");
        var since = BackupService.DaysSinceBackup();
        LastBackupText.Text = last.Length == 0
            ? "No backup has been made yet. The data folder is: " + AppPaths.Root
            : "Last backup: " + last + " (" + since + " day(s) ago).  The data folder is: " + AppPaths.Root;
    }

    // ---------------- settings ----------------

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(LowStockBox.Text.Trim(), out var low) || low < 0)
        {
            SetMsg(SettingsMsg, "Enter a whole number for the low stock warning.", true);
            return;
        }
        if (!int.TryParse(ExpiryDaysBox.Text.Trim(), out var days) || days < 0 || days > 365)
        {
            SetMsg(SettingsMsg, "Enter a number of days between 0 and 365.", true);
            return;
        }
        if (!int.TryParse(ReminderDaysBox.Text.Trim(), out var reminder) || reminder < 1 || reminder > 365)
        {
            SetMsg(SettingsMsg, "Enter a backup reminder between 1 and 365 days.", true);
            return;
        }
        if (!int.TryParse(AutoLockBox.Text.Trim(), out var lockMinutes) || lockMinutes < 0 || lockMinutes > 240)
        {
            SetMsg(SettingsMsg, "Enter the idle lock time between 0 and 240 minutes (0 turns it off).", true);
            return;
        }

        Db.SetSetting("OrgName", OrgBox.Text.Trim());
        Db.SetSetting("StateName", StateBox.Text.Trim());
        Db.SetSetting("LowStockThreshold", low.ToString());
        Db.SetSetting("ExpiryWarningDays", days.ToString());
        Db.SetSetting("BackupReminderDays", reminder.ToString());
        Db.SetSetting("AutoLockMinutes", lockMinutes.ToString());
        Db.Log("Settings changed", "system", "");

        SetMsg(SettingsMsg, "Settings saved.", false);
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (NewPwdBox.Password.Length < 8)
        {
            SetMsg(PwdMsg, "Use at least 8 characters for the new password.", true);
            return;
        }
        if (NewPwdBox.Password != NewPwd2Box.Password)
        {
            SetMsg(PwdMsg, "The two new passwords are not the same.", true);
            return;
        }

        if (!KeyStore.ChangePassword(Db.CurrentUser, OldPwdBox.Password, NewPwdBox.Password))
        {
            SetMsg(PwdMsg, "The current password is wrong.", true);
            return;
        }

        var hash = KeyStore.Load().Users.FirstOrDefault(u =>
            string.Equals(u.Username, Db.CurrentUser, StringComparison.OrdinalIgnoreCase))?.PwdHash ?? "";
        Repo.UpdateUserHash(Db.CurrentUser, hash);
        Db.Log("Password changed", "user", Db.CurrentUser);

        OldPwdBox.Password = "";
        NewPwdBox.Password = "";
        NewPwd2Box.Password = "";
        SetMsg(PwdMsg, "Password changed. Use the new password at the next sign in.", false);
    }

    // ---------------- users ----------------

    private void RefreshUsers()
    {
        UsersGrid.ItemsSource = Repo.UsersInDatabase();
    }

    private void AddUser_Click(object sender, RoutedEventArgs e)
    {
        var name = NewUserNameBox.Text.Trim();
        var role = NewUserRoleBox.SelectedItem as string ?? "Staff";

        if (!KeyStore.AddUser(name, role, NewUserPwdBox.Password, Db.KeyHex, out var error))
        {
            SetMsg(UserMsg, error, true);
            return;
        }

        var hash = KeyStore.Load().Users.FirstOrDefault(u =>
            string.Equals(u.Username, name, StringComparison.OrdinalIgnoreCase))?.PwdHash ?? "";
        Repo.EnsureUser(name, role, hash);

        Db.Log("User added", "user", name, "role " + role);
        NewUserNameBox.Text = "";
        NewUserPwdBox.Password = "";
        RefreshUsers();
        SetMsg(UserMsg, "User " + name + " added with role " + role + ".", false);
    }

    // ---------------- backup ----------------

    private void Backup_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog
        {
            Title = "Choose a folder for the backup",
            InitialDirectory = AppPaths.BackupsDir
        };

        try
        {
            if (picker.ShowDialog() != true) return;
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The folder window did not open: " + ex.Message, true);
            return;
        }

        try
        {
            var path = BackupService.CreateBackup(picker.FolderName);
            SetMsg(BackupMsg, "Backup saved to " + path, false);
            UpdateBackupText();
            LoadAudit();
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "Backup failed: " + ex.Message, true);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a backup folder" };
        try
        {
            if (dialog.ShowDialog() != true) return;
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The folder window did not open: " + ex.Message, true);
            return;
        }

        var answer = MessageBox.Show(
            "Replace the current data with the backup in this folder?\n\n" + dialog.FolderName +
            "\n\nMake a backup first if you are not sure.",
            "POC Tracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            BackupService.Restore(dialog.FolderName);
            SetMsg(BackupMsg, "Restore done. Close and open the app, then sign in with the password of that backup.",
                false);
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg,
                "Restore not complete: " + ex.Message + " Close the app and sign in again.", true);
        }
    }

    private void CheckBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a backup folder to check",
            InitialDirectory = AppPaths.BackupsDir
        };
        try
        {
            if (dialog.ShowDialog() != true) return;
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The folder window did not open: " + ex.Message, true);
            return;
        }

        try
        {
            var (ok, lines) = BackupService.Check(dialog.FolderName);
            SetMsg(BackupMsg,
                (ok ? "The backup looks good. " : "The backup has a problem. ") + string.Join("  ", lines),
                !ok);
            LoadAudit();
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The check failed: " + ex.Message, true);
        }
    }

    private void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder for the CSV files",
            InitialDirectory = AppPaths.Root
        };
        try
        {
            if (dialog.ShowDialog() != true) return;
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The folder window did not open: " + ex.Message, true);
            return;
        }

        try
        {
            var files = DataExport.ExportAll(dialog.FolderName);
            SetMsg(BackupMsg,
                "All data exported to " + dialog.FolderName + " (" + files.Count + " files: " +
                string.Join(", ", files) + ").", false);
            LoadAudit();
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The export failed: " + ex.Message, true);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            Process.Start(new ProcessStartInfo(AppPaths.Root) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, ex.Message, true);
        }
    }

    // ---------------- audit ----------------

    private bool TryFilters(out string from, out string to, out string user, out string action)
    {
        from = to = user = action = "";

        var fromText = AuditFromBox.Text.Trim();
        var toText = AuditToBox.Text.Trim();
        if (fromText.Length > 0)
        {
            if (!DateTime.TryParse(fromText, out var d))
            {
                SetMsg(BackupMsg, "The From date is not a date. Use yyyy-mm-dd.", true);
                return false;
            }
            from = Fmt.D(d) + " 00:00:00";
        }
        if (toText.Length > 0)
        {
            if (!DateTime.TryParse(toText, out var d))
            {
                SetMsg(BackupMsg, "The To date is not a date. Use yyyy-mm-dd.", true);
                return false;
            }
            to = Fmt.D(d) + " 23:59:59";
        }
        if (from.Length > 0 && to.Length > 0 && string.CompareOrdinal(from, to) > 0)
        {
            SetMsg(BackupMsg, "The From date is after the To date.", true);
            return false;
        }

        user = AuditUserBox.Text.Trim();
        action = AuditActionBox.Text.Trim();
        return true;
    }

    private void LoadAudit()
    {
        if (!TryFilters(out var from, out var to, out var user, out var action)) return;

        var total = Repo.AuditCount(from, to, user, action);
        var rows = Repo.AuditLog(AuditPage, _auditOffset, from, to, user, action);
        AuditGrid.ItemsSource = rows;

        var first = _auditOffset + 1;
        var last = _auditOffset + rows.Count;
        AuditCountText.Text = total == 0
            ? "No audit rows match these filters."
            : "Showing " + first + " to " + last + " of " + total + " row(s), newest first. Page size " +
              AuditPage + ".";
        AuditOlderButton.IsEnabled = _auditOffset + rows.Count < total;
    }

    private void AuditApply_Click(object sender, RoutedEventArgs e)
    {
        _auditOffset = 0;
        LoadAudit();
    }

    private void AuditNewest_Click(object sender, RoutedEventArgs e)
    {
        _auditOffset = 0;
        LoadAudit();
    }

    private void AuditOlder_Click(object sender, RoutedEventArgs e)
    {
        _auditOffset += AuditPage;
        LoadAudit();
    }

    private void AuditPdf_Click(object sender, RoutedEventArgs e) => ExportAudit(true);

    private void AuditCsv_Click(object sender, RoutedEventArgs e) => ExportAudit(false);

    private void ExportAudit(bool pdf)
    {
        if (!TryFilters(out var from, out var to, out var user, out var action)) return;

        var rows = Repo.AuditLog(100000, 0, from, to, user, action);
        var filterParts = new List<string>();
        if (from.Length > 0) filterParts.Add("from " + from[..10]);
        if (to.Length > 0) filterParts.Add("to " + to[..10]);
        if (user.Length > 0) filterParts.Add("user contains " + user);
        if (action.Length > 0) filterParts.Add("action contains " + action);

        var report = ReportService.AuditReport(rows, "All dates in the filter",
            string.Join(", ", filterParts));

        var dialog = new SaveFileDialog
        {
            Title = pdf ? "Save the audit log as PDF" : "Save the audit log as CSV",
            FileName = report.FileBase + (pdf ? ".pdf" : ".csv"),
            Filter = pdf ? "PDF files (*.pdf)|*.pdf" : "CSV files (*.csv)|*.csv"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            if (pdf) ReportService.ExportPdf(report, dialog.FileName);
            else ReportService.ExportCsv(report, dialog.FileName);
            Db.Log(pdf ? "Audit log exported as PDF" : "Audit log exported as CSV", "audit_log", "",
                rows.Count + " rows");
            SetMsg(BackupMsg, "Audit log saved to " + dialog.FileName, false);
            LoadAudit();
        }
        catch (Exception ex)
        {
            SetMsg(BackupMsg, "The export failed: " + ex.Message, true);
        }
    }

    private void SetMsg(TextBlock target, string text, bool error)
    {
        target.Text = text;
        target.Foreground = error
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Brand");
    }
}
