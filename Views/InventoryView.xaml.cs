using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using POCTracker.Data;

namespace POCTracker.Views;

public partial class InventoryView : UserControl
{
    private long _selectedLotId;

    public InventoryView()
    {
        InitializeComponent();

        NewTypeBox.ItemsSource = Options.TestTypes;
        NewTypeBox.SelectedIndex = 0;
        ReasonBox.ItemsSource = Options.AdjustReasons;
        ReasonBox.SelectedIndex = 0;
        NewReceivedPicker.SelectedDate = DateTime.Today;
        NewExpiryPicker.SelectedDate = DateTime.Today.AddMonths(12);

        Refresh();

        ReceiveLotButton.IsEnabled = Db.CanEdit;
        ApplyAdjustButton.IsEnabled = Db.CanEdit;

        Db.Log("Viewed inventory");
    }

    private void Refresh()
    {
        LotsGrid.ItemsSource = Repo.Lots();
    }

    private void Receive_Click(object sender, RoutedEventArgs e)
    {
        var type = NewTypeBox.SelectedItem as string ?? "HIV";
        var lotNumber = NewLotBox.Text.Trim();

        if (lotNumber.Length == 0)
        {
            SetMsg(Msg, "Enter the lot number.", true);
            return;
        }
        if (NewExpiryPicker.SelectedDate is not DateTime expiry)
        {
            SetMsg(Msg, "Choose the expiration date.", true);
            return;
        }
        if (!int.TryParse(NewQtyBox.Text.Trim(), out var qty) || qty <= 0)
        {
            SetMsg(Msg, "Enter a quantity of 1 or more.", true);
            return;
        }

        var received = NewReceivedPicker.SelectedDate is DateTime r ? Fmt.D(r) : Fmt.Today;
        Repo.ReceiveLot(type, lotNumber, NewMakerBox.Text.Trim(), received, Fmt.D(expiry), qty,
            NewNotesBox.Text.Trim());

        SetMsg(Msg, "Lot " + lotNumber + " received with " + qty + " kit(s).", false);
        NewLotBox.Text = "";
        NewMakerBox.Text = "";
        NewNotesBox.Text = "";
        Refresh();
    }

    private void Lots_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LotsGrid.SelectedItem is not KitLot lot) return;
        _selectedLotId = lot.Id;
        SelectedText.Text = lot.TestType + " lot " + lot.LotNumber + " - " + lot.QuantityLeft +
                            " of " + lot.QuantityReceived + " left - " + lot.Status;
        MovementList.ItemsSource = Repo.Movements(lot.Id).Select(m => m.Text).ToList();
        AdjustMsg.Text = "";
    }

    private void Adjust_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedLotId == 0)
        {
            SetMsg(AdjustMsg, "Choose a lot first.", true);
            return;
        }
        if (!int.TryParse(DeltaBox.Text.Trim(), out var delta) || delta == 0)
        {
            SetMsg(AdjustMsg, "Enter a whole number, for example -1 or 5.", true);
            return;
        }

        var reason = ReasonBox.SelectedItem as string ?? "Stock adjust";
        Repo.AdjustStock(_selectedLotId, delta, reason);

        SetMsg(AdjustMsg, "Stock changed by " + delta + " (" + reason + ").", false);
        Refresh();

        var lot = Repo.LotById(_selectedLotId);
        if (lot != null)
        {
            SelectedText.Text = lot.TestType + " lot " + lot.LotNumber + " - " + lot.QuantityLeft +
                                " of " + lot.QuantityReceived + " left - " + lot.Status;
            MovementList.ItemsSource = Repo.Movements(lot.Id).Select(m => m.Text).ToList();
        }
    }

    private void SetMsg(TextBlock target, string text, bool error)
    {
        target.Text = text;
        target.Foreground = error
            ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E))
            : (Brush)FindResource("Brand");
    }
}
