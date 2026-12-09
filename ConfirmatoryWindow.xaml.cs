using System.Windows;
using System.Windows.Media;
using POCTracker.Data;

namespace POCTracker;

/// <summary>Records a confirmatory result for a reactive test that is still waiting.</summary>
public partial class ConfirmatoryWindow : Window
{
    private readonly PendingConfirmRow _test;

    public ConfirmatoryWindow(PendingConfirmRow test)
    {
        InitializeComponent();
        _test = test;

        ResultBox.ItemsSource = Options.Confirmatory.Where(c => c.Length > 0).ToArray();
        ResultBox.SelectedIndex = 0;
        DatePicker.SelectedDate = DateTime.Today;

        SummaryText.Text = test.Date + "   " + test.Type + "   reactive result   " + test.Patient +
                           (test.Site.Length == 0 ? "" : "   at " + test.Site) +
                           "\nWaiting: " + test.Waiting + ".";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var result = ResultBox.SelectedItem as string ?? "";
        if (result.Length == 0)
        {
            SetMsg("Choose a confirmatory result.", true);
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            SetMsg("Choose the date of the result.", true);
            return;
        }

        Repo.SaveConfirmatory(_test.Id, result, Fmt.D(date), NoteBox.Text.Trim());
        DialogResult = true;
        Close();
    }

    private void SetMsg(string text, bool error)
    {
        Msg.Text = text;
        Msg.Foreground = error ? (Brush)FindResource("Danger") : (Brush)FindResource("Brand");
    }
}
