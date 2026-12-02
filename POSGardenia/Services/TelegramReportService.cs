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
    // The owner's Telegram reports.
    //   Text message: "sales so far" every few hours from the shop's opening time, and the Send Sales Now button.
    //   PDF (with net sale, expenses and kitchen items under it): log out, closing the POS, and the daily report.
    // What was sent is remembered in a file, so nothing is sent twice, and whatever could not be sent
    // (no internet, computer off) is sent later.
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

        // A day's numbers. Figures is compared with what was last sent, to see whether anything changed;
        // Text is the body of the text message.
        private record Totals(decimal NetSale, decimal Expenses, decimal Kitchen, string Figures, string Text, bool HasActivity);

        private class DaySent
        {
            public string? Message { get; set; }    // the figures last sent as the daily report
        }

        private class State
        {
            public long ChatId { get; set; }
            public DateTime ConnectedDay { get; set; }          // no daily reports from before this day
            public DateTime LastTimedSlot { get; set; }         // the last timed "sales so far" time that was dealt with
            public string? LastLeaveFigures { get; set; }       // last PDF sent on log out / close
            public Dictionary<string, DaySent> Days { get; set; } = new();
            public List<int> LowStockSent { get; set; } = new();   // items whose low-stock message was sent (until they are restocked)
        }

        // Sends whatever is due now. Called once a minute. Throws when sending fails; it is tried again next time.
        // Returns true when something was sent.
        public async Task<bool> SendDueAsync(AppSettings settings, string token)
        {
            var state = LoadState(settings.TelegramChatId);
            DateTime now = DateTime.Now;
            DateTime today = BusinessDay.Of(now);
            bool sent = false;

            // ---- daily reports: once a business day has ended (the last few days too, in case the computer was off)
            DateTime first = today.AddDays(-CatchUpDays);
            if (state.ConnectedDay > first)
                first = state.ConnectedDay;

            for (DateTime day = first; day < today; day = day.AddDays(1))
            {
                var totals = ReadTotals(day);
                if (!totals.HasActivity)
                    continue;

                string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!state.Days.TryGetValue(key, out var entry))
                    state.Days[key] = entry = new DaySent();

                // a day is sent again if its figures are not the ones already sent: a void or a late expense after the
                // report, or sales made after an earlier report of that day (a test, a day end that was changed)
                bool changedAfterReport = entry.Message != null && entry.Message != totals.Figures;

                if (entry.Message == null || changedAfterReport)
                {
                    await SendPdfAsync(token, settings.TelegramChatId, day, totals, DailyReportService.DefaultFileName(day),
                        label: changedAfterReport ? "Final" : null);
                    entry.Message = totals.Figures;
                    SaveState(state);
                    sent = true;
                }
            }

            // ---- sales so far
            int hours = settings.TelegramUpdateHours;
            if (hours > 0 && LatestSlot(now, hours, ShopOpens(settings)) is DateTime slot && slot > state.LastTimedSlot)
            {
                // a time with no sales yet passes without a message: the next one comes at the next time
                var totals = ReadTotals(today);
                if (totals.HasActivity)
                {
                    await SendTextAsync(token, settings.TelegramChatId,
                        Title(today, now.ToString("HH:mm", CultureInfo.InvariantCulture)), totals.Text);
                    sent = true;
                }

                state.LastTimedSlot = slot;
                SaveState(state);
            }

            return sent;
        }

        // The times of the "sales so far" text: every few hours from the time the shop opens, so 10:00 and
        // "every 3 hours" = 13:00, 16:00, 19:00 ... until the business day ends. They do not depend on when the
        // last report went (log out, Send Sales Now), and the first sale of the day sends nothing by itself.
        private static DateTime OpenAt(DateTime day, TimeSpan opens)
        {
            DateTime start = BusinessDay.EndOf(day.AddDays(-1));
            DateTime open = day.Date + opens;
            return open < start ? open.AddDays(1) : open;       // an opening time before the day starts is the next date
        }

        // The latest time (up to now) in today's business day at which a text is due; null before the first one.
        private static DateTime? LatestSlot(DateTime now, int hours, TimeSpan opens)
        {
            DateTime open = OpenAt(BusinessDay.Of(now), opens);
            if (now < open.AddHours(hours))
                return null;

            int count = (int)Math.Floor((now - open).TotalHours / hours);
            return open.AddHours(count * hours);
        }

        private static TimeSpan ShopOpens(AppSettings settings) =>
            BusinessDay.TryParse(settings.ShopOpens, out var opens) ? opens : TimeSpan.FromHours(10);

        // When the next "sales so far" text goes, for the settings page.
        public DateTime NextSalesSoFarAt(AppSettings settings)
        {
            DateTime now = DateTime.Now;
            DateTime day = BusinessDay.Of(now);
            TimeSpan opens = ShopOpens(settings);
            int hours = Math.Max(1, settings.TelegramUpdateHours);

            DateTime next = OpenAt(day, opens).AddHours(hours);
            while (next <= now)
                next = next.AddHours(hours);

            // past the end of the day: the first time of the next day
            return next >= BusinessDay.EndOf(day) ? OpenAt(day.AddDays(1), opens).AddHours(hours) : next;
        }

        // Log out / closing the POS: the sales so far as a PDF, without waiting for the next text. The same
        // figures are not sent twice (log out and then close sends one).
        public async Task<bool> SendOnLeaveAsync(AppSettings settings, string token)
        {
            var state = LoadState(settings.TelegramChatId);
            DateTime now = DateTime.Now;
            DateTime today = BusinessDay.Of(now);
            string key = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var totals = ReadTotals(today);
            string dayFigures = key + "\n" + totals.Figures;

            if (!totals.HasActivity || dayFigures == state.LastLeaveFigures)
                return false;

            // the file name carries the time, so the day's reports can be told apart on the phone
            await SendPdfAsync(token, settings.TelegramChatId, today, totals,
                $"Sales_{key}_{now.ToString("HHmm", CultureInfo.InvariantCulture)}.pdf");

            state.LastLeaveFigures = dayFigures;
            SaveState(state);
            return true;
        }

        // The "Send Sales Now" button.
        // One message for the items that have just gone low. An item is told about once; when it is restocked it is
        // forgotten, so it can be told about again the next time it runs low. Returns true when a message was sent.
        public async Task<bool> SendLowStockAsync(AppSettings settings, string token, IReadOnlyList<LowStockItem> low)
        {
            var state = LoadState(settings.TelegramChatId);

            // restocked since: forget them
            bool changed = state.LowStockSent.RemoveAll(id => !low.Any(l => l.Id == id)) > 0;

            var fresh = low.Where(l => !state.LowStockSent.Contains(l.Id)).ToList();
            if (fresh.Count == 0)
            {
                if (changed)
                    SaveState(state);
                return false;
            }

            var body = new StringBuilder();
            foreach (var item in fresh)
            {
                body.Append(item.Name).Append("\n");
                body.Append("  Left:     ").Append(item.Left).Append("\n");
                body.Append("  Alert at: ").Append(item.Level).Append("\n");
            }

            await SendTextAsync(token, settings.TelegramChatId, "LOW STOCK", body.ToString());

            state.LowStockSent.AddRange(fresh.Select(f => f.Id));
            SaveState(state);
            return true;
        }

        public Task SendSalesNowAsync(AppSettings settings, string token)
        {
            DateTime now = DateTime.Now;
            DateTime today = BusinessDay.Of(now);
            return SendTextAsync(token, settings.TelegramChatId,
                Title(today, now.ToString("HH:mm", CultureInfo.InvariantCulture)), ReadTotals(today).Text);
        }

        // Two lines (one is too wide for a phone): the name, then "(15:00) 30 Nov".
        private static string Title(DateTime day, string tag) =>
            $"Gardenia Restaurant\n({tag}) {day.ToString("d MMM", CultureInfo.InvariantCulture)}";

        // -----------------------------
        // The figures
        // -----------------------------

        // HasActivity = false for a day with nothing on it.
        private Totals ReadTotals(DateTime day)
        {
            string date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            decimal sales = _paymentRepository.GetSalesTotalBySingleDate(date);
            int paidBills = _paymentRepository.GetPaidBillCountBySingleDate(date);
            decimal expenses = _expenseRepository.GetDeductibleTotalByDate(date);
            decimal stockPurchases = _expenseRepository.GetStockPurchaseTotalByDate(date);
            decimal kitchen = _billItemRepository.GetKitchenSalesTotal(date);
            var payments = _paymentRepository.GetPaymentBreakdownBySingleDate(date);
            var items = _billItemRepository.GetItemSalesReportBySingleDate(date);

            string figures = string.Join("|",
                new[] { FormattableString.Invariant($"{sales};{paidBills};{expenses};{stockPurchases}") }
                    .Concat(payments.Select(p => FormattableString.Invariant($"{p.PaymentMethod};{p.TotalAmount}")))
                    .Concat(items.Select(i => FormattableString.Invariant($"{i.Item};{i.QuantitySold};{i.TotalSales}"))));

            // ---- the text message
            decimal netSale = sales - expenses;                 // stock purchases are not taken off

            var text = new StringBuilder();
            text.Append('\n');                                  // a blank line under the title
            Row(text, "Total sales", Money(sales));
            Row(text, "Paid bills", paidBills.ToString(CultureInfo.InvariantCulture));
            if (expenses != 0)
                Row(text, "Expenses", Money(expenses));
            if (stockPurchases != 0)
                Row(text, "Stock purchases", Money(stockPurchases));
            Row(text, "Net sale", Money(netSale));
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
            return new Totals(netSale, expenses, kitchen, figures, text.ToString(), hasActivity);
        }

        // "x 3"; liquor is counted in ml, so "x 750 ml". No-break spaces keep it together when a name wraps.
        private static string Quantity(ItemSalesReport item)
        {
            const char together = (char)160;
            string quantity = item.QuantitySold.ToString("#,0.##", CultureInfo.InvariantCulture);
            return string.Equals(item.Unit, "ml", StringComparison.OrdinalIgnoreCase)
                ? $"x{together}{quantity}{together}ml"
                : $"x{together}{quantity}";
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
        private static async Task SendTextAsync(string token, long chatId, string title, string body)
        {
            var part = new StringBuilder(title).Append('\n');

            foreach (var line in body.TrimEnd('\n').Split('\n'))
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

        // The report PDF with a few lines under it, so the main figures show without opening the file.
        // Made in a temporary folder, so no daily report folder is needed.
        // label = "Final" for a daily report sent again because its figures changed.
        private async Task SendPdfAsync(string token, long chatId, DateTime day, Totals totals, string fileName,
            string? label = null)
        {
            string caption = label == null ? "" : label + "\n";
            caption += $"Net sale: {Money(totals.NetSale)}\n";
            if (totals.Expenses != 0)
                caption += $"Expenses: {Money(totals.Expenses)}\n";
            caption += $"Kitchen items: {Money(totals.Kitchen)}";

            string path = Path.Combine(Path.GetTempPath(), fileName);
            _dailyReportService.SaveReport(path, day);

            try
            {
                await TelegramClient.SendDocumentAsync(token, chatId, path, caption);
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
