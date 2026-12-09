using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using POCTracker.Data;

namespace POCTracker.Views;

public partial class MileageView : UserControl
{
    private static readonly string[] MonthNames =
        CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray();

    public MileageView()
    {
        InitializeComponent();

        MonthBox.ItemsSource = MonthNames;
        MonthBox.SelectedIndex = DateTime.Today.Month - 1;

        var years = Enumerable.Range(DateTime.Today.Year - 5, 7).Reverse().ToList();
        YearBox.ItemsSource = years;
        YearBox.SelectedItem = DateTime.Today.Year;

        TripDatePicker.SelectedDate = DateTime.Today;
        Refresh();

        SaveTripButton.IsEnabled = Db.CanEdit;

        Db.Log("Viewed mileage");
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void Refresh()
    {
        var year = YearBox.SelectedItem is int y ? y : DateTime.Today.Year;
        var month = MonthBox.SelectedIndex + 1;
        if (month < 1) month = DateTime.Today.Month;

        var trips = Repo.MileageForMonth(year, month);
        Grid.ItemsSource = trips;
        TotalText.Text = trips.Count + " trip(s)   |   " + Fmt.Number(trips.Sum(t => t.Miles)) + " miles";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (TripDatePicker.SelectedDate is not DateTime date)
        {
            SetMsg("Choose the trip date.", true);
            return;
        }

        var startOk = double.TryParse(StartBox.Text.Trim(), out var start);
        var endOk = double.TryParse(EndBox.Text.Trim(), out var end);
        double miles;

        if (startOk && endOk && start > 0 && end >= start)
        {
            miles = end - start;
        }
        else if (double.TryParse(MilesBox.Text.Trim(), out var manual) && manual > 0)
        {
            miles = manual;
            start = 0;
            end = 0;
        }
        else
        {
            SetMsg("Enter both odometer values, or enter the miles.", true);
            return;
        }

        Repo.SaveMileage(Fmt.D(date), StaffBox.Text.Trim(), PurposeBox.Text.Trim(), SiteBox.Text.Trim(),
            start, end, miles, NotesBox.Text.Trim());

        SetMsg("Trip saved. " + Fmt.Number(miles) + " miles.", false);

        StartBox.Text = "";
        EndBox.Text = "";
        MilesBox.Text = "";
        PurposeBox.Text = "";
        NotesBox.Text = "";

        Refresh();
    }

    private void SetMsg(string text, bool error)
    {
        Msg.Text = text;
        Msg.Foreground = error
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Brand");
    }
}
