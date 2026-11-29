namespace POSGardenia.Models
{
    public class OpenBillDisplay
    {
        public int Id { get; set; }
        public string BillType { get; set; } = "";
        public string TableName { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public string Status { get; set; } = "";
        public decimal TotalAmount { get; set; }
        public decimal PaidAmount { get; set; }
        public string Remark { get; set; } = "";

        public decimal DueAmount => System.Math.Max(0, TotalAmount - PaidAmount);
        public bool IsPartiallyPaid => PaidAmount > 0;

        public string BillDate { get; set; } = "";
        public int DailyBillNumber { get; set; }

        public string VisibleBillNumber
        {
            get
            {
                if (string.IsNullOrWhiteSpace(BillDate) || DailyBillNumber <= 0)
                    return $"#{Id}";

                var compactDate = BillDate.Replace("-", "");
                return $"{compactDate}-{DailyBillNumber:D3}";
            }
        }

        // "Quick Sale", or the table's name for a table bill (the same as History and the receipt).
        public string TypeText => BillType == "TABLE" && !string.IsNullOrWhiteSpace(TableName) ? TableName : "Quick Sale";

        // The open-bill list in the POS cart: only the bill number and its type.
        public string DisplayText => $"{VisibleBillNumber} | {TypeText}";

        public string CardTitle
        {
            get
            {
                var tableText = string.IsNullOrWhiteSpace(TableName) ? "Quick Sale" : TableName;
                return tableText;
            }
        }

        // the card's title already says the type (the table's name or "Quick Sale")
        public string CardSubTitle => $"Bill No: {VisibleBillNumber}";
    }
}