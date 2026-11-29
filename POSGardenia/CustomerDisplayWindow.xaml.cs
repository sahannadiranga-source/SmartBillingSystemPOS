using POSGardenia.Models;
using POSGardenia.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace POSGardenia
{
    // One row of the order as the customer reads it.
    public record CustomerLine(string Name, string Qty, string Price, string Amount);

    // The second screen: shows the customer what is being rung up. Nothing on it can be tapped or changed.
    public partial class CustomerDisplayWindow : Window
    {
        private readonly ObservableCollection<CustomerLine> _lines = new();
        private readonly DispatcherTimer _thanksTimer = new() { Interval = TimeSpan.FromSeconds(12) };
        private ScreenArea? _screen;
        private bool _thanksShowing;

        public CustomerDisplayWindow()
        {
            InitializeComponent();
            ItemsList.ItemsSource = _lines;

            _thanksTimer.Tick += (_, _) => ShowWelcome();

            // the window must sit on its screen before it is first drawn, and again once WPF has laid it out
            SourceInitialized += (_, _) =>
            {
                ScreenInfo.MakeUntouchable(new WindowInteropHelper(this).EnsureHandle());
                PlaceNow();
            };
            ContentRendered += (_, _) => PlaceNow();
        }

        public void PlaceOn(ScreenArea screen)
        {
            _screen = screen;
            PlaceNow();
        }

        private void PlaceNow()
        {
            if (_screen == null)
                return;

            ScreenInfo.PlaceWindow(new WindowInteropHelper(this).EnsureHandle(), _screen);
        }

        // Nothing is being sold: the welcome picture (or the "thank you" while that is still showing).
        public void ShowIdle()
        {
            if (!_thanksShowing)
                ShowWelcome();
        }

        public void ShowWelcome()
        {
            _thanksTimer.Stop();
            _thanksShowing = false;
            _lines.Clear();

            WelcomePanel.Visibility = Visibility.Visible;
            OrderPanel.Visibility = Visibility.Collapsed;
            ThanksPanel.Visibility = Visibility.Collapsed;
        }

        // received / change are only passed while the cashier is taking cash that is more than the amount due.
        public void ShowOrder(IEnumerable<PosCartLine> cart, decimal total, decimal alreadyPaid, decimal due, decimal received, decimal change)
        {
            _thanksTimer.Stop();
            _thanksShowing = false;

            _lines.Clear();
            foreach (var line in cart)
                _lines.Add(new CustomerLine(line.ProductName, line.Quantity.ToString("0.##"), line.UnitPrice.ToString("F2"), line.LineTotal.ToString("F2")));

            TotalText.Text = total.ToString("F2");

            BalanceRow.Visibility = alreadyPaid > 0 ? Visibility.Visible : Visibility.Collapsed;
            PaidText.Text = $"Paid so far {alreadyPaid:F2}";
            DueText.Text = $"Balance due {due:F2}";

            ChangeRow.Visibility = change > 0 ? Visibility.Visible : Visibility.Collapsed;
            ReceivedText.Text = $"Received {received:F2}";
            ChangeText.Text = $"Change {change:F2}";

            WelcomePanel.Visibility = Visibility.Collapsed;
            ThanksPanel.Visibility = Visibility.Collapsed;
            OrderPanel.Visibility = Visibility.Visible;

            // the newest item is always in view
            Dispatcher.BeginInvoke(new Action(() => ItemsScroll.ScrollToEnd()), DispatcherPriority.Loaded);
        }

        // After a payment: the total and the change, for a few seconds, then back to the welcome picture.
        public void ShowThanks(decimal total, decimal received, decimal change, decimal due)
        {
            ThanksTotalText.Text = total.ToString("F2");
            ThanksReceivedText.Text = received.ToString("F2");
            ThanksChangeText.Text = change.ToString("F2");
            ThanksDueText.Text = due.ToString("F2");

            ThanksChangeRow.Visibility = change > 0 ? Visibility.Visible : Visibility.Collapsed;
            ThanksReceivedRow.Visibility = change > 0 ? Visibility.Visible : Visibility.Collapsed;
            ThanksDueRow.Visibility = due > 0 ? Visibility.Visible : Visibility.Collapsed;

            WelcomePanel.Visibility = Visibility.Collapsed;
            OrderPanel.Visibility = Visibility.Collapsed;
            ThanksPanel.Visibility = Visibility.Visible;

            _thanksShowing = true;
            _thanksTimer.Stop();
            _thanksTimer.Start();
        }
    }
}
