using System;
using System.Globalization;

namespace POSGardenia.Services
{
    // The trading day. A pub that stays open past midnight does not want the sales after 00:00 counted as the next
    // day, so the day does not end at midnight but at a set time ("Day ends at" in Settings, 05:00 by default).
    // With a morning time, a sale at 01:30 belongs to the day that started the evening before.
    // With a time from 12:00 on, the day ends on its own date and later sales belong to the next day.
    //
    // Everything that decides "which day is this?" (bill numbers, payments, reports, expenses, stock) uses this class.
    public static class BusinessDay
    {
        public const string DefaultEnds = "05:00";

        private static TimeSpan _ends = TimeSpan.FromHours(5);

        // The time of day when one business day ends and the next begins.
        public static TimeSpan Ends => _ends;

        // How far the end of a day is from the midnight after it: 05:00 = +5 hours, 21:00 = -3 hours.
        private static TimeSpan Shift => _ends < TimeSpan.FromHours(12) ? _ends : _ends - TimeSpan.FromHours(24);

        // Called when the settings are loaded or saved. A missing or wrong value falls back to 05:00.
        public static void Configure(string? text)
        {
            _ends = TryParse(text, out var parsed) ? parsed : TimeSpan.FromHours(5);
        }

        // Accepts HH:mm from 00:00 to 23:59 (00:00 = the day ends at midnight, like a normal calendar day).
        public static bool TryParse(string? text, out TimeSpan ends)
        {
            ends = default;

            if (!TimeSpan.TryParse(text?.Trim(), out var value))
                return false;

            if (value < TimeSpan.Zero || value >= TimeSpan.FromHours(24))
                return false;

            ends = new TimeSpan(value.Hours, value.Minutes, 0);
            return true;
        }

        // The business day (a date) a moment belongs to.
        public static DateTime Of(DateTime moment) => (moment - Shift).Date;

        // The moment a business day ends.
        public static DateTime EndOf(DateTime day) => day.Date.AddDays(1) + Shift;

        // The business day it is right now.
        public static DateTime Today => Of(DateTime.Now);

        // SQLite: moves a time so that its date is the business day, e.g. '-300 minutes' or '+180 minutes'.
        private static string SqlShift =>
            (-(int)Shift.TotalMinutes).ToString("+0;-0;+0", CultureInfo.InvariantCulture) + " minutes";

        // SQLite: the business day of a stored date-time column, e.g. Sql("PaidAt") = date(PaidAt, '-300 minutes').
        public static string Sql(string column) => $"date({column}, '{SqlShift}')";

        // SQLite: the business day it is right now.
        public static string SqlToday => $"date('now', 'localtime', '{SqlShift}')";
    }
}
