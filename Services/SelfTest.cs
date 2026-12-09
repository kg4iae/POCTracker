using System.Globalization;
using System.IO;
using System.Text;
using POCTracker.Data;
using POCTracker.Security;

namespace POCTracker.Services;

/// <summary>
/// Runs the app's data layer without the windows. Start it with: POCTracker.exe --selftest
/// It writes a log file and returns 0 when every check passes.
/// </summary>
public static class SelfTest
{
    private static readonly StringBuilder Log = new();
    private static int _failures;

    public static int Run()
    {
        var dir = Path.Combine(Path.GetTempPath(), "poctracker-selftest");

        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("POCTRACKER_DATA_DIR", dir);
            AppPaths.Ensure();

            Log.AppendLine("Data folder: " + dir);

            // 1. account and encrypted database
            var entry = KeyStore.CreateFirstUser("admin", "Test-Pass-123", out var key, out var recoveryCode);
            Check(key.Length == 64, "the database key is 32 random bytes");
            Check(recoveryCode.Length == 29, "a recovery code with five groups is made (" + recoveryCode + ")");
            Db.Open(key);
            Repo.EnsureUser("admin", "Admin", entry.PwdHash);
            Db.CurrentUser = "admin";
            Db.CurrentRole = "Admin";
            Check(Repo.UserRole("admin") == "Admin", "the user record is created");
            Check(Db.Setting("LowStockThreshold", "5") == "5", "default settings are seeded");

            // 1b. the idle lock rule
            Check(!POCTracker.Services.IdleLock.Due(TimeSpan.FromSeconds(1), 0), "an idle limit of 0 never locks");
            Check(!POCTracker.Services.IdleLock.Due(TimeSpan.FromSeconds(1), 10), "a short idle time does not lock");
            Check(POCTracker.Services.IdleLock.Due(TimeSpan.FromSeconds(4), 0.05),
                "the idle lock fires after 3 seconds when the limit is 0.05 minutes");
            Check(POCTracker.Services.IdleLock.Due(TimeSpan.FromMinutes(11), 10), "the idle lock fires after 10 minutes");
            Db.SetSetting("AutoLockMinutes", "0.05");
            Check(Math.Abs(Db.SettingDouble("AutoLockMinutes", 10) - 0.05) < 0.0001,
                "a short idle limit is read from the settings");
            Db.SetSetting("AutoLockMinutes", "10");
            Check(Math.Abs(Db.SettingDouble("AutoLockMinutes", 0) - 10) < 0.0001,
                "the normal idle limit is read from the settings");

            var head = new byte[16];
            using (var stream = new FileStream(AppPaths.DbFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                _ = stream.Read(head, 0, 16);
            }
            Check(Encoding.ASCII.GetString(head) != "SQLite format 3\0",
                "the database file is encrypted (no plain SQLite header)");

            Db.Log("Self test", "system", "", "start");

            // 2. patients, lots and tests
            var patientId = Repo.SavePatient(null, "P-0001", "Ana", "Sample", "1990-04-12", "Female",
                "555-0100", "1 Main St", "Black", "Not Hispanic", "");
            var hivLot = Repo.ReceiveLot("HIV", "LOT-HIV-1", "OraSure", Fmt.D(DateTime.Today.AddDays(-40)),
                Fmt.D(DateTime.Today.AddDays(150)), 20, "");
            var hcvLot = Repo.ReceiveLot("HCV", "LOT-HCV-1", "OraSure", Fmt.D(DateTime.Today.AddDays(-40)),
                Fmt.D(DateTime.Today.AddDays(10)), 4, "");
            Check(Repo.Patients().Count == 1, "patient saved and listed");

            var t1 = Repo.SaveTest(patientId, "HIV", hivLot, Fmt.Today, "Mobile unit", "RN Lee",
                "Reactive", "", "", "Linked to care", "");
            var t2 = Repo.SaveTest(patientId, "HCV", hcvLot, Fmt.Today, "Mobile unit", "RN Lee",
                "Non-reactive", "", "", "", "");

            Check(Repo.LotById(hivLot)?.QuantityLeft == 19, "a test removes one kit from the lot");
            Check(Repo.LotById(hcvLot)?.QuantityLeft == 3, "the second lot also drops by one");
            Check(Repo.RecentTests().Count == 2, "tests are listed");
            Check(Repo.Movements(hivLot).Count == 2, "the lot shows a receive and a use movement");

            // 2b. confirmatory follow-up worklist
            Check(Repo.PendingConfirmatory().Count == 1, "a reactive test waits for a confirmatory result");
            Repo.SaveConfirmatory(t1, "Positive", Fmt.Today, "Self test");
            Check(Repo.PendingConfirmatory().Count == 0, "a saved confirmatory result closes the worklist");
            Check(Repo.TestDetailById(t1)?.Code == "P-0001", "the test detail holds the patient code for a form");

            // 3. stock adjustment and expiry warning data
            Repo.AdjustStock(hcvLot, -1, "Expired/Waste");
            Check(Repo.LotById(hcvLot)?.QuantityLeft == 2, "stock adjustment subtracts units");
            var soon = Repo.Lots().First(l => l.Id == hcvLot);
            Check(soon.Status.StartsWith("Expires in", StringComparison.Ordinal), "expiry warning text is built");

            // 4. forms
            var source = Path.Combine(dir, "state-virology-form.txt");
            File.WriteAllText(source, "State virology form placeholder");
            var formId = Repo.SaveForm("State Virology Form", "Blank Template", "Louisiana", null, null, source);
            var stored = Repo.Forms().First(f => f.Id == formId);
            Check(formId > 0 && File.Exists(stored.Path), "form file copied into the forms folder");
            Check(Repo.Forms().Count == 1, "form is listed");

            // 5. mileage
            Repo.SaveMileage(Fmt.Today, "RN Lee", "Outreach testing", "Community Center", 1000, 1042.5, 42.5, "");
            Repo.SaveMileage(Fmt.D(DateTime.Today.AddDays(-1)), "RN Lee", "Home visits", "North side",
                1042.5, 1070, 27.5, "");
            var miles = Repo.MileageTotal(DateTime.Today.Year, DateTime.Today.Month);
            Check(Math.Abs(miles - (DateTime.Today.Day == 1 ? 42.5 : 70)) < 0.01,
                "monthly mileage total is correct (" + Fmt.Number(miles) + ")");

            // 6. reports
            Db.SetSetting("OrgName", "River Clinic");
            Db.SetSetting("StateName", "Louisiana");

            var screening = ReportService.Screening(DateTime.Today.Year, DateTime.Today.Month);
            Check(screening.Summary.Any(s => s == "People screened: 1"), "screening counts one person");
            Check(screening.Summary.Any(s => s == "HIV tests: 1"), "screening counts one HIV test");

            var mileage = ReportService.Mileage(DateTime.Today.Year, DateTime.Today.Month);
            Check(mileage.Summary.Any(s => s.StartsWith("Trips: ")), "mileage report has trip totals");

            var inventory = ReportService.Inventory(DateTime.Today.Year, DateTime.Today.Month);
            Check(inventory.Summary.Any(s => s == "Kits used: 2"), "inventory report counts kits used");

            // 6b. positivity rate and year-to-date reports
            Check(screening.Summary.Any(s => s.StartsWith("Positivity rate: ", StringComparison.Ordinal)),
                "the screening report shows the positivity rate");

            var yearScreening = ReportService.ScreeningYear(DateTime.Today.Year);
            Check(yearScreening.Period == "Year " + DateTime.Today.Year, "the year screening report names the year");
            Check(yearScreening.Summary.Any(s => s == "HIV tests: 1"), "the year report counts the year tests");

            var yearMileage = ReportService.MileageYear(DateTime.Today.Year);
            Check(yearMileage.FileBase.EndsWith("-year", StringComparison.Ordinal), "the year mileage report has a year file name");

            var yearInventory = ReportService.InventoryYear(DateTime.Today.Year);
            Check(yearInventory.Summary.Any(s => s == "Kits used: 2"), "the year kit report counts the year kits");

            var reportsDir = Path.Combine(dir, "reports");
            Directory.CreateDirectory(reportsDir);
            var pdf = Path.Combine(reportsDir, "screening.pdf");
            var csv = Path.Combine(reportsDir, "screening.csv");
            ReportService.ExportPdf(screening, pdf);
            ReportService.ExportCsv(screening, csv);
            Check(new FileInfo(pdf).Length > 1000, "screening PDF is written (" + new FileInfo(pdf).Length + " bytes)");
            Check(new FileInfo(csv).Length > 100, "screening CSV is written");

            var milePdf = Path.Combine(reportsDir, "mileage.pdf");
            var invPdf = Path.Combine(reportsDir, "inventory.pdf");
            ReportService.ExportPdf(mileage, milePdf);
            ReportService.ExportPdf(inventory, invPdf);
            Check(new FileInfo(milePdf).Length > 1000, "mileage PDF is written");
            Check(new FileInfo(invPdf).Length > 1000, "inventory PDF is written");

            // 6c. filled state form from a test
            var detail = Repo.TestDetailById(t1)!;
            var filledPdf = Path.Combine(reportsDir, "state-form.pdf");
            ReportService.FilledStateForm(detail, filledPdf);
            Check(File.Exists(filledPdf) && new FileInfo(filledPdf).Length > 1000,
                "a filled state form PDF is written (" + new FileInfo(filledPdf).Length + " bytes)");
            var filledTarget = Path.Combine(AppPaths.FormsDir, "state-form.pdf");
            File.Copy(filledPdf, filledTarget, true);
            Repo.SaveGeneratedForm("State form - " + detail.Code, detail.PatientId, t1, "state-form.pdf", filledTarget);
            Check(Repo.Forms().Count == 2, "the filled form is stored and linked to the patient");

            // 6d. audit log report
            var auditReport = ReportService.AuditReport(Repo.AuditLog(100000), "All dates", "");
            var auditPdf = Path.Combine(reportsDir, "audit.pdf");
            var auditCsv = Path.Combine(reportsDir, "audit.csv");
            ReportService.ExportPdf(auditReport, auditPdf);
            ReportService.ExportCsv(auditReport, auditCsv);
            Check(new FileInfo(auditPdf).Length > 1000, "the audit log exports to PDF");
            Check(File.ReadAllText(auditCsv).Contains("Signed in") || File.ReadAllText(auditCsv).Contains("Patient"),
                "the audit CSV holds actions");

            // 7. close, reopen with the same key, and reject a wrong key
            Db.Close();
            Db.Open(key);
            Check(Db.ScalarLong("SELECT COUNT(*) FROM patients;") == 1, "data survives a close and reopen");

            Db.Close();
            var wrongRejected = false;
            try
            {
                Db.Open(new string('A', 64));
            }
            catch (InvalidOperationException)
            {
                wrongRejected = true;
            }
            Check(wrongRejected, "a wrong key cannot open the database");
            Check(KeyStore.Unlock("admin", "wrong password") == null, "a wrong password does not unlock");

            Db.Open(key);
            Db.CurrentUser = "admin";

            // 8. password change
            Check(KeyStore.ChangePassword("admin", "Test-Pass-123", "New-Pass-456"), "password change succeeds");
            var afterChange = KeyStore.Unlock("admin", "New-Pass-456");
            Check(afterChange == key,
                "the new password opens the database key (" + KeyStore.LastError + ")");
            Check(KeyStore.Unlock("admin", "Test-Pass-123") == null, "the old password stops working");

            // 8b. recovery code
            Check(KeyStore.HasRecovery, "a recovery code is stored");
            Check(KeyStore.UnlockWithRecovery(recoveryCode) == key, "the recovery code opens the database key");
            Check(KeyStore.UnlockWithRecovery("AAAAA-AAAAA-AAAAA-AAAAA-AAAAA") == null,
                "a wrong recovery code does not open the key");
            Check(KeyStore.UnlockWithRecovery(recoveryCode.ToLowerInvariant().Replace("-", " ")) == key,
                "the recovery code is accepted with spaces and lower case");
            Check(KeyStore.ResetPasswordWithRecovery(recoveryCode, "admin", "Reset-Pass-789", out var resetError),
                "the recovery code sets a new password (" + resetError + ")");
            Check(KeyStore.Unlock("admin", "Reset-Pass-789") == key, "the reset password opens the database key");
            Check(KeyStore.ResetPasswordWithRecovery(recoveryCode, "nobody", "Reset-Pass-789", out _) == false,
                "a recovery reset needs a real user name");

            // 8c. a second user with a role
            Check(KeyStore.AddUser("viewer", "Viewer", "View-Pass-123", key, out var userError),
                "a second user is added (" + userError + ")");
            Check(KeyStore.RoleOf("viewer") == "Viewer", "the second user has the viewer role");
            Check(!KeyStore.AddUser("viewer", "Staff", "Other-Pass-123", key, out _),
                "a duplicate user name is refused");
            Check(!KeyStore.AddUser("short", "Staff", "123", key, out _),
                "a short password is refused for a new user");
            var viewerHash = KeyStore.Load().Users.First(u => u.Username == "viewer").PwdHash;
            Repo.EnsureUser("viewer", "Viewer", viewerHash);
            Check(Repo.UsersInDatabase().Count == 2, "the user list shows both users");
            Check(Repo.UserRole("viewer") == "Viewer", "the database holds the viewer role");

            // 9. backup
            var backup = BackupService.CreateBackup();
            Check(File.Exists(Path.Combine(backup, "poc.db")), "backup copies the database");
            Check(Directory.Exists(Path.Combine(backup, "forms")), "backup copies the form files");
            Check(Db.IsOpen, "the database is open again after the backup");
            Check(Repo.Patients().Count == 1, "the app still reads data after the backup");
            Check(BackupService.DaysSinceBackup() == 0, "the backup date is stored for the reminder");

            var (backupOk, backupLines) = BackupService.Check(backup);
            Check(backupOk, "a new backup passes the check");
            Check(backupLines.Any(l => l.Contains("patient(s)")), "the backup check counts the rows inside");
            var (noBackupOk, _) = BackupService.Check(Path.Combine(dir, "no-such-folder"));
            Check(!noBackupOk, "a folder that is not a backup fails the check");

            // 9b. every table to CSV, for a handover
            var exportDir = Path.Combine(dir, "export");
            var exported = DataExport.ExportAll(exportDir);
            Check(exported.Count == 7, "the full export writes seven files (" + exported.Count + ")");
            Check(File.Exists(Path.Combine(exportDir, "patients.csv")), "the export holds patients.csv");
            Check(File.ReadAllText(Path.Combine(exportDir, "patients.csv")).Contains("P-0001"),
                "the patient CSV holds the patient code");
            Check(File.ReadAllText(Path.Combine(exportDir, "audit_log.csv")).Contains("Patient created"),
                "the audit CSV holds the actions");

            // 10. audit trail, filter and paging
            Check(Repo.AuditLog().Count > 5, "the audit log records actions");
            var allAudit = Repo.AuditCount();
            Check(Repo.AuditLog(3).Count == 3, "the audit log pages with a smaller limit");
            Check(Repo.AuditLog(3, 3).Count == 3, "the audit log pages with an offset");
            Check(Repo.AuditLog(3, 0).First().Id > Repo.AuditLog(3, 3).First().Id,
                "the audit log is newest first");
            Check(Repo.AuditCount(action: "Patient") > 0 && Repo.AuditCount(action: "Patient") < allAudit,
                "the audit action filter narrows the rows");
            Check(Repo.AuditCount(user: "admin") == allAudit, "the audit user filter finds the user rows");
            Check(Repo.AuditCount(from: "2000-01-01", to: "2000-12-31") == 0,
                "the audit date filter finds no rows in an empty year");
            Check(Repo.AuditCount(from: Fmt.Today + " 00:00:00", to: Fmt.Today + " 23:59:59") == allAudit,
                "the audit date filter finds today's rows");
            Check(Repo.AuditLog(100, 0, "", "", "", "Patient").All(r => r.Action.Contains("Patient")),
                "the filtered audit rows match the filter");

            // 11. every screen and window builds (XAML parses and binds)
            new Views.DashboardView();
            new Views.PatientsView();
            new Views.TestingView();
            new Views.InventoryView();
            new Views.FormsView();
            new Views.MileageView();
            new Views.ReportsView();
            new Views.SettingsView();
            Check(true, "all seven screens build");

            var login = new LoginWindow();
            var shell = new MainWindow();
            Check(login != null && shell != null, "the login window and the main window build");

            // 12. a viewer gets read-only screens, an admin gets the write actions
            Db.CurrentRole = "Viewer";

            var viewerPatients = new Views.PatientsView();
            Check(!viewerPatients.SavePatientButton.IsEnabled && !viewerPatients.NewPatientButton.IsEnabled,
                "a viewer cannot save or add a patient");
            var viewerTesting = new Views.TestingView();
            Check(!viewerTesting.SaveTestButton.IsEnabled, "a viewer cannot save a test");
            var viewerInventory = new Views.InventoryView();
            Check(!viewerInventory.ReceiveLotButton.IsEnabled && !viewerInventory.ApplyAdjustButton.IsEnabled,
                "a viewer cannot receive or adjust a lot");
            var viewerMileage = new Views.MileageView();
            Check(!viewerMileage.SaveTripButton.IsEnabled, "a viewer cannot save a trip");
            var viewerForms = new Views.FormsView();
            Check(!viewerForms.UploadBlankButton.IsEnabled && !viewerForms.UploadDoneButton.IsEnabled &&
                  !viewerForms.FillFormButton.IsEnabled && !viewerForms.DeleteFormButton.IsEnabled,
                "a viewer cannot upload, make or delete a form");
            var viewerReports = new Views.ReportsView();
            Check(!viewerReports.ExportPdfButton.IsEnabled && !viewerReports.ExportCsvButton.IsEnabled,
                "a viewer can read a report but cannot export it");
            var viewerSettings = new Views.SettingsView();
            Check(!viewerSettings.SaveSettingsButton.IsEnabled && !viewerSettings.ChangePasswordButton.IsEnabled,
                "a viewer cannot change settings or the password");
            Check(!viewerSettings.BackupButton.IsEnabled && !viewerSettings.RestoreButton.IsEnabled &&
                  !viewerSettings.ExportAllButton.IsEnabled && !viewerSettings.AuditPdfButton.IsEnabled &&
                  !viewerSettings.AuditCsvButton.IsEnabled,
                "a viewer cannot back up, restore, export all data or export the audit log");
            Check(viewerSettings.UsersCard.Visibility == System.Windows.Visibility.Collapsed,
                "a viewer does not see the user list");
            var viewerDashboard = new Views.DashboardView();
            Check(!viewerDashboard.ConfirmButton.IsEnabled,
                "a viewer cannot record a confirmatory result");

            Db.CurrentRole = "Admin";
            var adminPatients = new Views.PatientsView();
            Check(adminPatients.SavePatientButton.IsEnabled && adminPatients.NewPatientButton.IsEnabled,
                "an admin can save and add a patient");
            var adminTesting = new Views.TestingView();
            Check(adminTesting.SaveTestButton.IsEnabled, "an admin can save a test");
            var adminInventory = new Views.InventoryView();
            Check(adminInventory.ReceiveLotButton.IsEnabled && adminInventory.ApplyAdjustButton.IsEnabled,
                "an admin can receive and adjust a lot");
            var adminForms = new Views.FormsView();
            Check(adminForms.UploadDoneButton.IsEnabled && adminForms.FillFormButton.IsEnabled &&
                  adminForms.DeleteFormButton.IsEnabled, "an admin can upload, make and delete a form");
            var adminReports = new Views.ReportsView();
            Check(adminReports.ExportPdfButton.IsEnabled && adminReports.ExportCsvButton.IsEnabled,
                "an admin can export a report");
            var adminSettings = new Views.SettingsView();
            Check(adminSettings.SaveSettingsButton.IsEnabled && adminSettings.BackupButton.IsEnabled &&
                  adminSettings.RestoreButton.IsEnabled && adminSettings.ExportAllButton.IsEnabled &&
                  adminSettings.AuditPdfButton.IsEnabled && adminSettings.AuditCsvButton.IsEnabled,
                "an admin can save settings, back up and export");
            Check(adminSettings.UsersCard.Visibility == System.Windows.Visibility.Visible,
                "an admin sees the user list");
            var adminDashboard = new Views.DashboardView();
            Check(adminDashboard.ConfirmButton.IsEnabled, "an admin can record a confirmatory result");
            Db.CurrentRole = "Admin";
        }
        catch (Exception ex)
        {
            _failures++;
            Log.AppendLine("EXCEPTION: " + ex);
        }

        Log.AppendLine(_failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED with " + _failures + " problem(s)");

        try
        {
            Db.Close();
        }
        catch
        {
            // ignore
        }

        var logPath = Path.Combine(Path.GetTempPath(), "poctracker-selftest-last.log");
        File.WriteAllText(logPath, Log.ToString());

        return _failures == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string name)
    {
        Log.AppendLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) _failures++;
    }
}
