using System.Windows;
using POCTracker.Services;

namespace POCTracker;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        // --data <folder> keeps the database, the forms and the backups in another folder.
        var dataIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--data", StringComparison.OrdinalIgnoreCase));
        if (dataIndex >= 0 && dataIndex + 1 < e.Args.Length)
        {
            POCTracker.Data.AppPaths.OverrideRoot = e.Args[dataIndex + 1];
        }

        if (e.Args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            var code = SelfTest.Run();
            Shutdown(code);
            return;
        }

        // Make the data folder on a machine that has never run the app.
        try
        {
            POCTracker.Data.AppPaths.Ensure();
        }
        catch
        {
            // the login window shows the real error if the folder cannot be made
        }

        var login = new LoginWindow();
        MainWindow = login;
        login.Show();
    }
}
