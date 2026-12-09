using System.Windows;
using System.Windows.Input;
using POCTracker.Data;
using POCTracker.Security;

namespace POCTracker;

public partial class LoginWindow : Window
{
    private readonly bool _create;

    public LoginWindow()
    {
        InitializeComponent();

        _create = !KeyStore.Exists;
        if (_create)
        {
            Heading.Text = "Create your account";
            Sub.Text = "Choose the password that locks the database. Use at least 8 characters.";
            ConfirmPanel.Visibility = Visibility.Visible;
            ActionButton.Content = "Create account";
        }
        else
        {
            Heading.Text = "Sign in";
            Sub.Text = "Enter your password to open the database.";
            ActionButton.Content = "Sign in";
            ForgotButton.Visibility = Visibility.Visible;
        }

        ForgotButton.Visibility = _create ? Visibility.Collapsed : Visibility.Visible;

        Loaded += (_, _) =>
        {
            if (_create) PasswordBox.Focus();
            else UsernameBox.Focus();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Action_Click(this, new RoutedEventArgs());
        };
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var username = UsernameBox.Text.Trim();
        var password = PasswordBox.Password;

        if (username.Length == 0)
        {
            ErrorText.Text = "Enter a user name.";
            return;
        }

        try
        {
            AppPaths.Ensure();

            if (_create)
            {
                if (password.Length < 8)
                {
                    ErrorText.Text = "Use at least 8 characters for the password.";
                    return;
                }
                if (password != ConfirmBox.Password)
                {
                    ErrorText.Text = "The two passwords are not the same.";
                    return;
                }

                var entry = KeyStore.CreateFirstUser(username, password, out var key, out var recoveryCode);
                Db.Open(key);
                Repo.EnsureUser(username, "Admin", entry.PwdHash);
                Db.CurrentUser = username;
                Db.CurrentRole = "Admin";
                Db.Log("Account created", "user", username);
                Db.Log("Signed in", "user", username);

                // The recovery code is shown once, before the app opens, so it cannot be missed.
                var recovery = new RecoveryWindow(recoveryCode, username) { Owner = this };
                recovery.ShowDialog();

                OpenMain();
                return;
            }

            var dbKey = KeyStore.Unlock(username, password);
            if (dbKey == null)
            {
                // The database is still locked, so the line goes to the waiting file.
                // It has the user name and the action only, never the password and no patient data.
                Db.LogPending("Sign in failed", username, "wrong user name or password");
                ErrorText.Text = "Wrong user name or password.";
                return;
            }

            Db.Open(dbKey);
            var role = Repo.UserRole(username);
            Db.CurrentUser = username;
            Db.CurrentRole = string.IsNullOrWhiteSpace(role) ? KeyStore.RoleOf(username) : role;
            Repo.EnsureUser(username, Db.CurrentRole, "");
            Db.Log("Signed in", "user", username);
            OpenMain();
        }
        catch (Exception ex)
        {
            Db.Close();
            ErrorText.Text = ex.Message;
        }
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var reset = new RecoveryResetWindow(UsernameBox.Text.Trim()) { Owner = this };
        reset.ShowDialog();
    }

    private void OpenMain()
    {
        var main = new MainWindow();
        Application.Current.MainWindow = main;
        main.Show();
        Close();
    }
}
