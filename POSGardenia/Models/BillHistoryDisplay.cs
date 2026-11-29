using System.ComponentModel;

namespace POSGardenia.Models
{
    public class BillHistoryDisplay
    {
        [Browsable(false)]   // used by the code, not shown
        public int Id { get; set; }
        public string VisibleBillNumber { get; set; } = "";

        // One "Bill Type" column: the table's name for a table bill, "Quick Sale" for any other.
        public string BillTypeText => BillType == "TABLE" && !string.IsNullOrWhiteSpace(TableName) ? TableName : "Quick Sale";

        [Browsable(false)]
        public string BillType { get; set; } = "";
        [Browsable(false)]
        public string TableName { get; set; } = "";
        // The plain bill status (OPEN / PAID / VOID), used by the code; the table shows PaymentStatus as "Status".
        [Browsable(false)]
        public string Status { get; set; } = "";
        public string PaymentStatus { get; set; } = "";
        public decimal CashAmount { get; set; }
        public decimal CardAmount { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal DueAmount { get; set; }
        public string Remark { get; set; } = "";

        // the dates and times come last (right side of the table)
        public string CreatedAt { get; set; } = "";
        public string PaidAt { get; set; } = "";

        [Browsable(false)]   // repeats the columns already shown
        public string DisplayText => $"Bill No: {VisibleBillNumber} | {TableName} | {Status}";
    }
}
