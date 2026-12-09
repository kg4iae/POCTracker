using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using POCTracker.Data;
using POCTracker.Services;

namespace POCTracker.Views;

public partial class ReportsView : UserControl
{
    private static readonly string[] MonthNames =
        CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray();

    private static readonly string[] ReportNames =
        { "Screening report", "Mileage report", "Kit usage report" };

    private ReportResult? _current;

    public ReportsView()
    {
        InitializeComponent();

        ReportBox.ItemsSource = ReportNames;
        ReportBox.SelectedIndex = 0;

        MonthBox.ItemsSource = MonthNames;
        MonthBox.SelectedIndex = DateTime.Today.Month - 1;

        var years = Enumerable.Range(DateTime.Today.Year - 5, 7).Reverse().ToList();
        YearBox.ItemsSource = years;
        YearBox.SelectedItem = DateTime.Today.Year;

        // A viewer can read a report on the screen but cannot write a file.
        ExportPdfButton.IsEnabled = Db.CanEdit;
        ExportCsvButton.IsEnabled = Db.CanEdit;

        ShowReport();

        Db.Log("Viewed reports");
    }

    private (int Year, int Month) Period()
    {
        var year = YearBox.SelectedItem is int y ? y : DateTime.Today.Year;
        var month = MonthBox.SelectedIndex + 1;
        if (month < 1) month = DateTime.Today.Month;
        return (year, month);
    }

    private void Generate_Click(object sender, RoutedEventArgs e) => ShowReport();

    private void WholeYear_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) ShowReport();
    }

    private void ShowReport()
    {
        var (year, month) = Period();
        var index = Math.Max(0, ReportBox.SelectedIndex);
        var wholeYear = WholeYearBox.IsChecked == true;

        _current = (index, wholeYear) switch
        {
            (1, true) => ReportService.MileageYear(year),
            (2, true) => ReportService.InventoryYear(year),
            (0, true) => ReportService.ScreeningYear(year),
            (1, false) => ReportService.Mileage(year, month),
            (2, false) => ReportService.Inventory(year, month),
            _ => ReportService.Screening(year, month)
        };

        SummaryText.Text = string.Join("      ", _current.Summary);
        TableCaption.Text = _current.Main.Caption;

        PreviewGrid.Columns.Clear();
        var headers = _current.Main.Headers;
        for (var i = 0; i < headers.Length; i++)
        {
            PreviewGrid.Columns.Add(new DataGridTextColumn
            {
                Header = headers[i],
                Binding = new Binding("[" + i + "]"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        }
        PreviewGrid.ItemsSource = _current.Main.Rows;

        SetMsg("Report ready: " + _current.Title + " for " + _current.Period + ".", false);
    }

    private void Pdf_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) ShowReport();
        if (_current == null) return;

        var dialog = new SaveFileDialog
        {
            Title = "Save the report as PDF",
            FileName = _current.FileBase + ".pdf",
            Filter = "PDF files (*.pdf)|*.pdf"
        };

        try
        {
            if (dialog.ShowDialog() != true) return;
            ReportService.ExportPdf(_current, dialog.FileName);
            Db.Log("Report exported as PDF", "reports", "", _current.FileBase);
            SetMsg("PDF saved to " + dialog.FileName, false);
        }
        catch (Exception ex)
        {
            SetMsg("Could not write the PDF: " + ex.Message, true);
        }
    }

    private void Csv_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) ShowReport();
        if (_current == null) return;

        var dialog = new SaveFileDialog
        {
            Title = "Save the report as CSV",
            FileName = _current.FileBase + ".csv",
            Filter = "CSV files (*.csv)|*.csv"
        };

        try
        {
            if (dialog.ShowDialog() != true) return;
            ReportService.ExportCsv(_current, dialog.FileName);
            Db.Log("Report exported as CSV", "reports", "", _current.FileBase);
            SetMsg("CSV saved to " + dialog.FileName, false);
        }
        catch (Exception ex)
        {
            SetMsg("Could not write the CSV: " + ex.Message, true);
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
