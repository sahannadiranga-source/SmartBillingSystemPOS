using POSGardenia.Controls;
using POSGardenia.Models;
using POSGardenia.Services;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace POSGardenia
{
    // Settings > Telegram Reports, and the timer that sends the owner's reports. The cashier does nothing:
    // sending runs by itself, never blocks billing, and problems only show on the settings page.
    public partial class MainWindow
    {
        private const int TelegramSendNothing = -1;     // the "Send nothing" choice in the list

        private readonly TelegramReportService _telegramReportService = new();
        private DispatcherTimer? _telegramTimer;
        private bool _telegramBusy;

        private void InitTelegram()
        {
            int choice = _appSettings.TelegramChatId != 0 && !_appSettings.TelegramEnabled
                ? TelegramSendNothing
                : _appSettings.TelegramUpdateHours;

            TelegramHoursComboBox.SelectedItem =
                TelegramHoursComboBox.Items.OfType<ComboBoxItem>()
                    .FirstOrDefault(i => (string)i.Tag == choice.ToString(CultureInfo.InvariantCulture));

            ShowTelegramTokenHint();
            ShowTelegramStatus();

            _telegramTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _telegramTimer.Tick += async (_, _) => await SendDueTelegramReports();
            _telegramTimer.Start();
        }

        private async Task SendDueTelegramReports()
        {
            if (_telegramBusy || !_appSettings.TelegramEnabled || _appSettings.TelegramChatId == 0)
                return;

            _telegramBusy = true;
            try
            {
                string token = TelegramClient.UnprotectToken(_appSettings.TelegramToken);
                if (token == "")
                {
                    TelegramStatusTextBlock.Text = "The saved bot token cannot be read. Paste it again and press Save.";
                    return;
                }

                if (await _telegramReportService.SendDueAsync(_appSettings, token))
                    TelegramStatusTextBlock.Text = $"Last report sent: {DateTime.Now:yyyy-MM-dd HH:mm}";
            }
            catch (Exception ex)
            {
                TelegramStatusTextBlock.Text = $"Not sent ({DateTime.Now:HH:mm}): {ex.Message} It will be tried again.";
            }
            finally
            {
                _telegramBusy = false;
            }
        }

        private void ShowTelegramStatus()
        {
            if (_appSettings.TelegramChatId == 0)
                TelegramStatusTextBlock.Text = "Not connected.";
            else
                TelegramStatusTextBlock.Text = $"Connected to {_appSettings.TelegramChatName}." +
                                               (_appSettings.TelegramEnabled ? "" : " Nothing is being sent.");
        }

        // Says whether a token is already saved, so an empty box does not look like a missing one.
        private void ShowTelegramTokenHint()
        {
            TelegramTokenHint.Text = TelegramClient.UnprotectToken(_appSettings.TelegramToken) == ""
                ? "Paste bot token"
                : "Bot token saved";
            TelegramTokenHint.Visibility = TelegramTokenBox.Password == "" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TelegramTokenBox_PasswordChanged(object sender, RoutedEventArgs e) => ShowTelegramTokenHint();

        private int SelectedTelegramChoice() =>
            TelegramHoursComboBox.SelectedItem is ComboBoxItem item &&
            int.TryParse((string)item.Tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
                ? hours
                : 3;

        // The one button: saves the choice, and connects first when a token was pasted or nobody is connected yet.
        private async void SaveTelegramSettings_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAccess(AppPermissions.SettingsReports, "change Telegram report settings"))
                return;

            if (_telegramBusy)
            {
                AppMessage.Show("A report is being sent. Try again in a moment.");
                return;
            }

            _telegramBusy = true;
            try
            {
                int choice = SelectedTelegramChoice();

                if (choice == TelegramSendNothing)
                {
                    _appSettings.TelegramEnabled = false;
                    _settingsService.Save(_appSettings);
                }
                else
                {
                    if (TelegramTokenBox.Password.Trim() != "" || _appSettings.TelegramChatId == 0)
                    {
                        if (!await ConnectTelegramOwner())
                            return;
                    }

                    _appSettings.TelegramEnabled = true;
                    _appSettings.TelegramUpdateHours = choice;
                    _settingsService.Save(_appSettings);
                    TelegramTokenBox.Clear();
                    ShowTelegramTokenHint();
                }

                ShowTelegramStatus();
                AppMessage.Show("Telegram settings saved.");
            }
            catch (Exception ex)
            {
                ShowTelegramStatus();
                AppMessage.Show("Failed to save Telegram settings.\n" + ex.Message);
            }
            finally
            {
                _telegramBusy = false;
            }
        }

        // Today's sales so far, on demand (the owner phones and asks).
        private async void SendTelegramNow_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAccess(AppPermissions.SettingsReports, "send the Telegram report"))
                return;

            if (_telegramBusy)
            {
                AppMessage.Show("A report is being sent. Try again in a moment.");
                return;
            }

            string token = TelegramClient.UnprotectToken(_appSettings.TelegramToken);
            if (token == "" || _appSettings.TelegramChatId == 0)
            {
                AppMessage.Show("Not connected yet. Paste the bot token and press Save first.");
                return;
            }

            _telegramBusy = true;
            try
            {
                TelegramStatusTextBlock.Text = "Sending...";
                await _telegramReportService.SendSalesNowAsync(_appSettings, token);
                TelegramStatusTextBlock.Text = $"Sales sent: {DateTime.Now:yyyy-MM-dd HH:mm}";
            }
            catch (Exception ex)
            {
                ShowTelegramStatus();
                AppMessage.Show("Failed to send.\n" + ex.Message);
            }
            finally
            {
                _telegramBusy = false;
            }
        }

        // Finds who last wrote to the bot (the owner pressing Start), asks to confirm, and keeps them as the
        // receiver. False = not connected; the reason has been shown.
        private async Task<bool> ConnectTelegramOwner()
        {
            // an empty box keeps the token already saved
            string token = TelegramTokenBox.Password.Trim();
            if (token == "")
                token = TelegramClient.UnprotectToken(_appSettings.TelegramToken);

            if (!TelegramClient.LooksLikeToken(token))
            {
                AppMessage.Show("Paste the bot token from @BotFather.");
                return false;
            }

            TelegramStatusTextBlock.Text = "Connecting...";
            var chat = await TelegramClient.FindLatestChatAsync(token);

            if (chat == null)
            {
                ShowTelegramStatus();
                AppMessage.Show("No message found.\nOn the owner's phone, open the bot and press Start (or send it any message), then press Save again.");
                return false;
            }

            if (!AppMessage.Confirm("Connect owner", $"Send the sales reports to {chat.Name}?", "Connect", "Cancel"))
            {
                ShowTelegramStatus();
                return false;
            }

            // the owner sees this message: it shows the connection works
            await TelegramClient.SendTableAsync(token, chat.Id, "Gardenia Restaurant\nReports are connected.");

            _appSettings.TelegramToken = TelegramClient.ProtectToken(token);
            _appSettings.TelegramChatId = chat.Id;
            _appSettings.TelegramChatName = chat.Name;
            return true;
        }
    }
}
