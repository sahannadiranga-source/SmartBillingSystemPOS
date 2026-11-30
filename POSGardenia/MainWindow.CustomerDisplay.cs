using Microsoft.Win32;
using POSGardenia.Controls;
using POSGardenia.Services;
using System;
using System.Linq;
using System.Windows;

namespace POSGardenia
{
    // The customer display: a second window on the second screen that follows the POS cart.
    public partial class MainWindow
    {
        private CustomerDisplayWindow? _customerDisplay;

        // Cash being taken and the change to give back (set while the cashier types the amount received).
        private decimal _posReceived;
        private decimal _posChange;

        private void InitCustomerDisplay()
        {
            CustomerDisplayCheckBox.Checked += (_, _) => CustomerDisplayCheckBox_Changed();
            CustomerDisplayCheckBox.Unchecked += (_, _) => CustomerDisplayCheckBox_Changed();

            AskReceiptCheckBox.Checked += (_, _) => PrintingOptions_Changed();
            AskReceiptCheckBox.Unchecked += (_, _) => PrintingOptions_Changed();
            AskKotCheckBox.Checked += (_, _) => PrintingOptions_Changed();
            AskKotCheckBox.Unchecked += (_, _) => PrintingOptions_Changed();

            // a screen plugged in or out while the program is running
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            Closed += (_, _) =>
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                CloseCustomerDisplay();
            };

            Loaded += (_, _) => SyncCustomerDisplay();
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(new Action(SyncCustomerDisplay));

        private void CustomerDisplayCheckBox_Changed()
        {
            try
            {
                _appSettings.CustomerDisplayEnabled = CustomerDisplayCheckBox.IsChecked == true;
                _settingsService.Save(_appSettings);
                SyncCustomerDisplay();
            }
            catch (Exception ex)
            {
                AppMessage.Show("Failed to save the customer display setting.\n" + ex.Message);
            }
        }

        private void PrintingOptions_Changed()
        {
            try
            {
                _appSettings.AskBeforePrintingReceipt = AskReceiptCheckBox.IsChecked == true;
                _appSettings.AskBeforeSendingKot = AskKotCheckBox.IsChecked == true;
                _settingsService.Save(_appSettings);
            }
            catch (Exception ex)
            {
                AppMessage.Show("Failed to save the printing setting.\n" + ex.Message);
            }
        }

        // Opens the display on the second screen, moves it if the screens changed, closes it when there is none.
        private void SyncCustomerDisplay()
        {
            try
            {
                var second = _appSettings.CustomerDisplayEnabled
                    ? ScreenInfo.GetScreens().FirstOrDefault(s => !s.IsPrimary)
                    : null;

                if (second == null)
                {
                    CloseCustomerDisplay();
                    CustomerDisplayStatusTextBlock.Text = _appSettings.CustomerDisplayEnabled
                        ? "No second screen found."
                        : "Off.";
                    return;
                }

                if (_customerDisplay == null)
                {
                    _customerDisplay = new CustomerDisplayWindow();
                    _customerDisplay.Closed += (_, _) => _customerDisplay = null;
                    _customerDisplay.PlaceOn(second);
                    _customerDisplay.Show();
                }
                else
                {
                    _customerDisplay.PlaceOn(second);
                }

                CustomerDisplayStatusTextBlock.Text = $"Showing on the second screen ({second.Width} x {second.Height}).";
                UpdateCustomerDisplay();
            }
            catch (Exception ex)
            {
                CustomerDisplayStatusTextBlock.Text = "Could not open the second screen.";
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }

        private void CloseCustomerDisplay()
        {
            var display = _customerDisplay;
            _customerDisplay = null;
            display?.Close();
        }

        // Shows the cart (and the change while cash is being taken). The welcome picture when signed out or nothing is in the cart.
        private void UpdateCustomerDisplay()
        {
            if (_customerDisplay == null)
                return;

            try
            {
                if (_currentUser == null)
                {
                    _customerDisplay.ShowWelcome();
                    return;
                }

                if (_cart.Count == 0)
                {
                    _customerDisplay.ShowIdle();
                    return;
                }

                decimal total = _cart.Sum(x => x?.LineTotal ?? 0);
                decimal alreadyPaid = _currentTargetBillId.HasValue
                    ? _paymentRepository.GetPaidTotalForBill(_currentTargetBillId.Value)
                    : 0;
                decimal due = Math.Max(0, total - alreadyPaid);

                _customerDisplay.ShowOrder(_cart, total, alreadyPaid, due, _posReceived, _posChange);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }

        private void ShowCustomerThanks(decimal total, decimal received, decimal change, decimal due)
        {
            _customerDisplay?.ShowThanks(total, received, change, due);
        }
    }
}
