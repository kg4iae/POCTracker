using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using POCTracker.Data;

namespace POCTracker.Views;

public partial class FormsView : UserControl
{
    private string _blankPath = "";
    private string _donePath = "";

    public FormsView()
    {
        InitializeComponent();

        PatientBox.ItemsSource = Repo.Patients();
        BlankStateBox.Text = Db.Setting("StateName", "");

        Refresh();

        var canEdit = Db.CanEdit;
        UploadBlankButton.IsEnabled = canEdit;
        UploadDoneButton.IsEnabled = canEdit;
        FillFormButton.IsEnabled = canEdit;
        DeleteFormButton.IsEnabled = canEdit;

        Db.Log("Viewed state forms");
    }

    private void Refresh()
    {
        FormsGrid.ItemsSource = Repo.Forms();
    }

    private void PickBlank_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = PickFile();
            if (path.Length == 0) return;
            _blankPath = path;
            BlankFileText.Text = System.IO.Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            Db.Log("File picker failed", "forms", "", ex.Message);
            SetMsg(BlankMsg, "The file window did not open: " + ex.Message, true);
        }
    }

    private void PickDone_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = PickFile();
            if (path.Length == 0) return;
            _donePath = path;
            DoneFileText.Text = System.IO.Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            Db.Log("File picker failed", "forms", "", ex.Message);
            SetMsg(DoneMsg, "The file window did not open: " + ex.Message, true);
        }
    }

    private string PickFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a form file",
            Filter = "Forms (*.pdf;*.png;*.jpg;*.jpeg)|*.pdf;*.png;*.jpg;*.jpeg|All files (*.*)|*.*"
        };

        // Give the window an explicit owner and make it the active window first.
        var owner = Window.GetWindow(this);
        if (owner == null) return dialog.ShowDialog() == true ? dialog.FileName : "";

        try
        {
            owner.Activate();
        }
        catch
        {
            // activation is best effort
        }

        return dialog.ShowDialog(owner) == true ? dialog.FileName : "";
    }

    private void UploadBlank_Click(object sender, RoutedEventArgs e)
    {
        var title = BlankTitleBox.Text.Trim();
        if (title.Length == 0)
        {
            SetMsg(BlankMsg, "Enter a form title.", true);
            return;
        }
        if (_blankPath.Length == 0)
        {
            SetMsg(BlankMsg, "Choose a file first.", true);
            return;
        }

        try
        {
            Repo.SaveForm(title, "Blank Template", BlankStateBox.Text.Trim(), null, null, _blankPath);
            SetMsg(BlankMsg, "Template stored. Use it as your reference copy.", false);
            _blankPath = "";
            BlankFileText.Text = "No file chosen";
            BlankTitleBox.Text = "";
            Refresh();
        }
        catch (Exception ex)
        {
            SetMsg(BlankMsg, ex.Message, true);
        }
    }

    private void UploadDone_Click(object sender, RoutedEventArgs e)
    {
        var title = DoneTitleBox.Text.Trim();
        if (title.Length == 0)
        {
            SetMsg(DoneMsg, "Enter a form title.", true);
            return;
        }
        if (_donePath.Length == 0)
        {
            SetMsg(DoneMsg, "Choose a file first.", true);
            return;
        }

        long? patientId = PatientBox.SelectedItem is Patient p ? p.Id : null;
        long? testId = TestBox.SelectedItem is TestRef t ? t.Id : null;
        if (testId != null && patientId == null) patientId = Db.ScalarLong(
            "SELECT patient_id FROM tests WHERE id=@id;", ("id", testId.Value));

        try
        {
            Repo.SaveForm(title, "Completed", Db.Setting("StateName", ""), patientId, testId, _donePath);
            SetMsg(DoneMsg, "Completed form stored and linked to the patient and test.", false);
            _donePath = "";
            DoneFileText.Text = "No file chosen";
            DoneTitleBox.Text = "";
            Refresh();
        }
        catch (Exception ex)
        {
            SetMsg(DoneMsg, ex.Message, true);
        }
    }

    private void FillForm_Click(object sender, RoutedEventArgs e)
    {
        if (TestBox.SelectedItem is not TestRef test)
        {
            SetMsg(FillMsg, "Choose the patient and then the test above.", true);
            return;
        }

        var detail = Repo.TestDetailById(test.Id);
        if (detail == null)
        {
            SetMsg(FillMsg, "The test was not found.", true);
            return;
        }

        try
        {
            AppPaths.Ensure();
            var fileName = "state-form-test-" + detail.Id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".pdf";
            var path = System.IO.Path.Combine(AppPaths.FormsDir, fileName);
            Services.ReportService.FilledStateForm(detail, path);

            var title = "State form - " + detail.Code + " - " + detail.Date + " " + detail.Type;
            Repo.SaveGeneratedForm(title, detail.PatientId, detail.Id, fileName, path);

            SetMsg(FillMsg, "Filled form made: " + fileName + ". It is in the list below. Check every value.", false);
            Refresh();
        }
        catch (Exception ex)
        {
            SetMsg(FillMsg, "The form was not made: " + ex.Message, true);
        }
    }

    private void Patient_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        TestBox.ItemsSource = PatientBox.SelectedItem is Patient p
            ? Repo.TestRefsForPatient(p.Id)
            : null;
        TestBox.SelectedIndex = -1;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (FormsGrid.SelectedItem is not FormRow row)
        {
            SetMsg(ListMsg, "Choose a form in the list first.", true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(row.Path) { UseShellExecute = true });
            Db.Log("Form opened", "forms", row.Id.ToString());
            SetMsg(ListMsg, "", false);
        }
        catch (Exception ex)
        {
            SetMsg(ListMsg, ex.Message, true);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (FormsGrid.SelectedItem is not FormRow row)
        {
            SetMsg(ListMsg, "Choose a form in the list first.", true);
            return;
        }

        var answer = MessageBox.Show("Remove the record for \"" + row.Title + "\"? The stored file is deleted too.",
            "POC Tracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        Repo.DeleteForm(row.Id);
        SetMsg(ListMsg, "Form removed.", false);
        Refresh();
    }

    private void SetMsg(TextBlock target, string text, bool error)
    {
        target.Text = text;
        target.Foreground = error
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Brand");
    }
}
