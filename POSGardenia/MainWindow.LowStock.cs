using POSGardenia.Controls;
using POSGardenia.Models;
using POSGardenia.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace POSGardenia
{
    // Low-stock ("left quantity") alert. Each main item can have an alert level (Inventory > Stock Items).
    // When what is left falls to that level or below: an orange bar shows at the top, the cashier sees one pop-up
    // (once per item, after the sale that caused it), the row turns amber in the tables, and Telegram is told once.
    public partial class MainWindow
    {
        private readonly HashSet<int> _lowStockShown = new();   // items already told on screen (until restocked)
        private bool _lowStockChecked;                          // the first check (program start) is silent

        private void WireLowStock()
        {
            LowStockBanner.MouseLeftButtonUp += LowStockBanner_Tapped;
        }

        // Looks at the stock now. popup = may show the pop-up for items that have just gone low.
        private void CheckLowStock(bool popup)
        {
            List<LowStockItem> low;

            try
            {
                low = _stockService.GetLowStock();
            }
            catch
            {
                return;     // a warning only: never stop billing
            }

            ShowLowStockBanner(low);

            // restocked items are forgotten, so they warn again the next time they run low
            _lowStockShown.RemoveWhere(id => !low.Any(l => l.Id == id));

            var fresh = low.Where(l => !_lowStockShown.Contains(l.Id)).ToList();
            foreach (var item in fresh)
                _lowStockShown.Add(item.Id);

            bool first = !_lowStockChecked;
            _lowStockChecked = true;

            if (popup && !first && fresh.Count > 0)
            {
                string text = string.Join("\n", fresh.Select(f => $"{f.Name}: {f.Left} left (alert at {f.Level})"));

                // after the payment pop-up, not on top of it
                Dispatcher.BeginInvoke(new Action(() => AppMessage.Show("Low stock\n\n" + text)), DispatcherPriority.Background);
            }

            _ = SendLowStockToTelegram(low);
        }

        private void ShowLowStockBanner(List<LowStockItem> low)
        {
            if (low.Count == 0)
            {
                LowStockBanner.Visibility = Visibility.Collapsed;
                LowStockTextBlock.Text = "";
                return;
            }

            LowStockTextBlock.Text = "⚠ Low stock: " + string.Join(", ", low.Select(l => $"{l.Name} ({l.Left} left)")) +
                                     "   (tap to open Stock Items)";
            LowStockBanner.Visibility = Visibility.Visible;
        }

        // Telegram: one message for the items that have just gone low. Never blocks anything; a failed send is
        // tried again on the next minute tick (the item is only marked as told after it went through).
        private async Task SendLowStockToTelegram(List<LowStockItem> low)
        {
            if (_telegramBusy || !_appSettings.TelegramEnabled || _appSettings.TelegramChatId == 0)
                return;

            _telegramBusy = true;
            try
            {
                string token = TelegramClient.UnprotectToken(_appSettings.TelegramToken);
                if (token == "")
                    return;

                if (await _telegramReportService.SendLowStockAsync(_appSettings, token, low))
                    TelegramStatusTextBlock.Text = $"Low stock message sent: {DateTime.Now:yyyy-MM-dd HH:mm}";
            }
            catch (Exception ex)
            {
                TelegramStatusTextBlock.Text = $"Low stock message not sent ({DateTime.Now:HH:mm}): {ex.Message} It will be tried again.";
            }
            finally
            {
                _telegramBusy = false;
            }
        }

        private void LowStockBanner_Tapped(object sender, MouseButtonEventArgs e)
        {
            if (InventoryTabItem.Visibility != Visibility.Visible || StockItemsSubTab.Visibility != Visibility.Visible)
            {
                AppMessage.Show("You do not have access to Stock Items.");
                return;
            }

            MainTabControl.SelectedItem = InventoryTabItem;
            InventorySubTabControl.SelectedItem = StockItemsSubTab;
        }

        // ---- the "Low stock alert" card (Inventory > Stock Items) ----

        // Typed in bottles / packs when the item has a size (ml and unit items), otherwise in its own unit.
        private static bool LowStockInPacks(StockItem item) =>
            item.PackSize is > 0 && !PackFormatter.IsCountedInBottles(item.TrackingUnit);

        private static string LowStockEntryUnit(StockItem item) =>
            LowStockInPacks(item)
                ? (string.IsNullOrWhiteSpace(item.PackName) ? PackFormatter.PackNameFor(item.TrackingUnit) : item.PackName.Trim()) + "s"
                : PackFormatter.Plural(item.TrackingUnit, 2);

        // Fills the card for the item chosen in "Add stock".
        private void ShowLowStockCard(StockItem? item)
        {
            LowStockResultTextBlock.Text = "";

            if (item == null)
            {
                LowStockItemTextBlock.Text = "Item: -";
                LowStockLevelTextBox.Clear();
                return;
            }

            LowStockItemTextBlock.Text = $"Item: {item.Name}  -  alert when left is at or below ({LowStockEntryUnit(item)})";

            if (item.LowStockLevel.HasValue)
            {
                decimal shown = LowStockInPacks(item) ? item.LowStockLevel.Value / item.PackSize!.Value : item.LowStockLevel.Value;
                LowStockLevelTextBox.Text = shown.ToString("0.##", CultureInfo.CurrentCulture);
            }
            else
            {
                LowStockLevelTextBox.Clear();
            }
        }

        private void SaveLowStockLevel_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAccess(AppPermissions.StockAlert, "set the low stock alert"))
                return;

            try
            {
                if (StockAddItemComboBox.SelectedItem is not StockItem item)
                {
                    AppMessage.Show("Select an item.");
                    return;
                }

                if (!decimal.TryParse(LowStockLevelTextBox.Text?.Trim(), out decimal typed) || typed <= 0)
                {
                    AppMessage.Show("Enter an amount greater than zero (or press Remove Alert).");
                    return;
                }

                decimal level = LowStockInPacks(item) ? typed * item.PackSize!.Value : typed;
                _stockService.SetLowStockLevel(item.Id, level);

                RefreshStockItems();
                RefreshDailyStock();
                CheckLowStock(false);

                LowStockResultTextBlock.Text =
                    $"{item.Name}: alert at {LowStockText.Level(level, item.TrackingUnit, item.PackName, item.PackSize)}.";
            }
            catch (Exception ex)
            {
                AppMessage.Show(ex.Message);
            }
        }

        private void RemoveLowStockLevel_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAccess(AppPermissions.StockAlert, "remove the low stock alert"))
                return;

            try
            {
                if (StockAddItemComboBox.SelectedItem is not StockItem item)
                {
                    AppMessage.Show("Select an item.");
                    return;
                }

                _stockService.SetLowStockLevel(item.Id, null);

                RefreshStockItems();
                RefreshDailyStock();
                CheckLowStock(false);

                LowStockResultTextBlock.Text = $"{item.Name}: alert removed.";
            }
            catch (Exception ex)
            {
                AppMessage.Show(ex.Message);
            }
        }
    }
}
