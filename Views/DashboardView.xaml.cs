using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using POCTracker.Data;
using POCTracker.Services;

namespace POCTracker.Views;

public partial class DashboardView : UserControl
{
    private sealed class Warning
    {
        public string Text { get; init; } = "";
        public Brush Color { get; init; } = Brushes.Black;
    }

    public DashboardView()
    {
        InitializeComponent();
        Load();
        Db.Log("Viewed dashboard");
    }

    private void Load()
    {
        var today = DateTime.Today;
        MonthText.Text = today.ToString("MMMM yyyy");

        PeopleText.Text = Repo.CountPeople(today.Year, today.Month).ToString();
        HivText.Text = Repo.CountTestsOfType(today.Year, today.Month, "HIV").ToString();
        HcvText.Text = Repo.CountTestsOfType(today.Year, today.Month, "HCV").ToString();

        var (start, end) = DateRange.Month(today.Year, today.Month);
        ReactiveText.Text = Db.ScalarLong("""
            SELECT COUNT(*) FROM tests WHERE result='Reactive' AND collection_date>=@s AND collection_date<@e;
            """, ("s", start), ("e", end)).ToString();

        RecentGrid.ItemsSource = Repo.RecentTests(12);

        var warnings = BuildWarnings();
        WarningsList.ItemsSource = warnings;

        LoadConfirmatory();
        ConfirmButton.IsEnabled = Db.CanEdit;
    }

    private void LoadConfirmatory()
    {
        var rows = Repo.PendingConfirmatory();
        ConfirmGrid.ItemsSource = rows;
        ConfirmHint.Text = rows.Count == 0
            ? "No reactive test waits for a confirmatory result."
            : rows.Count + " reactive test(s) have no final confirmatory result yet. " +
              "Choose a row, then record the result.";
    }

    private List<Warning> BuildWarnings()
    {
        var list = new List<Warning>();
        var threshold = Db.SettingInt("LowStockThreshold", 5);
        var window = Db.SettingInt("ExpiryWarningDays", 30);
        var today = DateTime.Today;
        var danger = new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E));
        var warn = new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x00));
        var info = new SolidColorBrush(Color.FromRgb(0x0F, 0x5C, 0x4A));

        // Backup reminder: a missing or old backup is the most likely way to lose work.
        var reminderDays = Math.Max(1, Db.SettingInt("BackupReminderDays", 7));
        var since = BackupService.DaysSinceBackup();
        if (since < 0)
        {
            list.Add(new Warning
            {
                Text = "NO BACKUP YET: open Settings and backup, then make the first backup.",
                Color = danger
            });
        }
        else if (since >= reminderDays)
        {
            list.Add(new Warning
            {
                Text = "BACKUP IS OLD: the last backup was " + since + " day(s) ago. Make a new one.",
                Color = warn
            });
        }

        foreach (var lot in Repo.Lots())
        {
            var exp = Fmt.Parse(lot.ExpirationDate);
            if (exp == null) continue;
            var days = (exp.Value.Date - today).Days;

            if (days < 0 && lot.QuantityLeft > 0)
            {
                list.Add(new Warning
                {
                    Text = "EXPIRED: " + lot.TestType + " lot " + lot.LotNumber + " expired " +
                           lot.ExpirationDate + ". " + lot.QuantityLeft + " kit(s) must be removed.",
                    Color = danger
                });
            }
            else if (days >= 0 && days <= window && lot.QuantityLeft > 0)
            {
                list.Add(new Warning
                {
                    Text = lot.TestType + " lot " + lot.LotNumber + " expires in " + days + " day(s) on " +
                           lot.ExpirationDate + ".",
                    Color = warn
                });
            }
        }

        foreach (var lot in Repo.Lots().Where(l =>
                     l.QuantityLeft > 0 && l.QuantityLeft <= threshold &&
                     (Fmt.Parse(l.ExpirationDate)?.Date ?? today) >= today))
        {
            list.Add(new Warning
            {
                Text = "LOW STOCK: " + lot.TestType + " lot " + lot.LotNumber + " has " + lot.QuantityLeft +
                       " kit(s) left (threshold " + threshold + ").",
                Color = warn
            });
        }

        if (list.Count == 0)
        {
            list.Add(new Warning
            {
                Text = "No warnings. All lots are in date, the backup is recent and stock is above the low level.",
                Color = info
            });
        }

        return list;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmGrid.SelectedItem is not PendingConfirmRow row)
        {
            ConfirmMsg.Text = "Choose a test in the list first.";
            return;
        }

        var dialog = new ConfirmatoryWindow(row) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
        {
            ConfirmMsg.Text = "Confirmatory result saved for the test on " + row.Date + ".";
            LoadConfirmatory();
        }
    }

    private void OpenInventory_Click(object sender, RoutedEventArgs e) =>
        ((MainWindow)Window.GetWindow(this)!).Navigate("inventory");

    private void OpenTesting_Click(object sender, RoutedEventArgs e) =>
        ((MainWindow)Window.GetWindow(this)!).Navigate("testing");
}
