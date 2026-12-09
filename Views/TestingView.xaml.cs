using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using POCTracker.Data;

namespace POCTracker.Views;

public partial class TestingView : UserControl
{
    private List<KitLot> _lots = new();

    public TestingView()
    {
        InitializeComponent();

        TypeBox.ItemsSource = Options.TestTypes;
        ResultBox.ItemsSource = Options.Results;
        ConfirmBox.ItemsSource = Options.Confirmatory;

        PatientBox.ItemsSource = Repo.Patients();
        DatePicker.SelectedDate = DateTime.Today;

        TypeBox.SelectedIndex = 0;
        ResultBox.SelectedIndex = 0;
        ReloadLots();
        ReloadRecent();

        SaveTestButton.IsEnabled = Db.CanEdit;

        Db.Log("Viewed testing screen");
    }

    private void ReloadLots()
    {
        var type = TypeBox.SelectedItem as string ?? "HIV";
        _lots = Repo.AvailableLots(type);
        LotBox.ItemsSource = _lots;
        LotBox.SelectedIndex = _lots.Count > 0 ? 0 : -1;
        LotHint.Text = _lots.Count == 0
            ? "No " + type + " lot is in stock and in date. Receive a lot on the inventory screen."
            : _lots.Count + " lot(s) in stock and in date.";
        LotHint.Foreground = _lots.Count == 0
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Sub");
    }

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ReloadLots();
    }

    private void ReloadRecent()
    {
        RecentGrid.ItemsSource = Repo.RecentTests(80);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PatientBox.SelectedItem is not Patient patient)
        {
            SetMsg("Choose a patient first. Add the patient on the Patients screen.", true);
            return;
        }
        if (LotBox.SelectedItem is not KitLot lot)
        {
            SetMsg("Choose a kit lot. Receive a lot first when stock is empty.", true);
            return;
        }
        var result = ResultBox.SelectedItem as string ?? "";
        if (result.Length == 0)
        {
            SetMsg("Choose a result.", true);
            return;
        }

        var date = DatePicker.SelectedDate is DateTime d ? Fmt.D(d) : Fmt.Today;
        var confirmDate = ConfirmDatePicker.SelectedDate is DateTime cd ? Fmt.D(cd) : "";
        var type = TypeBox.SelectedItem as string ?? "HIV";

        try
        {
            Repo.SaveTest(patient.Id, type, lot.Id, date, SiteBox.Text.Trim(), TesterBox.Text.Trim(),
                result, ConfirmBox.Text, confirmDate, LinkageBox.Text.Trim(), "");

            SetMsg("Test saved. One kit was removed from lot " + lot.LotNumber + ".", false);

            LinkageBox.Text = "";
            ConfirmBox.SelectedIndex = 0;
            ConfirmDatePicker.SelectedDate = null;

            ReloadLots();
            ReloadRecent();
        }
        catch (Exception ex)
        {
            SetMsg(ex.Message, true);
        }
    }

    private void SetMsg(string text, bool error)
    {
        Msg.Text = text;
        Msg.Foreground = error
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Brand");
    }
}
