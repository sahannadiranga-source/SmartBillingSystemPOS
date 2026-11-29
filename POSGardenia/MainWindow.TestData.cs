using POSGardenia.Controls;
using POSGardenia.Models;
using POSGardenia.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace POSGardenia
{
    // Settings > Test Data: deletes what was ticked (sales, expenses, stock history, products, stock items, categories).
    public partial class MainWindow
    {
        // History > Delete Bill: removes the selected bill(s) for good (test bills), from every screen and report.
        private void DeleteBills_Click(object sender, RoutedEventArgs e)
        {
            if (_currentUser?.IsAdmin != true)
            {
                AppMessage.Show("Only an administrator can delete bills.");
                return;
            }

            var selected = BillHistoryDataGrid.SelectedItems.OfType<BillHistoryDisplay>().ToList();
            if (selected.Count == 0)
            {
                AppMessage.Show("Select a bill first.");
                return;
            }

            string list = string.Join("\n", selected.Take(8).Select(b => $"• {b.VisibleBillNumber}   {b.BillTypeText}   {b.TotalAmount:F2}"));
            if (selected.Count > 8)
                list += $"\n• and {selected.Count - 8} more";

            if (!AppMessage.Confirm(
                    "Delete permanently",
                    $"{list}\n\nThe bill, its payments and its stock use are removed from all reports. This cannot be undone.",
                    "Delete", "Cancel", DialogKind.Warning, danger: true))
                return;

            try
            {
                // nothing is deleted unless the backup worked
                _backupService.BackupNow(_appSettings?.BackupFolderPath);

                var ids = selected.Select(b => b.Id).ToHashSet();
                TestDataService.DeleteBills(ids);

                // the screens must not keep showing what is gone
                if (_currentTargetBillId.HasValue && ids.Contains(_currentTargetBillId.Value))
                {
                    _cart.Clear();
                    PosRemarkTextBox.Clear();
                    ResetPosBillSelection();
                    RefreshCartView();
                }

                if (_selectedTablesBill != null && ids.Contains(_selectedTablesBill.Id))
                {
                    _selectedTablesBill = null;
                    SelectedBillItemsDataGrid.ItemsSource = null;
                    SelectedTableBillTitleTextBlock.Text = "Select an open bill";
                    SelectedTableBillInfoTextBlock.Text = "";
                    SelectedBillTotalTextBlock.Text = "Bill Total: 0.00";
                    SelectedBillPaidDueTextBlock.Visibility = Visibility.Collapsed;
                }

                if (BillHistoryDataGrid.ItemsSource is IEnumerable<BillHistoryDisplay> shown)
                    BillHistoryDataGrid.ItemsSource = shown.Where(b => !ids.Contains(b.Id)).ToList();

                _selectedHistoryBill = null;
                BillHistoryItemsDataGrid.ItemsSource = null;
                BillHistorySelectedTitleTextBlock.Text = "Select a bill";

                RefreshAllOpenBillViews();
                RefreshInventory();

                AppMessage.Show(selected.Count == 1 ? "Bill deleted." : $"{selected.Count} bills deleted.");
            }
            catch (Exception ex)
            {
                AppMessage.Show("Could not delete the bill.\n" + ex.Message);
            }
        }

        private void ClearTestData_Click(object sender, RoutedEventArgs e)
        {
            // an administrator only (the card is hidden from everyone else too)
            if (_currentUser?.IsAdmin != true)
            {
                AppMessage.Show("Only an administrator can clear the data.");
                return;
            }

            var dialog = new ClearDataDialog { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            var options = dialog.Chosen;

            if (!AppMessage.Confirm(
                    "Last check",
                    "This will delete:\n\n• " + string.Join("\n• ", options.Describe()) +
                    "\n\nThis cannot be undone (except from the backup).",
                    "Clear Selected", "Cancel", DialogKind.Warning, danger: true))
                return;

            try
            {
                // nothing is deleted unless the backup worked
                var backup = _backupService.BackupNow(_appSettings?.BackupFolderPath);

                TestDataService.Clear(options);

                // the screens must not keep showing what is gone
                _cart.Clear();
                PosRemarkTextBox.Clear();
                ResetPosBillSelection();
                _selectedTablesBill = null;
                _selectedHistoryBill = null;

                BillHistoryDataGrid.ItemsSource = null;
                BillHistoryItemsDataGrid.ItemsSource = null;
                BillHistorySelectedTitleTextBlock.Text = "Select a bill";

                SelectedBillItemsDataGrid.ItemsSource = null;
                SelectedTableBillTitleTextBlock.Text = "Select an open bill";
                SelectedTableBillInfoTextBlock.Text = "";
                SelectedBillTotalTextBlock.Text = "Bill Total: 0.00";
                SelectedBillPaidDueTextBlock.Visibility = Visibility.Collapsed;

                ClearCategoryForm();
                ClearProductForm();

                LoadCategories();
                LoadCategoriesGrid();
                LoadProducts();
                LoadMainItemOptions();
                LoadPosCategories();
                LoadPosProducts();

                RefreshCartView();
                RefreshAllOpenBillViews();
                RefreshInventory();
                LoadReports();

                AppMessage.Show("Done. The selected data was cleared.\n\nBackup before clearing:\n" + backup.Path);
            }
            catch (Exception ex)
            {
                AppMessage.Show("Could not clear the data.\n" + ex.Message);
            }
        }
    }
}
