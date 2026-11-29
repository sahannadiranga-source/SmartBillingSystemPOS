using POSGardenia.Services;
using System.Windows;
using System.Windows.Controls;

namespace POSGardenia.Controls
{
    // "Tick what to delete": the choices of Settings > Clear Test Data. A choice that another one needs is ticked
    // and greyed (products need the sales cleared, categories need the products, stock items need the stock history).
    public partial class ClearDataDialog : Window
    {
        private bool _syncing;

        // What was ticked (valid after the dialog returned true).
        public ClearOptions Chosen { get; private set; } = new(false, false, false, false, false, false);

        public ClearDataDialog()
        {
            InitializeComponent();

            foreach (var box in new[] { SalesBox, ExpensesBox, HistoryBox, ProductsBox, StockItemsBox, CategoriesBox })
            {
                box.Checked += (_, _) => Sync();
                box.Unchecked += (_, _) => Sync();
            }

            CancelButton.Click += (_, _) => DialogResult = false;
            ContinueButton.Click += (_, _) =>
            {
                Chosen = Read();
                DialogResult = true;
            };

            Sync();
        }

        private static bool On(CheckBox box) => box.IsChecked == true;

        private ClearOptions Read() =>
            new ClearOptions(On(SalesBox), On(ExpensesBox), On(HistoryBox), On(ProductsBox), On(StockItemsBox), On(CategoriesBox))
                .WithDependencies();

        private void Sync()
        {
            if (_syncing)
                return;

            _syncing = true;
            try
            {
                if (On(CategoriesBox))
                    ProductsBox.IsChecked = true;
                ProductsBox.IsEnabled = !On(CategoriesBox);

                if (On(ProductsBox))
                    SalesBox.IsChecked = true;
                SalesBox.IsEnabled = !On(ProductsBox);

                if (On(StockItemsBox))
                    HistoryBox.IsChecked = true;
                HistoryBox.IsEnabled = !On(StockItemsBox);

                ContinueButton.IsEnabled = Read().Any;
            }
            finally
            {
                _syncing = false;
            }
        }
    }
}
