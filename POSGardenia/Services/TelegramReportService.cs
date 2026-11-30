using POSGardenia.Data;
using POSGardenia.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace POSGardenia.Services
{
    // The owner's Telegram reports: a "sales so far" message every few hours, and the daily report
    // (message + PDF) at the daily report time. What was sent is remembered in a file, so nothing is sent
    // twice, and whatever could not be sent (no internet, computer off) is sent later.
    public class TelegramReportService
    {
        private const int Width = 31;            // characters per line: an iPhone shows 33 before it wraps
        private const int MaxMessage = 3500;     // Telegram's limit is 4096
        private const int CatchUpDays = 7;

        private readonly PaymentRepository _paymentRepository = new();
        private readonly ExpenseRepository _expenseRepository = new();
        private readonly BillItemRepository _billItemRepository = new();
        private readonly DailyReportService _dailyReportService = new();

        private static string StateFile => Path.Combine(DatabaseHelper.DataFolder, "telegram_state.json");

        private class DaySent
        {
            public string? Message { get; set; }    // the figures last sent as the daily report
            public string? Pdf { get; set; }        // the figures the last sent PDF belonged to
        }

        private class State
        {
            public long ChatId { get; set; }
            public DateTime ConnectedDay { get; set; }          // no daily reports from before this day
            public DateTime LastUpdateAt { get; set; }
            public string? LastUpdateFigures { get; set; }
            public Dictionary<string, DaySent> Days { get; set; } = new();
        }

        // Sends whatever is due now. Called once a minute. Throws when sending fails; it is tried again next time.
        // Returns true when something was sent.
        public async Task<bool> SendDueAsync(AppSettings settings, string token)
        {
            var state = LoadState(settings.TelegramChatId);
            DateTime now = DateTime.Now;
            DateTime today = BusinessDay.Of(now);
            bool sent = false;

            if (!TimeSpan.TryParse(settings.DailyReportTime, out var reportTime))
                reportTime = TimeSpan.FromHours(23);

            // ---- daily reports (the last few days too, in case the computer was off)
            DateTime first = today.AddDays(-CatchUpDays);
            if (state.ConnectedDay > first)
                first = state.ConnectedDay;

            for (DateTime day = first; day <= today; day = day.AddDays(1))
            {
                // the same rule as the PDF report: a morning time reports the day that closed that morning
                DateTime due = reportTime < TimeSpan.FromHours(12) ? day.AddDays(1) + reportTime : day + reportTime;
                if (now < due)
                    continue;

                var (figures, hasActivity) = BuildFigures(day);
                if (!hasActivity)
                    continue;

                string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!state.Days.TryGetValue(key, out var entry))
                    state.Days[key] = entry = new DaySent();

                // once the day has closed, yesterday is sent again if sales came in after its report
                bool changedAfterReport = entry.Message != null && day == today.AddDays(-1) && entry.Message != figures;

                if (entry.Message == null || changedAfterReport)
                {
                    await SendAsync(token, settings.TelegramChatId, Title(day, changedAfterReport ? "Final" : "Daily"), figures);
                    entry.Message = figures;
                    SaveState(state);
                    sent = true;
                }

                if (entry.Pdf != entry.Message)
                {
                    await SendPdfAsync(token, settings.TelegramChatId, day);
                    entry.Pdf = entry.Message;
                    SaveState(state);
                    sent = true;
                }
            }

            // ---- sales so far
            int hours = settings.TelegramUpdateHours;
            bool updateDue = hours > 0 &&
                             (state.LastUpdateAt > now || now - state.LastUpdateAt >= TimeSpan.FromHours(hours));

            if (updateDue)
            {
                var (figures, hasActivity) = BuildFigures(today);
                bool alreadyReported = state.Days.TryGetValue(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out var entry)
                                       && entry.Message == figures;

                // nothing new since the last message (a quiet night) = no message
                string dayFigures = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "\n" + figures;
                if (hasActivity && !alreadyReported && dayFigures != state.LastUpdateFigures)
                {
                    await SendAsync(token, settings.TelegramChatId, SoFarTitle(today, now), figures);
                    state.LastUpdateAt = now;
                    state.LastUpdateFigures = dayFigures;
                    SaveState(state);
                    sent = true;
                }
            }

            return sent;
        }

        // The "Send Sales Now" button.
        public async Task SendSalesNowAsync(AppSettings settings, string token)
        {
            DateTime now = DateTime.Now;
            DateTime today = BusinessDay.Of(now);
            var (figures, _) = BuildFigures(today);
            await SendAsync(token, settings.TelegramChatId, SoFarTitle(today, now), figures);
        }

        // Two lines (one is too wide for a phone): the name, then "(15:00) 30 Nov".
        // A daily report says (Daily) or (Final) instead of the time.
        private static string Title(DateTime day, string tag) =>
            $"Gardenia Restaurant\n({tag}) {day.ToString("d MMM", CultureInfo.InvariantCulture)}";

        private static string SoFarTitle(DateTime day, DateTime now) =>
            Title(day, now.ToString("HH:mm", CultureInfo.InvariantCulture));

        // -----------------------------
        // The message
        // -----------------------------

        // The same figures as the PDF report. hasActivity = false for a day with nothing on it.
        private (string Figures, bool HasActivity) BuildFigures(DateTime day)
        {
            string date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            decimal sales = _paymentRepository.GetSalesTotalBySingleDate(date);
            int paidBills = _paymentRepository.GetPaidBillCountBySingleDate(date);
            decimal expenses = _expenseRepository.GetDeductibleTotalByDate(date);
            decimal stockPurchases = _expenseRepository.GetStockPurchaseTotalByDate(date);
            decimal kitchen = _billItemRepository.GetKitchenSalesTotal(date);
            var payments = _paymentRepository.GetPaymentBreakdownBySingleDate(date);
            var items = _billItemRepository.GetItemSalesReportBySingleDate(date);

            var text = new StringBuilder();
            text.Append('\n');       // a blank line under the title
            Row(text, "Total sales", Money(sales));
            Row(text, "Paid bills", paidBills.ToString(CultureInfo.InvariantCulture));
            if (expenses != 0)
                Row(text, "Expenses", Money(expenses));
            if (stockPurchases != 0)
                Row(text, "Stock purchases", Money(stockPurchases));
            Row(text, "Net sale", Money(sales - expenses));     // stock purchases are not taken off
            Row(text, "Kitchen items", Money(kitchen));

            // only the payment methods that took money today
            var used = payments.Where(p => p.TotalAmount != 0).ToList();
            if (used.Count > 0)
            {
                text.Append('\n');
                foreach (var payment in used)
                    Row(text, string.IsNullOrWhiteSpace(payment.PaymentMethod) ? "UNKNOWN" : payment.PaymentMethod,
                        Money(payment.TotalAmount));
            }

            text.Append("\n\n");
            Row(text, "Item", "Total");
            text.Append('-', Width).Append('\n');

            if (items.Count == 0)
                text.Append("No items sold.\n");

            // the category name alone, its items (name x quantity, amount) under it, a blank line between categories
            bool firstCategory = true;
            foreach (var category in items.GroupBy(i => i.Category))
            {
                if (!firstCategory)
                    text.Append('\n');
                firstCategory = false;

                text.Append(category.Key.ToUpperInvariant()).Append('\n');
                foreach (var item in category)
                    Row(text, $" {item.Item} {Quantity(item)}", Money(item.TotalSales));
            }

            bool hasActivity = sales != 0 || paidBills > 0 || expenses != 0 || stockPurchases != 0;
            return (text.ToString(), hasActivity);
        }

        // "x 3"; liquor is counted in ml, so "x 750 ml". The no-break spaces keep it together when a name wraps.
        private static string Quantity(ItemSalesReport item)
        {
            string quantity = item.QuantitySold.ToString("#,0.##", CultureInfo.InvariantCulture);
            return string.Equals(item.Unit, "ml", StringComparison.OrdinalIgnoreCase)
                ? $"x {quantity} ml"
                : $"x {quantity}";
        }

        // Label on the left, amount on the right. A long name continues on the next line (between words), and the
        // amount stays beside the last part of it, so no line is wider than the phone.
        private static void Row(StringBuilder text, string label, string value)
        {
            int room = Width - value.Length - 1;      // for the label on the amount's line
            string indent = label.StartsWith(' ') ? "  " : "";

            while (label.Length > room)
            {
                int cut = label.LastIndexOf(' ', Math.Min(Width, label.Length - 1));
                if (cut <= indent.Length)
                    break;                            // one long word: nothing to split

                text.Append(label, 0, cut).Append('\n');
                label = indent + label.Substring(cut + 1);
            }

            if (label.Length > room)
            {
                text.Append(label).Append('\n');
                label = "";
            }

            text.Append(label.PadRight(Math.Max(0, Width - value.Length))).Append(value).Append('\n');
        }

        private static string Money(decimal value) => value.ToString("#,0.00", CultureInfo.InvariantCulture);

        // -----------------------------
        // Sending
        // -----------------------------

        // A long list of items goes out as several messages, split between lines.
        private static async Task SendAsync(string token, long chatId, string title, string figures)
        {
            var part = new StringBuilder(title).Append('\n');

            foreach (var line in figures.TrimEnd('\n').Split('\n'))
            {
                if (part.Length + line.Length > MaxMessage)
                {
                    await TelegramClient.SendTableAsync(token, chatId, part.ToString());
                    part.Clear();
                }

                part.Append(line).Append('\n');
            }

            await TelegramClient.SendTableAsync(token, chatId, part.ToString());
        }

        // Made in a temporary folder, so it works even when no daily report folder is chosen.
        private async Task SendPdfAsync(string token, long chatId, DateTime day)
        {
            string path = Path.Combine(Path.GetTempPath(), DailyReportService.DefaultFileName(day));
            _dailyReportService.SaveReport(path, day);

            try
            {
                await TelegramClient.SendDocumentAsync(token, chatId, path);
            }
            finally
            {
                try { File.Delete(path); } catch { /* a temporary file */ }
            }
        }

        // -----------------------------
        // What has been sent
        // -----------------------------

        // A different chat (a new owner phone) starts fresh, from today.
        private static State LoadState(long chatId)
        {
            try
            {
                if (File.Exists(StateFile))
                {
                    var state = JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile));
                    if (state != null && state.ChatId == chatId)
                        return state;
                }
            }
            catch
            {
                // an unreadable file is replaced
            }

            var fresh = new State { ChatId = chatId, ConnectedDay = BusinessDay.Today };
            SaveState(fresh);
            return fresh;
        }

        private static void SaveState(State state)
        {
            // only the days that can still be sent are worth keeping
            string oldest = BusinessDay.Today.AddDays(-CatchUpDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var key in state.Days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList())
                state.Days.Remove(key);

            File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
        }
    }
}
