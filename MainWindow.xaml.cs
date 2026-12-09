using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using POCTracker.Data;
using POCTracker.Services;
using POCTracker.Views;

namespace POCTracker;

public partial class MainWindow : Window
{
    // A short tick keeps the lock close to the limit that the user set.
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _lastInput = DateTime.Now;
    private bool _locking;

    public MainWindow()
    {
        InitializeComponent();

        // Keep the window size the user chose.
        var width = Db.SettingInt("WindowWidth", 1340);
        var height = Db.SettingInt("WindowHeight", 860);
        if (width >= MinWidth) Width = width;
        if (height >= MinHeight) Height = height;

        UserText.Text = Db.CurrentUser + "  (" + Db.CurrentRole + ")";
        UpdateOrg();

        PreviewMouseMove += (_, _) => _lastInput = DateTime.Now;
        PreviewMouseDown += (_, _) => _lastInput = DateTime.Now;
        PreviewKeyDown += (_, _) => _lastInput = DateTime.Now;

        _idleTimer.Tick += (_, _) => CheckIdle();
        _idleTimer.Start();
        Closing += (_, _) => _idleTimer.Stop();

        Navigate("dash");
    }

    private void UpdateOrg()
    {
        var org = Db.Setting("OrgName", "");
        OrgText.Text = string.IsNullOrWhiteSpace(org) ? "No organization name set" : org;
    }

    /// <summary>Locks the screen after the set number of idle minutes. 0 turns it off.</summary>
    private void CheckIdle()
    {
        if (_locking || !Db.IsOpen) return;

        // A dialog on top of the window means the user is busy. Do not lock under it.
        if (OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;

        var minutes = Db.SettingDouble("AutoLockMinutes", 10);
        if (!IdleLock.Due(DateTime.Now - _lastInput, minutes)) return;
        LockScreen("Locked after idle");
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string tag) Navigate(tag);
    }

    public void Navigate(string tag)
    {
        UpdateOrg();

        Host.Content = tag switch
        {
            "patients" => new PatientsView(),
            "testing" => new TestingView(),
            "inventory" => new InventoryView(),
            "forms" => new FormsView(),
            "mileage" => new MileageView(),
            "reports" => new ReportsView(),
            "settings" => new SettingsView(),
            _ => new DashboardView()
        };
    }

    private void Find_Click(object sender, RoutedEventArgs e) => FindPatient();

    private void Find_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FindPatient();
    }

    private void FindPatient()
    {
        var text = FindBox.Text.Trim();
        Navigate("patients");
        if (Host.Content is PatientsView view) view.SetSearch(text);
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) => LockScreen("Signed out");

    private void Lock_Click(object sender, RoutedEventArgs e) => LockScreen("Locked by the user");

    private void LockScreen(string action)
    {
        if (_locking) return;
        _locking = true;
        _idleTimer.Stop();

        try
        {
            var width = (int)ActualWidth;
            var height = (int)ActualHeight;
            if (width > 0 && height > 0)
            {
                Db.SetSetting("WindowWidth", width.ToString());
                Db.SetSetting("WindowHeight", height.ToString());
            }
            Db.Log(action, "user", Db.CurrentUser);
        }
        catch
        {
            // The screen must lock even when the settings write fails.
        }

        Db.Close();

        var login = new LoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }
}
