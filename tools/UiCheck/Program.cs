using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Microsoft.Data.Sqlite;
using UglyToad.PdfPig;

namespace UiCheck;

/// <summary>
/// Drives the published POC Tracker window with Windows UI Automation.
/// Usage: UiCheck.exe <POCTracker.exe> <work folder>
/// </summary>
internal static class Program
{
    private static readonly StringBuilder Log = new();
    private static readonly string Org = "River Clinic";
    private static readonly string State = "Louisiana";
    private const string Password = "Pass-A-1234";
    private const string NewPassword = "Pass-B-5678";

    private static string _exe = "";
    private static string _work = "";
    private static string _dataDir = "";
    private static string _reports = "";
    private static string _shots = "";
    private static string _backupParent = "";
    private static string _backupFolder = "";
    private static string _recoveryCode = "";

    private static UIA3Automation _auto = null!;
    private static Application? _app;
    private static Window? _win;
    private static int _fails;
    private static string _shotPrefix = "";

    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: UiCheck <POCTracker.exe> <work folder>");
            return 2;
        }

        _exe = Path.GetFullPath(args[0]);
        _work = Path.GetFullPath(args[1]);
        _dataDir = Path.Combine(_work, "data");
        _reports = Path.Combine(_work, "reports");
        _shots = Path.Combine(_work, "screenshots");
        _backupParent = Path.Combine(_work, "backup");

        try
        {
            if (Directory.Exists(_work)) Directory.Delete(_work, true);
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(_reports);
            Directory.CreateDirectory(_shots);
            Directory.CreateDirectory(_backupParent);

            Log.AppendLine("App:  " + _exe);
            Log.AppendLine("Data: " + _dataDir);
            Log.AppendLine();

            RunFlow();
        }
        catch (Exception ex)
        {
            Fail("run stopped by an exception: " + ex.Message);
            Log.AppendLine(ex.ToString());
        }
        finally
        {
            try { _win?.Close(); } catch { }
            Thread.Sleep(800);
            try { if (_app != null && !_app.HasExited) _app.Kill(); } catch { }

            Log.AppendLine();
            Log.AppendLine(_fails == 0 ? "UI CHECK OK" : "UI CHECK FAILED: " + _fails + " problem(s)");
            File.WriteAllText(Path.Combine(_work, "run.log"), Log.ToString());
            Console.WriteLine(Log.ToString());
        }

        return _fails == 0 ? 0 : 1;
    }

    private static void RunFlow()
    {
        Launch();
        CreateAccount();
        SetOrganization();
        AddPatients();
        ReceiveLots();
        CheckWarnings();
        RecordTests();
        UploadForms();
        AddMileage();
        ExportReports();
        SettingsAndBackup();
        CloseApp();
        CorruptLiveData();
        RelaunchAndRestore();
        VerifyDatabase();
        DefaultPathFlow();
    }

    // ---------------- login and shell ----------------

    private static void Launch(bool defaultData = false)
    {
        // Start through the shell, so the window lands on the desktop the user can see.
        var psi = new ProcessStartInfo(_exe)
        {
            WorkingDirectory = Path.GetDirectoryName(_exe)!,
            UseShellExecute = true
        };
        if (!defaultData)
        {
            psi.ArgumentList.Add("--data");
            psi.ArgumentList.Add(_dataDir);
        }

        _app = Application.Launch(psi);
        _auto = new UIA3Automation();

        var login = WaitWindow(w => CanFind(w, "UsernameBox"), 60);
        Check(login != null, "the login window appears");
        if (login == null) throw new Exception("the login window did not appear");
        _win = login;
        login.Focus();
        Thread.Sleep(600);
    }

    private static void CreateAccount()
    {
        Step("Create the account");
        Check(Text("Heading").Contains("Create your account"), "the first run asks to create the account");
        Set("UsernameBox", "admin");
        Set("PasswordBox", Password);
        Set("ConfirmBox", Password);
        ClickId("ActionButton");

        // The one-time recovery code is shown before the app opens.
        var recovery = WaitWindow(w => CanFind(w, "DoneButton"), 40);
        Check(recovery != null, "the recovery code window opens after the account is created");
        if (recovery != null)
        {
            _win = recovery;
            var code = Text("CodeText").Trim();
            _recoveryCode = code;
            Check(code.Replace("-", "").Length == 25,
                "the recovery window shows a 25-character code (" + code + ")");
            Shot("00b-recovery-code");
            ClickId("DoneButton");
        }

        _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
        Check(_win != null, "the main window opens after the account is created");
        if (_win == null)
        {
            var still = WaitWindow(w => CanFind(w, "UsernameBox"), 3);
            if (still != null)
            {
                _win = still;
                Log.AppendLine("still on the login window. message: " + Text("ErrorText"));
                Shot("00-login-stuck");
            }
            foreach (var w in _app!.GetAllTopLevelWindows(_auto)) Dump(w);
            throw new Exception("the main window did not open");
        }
        Thread.Sleep(800);
        Shot("01-dashboard-empty");
    }

    private static void SetOrganization()
    {
        Step("Set the organization, the state and the warning levels");
        Nav("Settings and backup");
        Set("OrgBox", Org);
        Set("StateBox", State);
        Set("LowStockBox", "5");
        Set("ExpiryDaysBox", "30");
        ClickId("SaveSettingsButton");
        Check(Text("SettingsMsg").Contains("Settings saved"), "settings are saved (" + Text("SettingsMsg") + ")");
        Shot("02-settings");
    }

    // ---------------- patients ----------------

    private static void AddPatients()
    {
        Step("Add a code-only patient and a patient with all fields");
        Nav("Patients");
        ClickId("NewPatientButton");
        Check(Value("CodeBox") == "P-0001", "the next patient code is filled in (" + Value("CodeBox") + ")");
        ClickId("SavePatientButton");
        Check(Text("Msg").Contains("Patient saved"), "the code-only patient is saved (" + Text("Msg") + ")");

        ClickId("NewPatientButton");
        Set("CodeBox", "P-0002");
        Set("FirstBox", "Ana");
        Set("LastBox", "Sample");
        SetDate("DobPicker", new DateTime(1985, 3, 15), "PhoneBox");
        SelectItem(Need("SexBox"), "Female");
        Set("PhoneBox", "555-0100");
        Set("AddressBox", "1 Main St, Baton Rouge");
        Set("RaceBox", "Black");
        Set("EthnicityBox", "Not Hispanic");
        Set("NotesBox", "Prefers the mobile unit in the morning.");
        ClickId("SavePatientButton");
        Check(Text("Msg").Contains("Patient saved"), "the full patient is saved (" + Text("Msg") + ")");

        Step("Edit the full patient, so the audit log can show the change");
        Check(SelectRowContaining("Grid", "P-0002"), "the full patient can be selected for an edit");
        Thread.Sleep(400);
        Check(ListCount("HistoryList") == 0, "the selected patient shows an empty history (" + ListCount("HistoryList") + ")");
        Set("NotesBox", "Prefers the mobile unit in the morning. Called 9 Dec.");
        ClickId("SavePatientButton");
        Check(Text("Msg").Contains("Patient saved"), "the patient edit is saved (" + Text("Msg") + ")");

        var rows = RowCount("Grid");
        Check(rows == 2, "the patient list shows 2 rows (got " + rows + ")");
        Shot("03-patients");

        Step("Find a patient from the sidebar, on another screen");
        Nav("Mileage");
        Set("FindBox", "P-0002");
        ClickId("FindButton");
        Thread.Sleep(700);
        Check(Value("SearchBox") == "P-0002", "the find box fills the patient search (" + Value("SearchBox") + ")");
        Check(RowCount("Grid") == 1, "the find box narrows the patient list (got " + RowCount("Grid") + ")");
        Set("SearchBox", "");
        Thread.Sleep(500);
        Check(RowCount("Grid") == 2, "the full patient list comes back");
    }

    // ---------------- lots and warnings ----------------

    private static void ReceiveLots()
    {
        Step("Receive four kit lots: expired, expiring soon, in date");
        Nav("Inventory and lots");

        ReceiveLot("HIV", "LOT-HIV-EXP", DateTime.Today.AddDays(-40), 5);
        ReceiveLot("HIV", "LOT-HIV-SOON", DateTime.Today.AddDays(10), 1);
        ReceiveLot("HCV", "LOT-HCV-EXP", DateTime.Today.AddDays(-10), 3);
        ReceiveLot("HCV", "LOT-HCV-OK", DateTime.Today.AddDays(200), 10);

        var rows = RowCount("LotsGrid");
        Check(rows == 4, "the lot table shows 4 lots (got " + rows + ")");
        Shot("04-inventory");

        Step("Discard the expired HIV lot");
        Check(SelectRowContaining("LotsGrid", "LOT-HIV-EXP"), "the expired HIV lot row can be selected");
        Thread.Sleep(500);
        Check(Text("SelectedText").Contains("LOT-HIV-EXP"), "the selected lot is LOT-HIV-EXP (" + Text("SelectedText") + ")");
        Set("DeltaBox", "-2");
        SelectItem(Need("ReasonBox"), "Expired/Waste");
        ClickId("ApplyAdjustButton");
        Check(Text("AdjustMsg").Contains("Stock changed"), "the stock change is applied (" + Text("AdjustMsg") + ")");
        Check(ListCount("MovementList") >= 2, "the lot shows a stock history (" + ListCount("MovementList") + " rows)");
    }

    private static void ReceiveLot(string type, string lot, DateTime expiry, int qty)
    {
        SelectItem(Need("NewTypeBox"), type);
        Set("NewLotBox", lot);
        Set("NewMakerBox", "OraSure");
        SetDate("NewExpiryPicker", expiry, "NewQtyBox");
        Set("NewQtyBox", qty.ToString(CultureInfo.InvariantCulture));
        ClickId("ReceiveLotButton");
        Check(Text("Msg").Contains("received"), "lot " + lot + " is received (" + Text("Msg") + ")");
    }

    private static void CheckWarnings()
    {
        Step("Check the dashboard warnings");
        Nav("Dashboard");
        Thread.Sleep(500);

        var warnings = WarningTexts();
        Log.AppendLine("warnings: " + string.Join(" | ", warnings));

        Check(warnings.Any(w => w.StartsWith("EXPIRED") && w.Contains("LOT-HIV-EXP")),
            "the expired HIV lot raises a warning");
        Check(warnings.Any(w => w.StartsWith("EXPIRED") && w.Contains("LOT-HCV-EXP")),
            "the expired HCV lot raises a warning");
        Check(warnings.Any(w => w.Contains("LOT-HIV-SOON") && w.Contains("expires in 10 day")),
            "the lot that expires in 10 days raises a warning");
        Check(warnings.Any(w => w.StartsWith("LOW STOCK") && w.Contains("LOT-HIV-SOON")),
            "the low stock warning fires");
        Check(warnings.Any(w => w.StartsWith("NO BACKUP YET")),
            "the dashboard asks for the first backup");
        Check(Text("ConfirmHint").Contains("No reactive test"),
            "the confirmatory worklist is empty when every reactive test has a result (" +
            Text("ConfirmHint") + ")");
        Shot("05-dashboard-warnings");
    }

    // ---------------- tests ----------------

    private static void RecordTests()
    {
        Step("Record a test with a confirmatory result, a site, a tester and a linkage note");
        Nav("Testing");
        Thread.Sleep(400);

        Check(SelectItem(Need("PatientBox"), "P-0001"), "the code-only patient can be chosen");
        SelectItem(Need("TypeBox"), "HIV");
        Thread.Sleep(500);

        var hivLots = ComboItems(Need("LotBox"));
        Log.AppendLine("HIV lots offered: " + string.Join(" | ", hivLots));
        Check(hivLots.Any(l => l.Contains("LOT-HIV-SOON")), "the in-date HIV lot is offered");
        Check(!hivLots.Any(l => l.Contains("LOT-HIV-EXP")), "the expired HIV lot is NOT offered");

        Check(SelectItem(Need("LotBox"), "LOT-HIV-SOON", true), "the HIV lot can be chosen");
        SelectItem(Need("ResultBox"), "Reactive");
        SelectItem(Need("ConfirmBox"), "Positive");
        SetDate("ConfirmDatePicker", DateTime.Today, "SiteBox");
        Set("SiteBox", "Mobile unit");
        Set("TesterBox", "RN Lee");
        Set("LinkageBox", "Linked to care at River Clinic. Appointment 12 Dec.");
        ClickId("SaveTestButton");
        Check(Text("Msg").Contains("Test saved"), "the HIV test is saved (" + Text("Msg") + ")");

        Step("Record an HCV test");
        Check(SelectItem(Need("PatientBox"), "P-0002", true), "the second patient can be chosen");
        SelectItem(Need("TypeBox"), "HCV");
        Thread.Sleep(500);
        Check(SelectItem(Need("LotBox"), "LOT-HCV-OK", true), "the in-date HCV lot can be chosen");
        SelectItem(Need("ResultBox"), "Non-reactive");
        Set("SiteBox", "Mobile unit");
        Set("TesterBox", "RN Lee");
        ClickId("SaveTestButton");
        Check(Text("Msg").Contains("Test saved"), "the HCV test is saved (" + Text("Msg") + ")");

        var rows = RowCount("RecentGrid");
        Check(rows == 2, "the recent tests show 2 rows (got " + rows + ")");
        Shot("06-testing");

        Step("Check the last HIV unit took the lot out of the choice");
        SelectItem(Need("TypeBox"), "HIV");
        Thread.Sleep(600);
        var afterUse = ComboItems(Need("LotBox"));
        Log.AppendLine("HIV lots after use: " + string.Join(" | ", afterUse));
        Check(!afterUse.Any(l => l.Contains("LOT-HIV-SOON")),
            "the used-up lot is removed from the choice");
        Check(!afterUse.Any(l => l.Contains("LOT-HIV-EXP")), "the expired lot is still not offered");
        Check(Text("LotHint").Contains("No HIV lot"), "the form says no HIV lot is available (" + Text("LotHint") + ")");
    }

    // ---------------- forms ----------------

    private static void UploadForms()
    {
        Step("Upload a blank state form and a completed form linked to a patient and a test");
        var blank = Path.Combine(_work, "state-virology-form-123.pdf");
        var done = Path.Combine(_work, "completed-form-p0001.pdf");
        File.WriteAllText(blank, MakePdf("State Virology Form 123 (blank)"));
        File.WriteAllText(done, MakePdf("Completed virology report for P-0001"));

        Nav("State forms");
        Set("BlankTitleBox", "State Virology Form 123");

        // Prove that a button on this screen runs its handler.
        ClickId("UploadBlankButton");
        Thread.Sleep(500);
        Check(Text("BlankMsg").Contains("Choose a file first"),
            "the buttons on the forms screen run (" + Text("BlankMsg") + ")");
        FillFileDialog(blank, "BlankPickButton");
        ClickId("UploadBlankButton");
        Check(WaitText("BlankMsg", "Template stored").Contains("Template stored"),
            "the blank template is stored (" + Text("BlankMsg") + ")");

        Set("DoneTitleBox", "Completed virology form P-0001");
        Check(SelectItem(Need("PatientBox"), "P-0001"), "the patient can be chosen for the completed form");
        Thread.Sleep(600);
        var tests = ComboItems(Need("TestBox"));
        Log.AppendLine("tests offered for the form: " + string.Join(" | ", tests));
        Check(tests.Length >= 1, "the patient's tests are offered for the form");
        if (tests.Length > 0) Check(SelectItem(Need("TestBox"), tests[0]), "a test can be chosen for the form");

        FillFileDialog(done, "DonePickButton");
        ClickId("UploadDoneButton");
        Check(WaitText("DoneMsg", "Completed form stored").Contains("Completed form stored"),
            "the completed form is stored (" + Text("DoneMsg") + ")");

        var rows = RowCount("FormsGrid");
        Check(rows == 2, "the form list shows 2 rows (got " + rows + ")");
        Shot("07-forms");

        Step("Check the patient history shows the test and the form");
        Nav("Patients");
        Check(SelectRowContaining("Grid", "P-0001"), "the code-only patient can be selected in the list");
        Thread.Sleep(600);
        var history = ListCount("HistoryList");
        Check(history == 2, "the patient history shows 1 test and 1 form (got " + history + " rows)");
        Shot("07b-patient-history");
    }

    // ---------------- mileage ----------------

    private static void AddMileage()
    {
        Step("Add a trip by odometer and a trip by miles");
        Nav("Mileage");
        Set("StaffBox", "RN Lee");
        Set("PurposeBox", "Outreach testing");
        Set("SiteBox", "Community Center");
        Set("StartBox", "1000");
        Set("EndBox", "1042.5");
        ClickId("SaveTripButton");
        Check(Text("Msg").Contains("42.5 miles"), "the odometer trip is saved (" + Text("Msg") + ")");

        Set("StaffBox", "RN Lee");
        Set("PurposeBox", "Home visits");
        Set("SiteBox", "North side");
        Set("MilesBox", "27.5");
        ClickId("SaveTripButton");
        Check(Text("Msg").Contains("27.5 miles"), "the direct miles trip is saved (" + Text("Msg") + ")");

        var total = Text("TotalText");
        Log.AppendLine("mileage total: " + total);
        Check(total.Contains("2 trip(s)"), "the month shows 2 trips (" + total + ")");
        Check(total.Contains("70"), "the month total is 70 miles (" + total + ")");
        Shot("08-mileage");
    }

    // ---------------- reports ----------------

    private static void ExportReports()
    {
        Step("Export the screening report");
        Nav("Monthly reports");
        Thread.Sleep(900);

        var month = DateTime.Today.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var screening = Text("SummaryText");
        Log.AppendLine("screening summary: " + screening);
        Check(screening.Contains("People screened: 2"), "the screening report counts 2 people");
        Check(screening.Contains("HIV tests: 1"), "the screening report counts 1 HIV test");
        Check(screening.Contains("Hepatitis C tests: 1"), "the screening report counts 1 HCV test");
        Check(screening.Contains("Reactive results: 1"), "the screening report counts 1 reactive result");
        Check(screening.Contains("Confirmatory positive: 1"), "the screening report counts 1 confirmed positive");
        Shot("09-screening");

        FillFileDialog(Path.Combine(_reports, "screening.pdf"), "ExportPdfButton");
        FillFileDialog(Path.Combine(_reports, "screening.csv"), "ExportCsvButton");

        Step("Export the mileage report");
        SelectItem(Need("ReportBox"), "Mileage report");
        ClickId("ShowReportButton");
        Thread.Sleep(700);
        Check(Text("SummaryText").Contains("Total miles: 70"), "the mileage report totals 70 miles (" + Text("SummaryText") + ")");
        FillFileDialog(Path.Combine(_reports, "mileage.pdf"), "ExportPdfButton");
        FillFileDialog(Path.Combine(_reports, "mileage.csv"), "ExportCsvButton");

        Step("Export the kit usage report");
        SelectItem(Need("ReportBox"), "Kit usage report");
        ClickId("ShowReportButton");
        Thread.Sleep(700);
        var inventory = Text("SummaryText");
        Log.AppendLine("inventory summary: " + inventory);
        Check(inventory.Contains("Kits used: 2"), "the kit report counts 2 kits used (" + inventory + ")");
        Check(inventory.Contains("Kits discarded: 2"), "the kit report counts 2 discarded kits");
        Check(inventory.Contains("Expired kits still on hand: 6"), "the kit report counts 6 expired kits on hand");
        FillFileDialog(Path.Combine(_reports, "kit-usage.pdf"), "ExportPdfButton");
        FillFileDialog(Path.Combine(_reports, "kit-usage.csv"), "ExportCsvButton");

        Step("Switch the screening report to the whole year");
        SelectItem(Need("ReportBox"), "Screening report");
        ClickId("ShowReportButton");
        Toggle("WholeYearBox");
        ClickId("ShowReportButton");
        Thread.Sleep(800);
        var yearSummary = Text("SummaryText");
        Log.AppendLine("year summary: " + yearSummary);
        Check(yearSummary.Contains("Positivity rate"),
            "the screening summary shows the positivity rate (" + yearSummary + ")");
        Check(yearSummary.Contains("HIV tests: 1"), "the year report counts the year HIV test");
        FillFileDialog(Path.Combine(_reports, "screening-year.pdf"), "ExportPdfButton");
        CheckPdfFile(Path.Combine(_reports, "screening-year.pdf"), "screening-year.pdf");
        Toggle("WholeYearBox");
        ClickId("ShowReportButton");
        Thread.Sleep(700);

        Step("Read the exported files");
        CheckCsv("screening.csv", Org, month,
            "People screened: 2", "HIV tests: 1", "Hepatitis C tests: 1", "Reactive results: 1",
            "Confirmatory positive: 1", "Results by test type", "By site", "Mobile unit",
            "HIV,Reactive,1", "HCV,Non-reactive,1");
        CheckCsv("mileage.csv", Org, month, "Trips: 2", "Total miles: 70", "Community Center", "North side", "TOTAL,70");
        CheckCsv("kit-usage.csv", Org, month, "Kits used: 2", "Kits discarded: 2",
            "Expired kits still on hand: 6", "LOT-HCV-OK", "LOT-HIV-EXP");

        PdfContent(month);
    }

    // ---------------- PDF content ----------------

    private static void PdfContent(string month)
    {
        Step("Read the text inside the exported PDFs");
        var today = DateTime.Today;

        var screening = CheckPdfFile(Path.Combine(_reports, "screening.pdf"), "screening.pdf");
        var mileageText = CheckPdfFile(Path.Combine(_reports, "mileage.pdf"), "mileage.pdf");
        var kit = CheckPdfFile(Path.Combine(_reports, "kit-usage.pdf"), "kit-usage.pdf");

        foreach (var (name, text) in new[] { ("screening.pdf", screening), ("mileage.pdf", mileageText),
                     ("kit-usage.pdf", kit) })
        {
            Check(text.Contains(Org, StringComparison.OrdinalIgnoreCase),
                name + " carries the organization name");
            Check(text.Contains(State, StringComparison.OrdinalIgnoreCase),
                name + " carries the state name");
            Check(text.Contains(month, StringComparison.OrdinalIgnoreCase),
                name + " carries the month " + month);
        }

        Log.AppendLine("screening pdf text: " + Compact(screening));
        Log.AppendLine("mileage pdf text: " + Compact(mileageText));
        Log.AppendLine("kit usage pdf text: " + Compact(kit));

        // Screening: the counts, the result breakdown and the site rows.
        foreach (var line in new[] { "People screened: 2", "HIV tests: 1", "Hepatitis C tests: 1",
                     "Reactive results: 1", "Confirmatory positive: 1", "Confirmatory pending: 0",
                     "Results by test type", "By site" })
        {
            Check(screening.Contains(line, StringComparison.OrdinalIgnoreCase),
                "screening.pdf carries \"" + line + "\"");
        }
        CheckPdfRow(screening, "HIV,Reactive,1");
        CheckPdfRow(screening, "HCV,Non-reactive,1");
        CheckPdfRow(screening, "HIV,Non-reactive,0");
        CheckPdfRow(screening, "Mobile unit,2,2,1");

        // Mileage: the trips, the total and the site rows.
        Check(mileageText.Contains("Trips: 2", StringComparison.OrdinalIgnoreCase),
            "mileage.pdf carries \"Trips: 2\"");
        Check(mileageText.Contains("Total miles: 70", StringComparison.OrdinalIgnoreCase),
            "mileage.pdf carries \"Total miles: 70\"");
        CheckPdfRow(mileageText, today.ToString("yyyy-MM-dd") + ",RN Lee,Outreach testing,Community Center,42.5");
        CheckPdfRow(mileageText, today.ToString("yyyy-MM-dd") + ",RN Lee,Home visits,North side,27.5");
        CheckPdfRow(mileageText, "Community Center,1,42.5");
        CheckPdfRow(mileageText, "North side,1,27.5");
        CheckPdfRow(mileageText, "TOTAL,70");

        // Inventory: per-lot use, waste and the expired stock still on the shelf.
        Check(kit.Contains("Kits used: 2", StringComparison.OrdinalIgnoreCase),
            "kit-usage.pdf carries \"Kits used: 2\"");
        Check(kit.Contains("Kits discarded: 2", StringComparison.OrdinalIgnoreCase),
            "kit-usage.pdf carries \"Kits discarded: 2\"");
        Check(kit.Contains("Expired kits still on hand: 6", StringComparison.OrdinalIgnoreCase),
            "kit-usage.pdf carries \"Expired kits still on hand: 6\"");
        Check(kit.Contains("Kits on hand now", StringComparison.OrdinalIgnoreCase),
            "kit-usage.pdf has the on-hand section");
        CheckPdfRow(kit, "HIV,LOT-HIV-SOON," + today.AddDays(10).ToString("yyyy-MM-dd") + ",1,0,0");
        CheckPdfRow(kit, "HCV,LOT-HCV-OK," + today.AddDays(200).ToString("yyyy-MM-dd") + ",1,0,9");
        CheckPdfRow(kit, "HIV,LOT-HIV-EXP," + today.AddDays(-40).ToString("yyyy-MM-dd") + ",0,2,3");
        CheckPdfRow(kit, "HIV,LOT-HIV-EXP," + today.AddDays(-40).ToString("yyyy-MM-dd") + ",3,EXPIRED 40 days");

        // Every summary line of each CSV must also be in its PDF.
        foreach (var csv in new[] { "screening.csv", "mileage.csv", "kit-usage.csv" })
        {
            var pdfText = csv.StartsWith("screening") ? screening
                : csv.StartsWith("mileage") ? mileageText : kit;
            CheckCsvLinesInPdf(csv, pdfText);
        }
    }

    private static void CheckCsvLinesInPdf(string csvFile, string pdfText)
    {
        var path = Path.Combine(_reports, csvFile);
        if (!File.Exists(path))
        {
            Fail(csvFile + " was not written");
            return;
        }

        var compactPdf = Compact(pdfText);
        var lines = File.ReadAllLines(path)
            .Select(l => l.TrimStart('\ufeff'))
            .Where(l => l.Contains(": ") && !l.Contains(','))
            .ToList();

        Check(lines.Count >= 2, csvFile + " has summary lines to compare (" + lines.Count + ")");
        foreach (var line in lines)
        {
            Check(compactPdf.Contains(Compact(line), StringComparison.OrdinalIgnoreCase),
                csvFile + " line also sits in the PDF: " + line);
        }
    }

    // ---------------- settings, backup, restore ----------------

    private static void SettingsAndBackup()
    {
        Step("Change the warning levels and the password");
        Nav("Settings and backup");
        Set("LowStockBox", "3");
        Set("ExpiryDaysBox", "45");
        ClickId("SaveSettingsButton");
        Check(Text("SettingsMsg").Contains("Settings saved"), "the warning levels are saved");

        Set("OldPwdBox", Password);
        Set("NewPwdBox", NewPassword);
        Set("NewPwd2Box", NewPassword);
        ClickId("ChangePasswordButton");
        Check(Text("PwdMsg").Contains("Password changed"), "the password is changed (" + Text("PwdMsg") + ")");

        Step("Back up to a folder");
        FillFileDialog(_backupParent, "BackupButton");

        var message = WaitText("BackupMsg", "Backup saved");
        Log.AppendLine("backup message: " + message);
        Check(message.Contains("Backup saved"), "the backup is written (" + message + ")");
        _backupFolder = message.Replace("Backup saved to ", "").Trim();
        Check(Directory.Exists(_backupFolder), "the backup folder exists (" + _backupFolder + ")");
        Check(File.Exists(Path.Combine(_backupFolder, "poc.db")), "the backup holds the database");
        Check(Directory.GetFiles(Path.Combine(_backupFolder, "forms")).Length == 2,
            "the backup holds the 2 form files");

        var audit = RowCount("AuditGrid");
        Check(audit > 8, "the audit log has rows (" + audit + ")");

        var auditText = GridText("AuditGrid");
        Log.AppendLine("audit screen text: " + (auditText.Length > 600 ? auditText[..600] + " ..." : auditText));
        Check(auditText.Contains("admin"), "the audit screen names the user");
        Check(auditText.Contains("Backup created"), "the audit screen shows the backup row");
        Check(auditText.Contains(DateTime.Today.ToString("yyyy-MM-dd")), "the audit screen shows the date");
        Check(auditText.Contains("#admin") && auditText.Contains("system"),
            "the audit screen shows the record column");
        Shot("10-settings-audit");
    }

    private static void CloseApp()
    {
        Step("Close the app");
        try { _win?.Close(); } catch { }
        Thread.Sleep(1500);
        try { if (_app != null && !_app.HasExited) _app.Kill(); } catch { }
        try { _app?.Dispose(); } catch { }
        _app = null;
        _win = null;
    }

    private static void CorruptLiveData()
    {
        Step("Delete the live database and one form file");
        var db = Path.Combine(_dataDir, "poc.db");
        if (File.Exists(db)) File.Delete(db);
        var forms = Directory.GetFiles(Path.Combine(_dataDir, "forms"));
        if (forms.Length > 0) File.Delete(forms[0]);
        Check(!File.Exists(db), "the live database is gone");
        Check(Directory.GetFiles(Path.Combine(_dataDir, "forms")).Length == 1,
            "one form file is deleted from the live data");
    }

    private static void RelaunchAndRestore()
    {
        Step("Open the app again and try the old password");
        Launch();
        Set("UsernameBox", "admin");
        Set("PasswordBox", Password);
        ClickId("ActionButton");
        Thread.Sleep(1500);
        var error = Text("ErrorText");
        Check(error.Contains("Wrong user name or password"), "the old password is refused (" + error + ")");
        Shot("11-old-password-refused");

        Step("Sign in with the new password");
        Set("PasswordBox", NewPassword);
        ClickId("ActionButton");
        _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
        Check(_win != null, "the app opens with the new password");
        if (_win == null) throw new Exception("the app did not open after the password change");
        Thread.Sleep(700);

        Step("Restore the backup");
        Nav("Settings and backup");
        FillFileDialog(_backupFolder, "RestoreButton");

        var box = WaitDialog(20);
        if (box == null) throw new Exception("the restore confirmation did not appear");
        var yes = box.FindFirstDescendant(cf => cf.ByName("Yes").And(cf.ByControlType(ControlType.Button)))
                  ?? box.FindFirstDescendant(cf => cf.ByName("&Yes").And(cf.ByControlType(ControlType.Button)));
        if (yes == null)
        {
            Dump(box);
            throw new Exception("no Yes button in the restore confirmation");
        }
        var yesButton = yes.AsButton();
        InvokeOnStaThread(() => yesButton.Invoke());
        Thread.Sleep(2500);

        Check(WaitText("BackupMsg", "Restore done").Contains("Restore done"),
            "the restore is reported (" + Text("BackupMsg") + ")");

        Step("Check the data and the form files came back");
        Nav("Patients");
        var patients = RowCount("Grid");
        Check(patients == 2, "2 patients are back after the restore (got " + patients + ")");
        Nav("State forms");
        var forms = RowCount("FormsGrid");
        Check(forms == 2, "2 form records are back after the restore (got " + forms + ")");
        var files = Directory.GetFiles(Path.Combine(_dataDir, "forms"));
        Check(files.Length == 2, "2 form files are back on disk (" + files.Length + ")");
        Shot("12-after-restore");

        Step("Close the app, open it again and try a wrong password");
        CloseApp();
        Launch();
        Set("UsernameBox", "admin");
        Set("PasswordBox", Password);
        ClickId("ActionButton");
        Thread.Sleep(1500);
        var refused = Text("ErrorText");
        Check(refused.Contains("Wrong user name or password"),
            "the wrong password is refused after a new start (" + refused + ")");

        Set("PasswordBox", NewPassword);
        ClickId("ActionButton");
        _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
        Check(_win != null, "the app opens after the refused try");
        if (_win == null) throw new Exception("the app did not open after the refused sign in");
        Thread.Sleep(700);

        Step("Check a backup, export all data and add a user, after the restart");
        Nav("Settings and backup");
        FillFileDialog(_backupFolder, "CheckBackupButton");
        var checkMessage = WaitText("BackupMsg", "looks good");
        Log.AppendLine("backup check: " + checkMessage);
        Check(checkMessage.Contains("looks good") && checkMessage.Contains("patient(s)"),
            "the backup check opens the copy and counts its rows (" + checkMessage + ")");

        var exportDir = Path.Combine(_work, "export");
        Directory.CreateDirectory(exportDir);
        FillFileDialog(exportDir, "ExportAllButton");
        Check(WaitText("BackupMsg", "All data exported").Contains("All data exported"),
            "the full export is reported (" + Text("BackupMsg") + ")");
        Check(File.Exists(Path.Combine(exportDir, "patients.csv")), "the export folder holds patients.csv");
        Check(File.Exists(Path.Combine(exportDir, "audit_log.csv")), "the export folder holds audit_log.csv");
        if (File.Exists(Path.Combine(exportDir, "patients.csv")))
        {
            Check(File.ReadAllText(Path.Combine(exportDir, "patients.csv")).Contains("P-0002"),
                "the patient CSV holds the patient code");
        }

        Set("NewUserNameBox", "viewer");
        SelectItem(Need("NewUserRoleBox"), "Viewer");
        Set("NewUserPwdBox", "View-Pass-123");
        ClickId("AddUserButton");
        Check(WaitText("UserMsg", "added").Contains("added"),
            "the second user is added (" + Text("UserMsg") + ")");
        Check(RowCount("UsersGrid") == 2, "the user list shows 2 users (got " + RowCount("UsersGrid") + ")");
        Check(GridText("UsersGrid").Contains("Viewer"), "the user list shows the viewer role");

        Step("Filter the audit log and page it");
        Set("AuditActionBox", "Patient");
        ClickId("AuditApplyButton");
        Thread.Sleep(700);
        var filteredText = GridText("AuditGrid");
        Check(filteredText.Contains("Patient created"), "the audit filter keeps the patient rows");
        Check(!filteredText.Contains("Mileage added"), "the audit filter drops the other rows");
        Check(Text("AuditCountText").Contains("Showing"),
            "the audit screen says how many rows it shows (" + Text("AuditCountText") + ")");

        Step("Export the filtered audit log");
        FillFileDialog(Path.Combine(_reports, "audit.pdf"), "AuditPdfButton");
        Check(File.Exists(Path.Combine(_reports, "audit.pdf")), "the audit log PDF is written");
        FillFileDialog(Path.Combine(_reports, "audit.csv"), "AuditCsvButton");
        var auditCsvText = File.Exists(Path.Combine(_reports, "audit.csv"))
            ? File.ReadAllText(Path.Combine(_reports, "audit.csv"))
            : "";
        Check(auditCsvText.Contains("Patient created"), "the audit CSV holds the filtered row");
        Check(!auditCsvText.Contains("Mileage added"), "the audit CSV keeps the filter");
        if (File.Exists(Path.Combine(_reports, "audit.pdf")))
        {
            var auditPdfText = CheckPdfFile(Path.Combine(_reports, "audit.pdf"), "audit.pdf");
            Check(auditPdfText.Contains("Patient created"), "the audit PDF holds the filtered row");
        }

        Step("Clear the audit filter");
        Set("AuditActionBox", "");
        ClickId("AuditNewestButton");
        Thread.Sleep(700);

        Step("Make a filled state form from a stored test");
        Nav("State forms");
        Check(SelectItem(Need("PatientBox"), "P-0001"), "the patient can be chosen for a filled form");
        Thread.Sleep(700);
        var formTests = ComboItems(Need("TestBox"));
        Log.AppendLine("tests offered for the filled form: " + string.Join(" | ", formTests));
        Check(formTests.Length > 0, "the patient's test is offered for a filled form");
        if (formTests.Length > 0) Check(SelectItem(Need("TestBox"), formTests[0]),
            "a test can be chosen for a filled form");
        ClickId("FillFormButton");
        Check(WaitText("FillMsg", "Filled form made").Contains("Filled form made"),
            "the filled form is made (" + Text("FillMsg") + ")");
        Check(RowCount("FormsGrid") == 3, "the form list shows the filled form (got " +
                                           RowCount("FormsGrid") + ")");
        var made = Directory.GetFiles(Path.Combine(_dataDir, "forms"), "state-form-test-*.pdf");
        Check(made.Length == 1, "the filled form PDF is stored with the forms (" + made.Length + ")");
        if (made.Length == 1)
        {
            var madeText = ReadPdf(made[0], out _, out _) ?? "";
            Log.AppendLine("filled form text: " + Compact(madeText));
            Check(madeText.Contains("P-0001"), "the filled form holds the patient code");
            Check(madeText.Contains("Reactive"), "the filled form holds the test result");
            Check(madeText.Contains("LOT-HCV-OK") || madeText.Contains("LOT-HIV"),
                "the filled form holds the kit lot");
        }

        Step("Read the audit log on the settings screen");
        Nav("Settings and backup");
        Thread.Sleep(900);
        var afterRestart = GridText("AuditGrid");
        Log.AppendLine("audit screen after the restart: " +
                       (afterRestart.Length > 600 ? afterRestart[..600] + " ..." : afterRestart));
        Check(afterRestart.Contains("Sign in failed"), "the audit screen shows the refused sign in");
        Check(afterRestart.Contains("admin"), "the audit screen still names the user after the restart");

        // The earlier rows are older than one screen, so the filter brings them back.
        Set("AuditActionBox", "Password");
        ClickId("AuditApplyButton");
        Thread.Sleep(700);
        var olderRows = GridText("AuditGrid");
        Check(olderRows.Contains("Password changed"),
            "the audit screen keeps rows from the earlier session after the restart (" + olderRows + ")");
        Check(Text("AuditCountText").Contains("Showing"), "the audit screen counts the filtered rows");
        Set("AuditActionBox", "");
        ClickId("AuditNewestButton");
        Thread.Sleep(500);
        Shot("13-audit-log");

        Step("Lock the screen and sign in again");
        ClickId("LockButton");
        _win = WaitWindow(w => CanFind(w, "UsernameBox"), 25);
        Check(_win != null, "the lock button shows the login window");
        if (_win != null)
        {
            Set("UsernameBox", "admin");
            Set("PasswordBox", NewPassword);
            ClickId("ActionButton");
            _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
            Check(_win != null, "the app opens again after the lock");
        }

        Step("Set a 9 second idle limit and wait for the app to lock itself");
        SetSetting("AutoLockMinutes", "0.15");
        Thread.Sleep(1500);
        Check(CanFind(_win!, "NavDashboard"), "the app is still open just after the idle limit is set");
        Thread.Sleep(4000);
        Check(CanFind(_win!, "NavDashboard"), "the app is still open before the idle limit is reached");
        var idleLogin = WaitWindow(w => CanFind(w, "UsernameBox"), 30);
        Check(idleLogin != null, "the app locks itself after the idle time, with no click");
        if (idleLogin != null)
        {
            _win = idleLogin;
            Shot("14-idle-lock");
            // Stop a second lock while the sign in runs.
            SetSetting("AutoLockMinutes", "0");
            Set("UsernameBox", "admin");
            Set("PasswordBox", NewPassword);
            ClickId("ActionButton");
            _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
            Check(_win != null, "the app opens again after the idle lock");
        }
        SetSetting("AutoLockMinutes", "10");

        Step("Sign in as the viewer and check the write buttons are disabled");
        ClickId("LockButton");
        _win = WaitWindow(w => CanFind(w, "UsernameBox"), 25);
        Check(_win != null, "the sign in window opens for the viewer");
        if (_win != null)
        {
            Set("UsernameBox", "viewer");
            Set("PasswordBox", "View-Pass-123");
            ClickId("ActionButton");
            _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
            Check(_win != null, "the viewer can sign in");
        }

        if (_win != null && CanFind(_win, "NavDashboard"))
        {
            Check(Text("UserText").Contains("Viewer"),
                "the screen names the viewer role (" + Text("UserText") + ")");

            Nav("Patients");
            Check(!IsEnabled("SavePatientButton"), "the viewer cannot save a patient");
            Check(!IsEnabled("NewPatientButton"), "the viewer cannot start a new patient");

            Nav("Testing");
            Check(!IsEnabled("SaveTestButton"), "the viewer cannot save a test");

            Nav("Inventory and lots");
            Check(!IsEnabled("ReceiveLotButton"), "the viewer cannot receive a lot");
            Check(!IsEnabled("ApplyAdjustButton"), "the viewer cannot change stock");

            Nav("Mileage");
            Check(!IsEnabled("SaveTripButton"), "the viewer cannot save a trip");

            Nav("State forms");
            Check(!IsEnabled("UploadBlankButton") && !IsEnabled("UploadDoneButton"),
                "the viewer cannot upload a form");
            Check(!IsEnabled("FillFormButton") && !IsEnabled("DeleteFormButton"),
                "the viewer cannot make or delete a form");

            Nav("Monthly reports");
            Check(!IsEnabled("ExportPdfButton") && !IsEnabled("ExportCsvButton"),
                "the viewer can read a report but cannot export it");
            Check(Text("SummaryText").Contains("People screened"),
                "the viewer can still show a report (" + Text("SummaryText") + ")");

            Nav("Settings and backup");
            Check(!IsEnabled("SaveSettingsButton") && !IsEnabled("ChangePasswordButton"),
                "the viewer cannot change settings or the password");
            Check(!IsEnabled("BackupButton") && !IsEnabled("RestoreButton") && !IsEnabled("ExportAllButton"),
                "the viewer cannot back up, restore or export all data");
            Check(!IsEnabled("AuditPdfButton") && !IsEnabled("AuditCsvButton"),
                "the viewer cannot export the audit log");
            Check(!CanFind(_win, "UsersGrid"), "the viewer does not see the user list");

            Nav("Dashboard");
            Check(!IsEnabled("ConfirmButton"), "the viewer cannot record a confirmatory result");

            Shot("15-viewer-readonly");
        }

        Step("Sign in as the admin and check the same buttons are enabled");
        ClickId("LockButton");
        _win = WaitWindow(w => CanFind(w, "UsernameBox"), 25);
        Check(_win != null, "the sign in window opens for the admin");
        if (_win != null)
        {
            Set("UsernameBox", "admin");
            Set("PasswordBox", NewPassword);
            ClickId("ActionButton");
            _win = WaitWindow(w => CanFind(w, "NavDashboard"), 40);
            Check(_win != null, "the admin can sign in again");
        }

        if (_win != null && CanFind(_win, "NavDashboard"))
        {
            Nav("Patients");
            Check(IsEnabled("SavePatientButton") && IsEnabled("NewPatientButton"),
                "the admin can save and add a patient");
            Nav("Testing");
            Check(IsEnabled("SaveTestButton"), "the admin can save a test");
            Nav("Inventory and lots");
            Check(IsEnabled("ReceiveLotButton") && IsEnabled("ApplyAdjustButton"),
                "the admin can receive a lot and change stock");
            Nav("State forms");
            Check(IsEnabled("UploadDoneButton") && IsEnabled("FillFormButton") && IsEnabled("DeleteFormButton"),
                "the admin can upload, make and delete a form");
            Nav("Monthly reports");
            Check(IsEnabled("ExportPdfButton") && IsEnabled("ExportCsvButton"),
                "the admin can export a report");
            Nav("Settings and backup");
            Check(IsEnabled("SaveSettingsButton") && IsEnabled("BackupButton") && IsEnabled("RestoreButton") &&
                  IsEnabled("ExportAllButton") && IsEnabled("AuditPdfButton") && IsEnabled("AuditCsvButton"),
                "the admin can save settings, back up and export");
            Check(CanFind(_win, "UsersGrid"), "the admin sees the user list");
            Shot("16-admin-write");
        }

        CloseApp();
    }

    // ---------------- default data folder ----------------

    /// <summary>Runs the app with no --data argument on a clean profile.</summary>
    private static void DefaultPathFlow()
    {
        Step("Run the app on its default data folder with no --data argument");
        var defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "POCTracker");
        var stash = Path.Combine(_work, "default-profile-before");
        var hadFolder = Directory.Exists(defaultDir);

        if (hadFolder)
        {
            Log.AppendLine("the default folder already exists and is set aside for this check");
            Directory.Move(defaultDir, stash);
        }

        Check(!Directory.Exists(defaultDir), "the default folder is empty before the run (" + defaultDir + ")");
        _shotPrefix = "default-";

        Launch(true);
        CreateAccount();
        SetOrganization();

        Nav("Patients");
        ClickId("NewPatientButton");
        ClickId("SavePatientButton");
        Check(Text("Msg").Contains("Patient saved"), "the default run saves a patient (" + Text("Msg") + ")");

        Nav("Inventory and lots");
        ReceiveLot("HIV", "LOT-DEFAULT-1", DateTime.Today.AddDays(120), 4);

        Nav("Testing");
        Thread.Sleep(400);
        Check(SelectItem(Need("PatientBox"), "P-0001"), "the patient can be chosen in the default run");
        SelectItem(Need("TypeBox"), "HIV");
        Thread.Sleep(500);
        Check(SelectItem(Need("LotBox"), "LOT-DEFAULT-1", true), "the lot can be chosen in the default run");
        SelectItem(Need("ResultBox"), "Reactive");
        Set("SiteBox", "Mobile unit");
        Set("TesterBox", "RN Lee");
        ClickId("SaveTestButton");
        Check(Text("Msg").Contains("Test saved"), "the default run records a test (" + Text("Msg") + ")");

        Step("Record the confirmatory result from the dashboard worklist");
        Nav("Dashboard");
        Thread.Sleep(800);
        Check(Text("ConfirmHint").Contains("1 reactive test"),
            "the worklist shows the reactive test (" + Text("ConfirmHint") + ")");
        Check(SelectRowContaining("ConfirmGrid", "HIV"), "the reactive test can be selected");
        ClickIdNoWait("ConfirmButton");
        var confirmDialog = WaitWindow(w => CanFind(w, "SaveButton") && w != _win, 25);
        Check(confirmDialog != null, "the confirmatory window opens");
        if (confirmDialog != null)
        {
            var main = _win;
            _win = confirmDialog;
            Check(SelectItem(Need("ResultBox"), "Positive"), "a confirmatory result can be chosen");
            ClickId("SaveButton");
            _win = main;
            Thread.Sleep(1500);
            Check(WaitText("ConfirmHint", "No reactive test").Contains("No reactive test"),
                "the worklist is empty after the confirmatory result (" + Text("ConfirmHint") + ")");
        }

        Nav("Mileage");
        Set("StaffBox", "RN Lee");
        Set("PurposeBox", "Outreach testing");
        Set("SiteBox", "Community Center");
        Set("MilesBox", "12.5");
        ClickId("SaveTripButton");
        Check(Text("Msg").Contains("12.5 miles"), "the default run records a trip (" + Text("Msg") + ")");

        Nav("Monthly reports");
        Thread.Sleep(900);
        var reportPath = Path.Combine(defaultDir, "screening.pdf");
        FillFileDialog(reportPath, "ExportPdfButton");
        Thread.Sleep(800);
        Check(File.Exists(reportPath), "the report is written into the default folder");

        Check(Directory.Exists(defaultDir), "the default folder is created");
        var db = Path.Combine(defaultDir, "poc.db");
        var key = Path.Combine(defaultDir, "poc.key");
        Check(File.Exists(db), "the default folder holds the database");
        Check(File.Exists(key), "the default folder holds the key file");
        if (File.Exists(db))
        {
            var head = new byte[16];
            using (var stream = new FileStream(db, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                _ = stream.Read(head, 0, 16);
            }
            Check(Encoding.ASCII.GetString(head) != "SQLite format 3\0",
                "the default database is encrypted at rest");
        }

        if (File.Exists(reportPath)) CheckPdfFile(reportPath, "the default-folder report");

        var contents = Directory.Exists(defaultDir)
            ? string.Join(", ", Directory.GetFileSystemEntries(defaultDir).Select(Path.GetFileName))
            : "(none)";
        Log.AppendLine("default folder contents: " + contents);
        File.WriteAllText(Path.Combine(_work, "default-profile.txt"),
            defaultDir + Environment.NewLine + contents + Environment.NewLine +
            (File.Exists(reportPath) ? "report: " + new FileInfo(reportPath).Length + " bytes" : "report: missing"));
        Shot("99-default-profile");

        CloseApp();

        // Leave the machine as it was before this check.
        if (hadFolder)
        {
            try
            {
                if (Directory.Exists(defaultDir)) Directory.Delete(defaultDir, true);
                Directory.Move(stash, defaultDir);
                Log.AppendLine("the earlier default folder is back in place");
            }
            catch (Exception ex)
            {
                Log.AppendLine("could not put the earlier default folder back: " + ex.Message);
            }
        }
        else
        {
            try
            {
                if (Directory.Exists(defaultDir)) Directory.Delete(defaultDir, true);
            }
            catch (Exception ex)
            {
                Log.AppendLine("could not remove the test default folder: " + ex.Message);
            }
        }

        _shotPrefix = "";
    }

    // ---------------- database proof ----------------

    private static void VerifyDatabase()
    {
        Step("Read the database to prove the stored fields");
        var dbFile = Path.Combine(_dataDir, "poc.db");
        var keyFile = Path.Combine(_dataDir, "poc.key");

        var head = new byte[16];
        using (var stream = new FileStream(dbFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            _ = stream.Read(head, 0, 16);
        }
        Check(Encoding.ASCII.GetString(head) != "SQLite format 3\0", "the database file is encrypted at rest");

        var key = UnlockKey(keyFile, "admin", NewPassword);
        Check(key.Length == 64, "the new password unwraps the database key");

        var wrongKeyRejected = false;
        try
        {
            using var bad = OpenDb(dbFile, new string('A', 64));
        }
        catch (Exception)
        {
            wrongKeyRejected = true;
        }
        Check(wrongKeyRejected, "a wrong key cannot open the database");

        using var conn = OpenDb(dbFile, key);

        Check(S(conn, "SELECT COUNT(*) FROM patients;") == "2", "2 patients are stored");
        Check(S(conn, "SELECT COALESCE(first_name,'') || COALESCE(last_name,'') FROM patients WHERE patient_code='P-0001';") == "",
            "patient P-0001 is stored with no name (code-only mode)");
        Check(S(conn, "SELECT race FROM patients WHERE patient_code='P-0002';") == "Black", "race is stored");
        Check(S(conn, "SELECT ethnicity FROM patients WHERE patient_code='P-0002';") == "Not Hispanic", "ethnicity is stored");
        Check(S(conn, "SELECT address FROM patients WHERE patient_code='P-0002';").Contains("1 Main St"), "address is stored");
        Check(S(conn, "SELECT notes FROM patients WHERE patient_code='P-0002';").Contains("mobile unit"), "notes are stored");

        Check(S(conn, "SELECT COUNT(*) FROM kit_lots;") == "4", "4 kit lots are stored");
        Check(S(conn, "SELECT quantity_received FROM kit_lots WHERE lot_number='LOT-HCV-OK';") == "10", "quantity received is stored");
        Check(S(conn, "SELECT quantity_left FROM kit_lots WHERE lot_number='LOT-HCV-OK';") == "9", "quantity left drops by one test");
        Check(S(conn, "SELECT quantity_left FROM kit_lots WHERE lot_number='LOT-HIV-SOON';") == "0", "the last unit drops the lot to zero");
        Check(S(conn, "SELECT quantity_left FROM kit_lots WHERE lot_number='LOT-HIV-EXP';") == "3",
            "the expired lot was partly discarded (3 left)");
        Check(string.CompareOrdinal(S(conn, "SELECT expiration_date FROM kit_lots WHERE lot_number='LOT-HIV-EXP';"),
            DateTime.Today.ToString("yyyy-MM-dd")) < 0, "the expired lot has a past expiration date");

        Check(S(conn, "SELECT COUNT(*) FROM tests;") == "2", "2 tests are stored");
        Check(S(conn, """
            SELECT t.confirmatory_result FROM tests t
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """) == "Positive", "the confirmatory result is stored");
        Check(S(conn, """
            SELECT COALESCE(t.confirmatory_date,'') FROM tests t
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """) == DateTime.Today.ToString("yyyy-MM-dd"), "the confirmatory date is stored");
        Check(S(conn, """
            SELECT COALESCE(t.linkage_note,'') FROM tests t
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """).Contains("Linked to care"), "the linkage note is stored");
        Check(S(conn, """
            SELECT COALESCE(t.site,'') FROM tests t
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """) == "Mobile unit", "the collection site is stored");
        Check(S(conn, """
            SELECT COALESCE(t.tester,'') FROM tests t
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """) == "RN Lee", "the tester is stored");
        Check(S(conn, """
            SELECT l.lot_number FROM tests t
            JOIN kit_lots l ON l.id=t.kit_lot_id
            JOIN patients p ON p.id=t.patient_id WHERE p.patient_code='P-0001';
            """) == "LOT-HIV-SOON", "the test is linked to the kit lot");

        Check(S(conn, "SELECT COUNT(*) FROM forms;") == "3", "3 forms are stored");
        Check(S(conn, "SELECT COUNT(*) FROM forms WHERE form_type='Blank Template' AND patient_id IS NULL AND test_id IS NULL;") == "1",
            "the blank template is stored with no patient and no test");
        Check(S(conn, "SELECT COUNT(*) FROM forms WHERE form_type='Completed' AND patient_id IS NOT NULL AND test_id IS NOT NULL;") == "2",
            "both completed forms are linked to a patient and a test");

        Check(S(conn, "SELECT COUNT(*) FROM mileage;") == "2", "2 trips are stored");
        Check(S(conn, "SELECT miles FROM mileage WHERE miles > 40;") == "42.5", "the odometer trip stores 42.5 miles");
        Check(S(conn, "SELECT start_odometer FROM mileage WHERE miles > 40;") == "1000", "the start odometer is stored");
        Check(S(conn, "SELECT end_odometer FROM mileage WHERE miles > 40;") == "1042.5", "the end odometer is stored");
        Check(S(conn, "SELECT miles FROM mileage WHERE miles < 40;") == "27.5", "the direct miles trip stores 27.5 miles");

        // The audit trail: who did what, to which record, and when.
        var audit = Db.Rows(conn, """
            SELECT ts, COALESCE(username,'') AS username, action, COALESCE(entity,'') AS entity,
                   COALESCE(entity_id,'') AS entity_id, COALESCE(detail,'') AS detail
            FROM audit_log ORDER BY id;
            """);
        Log.AppendLine("audit rows in the database: " + audit.Count);
        // One sample row for each kind of action, so the log shows every part of the trail.
        foreach (var group in audit.GroupBy(r => r[2]))
        {
            foreach (var row in group.Take(1))
            {
                Log.AppendLine("audit row: " + string.Join(" | ", row));
            }
        }
        Log.AppendLine("audit sign-in rows: " + string.Join(" || ",
            audit.Where(r => r[2].StartsWith("Sign")).Select(r => string.Join(" | ", r))));

        Check(audit.Count >= 25, "the audit log holds the session's rows (" + audit.Count + ")");
        Check(audit.All(r => r[0].Length >= 19), "every audit row has a timestamp");
        Check(audit.All(r => r[1].Length > 0), "every audit row names the user");
        Check(audit.All(r => r[2].Length > 0), "every audit row names the action");

        var actions = string.Join("|", audit.Select(r => r[2]));
        Log.AppendLine("audit actions: " + actions);
        foreach (var wanted in new[]
                 {
                     "Account created", "Signed in", "Sign in failed", "Patient created", "Patient updated",
                     "Viewed patient history", "Viewed testing screen", "Viewed state forms",
                     "Test recorded", "Lot received", "Stock adjusted", "Form uploaded", "Mileage added",
                     "Settings changed", "Password changed", "Backup created", "Backup restored",
                     "Report exported as CSV", "Report exported as PDF", "Viewed settings", "Viewed reports",
                     "Recovery code shown", "Backup checked", "All data exported", "User added",
                     "Audit log exported as PDF", "Audit log exported as CSV", "Form generated from test",
                     "Locked by the user", "Locked after idle"
                 })
        {
            Check(actions.Contains(wanted), "the audit log has \"" + wanted + "\"");
        }

        var refused = audit.Where(r => r[2] == "Sign in failed").ToList();
        Check(refused.Count > 0, "a refused sign in is in the audit log (" + refused.Count + ")");
        Check(refused.All(r => r[1] == "admin"), "the refused sign in names the user who tried");
        Check(refused.All(r => !r[5].Contains("Ana") && !r[5].Contains("P-000") && !r[5].ToLower().Contains("pass-")),
            "the refused sign in row holds no patient data and no password");

        var created = audit.FirstOrDefault(r => r[2] == "Patient created");
        Check(created != null && created[3] == "patients" && created[4].Length > 0,
            "the patient create row points at the patient record");
        var opened = audit.FirstOrDefault(r => r[2] == "Viewed patient history");
        Check(opened != null && opened[3] == "patients" && opened[4].Length > 0,
            "the patient history view row points at the patient record");
        Check(audit.Any(r => r[2] == "Test recorded" && r[3] == "tests" && r[4].Length > 0),
            "the test row points at the test record");
        Check(audit.Any(r => r[2] == "Form uploaded" && r[5].Contains("patient id")),
            "the form row names the patient it is attached to");
        Check(audit.Count(r => r[2] == "Signed in") >= 2,
            "each sign in is in the audit log (" + audit.Count(r => r[2] == "Signed in") + ")");

        Check(S(conn, "SELECT COUNT(*) FROM users;") == "2", "2 users are stored");
        Check(S(conn, "SELECT role FROM users WHERE username='viewer';") == "Viewer",
            "the viewer role is stored for the second user");
        Check(File.ReadAllText(keyFile).Contains("\"Recovery\""), "the key file holds a recovery entry");

        var pendingFile = Path.Combine(_dataDir, "audit-pending.log");
        Check(!File.Exists(pendingFile), "the waiting sign-in file is moved into the audit log");
        Check(!File.Exists(Path.Combine(_dataDir, "audit-errors.log")), "no audit write failed");
    }

    // ---------------- UI helpers ----------------

    private static void Step(string text) => Log.AppendLine("== " + text);

    private static void Check(bool ok, string what)
    {
        Log.AppendLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fails++;
    }

    private static void Fail(string what) => Check(false, what);

    private static bool CanFind(Window window, string id)
    {
        try
        {
            return window.FindFirstDescendant(cf => cf.ByAutomationId(id)) != null;
        }
        catch
        {
            return false;
        }
    }

    private static Window? WaitWindow(Func<Window, bool> match, int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            try
            {
                foreach (var w in _app!.GetAllTopLevelWindows(_auto))
                {
                    try
                    {
                        if (match(w)) return w;
                    }
                    catch
                    {
                        // the window went away while we looked at it
                    }
                }
            }
            catch
            {
                // the app is still starting
            }
            Thread.Sleep(250);
        }
        return null;
    }

    private static T? WaitFor<T>(Func<T?> get, int ms = 10000) where T : class
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            try
            {
                var value = get();
                if (value != null) return value;
            }
            catch
            {
                // element not ready
            }
            Thread.Sleep(120);
        }
        return null;
    }

    private static AutomationElement Need(string id) =>
        WaitFor(() => _win!.FindFirstDescendant(cf => cf.ByAutomationId(id)))
        ?? throw new Exception("element not found: " + id);

    private static string Text(string id)
    {
        try
        {
            var el = WaitFor(() => _win!.FindFirstDescendant(cf => cf.ByAutomationId(id)), 4000);
            return el?.Name ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string Value(string id)
    {
        try
        {
            var el = Need(id);
            return el.Patterns.Value.Pattern.Value ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static bool IsEnabled(string id)
    {
        try
        {
            return Need(id).Properties.IsEnabled.Value;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Writes one setting into the encrypted database while the app is open.</summary>
    private static void SetSetting(string key, string value)
    {
        var dbFile = Path.Combine(_dataDir, "poc.db");
        var keyHex = UnlockKey(Path.Combine(_dataDir, "poc.key"), "admin", NewPassword);
        using var conn = OpenDb(dbFile, keyHex);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE settings SET value=$v WHERE key=$k;";
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    private static bool Toggle(string id)
    {
        try
        {
            var el = Need(id);
            el.AsCheckBox().Toggle();
            Thread.Sleep(450);
            return true;
        }
        catch (Exception ex)
        {
            Log.AppendLine("  toggle failed for " + id + ": " + ex.Message);
            return false;
        }
    }

    private static void Set(string id, string text) => Set(Need(id), text);

    private static void Set(AutomationElement element, string text)
    {
        if (element.Patterns.Value.IsSupported)
        {
            element.Patterns.Value.Pattern.SetValue(text);
            return;
        }
        element.AsTextBox().Text = text;
    }

    private static void ClickId(string id)
    {
        var el = Need(id);
        el.AsButton().Invoke();
        Thread.Sleep(400);
    }

    /// <summary>For buttons that open a modal window: the invoke call blocks until the window closes.</summary>
    private static void ClickIdNoWait(string id)
    {
        BringToFront();
        var button = Need(id).AsButton();
        InvokeOnStaThread(() => button.Invoke());
        Thread.Sleep(1200);
    }

    /// <summary>UIA calls need an STA thread. A modal dialog also blocks the invoke call.</summary>
    private static void InvokeOnStaThread(Action action)
    {
        var thread = new Thread(() =>
        {
            try { action(); } catch (Exception ex) { Log.AppendLine("  invoke on STA failed: " + ex.Message); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private static string WaitText(string id, string contains, int seconds = 25)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        var text = "";
        while (DateTime.UtcNow < end)
        {
            text = Text(id);
            if (text.Contains(contains, StringComparison.OrdinalIgnoreCase)) return text;
            Thread.Sleep(300);
        }
        return text;
    }

    private static void Nav(string name)
    {
        var id = name switch
        {
            "Dashboard" => "NavDashboard",
            "Patients" => "NavPatients",
            "Testing" => "NavTesting",
            "Inventory and lots" => "NavInventory",
            "State forms" => "NavForms",
            "Mileage" => "NavMileage",
            "Monthly reports" => "NavReports",
            "Settings and backup" => "NavSettings",
            _ => "Nav" + name.Replace(" ", "")
        };

        var el = WaitFor(() => _win!.FindFirstDescendant(cf => cf.ByAutomationId(id)));
        if (el == null) throw new Exception("nav button not found: " + name + " (" + id + ")");
        el.AsButton().Invoke();
        Thread.Sleep(700);
    }

    private static void SetDate(string id, DateTime date, string focusAfterId)
    {
        var picker = Need(id);
        var box = WaitFor(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("PART_TextBox")))
                  ?? throw new Exception("no text box in date picker " + id);
        try { box.Click(); } catch { }
        Thread.Sleep(150);
        Set(box, date.ToString("M/d/yyyy", CultureInfo.InvariantCulture));
        try { Need(focusAfterId).Focus(); } catch { }
        Thread.Sleep(250);
    }

    private static string[] ComboItems(AutomationElement combo)
    {
        try
        {
            var cb = combo.AsComboBox();
            try { cb.Expand(); } catch { }
            Thread.Sleep(300);
            var names = combo.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
                .Select(i => i.Name ?? "")
                .Where(n => n.Length > 0)
                .ToArray();
            try { cb.Collapse(); } catch { }
            return names;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static bool SelectItem(AutomationElement combo, string text, bool contains = false)
    {
        var cb = combo.AsComboBox();
        try { cb.Expand(); } catch { }
        Thread.Sleep(250);

        var items = combo.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        var item = items.FirstOrDefault(i => contains
            ? (i.Name ?? "").Contains(text, StringComparison.OrdinalIgnoreCase)
            : string.Equals(i.Name, text, StringComparison.OrdinalIgnoreCase));

        if (item == null)
        {
            Log.AppendLine("  item not found: " + text + " in [" +
                           string.Join(" | ", items.Select(i => i.Name)) + "]");
            try { cb.Collapse(); } catch { }
            return false;
        }

        try
        {
            item.Patterns.SelectionItem.Pattern.Select();
        }
        catch
        {
            item.Click();
        }
        Thread.Sleep(250);
        return true;
    }

    private static int ListCount(string listId)
    {
        try
        {
            var list = Need(listId);
            return list.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Length;
        }
        catch
        {
            return -1;
        }
    }

    private static bool SelectRowContaining(string gridId, string text)
    {
        try
        {
            var grid = Need(gridId);
            var rows = grid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));
            foreach (var row in rows)
            {
                var cells = row.FindAllDescendants(cf => cf.ByControlType(ControlType.Text));
                if (!cells.Any(c => (c.Name ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    row.Patterns.SelectionItem.Pattern.Select();
                }
                catch
                {
                    row.Click();
                }
                Thread.Sleep(300);
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string GridText(string gridId)
    {
        try
        {
            var grid = Need(gridId);
            return string.Join(" | ", grid.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                .Select(t => t.Name ?? "")
                .Where(t => t.Length > 0));
        }
        catch
        {
            return "";
        }
    }

    private static int RowCount(string gridId)
    {
        try
        {
            var grid = Need(gridId);
            var rows = grid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));
            return rows.Length;
        }
        catch
        {
            return -1;
        }
    }

    private static bool SelectRow(string gridId, int index)
    {
        try
        {
            var grid = Need(gridId);
            var rows = grid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));
            if (rows.Length <= index) return false;
            try
            {
                rows[index].Patterns.SelectionItem.Pattern.Select();
            }
            catch
            {
                rows[index].Click();
            }
            Thread.Sleep(400);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string[] WarningTexts()
    {
        try
        {
            var list = Need("WarningsList");
            return list.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                .Select(t => t.Name ?? "")
                .Where(t => t.Length > 0)
                .Distinct()
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static void FillFileDialog(string path, string? openerId = null)
    {
        if (openerId != null)
        {
            BringToFront();
            var opener = Need(openerId);
            Log.AppendLine("  opener " + openerId + ": enabled=" + opener.Properties.IsEnabled.Value +
                           " offscreen=" + opener.Properties.IsOffscreen.Value);
            ClickIdNoWait(openerId);
            Thread.Sleep(2000);
            ShotScreen("probe-after-click");

            if (WaitDialog(6) == null)
            {
                Log.AppendLine("  no dialog after the invoke; trying a mouse click");
                BringToFront();
                Need(openerId).Click();
                Thread.Sleep(2000);
                ShotScreen("00-desktop");
            }
        }

        var dialog = WaitDialog(25);
        if (dialog == null)
        {
            Log.AppendLine("app exited: " + (_app?.HasExited));
            try
            {
                foreach (var w in _app!.GetAllTopLevelWindows(_auto))
                {
                    Log.AppendLine("window: name=" + w.Name + " class=" + w.ClassName);
                }
            }
            catch (Exception ex)
            {
                Log.AppendLine("window list failed: " + ex.Message);
            }
            try
            {
                foreach (var el in _auto.GetDesktop().FindAllChildren())
                {
                    try
                    {
                        Log.AppendLine("desktop: pid=" + el.Properties.ProcessId.Value + " name=" + el.Name +
                                       " type=" + el.ControlType);
                    }
                    catch
                    {
                        Log.AppendLine("desktop: (unreadable element)");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.AppendLine("desktop list failed: " + ex.Message);
            }
            Log.AppendLine("  form message: " + Text("BlankMsg") + " | " + Text("DoneMsg") + " | " +
                           Text("Msg") + " | " + Text("BackupMsg"));
            Shot("00-no-dialog");
            throw new Exception("the file dialog did not open for " + path);
        }
        Thread.Sleep(700);

        var edits = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit));
        var edit = edits.FirstOrDefault(e => (e.Name ?? "").Contains("File name", StringComparison.OrdinalIgnoreCase))
                   ?? edits.FirstOrDefault(e => (e.Name ?? "").Contains("Folder", StringComparison.OrdinalIgnoreCase))
                   ?? edits.FirstOrDefault(e => SafeId(e) is "1148" or "1001" or "1152")
                   ?? edits.LastOrDefault();

        if (edit == null)
        {
            Dump(dialog);
            throw new Exception("no text box in the file dialog");
        }

        Log.AppendLine("  file box id=" + SafeId(edit) + " name=" + edit.Name);

        try { edit.Click(); } catch { }
        Set(edit, path);
        Thread.Sleep(500);

        // The main button carries id 1. Its name is Open, Save or Select Folder.
        AutomationElement? accept = null;
        var buttons = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Button));
        accept = buttons.FirstOrDefault(b => SafeId(b) == "1");
        accept ??= buttons.FirstOrDefault(b =>
            SafeId(b) != "2" && SafeId(b) != "DropDown" &&
            new[] { "Open", "Save", "Select Folder", "OK" }
                .Contains((b.Name ?? "").Trim(), StringComparer.OrdinalIgnoreCase));

        if (accept != null)
        {
            Log.AppendLine("  accept: id=" + SafeId(accept) + " name=" + accept.Name + " path=" + path);
            accept.AsButton().Invoke();
            Thread.Sleep(1500);
            return;
        }

        // Some dialogs draw their main button as a split button. Then press Enter.
        Log.AppendLine("  no plain accept button; pressing Enter (" + path + ")");
        PressEnter();
        Thread.Sleep(1500);
    }

    private static Window? WaitDialog(int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        var pid = _app?.ProcessId ?? 0;

        while (DateTime.UtcNow < end)
        {
            try
            {
                foreach (var window in _app!.GetAllTopLevelWindows(_auto))
                {
                    if (IsDialog(window)) return window;
                }
            }
            catch
            {
                // the app is busy
            }

            // A modal window can appear as a child of the window that owns it.
            try
            {
                if (_win != null)
                {
                    foreach (var child in _win.FindAllDescendants(cf => cf.ByControlType(ControlType.Window)))
                    {
                        var name = child.Name ?? "";
                        if (name.Length > 0) return child.AsWindow();
                    }
                }
            }
            catch
            {
                // the app is busy
            }

            try
            {
                foreach (var element in _auto.GetDesktop().FindAllChildren())
                {
                    try
                    {
                        if (pid != 0 && element.Properties.ProcessId.Value != pid) continue;
                        if (element.ControlType != ControlType.Window) continue;
                        var name = element.Name ?? "";
                        if (name.Length == 0 || name == "POC Tracker") continue;
                        return element.AsWindow();
                    }
                    catch
                    {
                        // skip this window
                    }
                }
            }
            catch
            {
                // the desktop is busy
            }

            Thread.Sleep(250);
        }

        return null;
    }

    private static bool IsDialog(Window window)
    {
        try
        {
            if (window.ClassName == "#32770") return true;
            var name = window.Name ?? "";
            return name.StartsWith("Choose", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Save the report", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Open", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Select", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

    private static void PressEnter()
    {
        const byte enter = 0x0D;
        keybd_event(enter, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        keybd_event(enter, 0, 2, IntPtr.Zero);
    }

    private static string SafeId(AutomationElement element)
    {
        try
        {
            return element.AutomationId ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string SafeValue(AutomationElement element)
    {
        try
        {
            return element.Patterns.Value.IsSupported ? element.Patterns.Value.Pattern.Value ?? "" : "";
        }
        catch
        {
            return "?";
        }
    }

    private static void Dump(AutomationElement root, int depth = 0)
    {
        if (depth > 3) return;
        try
        {
            Log.AppendLine(new string(' ', depth * 2) + root.ControlType + " id=" + root.AutomationId +
                           " name=" + root.Name);
            foreach (var child in root.FindAllChildren())
            {
                Dump(child, depth + 1);
            }
        }
        catch (Exception ex)
        {
            Log.AppendLine("  dump stopped: " + ex.Message);
        }
    }

    // ---------------- screenshots ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height,
        uint flags);

    private static void BringToFront()
    {
        try
        {
            if (_win == null) return;
            var handle = new IntPtr(_win.Properties.NativeWindowHandle.Value);
            if (handle == IntPtr.Zero) return;

            ShowWindow(handle, 9);

            // Put the window fully on the screen and keep it above the other windows.
            // A covered or off-screen owner stops Windows from showing a modal dialog.
            SetWindowPos(handle, new IntPtr(-1), 0, 0, 1200, 660, 0x40);
            BringWindowToTop(handle);

            GetWindowRect(handle, out var rect);
            Log.AppendLine("  window rect: " + rect.Left + "," + rect.Top + " " +
                           (rect.Right - rect.Left) + "x" + (rect.Bottom - rect.Top) + " offscreen=" +
                           _win.Properties.IsOffscreen.Value);

            // A background process may not take the foreground directly. Attach to the
            // current foreground thread for the duration of the call.
            var foreground = GetForegroundWindow();
            if (foreground != handle)
            {
                var foregroundThread = GetWindowThreadProcessId(foreground, out _);
                var ownThread = GetWindowThreadProcessId(handle, out _);
                if (foregroundThread != 0 && ownThread != 0 && foregroundThread != ownThread)
                {
                    AttachThreadInput(foregroundThread, ownThread, true);
                    SetForegroundWindow(handle);
                    AttachThreadInput(foregroundThread, ownThread, false);
                }
                else
                {
                    SetForegroundWindow(handle);
                }
            }

            _win.Focus();
            Thread.Sleep(500);
            Log.AppendLine("  foreground: " + (GetForegroundWindow() == handle));
        }
        catch (Exception ex)
        {
            Log.AppendLine("  bring to front failed: " + ex.Message);
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static void ShotScreen(string name)
    {
        try
        {
            var width = GetSystemMetrics(0);
            var height = GetSystemMetrics(1);
            if (width <= 0 || height <= 0) return;
            using var bitmap = new Bitmap(width, height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
            }
            bitmap.Save(Path.Combine(_shots, _shotPrefix + name + ".png"), ImageFormat.Png);
        }
        catch (Exception ex)
        {
            Log.AppendLine("screen shot " + name + " failed: " + ex.Message);
        }
    }

    private static void Shot(string name)
    {
        try
        {
            if (_win == null) return;
            var handle = new IntPtr(_win.Properties.NativeWindowHandle.Value);
            if (handle == IntPtr.Zero) return;

            GetWindowRect(handle, out var rect);
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0) return;

            using var bitmap = new Bitmap(width, height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var hdc = graphics.GetHdc();
                PrintWindow(handle, hdc, 2);
                graphics.ReleaseHdc(hdc);
            }
            bitmap.Save(Path.Combine(_shots, _shotPrefix + name + ".png"), ImageFormat.Png);
        }
        catch (Exception ex)
        {
            Log.AppendLine("screenshot " + name + " failed: " + ex.Message);
        }
    }

    // ---------------- file checks ----------------

    private static void CheckPdf(string file)
    {
        CheckPdfFile(Path.Combine(_reports, file), file);
    }

    /// <summary>Checks the PDF and returns the words on its pages, joined with spaces.</summary>
    private static string CheckPdfFile(string path, string label)
    {
        if (!File.Exists(path))
        {
            Fail(label + " was not written");
            return "";
        }

        var size = new FileInfo(path).Length;
        var head = Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 5);
        Check(size > 1000 && head == "%PDF-", label + " is a PDF (" + size + " bytes)");

        var text = ReadPdf(path, out var pages, out var error);
        Check(text != null, label + " opens as a document" + (error.Length > 0 ? " (" + error + ")" : ""));
        Check(pages >= 1, label + " has " + pages + " page(s)");
        return text ?? "";
    }

    private static string? ReadPdf(string path, out int pages, out string error)
    {
        pages = 0;
        error = "";
        try
        {
            using var document = PdfDocument.Open(path);
            pages = document.NumberOfPages;
            var sb = new StringBuilder();
            for (var i = 1; i <= pages; i++)
            {
                sb.AppendLine(string.Join(" ", document.GetPage(i).GetWords().Select(w => w.Text)));
            }
            return sb.ToString();
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    private static string Compact(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (!char.IsWhiteSpace(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>A table row as the CSV writes it must sit in the PDF in the same order.</summary>
    private static void CheckPdfRow(string pdfText, string csvRow)
    {
        var wanted = Compact(csvRow.Replace(",", ""));
        Check(Compact(pdfText).Contains(wanted, StringComparison.OrdinalIgnoreCase),
            "the PDF carries the row \"" + csvRow + "\"");
    }

    private static void CheckCsv(string file, params string[] mustContain)
    {
        var path = Path.Combine(_reports, file);
        if (!File.Exists(path))
        {
            Fail(file + " was not written");
            return;
        }

        var text = File.ReadAllText(path);
        foreach (var wanted in mustContain)
        {
            Check(text.Contains(wanted, StringComparison.OrdinalIgnoreCase),
                file + " contains \"" + wanted + "\"");
        }
    }

    private static string MakePdf(string title) =>
        "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n" +
        "2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
        "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\n" +
        "trailer<</Root 1 0 R>>\n% " + title + "\n%%EOF\n";

    // ---------------- database helpers ----------------

    private static string UnlockKey(string keyFile, string username, string password)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(keyFile));
        foreach (var user in document.RootElement.GetProperty("Users").EnumerateArray())
        {
            if (!string.Equals(user.GetProperty("Username").GetString(), username, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var salt = Convert.FromBase64String(user.GetProperty("Salt").GetString()!);
            var nonce = Convert.FromBase64String(user.GetProperty("Nonce").GetString()!);
            var wrapped = Convert.FromBase64String(user.GetProperty("Wrapped").GetString()!);
            var tag = Convert.FromBase64String(user.GetProperty("Tag").GetString()!);
            var iterations = user.GetProperty("Iterations").GetInt32();

            var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
                HashAlgorithmName.SHA256, 32);
            var key = new byte[wrapped.Length];
            using var aes = new System.Security.Cryptography.AesGcm(derived, 16);
            aes.Decrypt(nonce, wrapped, tag, key,
                Encoding.UTF8.GetBytes(username.ToLowerInvariant()));
            return Convert.ToHexString(key);
        }

        throw new Exception("the key file has no user " + username);
    }

    private static SqliteConnection OpenDb(string dbPath, string keyHex)
    {
        SQLitePCL.Batteries_V2.Init();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        try
        {
            using (var key = connection.CreateCommand())
            {
                key.CommandText = "PRAGMA key = \"x'" + keyHex + "'\";";
                key.ExecuteNonQuery();
            }
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT count(*) FROM sqlite_master;";
                check.ExecuteScalar();
            }
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        return connection;
    }

    private static string S(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value == null || value == DBNull.Value
            ? ""
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    private static class Db
    {
        public static IEnumerable<string> Query(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                yield return reader.IsDBNull(0) ? "" : reader.GetString(0);
            }
        }

        public static List<string[]> Rows(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<string[]>();
            while (reader.Read())
            {
                var values = new string[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    values[i] = reader.IsDBNull(i)
                        ? ""
                        : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "";
                }
                rows.Add(values);
            }
            return rows;
        }
    }
}
