using POSGardenia.Controls;
using POSGardenia.Models;
using POSGardenia.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace POSGardenia
{
    // Inventory tab: Daily Stock sheet with stock entries (Received / Adjust / Wastage) and the Stock Items list.
    public partial class MainWindow
    {
        private readonly StockService _stockService = new();


        // Handlers are attached here (not in XAML) so nothing fires during InitializeComponent.
        private void WireInventoryControls()
        {
            DailyStockDatePicker.SelectedDate = BusinessDay.Today;

            foreach (var grid in new[] { DailyStockDataGrid, StockItemsDataGrid })
                grid.AutoGeneratingColumn += StockGrid_AutoGeneratingColumn;

            ProductsDataGrid.AutoGeneratingColumn += ProductsGrid_AutoGeneratingColumn;
            BillHistoryDataGrid.AutoGeneratingColumn += BillHistoryGrid_AutoGeneratingColumn;
            BillHistoryItemsDataGrid.AutoGeneratingColumn += HistoryItemsGrid_AutoGeneratingColumn;
            SelectedBillItemsDataGrid.AutoGeneratingColumn += TablesItemsGrid_AutoGeneratingColumn;
            ExpensesDataGrid.AutoGeneratingColumn += ExpensesGrid_AutoGeneratingColumn;
            ExpensesDataGrid.LoadingRow += ExpensesDataGrid_LoadingRow;
            ItemSalesReportDataGrid.AutoGeneratingColumn += ItemSalesGrid_AutoGeneratingColumn;

            DailyStockDataGrid.LoadingRow += DailyStockDataGrid_LoadingRow;

            StockItemsDataGrid.BeginningEdit += (_, e) =>
            {
                // typing a count needs its own permission: without it the cell simply does not open
                if (!RequireAccess(AppPermissions.StockCount, "enter the morning manual count"))
                {
                    e.Cancel = true;
                    return;
                }

                if (e.Row.Item is StockItemDisplay row)
                    row.BeginCountEdit();
            };
            StockItemsDataGrid.CellEditEnding += StockItemsGrid_CellEditEnding;
            DailyStockDatePicker.SelectedDateChanged += (_, _) => RefreshDailyStock();
            StockAddItemComboBox.SelectionChanged += (_, _) => OnAddStockItemChanged();
            StockItemsDataGrid.SelectionChanged += (_, _) =>
            {
                if (StockItemsDataGrid.SelectedItem is StockItemDisplay row && StockAddItemComboBox.ItemsSource is IEnumerable<StockItem> items)
                    StockAddItemComboBox.SelectedItem = items.FirstOrDefault(i => i.Id == row.Id);
            };

            MainTabControl.SelectionChanged += (s, e) =>
            {
                // Nested tab controls bubble their own SelectionChanged; only react to the main one.
                if (ReferenceEquals(e.OriginalSource, MainTabControl) && InventoryTabItem.IsSelected)
                    RefreshInventory();

                // the bills made since the History tab was last open show at once
                // Opening the tab always starts at today's bills (an earlier day or bill number picked before is forgotten).
                if (ReferenceEquals(e.OriginalSource, MainTabControl) && HistoryTab.IsSelected)
                {
                    _historyNumberQuery = null;
                    BillHistorySearchTextBox.Clear();
                    _selectedHistoryBill = null;
                    BillHistoryDatePicker.SelectedDate = BusinessDay.Today;
                    RefreshBillHistory();
                }
            };

            // another date picked: the list follows it (no need to press Search Date)
            BillHistoryDatePicker.SelectedDateChanged += (_, _) =>
            {
                _historyNumberQuery = null;
                RefreshBillHistory();
            };
        }

        // Bill History: one Status column (Paid / Partially Paid / Unpaid / VOID); the plain bill status repeated it.
        private static void BillHistoryGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            HideNonBrowsableColumns(sender, e);
            if (e.Cancel)
                return;

            // the bill number already holds the date it was made, so Created is not shown
            if (e.PropertyName == nameof(BillHistoryDisplay.CreatedAt))
            {
                e.Cancel = true;
                return;
            }

            // the headings, in plain words
            string? header = e.PropertyName switch
            {
                nameof(BillHistoryDisplay.VisibleBillNumber) => "Bill No",
                nameof(BillHistoryDisplay.BillTypeText) => "Bill Type",
                nameof(BillHistoryDisplay.PaymentStatus) => "Status",
                nameof(BillHistoryDisplay.CashAmount) => "Cash",
                nameof(BillHistoryDisplay.CardAmount) => "Card",
                nameof(BillHistoryDisplay.TotalAmount) => "Total",
                nameof(BillHistoryDisplay.DueAmount) => "Due",
                nameof(BillHistoryDisplay.CreatedAt) => "Created",
                nameof(BillHistoryDisplay.PaidAt) => "Paid",
                _ => null
            };
            if (header != null)
                e.Column.Header = header;

            // The columns share the width of the table (a weight each, with a smallest width), so on a normal screen
            // all of them show and nothing has to be scrolled sideways.
            (double weight, double min) = e.PropertyName switch
            {
                nameof(BillHistoryDisplay.VisibleBillNumber) => (1.0, 128.0),
                nameof(BillHistoryDisplay.BillTypeText) => (1.1, 104.0),
                nameof(BillHistoryDisplay.PaymentStatus) => (1.2, 120.0),
                nameof(BillHistoryDisplay.Remark) => (1.4, 100.0),
                nameof(BillHistoryDisplay.CreatedAt) or nameof(BillHistoryDisplay.PaidAt) => (1.6, 150.0),
                _ => (1.0, 84.0)
            };
            e.Column.Width = new DataGridLength(weight, DataGridLengthUnitType.Star);
            e.Column.MinWidth = min;
        }

        // The items of a bill (History and Tables): what was sold and for how much. The id, the line status and the
        // kitchen flag are for the program, not the user.
        private static void BillItemsGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            if (e.PropertyName is nameof(BillItemDisplay.Id) or nameof(BillItemDisplay.Status) or nameof(BillItemDisplay.IsKitchenPrinted))
                e.Cancel = true;
        }

        // History: the same four columns as the Tables page, a little narrower so the small panel needs no side scroll.
        private static void HistoryItemsGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            TablesItemsGrid_AutoGeneratingColumn(sender, e);
            if (e.Cancel)
                return;

            switch (e.PropertyName)
            {
                case nameof(BillItemDisplay.UnitPrice):
                    e.Column.Width = 88;
                    break;
                case nameof(BillItemDisplay.Quantity):
                    e.Column.Width = 56;
                    break;
                case nameof(BillItemDisplay.LineTotal):
                    e.Column.Width = 96;
                    break;
            }
        }

        // Tables: the bill's items read like the POS cart - Item (whole name), Price, Qty, Total.
        private static void TablesItemsGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            BillItemsGrid_AutoGeneratingColumn(sender, e);
            if (e.Cancel || e.Column is not DataGridTextColumn column || column.Binding is not Binding binding)
                return;

            switch (e.PropertyName)
            {
                case nameof(BillItemDisplay.ProductName):
                    column.Header = "Item";
                    column.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                    var wrap = new Style(typeof(TextBlock));
                    wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
                    column.ElementStyle = wrap;
                    break;
                case nameof(BillItemDisplay.UnitPrice):
                    column.Header = "Price";
                    column.Width = 120;
                    binding.StringFormat = "F2";
                    break;
                case nameof(BillItemDisplay.Quantity):
                    column.Header = "Qty";
                    column.Width = 80;
                    binding.StringFormat = "0.##";
                    break;
                case nameof(BillItemDisplay.LineTotal):
                    column.Header = "Total";
                    column.Width = 130;
                    binding.StringFormat = "F2";
                    break;
            }
        }

        private static void ProductsGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            HideNonBrowsableColumns(sender, e);
            if (e.Cancel)
                return;

            if (e.PropertyName == nameof(ProductDisplay.MainItem))
                e.Column.Header = "Main Item";
            else if (e.PropertyName == nameof(ProductDisplay.UnitsPerSale))
                e.Column.Header = "Stock Used Per Sale";
        }

        private static void ItemSalesGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            HideNonBrowsableColumns(sender, e);
            if (e.Cancel)
                return;

            // the unit already shows in "Bottles / Packs"
            if (e.PropertyName == nameof(ItemSalesReport.Unit))
            {
                e.Cancel = true;
                return;
            }

            e.Column.Header = e.PropertyName switch
            {
                nameof(ItemSalesReport.QuantitySold) => "Sold",
                nameof(ItemSalesReport.InPacks) => "Bottles / Packs",
                nameof(ItemSalesReport.TotalSales) => "Total Sales",
                _ => e.Column.Header
            };

            if (e.Column is DataGridTextColumn textColumn && textColumn.Binding is Binding binding)
            {
                if (e.PropertyName == nameof(ItemSalesReport.QuantitySold))
                    binding.StringFormat = "#,0.##";
                else if (e.PropertyName == nameof(ItemSalesReport.TotalSales))
                    binding.StringFormat = "#,0.00";
            }
        }

        // The DataGrid does not honour [Browsable(false)] by itself, so hidden columns are dropped here.
        private static void HideNonBrowsableColumns(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            if (e.PropertyDescriptor is System.ComponentModel.PropertyDescriptor descriptor && !descriptor.IsBrowsable)
                e.Cancel = true;
        }

        private static void StockGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            HideNonBrowsableColumns(sender, e);
            if (e.Cancel)
                return;

            bool dailySheet = sender is DataGrid grid && grid.Name == nameof(DailyStockDataGrid);

            // Stock Items: the unit and the number of linked products are not shown (the unit is on "Add stock" below)
            if (!dailySheet && e.PropertyName is nameof(StockItemDisplay.Unit) or nameof(StockItemDisplay.LinkedProducts))
            {
                e.Cancel = true;
                return;
            }

            // The second Counted column of Stock Items is where the count is usually typed: bottles first, then the rest.
            if (!dailySheet && e.PropertyName == nameof(StockItemDisplay.CountedInPacks))
                // (no explicit OneWay: WPF would then treat the column as read-only)
                e.Column = new CountedBottlesColumn { Binding = new Binding(nameof(StockItemDisplay.CountedInPacks)) };

            // Everything is read-only except the two Counted columns of Stock Items (you type the count there).
            e.Column.IsReadOnly = dailySheet ||
                (e.PropertyName != nameof(StockItemDisplay.Counted) && e.PropertyName != nameof(StockItemDisplay.CountedInPacks));

            // The cell's text box is tagged "decimal" when it is created (before it takes focus), so the number
            // keypad opens for it, not the full keyboard.
            if (e.PropertyName == nameof(StockItemDisplay.Counted) && !dailySheet && e.Column is DataGridTextColumn countedColumn)
            {
                var editStyle = new Style(typeof(TextBox), (sender as FrameworkElement)?.TryFindResource(typeof(TextBox)) as Style);
                editStyle.Setters.Add(new Setter(FrameworkElement.TagProperty, "decimal"));
                countedColumn.EditingElementStyle = editStyle;
            }

            e.Column.Header = e.PropertyName switch
            {
                nameof(DailyStockDisplay.InPacks) => dailySheet ? "Left Quantity" : "Current Stock",
                nameof(DailyStockDisplay.SoldInPacks) => "Sold",
                nameof(DailyStockDisplay.SalesValue) => "Sales Amount",

                // Stock Items: the stock now, what the books said this morning, and what was counted by hand
                nameof(StockItemDisplay.InStock) => "Current Stock",
                nameof(StockItemDisplay.SystemCount) => "Morning Sys Count",
                nameof(StockItemDisplay.Counted) => "Morning Manual Count",
                nameof(StockItemDisplay.CountedInPacks) => "Morning Manual Count",
                _ => Regex.Replace(e.PropertyName, "(?<=[a-z])(?=[A-Z])", " ")
            };

            if (e.Column is DataGridTextColumn textColumn &&
                textColumn.Binding is Binding binding &&
                (e.PropertyType == typeof(decimal) || e.PropertyType == typeof(decimal?)))
            {
                binding.StringFormat = e.PropertyName switch
                {
                    nameof(DailyStockDisplay.SalesValue) => "#,0.00",
                    nameof(DailyStockDisplay.Difference) => "+0.##;-0.##;0",
                    _ => "0.##"
                };
            }
        }

        // Stock purchases have a light blue row so they stand apart from the normal expenses.
        private static void ExpensesGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            HideNonBrowsableColumns(sender, e);
            if (!e.Cancel && e.PropertyName == nameof(Expense.ShownDescription))
                e.Column.Header = "Description";
        }

        private static void ExpensesDataGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            if (e.Row.Item is Expense expense && expense.IsStockPurchase)
                e.Row.Background = new SolidColorBrush(Color.FromRgb(0xCF, 0xE8, 0xFC));
            else
                e.Row.ClearValue(DataGridRow.BackgroundProperty);
        }

        private static void DailyStockDataGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            if (e.Row.Item is DailyStockDisplay row && row.IsNegative)
                e.Row.Background = new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
            else
                e.Row.ClearValue(DataGridRow.BackgroundProperty);
        }

        private void RefreshInventory()
        {
            try
            {
                RefreshStockItems();
                RefreshDailyStock();
            }
            catch (Exception ex)
            {
                AppMessage.Show("Failed to load inventory.\n" + ex.Message);
            }
        }

        // -----------------------------
        // Daily Stock
        // -----------------------------

        private DateTime SelectedStockDate => DailyStockDatePicker.SelectedDate ?? BusinessDay.Today;

        private void RefreshDailyStock_Click(object sender, RoutedEventArgs e) => RefreshDailyStock();

        private void RefreshDailyStock()
        {
            try
            {
                var date = SelectedStockDate;
                int? selectedId = (DailyStockDataGrid.SelectedItem as DailyStockDisplay)?.StockItemId;

                var rows = _stockService.GetDailySheet(date);

                var display = rows.Select(r =>
                {
                    var status = new List<string>();
                    if (r.IsNegative) status.Add("NEGATIVE");

                    return new DailyStockDisplay
                    {
                        StockItemId = r.StockItemId,
                        Item = r.StockItemName,
                        Unit = r.TrackingUnit,
                        Opening = r.OpeningQuantity,
                        Difference = r.Difference,
                        Received = r.ReceivedQuantity,
                        Sold = r.SoldQuantity,
                        Adjusted = r.AdjustedQuantity,
                        Closing = r.ClosingQuantity,
                        SoldInPacks = PackFormatter.Describe(r.SoldQuantity, r.TrackingUnit, r.PackName, r.PackSize),
                        InPacks = PackFormatter.Describe(r.ClosingQuantity, r.TrackingUnit, r.PackName, r.PackSize),
                        SalesValue = r.SalesValue,
                        Status = string.Join(" | ", status),
                        IsNegative = r.IsNegative
                    };
                }).ToList();

                DailyStockDataGrid.ItemsSource = null;
                DailyStockDataGrid.ItemsSource = display;

                if (selectedId.HasValue)
                    DailyStockDataGrid.SelectedItem = display.FirstOrDefault(d => d.StockItemId == selectedId.Value);

                int negative = display.Count(d => d.IsNegative);

                DailyStockSummaryTextBlock.Text =
                    $"{date:yyyy-MM-dd}: {display.Count} items, {negative} negative.   Sales amount: {display.Sum(d => d.SalesValue):#,0.00}";
            }
            catch (Exception ex)
            {
                AppMessage.Show("Failed to load daily stock.\n" + ex.Message);
            }
        }

        // Typing a count into either Counted column saves it as today's opening count; clearing it removes it.
        private void StockItemsGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not StockItemDisplay row)
                return;

            if (_currentUser?.Can(AppPermissions.StockCount) != true)
            {
                e.Cancel = true;
                return;
            }

            try
            {
                decimal? total;

                if (e.Column is CountedBottlesColumn)
                {
                    // bottles first, then the rest
                    if (!row.TryGetCountedTotal(out total, out string error))
                    {
                        AppMessage.Show(error);
                        e.Cancel = true;
                        return;
                    }
                }
                else if (e.EditingElement is TextBox box)
                {
                    string text = box.Text?.Trim() ?? "";

                    if (text.Length == 0)
                    {
                        total = null;
                    }
                    else if (decimal.TryParse(text, out decimal counted) && counted >= 0)
                    {
                        total = counted;
                    }
                    else
                    {
                        AppMessage.Show("Morning Manual Count: enter a number (0 or more), or leave it blank.");
                        e.Cancel = true;
                        return;
                    }
                }
                else
                {
                    return;
                }

                if (total.HasValue)
                    _stockService.SaveOpeningCount(row.Id, BusinessDay.Today, total.Value);
                else if (row.Counted.HasValue)
                    _stockService.ClearOpeningCount(row.Id, BusinessDay.Today);
                else
                    return;

                // refresh after the cell has finished committing
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RefreshStockItems();
                    RefreshDailyStock();
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                AppMessage.Show(ex.Message);
                e.Cancel = true;
            }
        }

        // Stock Items tab: the quantity label follows the unit of the chosen item.
        private void OnAddStockItemChanged()
        {
            var item = StockAddItemComboBox.SelectedItem as StockItem;
            StockAddQuantityLabel.Text = item == null ? "Quantity" : $"Quantity ({item.TrackingUnit})";
        }

        // Stock only comes in as "received", always dated today (the sheet for any day can still be viewed on Daily Stock).
        private void AddStock_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAccess(AppPermissions.StockAdd, "add stock"))
                return;

            try
            {
                if (StockAddItemComboBox.SelectedItem is not StockItem item)
                {
                    AppMessage.Show("Select an item.");
                    return;
                }

                if (!decimal.TryParse(StockAddQuantityTextBox.Text?.Trim(), out decimal quantity) || quantity <= 0)
                {
                    AppMessage.Show("Enter a quantity greater than zero.");
                    return;
                }

                string? note = string.IsNullOrWhiteSpace(StockAddNoteTextBox.Text) ? null : StockAddNoteTextBox.Text.Trim();

                decimal? purchase = null;
                if (!string.IsNullOrWhiteSpace(StockAddCostTextBox.Text))
                {
                    if (!decimal.TryParse(StockAddCostTextBox.Text.Trim(), out decimal paid) || paid <= 0)
                    {
                        AppMessage.Show("Purchase amount: enter a number greater than zero, or leave it blank.");
                        return;
                    }

                    purchase = paid;
                }

                _stockService.ReceiveStock(item.Id, quantity, note, BusinessDay.Today, purchase);

                StockAddQuantityTextBox.Clear();
                StockAddCostTextBox.Clear();
                StockAddNoteTextBox.Clear();
                RefreshStockItems();
                RefreshDailyStock();
                LoadExpensesForSelectedDate();

                StockAddResultTextBlock.Text = purchase.HasValue
                    ? $"Added {quantity:0.##} {item.TrackingUnit} to {item.Name}. {purchase.Value:#,0.00} saved as today's expense."
                    : $"Added {quantity:0.##} {item.TrackingUnit} to {item.Name}.";
            }
            catch (Exception ex)
            {
                AppMessage.Show(ex.Message);
            }
        }

        // -----------------------------
        // Stock items
        // -----------------------------

        private void RefreshStockItems()
        {
            var items = _stockService.GetStockItemsForDisplay();
            int? selectedId = (StockItemsDataGrid.SelectedItem as StockItemDisplay)?.Id;

            StockItemsDataGrid.ItemsSource = null;
            StockItemsDataGrid.ItemsSource = items;
            if (selectedId.HasValue)
                StockItemsDataGrid.SelectedItem = items.FirstOrDefault(i => i.Id == selectedId.Value);

            // Active items only; keep the current choice, and never leave the cards blank.
            var active = _stockService.GetActiveStockItems();
            int? addId = (StockAddItemComboBox.SelectedItem as StockItem)?.Id;
            StockAddItemComboBox.ItemsSource = null;
            StockAddItemComboBox.ItemsSource = active;
            StockAddItemComboBox.SelectedItem =
                (addId.HasValue ? active.FirstOrDefault(i => i.Id == addId.Value) : null) ?? active.FirstOrDefault();
        }

    }
}
