using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using POCTracker.Data;

namespace POCTracker;

/// <summary>Shows the one-time recovery code after the account is created, and lets the user keep it.</summary>
public partial class RecoveryWindow : Window
{
    private readonly string _code;

    public RecoveryWindow(string code, string username)
    {
        InitializeComponent();
        _code = code;
        CodeText.Text = code;

        // The user name is part of the note, so a second person knows which login it belongs to.
        Msg.Text = "User name: " + username + "    Data folder: " + AppPaths.Root;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_code);
            Msg.Text = "The code is copied. Paste it into a note and print the note.";
        }
        catch (Exception ex)
        {
            Msg.Text = "Copy did not work: " + ex.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save the recovery code",
            FileName = "POCTracker-recovery-code.txt",
            Filter = "Text files (*.txt)|*.txt"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var text = "POC Tracker recovery code\r\n\r\n" + _code + "\r\n\r\n" +
                       "Data folder: " + AppPaths.Root + "\r\n" +
                       "Created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\r\n\r\n" +
                       "Keep this paper away from the laptop. This code opens the encrypted database\r\n" +
                       "if the password is forgotten. Anyone with this code can read the patient data.\r\n";
            File.WriteAllText(dialog.FileName, text);
            Msg.Text = "Saved to " + dialog.FileName;
            Db.Log("Recovery code saved to a file", "user", Db.CurrentUser);
        }
        catch (Exception ex)
        {
            Msg.Text = "The file was not saved: " + ex.Message;
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var doc = new FlowDocument
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                PagePadding = new Thickness(60)
            };
            doc.Blocks.Add(new Paragraph(new Run("POC Tracker recovery code"))
                { FontSize = 20, FontWeight = FontWeights.Bold });
            doc.Blocks.Add(new Paragraph(new Run(Environment.NewLine + _code))
                { FontFamily = new FontFamily("Consolas"), FontSize = 20, FontWeight = FontWeights.Bold });
            doc.Blocks.Add(new Paragraph(new Run("Data folder: " + AppPaths.Root)));
            doc.Blocks.Add(new Paragraph(new Run(
                "Keep this paper away from the laptop. This code opens the encrypted database if the " +
                "password is forgotten. Anyone with this code can read the patient data.")));

            var print = new System.Windows.Controls.PrintDialog();
            if (print.ShowDialog() != true) return;
            print.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, "POC Tracker recovery code");
            Msg.Text = "Sent to the printer.";
        }
        catch (Exception ex)
        {
            Msg.Text = "Print did not work: " + ex.Message + " Use Copy or Save instead.";
        }
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Db.Log("Recovery code shown", "user", Db.CurrentUser);
        DialogResult = true;
        Close();
    }
}
