using System.Windows;
using System.Windows.Media;
using POCTracker.Data;
using POCTracker.Security;

namespace POCTracker;

/// <summary>Sets a new password with the recovery code. Used when the password is forgotten.</summary>
public partial class RecoveryResetWindow : Window
{
    public RecoveryResetWindow(string username)
    {
        InitializeComponent();
        if (username.Trim().Length > 0) UserBox.Text = username.Trim();

        if (!KeyStore.HasRecovery)
        {
            SetMsg("This data folder has no recovery code. The password cannot be reset here.", true);
            ApplyButton.IsEnabled = false;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var username = UserBox.Text.Trim();
        var code = CodeBox.Text.Trim();

        if (username.Length == 0 || code.Length == 0)
        {
            SetMsg("Enter the user name and the recovery code.", true);
            return;
        }
        if (NewBox.Password.Length < 8)
        {
            SetMsg("Use at least 8 characters for the new password.", true);
            return;
        }
        if (NewBox.Password != New2Box.Password)
        {
            SetMsg("The two new passwords are not the same.", true);
            return;
        }

        if (!KeyStore.ResetPasswordWithRecovery(code, username, NewBox.Password, out var error))
        {
            SetMsg(error, true);
            Db.LogPending("Password reset failed", username, "recovery code or user name not accepted");
            return;
        }

        // The database is still locked, so the audit line waits in the pending file.
        Db.LogPending("Password reset with recovery code", username, "new password set");
        SetMsg("The new password is set. Close this window and sign in.", false);
        ApplyButton.IsEnabled = false;
    }

    private void SetMsg(string text, bool error)
    {
        Msg.Text = text;
        Msg.Foreground = error ? (Brush)FindResource("Danger") : (Brush)FindResource("Brand");
    }
}
