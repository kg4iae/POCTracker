using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using POCTracker.Data;

namespace POCTracker.Views;

public partial class PatientsView : UserControl
{
    private long? _editId;
    private long _historyLoggedFor = -1;

    public PatientsView()
    {
        InitializeComponent();
        SexBox.ItemsSource = Options.Sexes;
        Refresh();
        Db.Log("Viewed patient list");

        // A viewer can read every record but cannot change one.
        SavePatientButton.IsEnabled = Db.CanEdit;
        NewPatientButton.IsEnabled = Db.CanEdit;
    }

    /// <summary>Fills the search box from the sidebar find field.</summary>
    public void SetSearch(string text)
    {
        SearchBox.Text = text;
        Refresh();
    }

    private void Refresh()
    {
        var list = Repo.Patients(SearchBox.Text);
        Grid.ItemsSource = list;
        CountText.Text = list.Count + " patient(s)";
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Refresh();

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Grid.SelectedItem is not Patient patient) return;
        _editId = patient.Id;

        CodeBox.Text = patient.Code;
        FirstBox.Text = patient.FirstName;
        LastBox.Text = patient.LastName;
        DobPicker.SelectedDate = Fmt.Parse(patient.Dob);
        SexBox.Text = patient.Sex;
        PhoneBox.Text = patient.Phone;
        AddressBox.Text = patient.Address;
        RaceBox.Text = patient.Race;
        EthnicityBox.Text = patient.Ethnicity;
        NotesBox.Text = patient.Notes;

        var history = Repo.TestsForPatient(patient.Id)
            .Select(t => t.Date + "   " + t.Type + "   " + t.Result +
                         (string.IsNullOrWhiteSpace(t.Confirmatory) ? "" : "   conf: " + t.Confirmatory))
            .ToList();
        history.AddRange(Repo.FormsForPatient(patient.Id)
            .Select(f => f.Uploaded[..10] + "   FORM   " + f.Title + "   " + f.FormType));
        HistoryList.ItemsSource = history;

        if (_historyLoggedFor != patient.Id)
        {
            _historyLoggedFor = patient.Id;
            Db.Log("Viewed patient history", "patients", patient.Id.ToString(), "code " + patient.Code);
        }
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        _editId = null;
        _historyLoggedFor = -1;
        CodeBox.Text = NextCode();
        FirstBox.Text = "";
        LastBox.Text = "";
        DobPicker.SelectedDate = null;
        SexBox.SelectedIndex = -1;
        PhoneBox.Text = "";
        AddressBox.Text = "";
        RaceBox.Text = "";
        EthnicityBox.Text = "";
        NotesBox.Text = "";
        HistoryList.ItemsSource = null;
        Msg.Text = "";
        CodeBox.Focus();
    }

    private static string NextCode()
    {
        var count = Db.ScalarLong("SELECT COUNT(*) FROM patients;");
        return "P-" + (count + 1).ToString("D4");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var code = CodeBox.Text.Trim();
        if (code.Length == 0)
        {
            SetMsg("Enter a patient code.", true);
            return;
        }

        var duplicate = Db.ScalarLong(
            "SELECT COUNT(*) FROM patients WHERE patient_code=@c AND id<>@id;",
            ("c", code), ("id", _editId ?? -1));
        if (duplicate > 0)
        {
            SetMsg("This patient code is already used.", true);
            return;
        }

        var dob = DobPicker.SelectedDate is DateTime d ? Fmt.D(d) : "";

        try
        {
            _editId = Repo.SavePatient(_editId, code, FirstBox.Text.Trim(), LastBox.Text.Trim(), dob,
                SexBox.Text, PhoneBox.Text.Trim(), AddressBox.Text.Trim(), RaceBox.Text.Trim(),
                EthnicityBox.Text.Trim(), NotesBox.Text.Trim());

            Refresh();
            SetMsg("Patient saved.", false);
        }
        catch (Exception ex)
        {
            SetMsg(ex.Message, true);
        }
    }

    private void SetMsg(string text, bool error)
    {
        Msg.Text = text;
        Msg.Foreground = error ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E)) : (Brush)FindResource("Brand");
    }
}
