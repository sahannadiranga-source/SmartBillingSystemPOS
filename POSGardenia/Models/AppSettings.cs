namespace POSGardenia.Models
{
    public class AppSettings
    {
        public string ReceiptPrinterName { get; set; } = "";

        // Printer for kitchen tickets; blank = use the receipt printer.
        public string KitchenPrinterName { get; set; } = "";
        public string BackupFolderPath { get; set; } = "";
        public int BackupIntervalMinutes { get; set; } = 15;

        public string DailyReportFolderPath { get; set; } = "";

        // The business day does not end at midnight but at this time (see Services/BusinessDay).
        // The daily report is made then, and saved in the folder above.
        public string BusinessDayEnds { get; set; } = "05:00";

        // The time the shop opens. The Telegram "sales so far" texts are counted from it (see TelegramReportService).
        public string ShopOpens { get; set; } = "10:00";

        // Touch screens: show the on-screen keyboard / keypad when a text field is tapped.
        public bool UseOnScreenKeyboard { get; set; } = true;

        // Second screen for the customer: shows the items and the total (only when a second screen is connected).
        public bool CustomerDisplayEnabled { get; set; } = true;

        // After Pay Now: ask whether a receipt is wanted (some customers do not need one).
        public bool AskBeforePrintingReceipt { get; set; } = true;

        // Before a kitchen order is printed: ask whether it is wanted.
        public bool AskBeforeSendingKot { get; set; } = true;

        // Telegram reports to the owner. The token is stored encrypted (see TelegramClient).
        public bool TelegramEnabled { get; set; }
        public string TelegramToken { get; set; } = "";
        public long TelegramChatId { get; set; }
        public string TelegramChatName { get; set; } = "";

        // "Sales so far" message every this many hours; 0 = only the daily report.
        public int TelegramUpdateHours { get; set; } = 3;
    }
}