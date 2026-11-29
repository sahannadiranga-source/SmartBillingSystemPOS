using System;

namespace POSGardenia.Services
{
    // The trading day. A pub that stays open past midnight does not want the sales after 00:00 counted as the next
    // day, so the day does not end at midnight but at a set time ("Day ends at" in Settings, 05:00 by default).
    // A sale at 01:30 belongs to the day that started the evening before.
    //
    // Everything that decides "which day is this?" (bill numbers, payments, reports, expenses, stock) uses this class.
    public static class BusinessDay
    {
        public const string DefaultEnds = "05:00";

        private static TimeSpan _ends = TimeSpan.FromHours(5);

        // The time of day when one business day ends and the next begins.
        public static TimeSpan Ends => _ends;

        // Called when the settings are loaded or saved. A missing or wrong value falls back to 05:00.
        public static void Configure(string? text)
        {
            _ends = TryParse(text, out var parsed) ? parsed : TimeSpan.FromHours(5);
        }

        // Accepts HH:mm from 00:00 to 11:59 (00:00 = the day ends at midnight, like a normal calendar day).
        public static bool TryParse(string? text, out TimeSpan ends)
        {
            ends = default;

            if (!TimeSpan.TryParse(text?.Trim(), out var value))
                return false;

            if (value < TimeSpan.Zero || value >= TimeSpan.FromHours(12))
                return false;

            ends = new TimeSpan(value.Hours, value.Minutes, 0);
            return true;
        }

        // The business day (a date) a moment belongs to.
        public static DateTime Of(DateTime moment) => (moment - _ends).Date;

        // The business day it is right now.
        public static DateTime Today => Of(DateTime.Now);

        // SQLite: the business day of a stored date-time column, e.g. Sql("PaidAt") = date(PaidAt, '-300 minutes').
        public static string Sql(string column) => $"date({column}, '-{(int)_ends.TotalMinutes} minutes')";

        // SQLite: the business day it is right now.
        public static string SqlToday => $"date('now', 'localtime', '-{(int)_ends.TotalMinutes} minutes')";
    }
}
