using POSGardenia.Models;
using POSGardenia.Services;
using System.Collections.Generic;
using System.Linq;
using System;
namespace POSGardenia.Data
{
    public class BillItemRepository
    {
        private readonly StockService _stockService = new();

        // The line and its stock deduction are saved together, or not at all.
        public void Add(BillItem billItem)
        {
            try
            {
                if (billItem == null)
                    throw new Exception("Bill item is null.");

                using var connection = DatabaseHelper.GetConnection();
                connection.Open();
                using var transaction = connection.BeginTransaction();

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
            INSERT INTO BillItems
            (BillId, ProductId, UnitPrice, Quantity, Status, IsKitchenPrinted)
            VALUES
            (@billId, @productId, @unitPrice, @quantity, @status, @isKitchenPrinted);
            SELECT last_insert_rowid();";

                    command.Parameters.AddWithValue("@billId", billItem.BillId);
                    command.Parameters.AddWithValue("@productId", billItem.ProductId);
                    command.Parameters.AddWithValue("@unitPrice", billItem.UnitPrice);
                    command.Parameters.AddWithValue("@quantity", billItem.Quantity);
                    command.Parameters.AddWithValue("@status", billItem.Status ?? "ACTIVE");
                    command.Parameters.AddWithValue("@isKitchenPrinted", billItem.IsKitchenPrinted ? 1 : 0);

                    int billItemId = Convert.ToInt32(command.ExecuteScalar());

                    if ((billItem.Status ?? "ACTIVE") == "ACTIVE")
                        _stockService.RecordSale(connection, transaction, billItemId, billItem.ProductId, billItem.Quantity, BusinessDay.Today);
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                throw new Exception("Failed to add bill item. " + ex.Message, ex);
            }
        }

        public List<BillItemDisplay> GetByBillIdForDisplay(int billId)
        {
            var items = new List<BillItemDisplay>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT 
            bi.Id,
            p.Name,
            bi.UnitPrice,
            bi.Quantity,
            (bi.UnitPrice * bi.Quantity) as LineTotal,
            bi.Status,
            bi.IsKitchenPrinted
        FROM BillItems bi
        INNER JOIN Products p ON bi.ProductId = p.Id
        WHERE bi.BillId = @billId
          AND bi.Status <> 'CANCELLED'
        ORDER BY bi.Id;";

            command.Parameters.AddWithValue("@billId", billId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new BillItemDisplay
                {
                    Id = reader.GetInt32(0),
                    ProductName = reader.GetString(1),
                    UnitPrice = reader.GetDecimal(2),
                    Quantity = reader.GetDecimal(3),
                    LineTotal = reader.GetDecimal(4),
                    Status = reader.GetString(5),
                    IsKitchenPrinted = reader.GetInt32(6) == 1
                });
            }

            return items;
        }

        // ACTIVE-only variant used when loading an open bill into the POS cart, so the cart
        // total (and the default amount to pay) matches what the bill is actually charged.
        public List<BillItemDisplay> GetActiveByBillIdForDisplay(int billId)
        {
            var items = new List<BillItemDisplay>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT
            bi.Id,
            p.Name,
            bi.UnitPrice,
            bi.Quantity,
            (bi.UnitPrice * bi.Quantity) as LineTotal,
            bi.Status,
            bi.IsKitchenPrinted
        FROM BillItems bi
        INNER JOIN Products p ON bi.ProductId = p.Id
        WHERE bi.BillId = @billId
          AND bi.Status = 'ACTIVE'
        ORDER BY bi.Id;";

            command.Parameters.AddWithValue("@billId", billId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new BillItemDisplay
                {
                    Id = reader.GetInt32(0),
                    ProductName = reader.GetString(1),
                    UnitPrice = reader.GetDecimal(2),
                    Quantity = reader.GetDecimal(3),
                    LineTotal = reader.GetDecimal(4),
                    Status = reader.GetString(5),
                    IsKitchenPrinted = reader.GetInt32(6) == 1
                });
            }

            return items;
        }

        public decimal GetBillTotal(int billId)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT IFNULL(SUM(UnitPrice * Quantity), 0)
        FROM BillItems
        WHERE BillId = @billId
          AND Status = 'ACTIVE';";

            command.Parameters.AddWithValue("@billId", billId);

            var result = command.ExecuteScalar();
            return Convert.ToDecimal(result);
        }

        // Item sales are grouped by STOCK item (a liquor's bottle and shots together, in ml).
        // Products that are not tracked in stock keep their own row. A bill counts on the day of its first payment.
        // dateFilter is a SQL condition on pay.FirstPaidAt.
        private List<ItemSalesReport> QueryItemSales(string dateFilter, Action<Microsoft.Data.Sqlite.SqliteCommand> addParameters)
        {
            var items = new List<ItemSalesReport>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = $@"
                SELECT
                    CASE WHEN si.Id IS NOT NULL AND p.UnitsPerSale > 0 THEN si.Name ELSE p.Name END AS ItemName,
                    CASE WHEN si.Id IS NOT NULL AND p.UnitsPerSale > 0 THEN si.TrackingUnit ELSE '' END AS Unit,
                    IFNULL(SUM(CASE WHEN si.Id IS NOT NULL AND p.UnitsPerSale > 0
                                    THEN bi.Quantity * p.UnitsPerSale
                                    ELSE bi.Quantity END), 0) AS QuantitySold,
                    IFNULL(SUM(bi.UnitPrice * bi.Quantity), 0) AS TotalSales,
                    si.PackName,
                    si.PackSize,
                    c.Name AS CategoryName
                FROM BillItems bi
                INNER JOIN Products p ON bi.ProductId = p.Id
                INNER JOIN Categories c ON c.Id = p.CategoryId
                LEFT JOIN StockItems si ON si.Id = p.StockItemId AND si.IsDeleted = 0
                INNER JOIN (SELECT BillId, MIN(PaidAt) AS FirstPaidAt FROM Payments GROUP BY BillId) pay ON bi.BillId = pay.BillId
                WHERE bi.Status = 'ACTIVE'
                  AND {dateFilter}
                GROUP BY c.Id, CASE WHEN si.Id IS NOT NULL AND p.UnitsPerSale > 0 THEN 'S' || si.Id ELSE 'P' || p.Id END
                ORDER BY TotalSales DESC;";

            addParameters(command);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new ItemSalesReport
                {
                    Item = reader.GetString(0),
                    Unit = reader.GetString(1),
                    QuantitySold = reader.GetDecimal(2),
                    TotalSales = reader.GetDecimal(3),
                    PackName = reader.IsDBNull(4) ? null : reader.GetString(4),
                    PackSize = reader.IsDBNull(5) ? null : reader.GetDecimal(5),
                    Category = reader.GetString(6)
                });
            }

            // category by category, the biggest seller first; inside a category the biggest item first
            var grouped = new List<ItemSalesReport>();
            foreach (var category in items.GroupBy(i => i.Category).OrderByDescending(g => g.Sum(i => i.TotalSales)))
            {
                string heading = $"{category.Key}   -   {category.Sum(i => i.TotalSales):#,0.00}";
                foreach (var item in category.OrderByDescending(i => i.TotalSales))
                {
                    item.CategoryHeading = heading;
                    grouped.Add(item);
                }
            }

            return grouped;
        }

        public List<ItemSalesReport> GetTodayItemSalesReport()
        {
            return QueryItemSales($"{BusinessDay.Sql("pay.FirstPaidAt")} = {BusinessDay.SqlToday}", _ => { });
        }

        // Kitchen items of a bill (active lines only). pendingOnly = just the ones not yet sent to the kitchen.
        public List<BillItemDisplay> GetPendingKitchenItemsByBillId(int billId, bool pendingOnly = true)
        {
            var items = new List<BillItemDisplay>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT 
            bi.Id,
            p.Name,
            bi.UnitPrice,
            bi.Quantity,
            (bi.UnitPrice * bi.Quantity) as LineTotal,
            bi.Status,
            bi.IsKitchenPrinted
        FROM BillItems bi
        INNER JOIN Products p ON bi.ProductId = p.Id
        WHERE bi.BillId = @billId
          AND bi.Status = 'ACTIVE'
          AND p.IsKitchenItem = 1
          AND (@pendingOnly = 0 OR bi.IsKitchenPrinted = 0)
        ORDER BY bi.Id;";

            command.Parameters.AddWithValue("@billId", billId);
            command.Parameters.AddWithValue("@pendingOnly", pendingOnly ? 1 : 0);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new BillItemDisplay
                {
                    Id = reader.GetInt32(0),
                    ProductName = reader.GetString(1),
                    UnitPrice = reader.GetDecimal(2),
                    Quantity = reader.GetDecimal(3),
                    LineTotal = reader.GetDecimal(4),
                    Status = reader.GetString(5),
                    IsKitchenPrinted = reader.GetInt32(6) == 1
                });
            }

            return items;
        }

        // The cashier chose "No KOT": the lines count as handled, without a ticket number or sent time.
        public void MarkKitchenItemsSkipped(List<int> billItemIds)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            foreach (int id in billItemIds)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE BillItems SET IsKitchenPrinted = 1 WHERE Id = @id;";
                command.Parameters.AddWithValue("@id", id);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        // What the kitchen items sold for on a business day (same bills as the Items Sold report).
        public decimal GetKitchenSalesTotal(string reportDate)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = $@"
                SELECT IFNULL(SUM(bi.UnitPrice * bi.Quantity), 0)
                FROM BillItems bi
                INNER JOIN Products p ON bi.ProductId = p.Id
                INNER JOIN (SELECT BillId, MIN(PaidAt) AS FirstPaidAt FROM Payments GROUP BY BillId) pay ON bi.BillId = pay.BillId
                WHERE bi.Status = 'ACTIVE'
                  AND p.IsKitchenItem = 1
                  AND {BusinessDay.Sql("pay.FirstPaidAt")} = date(@reportDate);";
            command.Parameters.AddWithValue("@reportDate", reportDate);

            return Convert.ToDecimal(command.ExecuteScalar());
        }

        // True when this bill already sent kitchen items (so the next ticket is an add-on).
        public bool HasSentKitchenItems(int billId)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT 1
        FROM BillItems bi
        INNER JOIN Products p ON bi.ProductId = p.Id
        WHERE bi.BillId = @billId
          AND bi.Status = 'ACTIVE'
          AND p.IsKitchenItem = 1
          AND bi.IsKitchenPrinted = 1
          AND bi.KotSentAt IS NOT NULL
        LIMIT 1;";
            command.Parameters.AddWithValue("@billId", billId);

            return command.ExecuteScalar() != null;
        }

        // The next kitchen ticket number: 1 for the first ticket of the day, then 2, 3 ...
        // A number is only used up once its ticket is recorded as sent, so a failed print leaves no gap.
        public int GetNextKotNumber()
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            // the kitchen numbers start again at 1 with each business day
            command.CommandText = $"SELECT IFNULL(MAX(KotNo), 0) FROM BillItems WHERE {BusinessDay.Sql("KotSentAt")} = @today;";
            command.Parameters.AddWithValue("@today", BusinessDay.Today.ToString("yyyy-MM-dd"));

            return Convert.ToInt32(command.ExecuteScalar()) + 1;
        }

        // The ticket numbers this bill's kitchen items were sent on (for a reprint).
        public List<int> GetKotNumbersForBill(int billId)
        {
            var numbers = new List<int>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT DISTINCT KotNo FROM BillItems
        WHERE BillId = @billId AND Status = 'ACTIVE' AND KotNo IS NOT NULL
        ORDER BY KotNo;";
            command.Parameters.AddWithValue("@billId", billId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
                numbers.Add(reader.GetInt32(0));

            return numbers;
        }

        // Marks exactly these bill lines as sent to the kitchen on ticket kotNo (only ever called after the ticket printed).
        public void MarkKitchenItemsSent(List<int> billItemIds, int kotNo)
        {
            if (billItemIds == null || billItemIds.Count == 0)
                return;

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            string sentAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            foreach (int id in billItemIds)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE BillItems SET IsKitchenPrinted = 1, KotSentAt = @sentAt, KotNo = @kotNo WHERE Id = @id AND IsKitchenPrinted = 0;";
                command.Parameters.AddWithValue("@id", id);
                command.Parameters.AddWithValue("@kotNo", kotNo);
                command.Parameters.AddWithValue("@sentAt", sentAt);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public List<ItemSalesReport> GetItemSalesReportByDateRange(string fromDate, string toDate)
        {
            try
            {
                return QueryItemSales(
                    $"{BusinessDay.Sql("pay.FirstPaidAt")} >= date(@fromDate) AND {BusinessDay.Sql("pay.FirstPaidAt")} <= date(@toDate)",
                    command =>
                    {
                        command.Parameters.AddWithValue("@fromDate", fromDate);
                        command.Parameters.AddWithValue("@toDate", toDate);
                    });
            }
            catch (Exception ex)
            {
                throw new Exception("Failed to get item sales report by date range. " + ex.Message, ex);
            }
        }

        public List<ItemSalesReport> GetItemSalesReportBySingleDate(string reportDate)
        {
            try
            {
                return QueryItemSales(
                    $"{BusinessDay.Sql("pay.FirstPaidAt")} = date(@reportDate)",
                    command => command.Parameters.AddWithValue("@reportDate", reportDate));
            }
            catch (Exception ex)
            {
                throw new Exception("Failed to get item sales report by date. " + ex.Message, ex);
            }
        }

        public List<ReceiptLine> GetReceiptLinesByBillId(int billId)
        {
            try
            {
                var lines = new List<ReceiptLine>();

                using var connection = DatabaseHelper.GetConnection();
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = @"
            SELECT 
                p.Name,
                bi.Quantity,
                bi.UnitPrice
            FROM BillItems bi
            INNER JOIN Products p ON bi.ProductId = p.Id
            WHERE bi.BillId = @billId
              AND bi.Status = 'ACTIVE'
            ORDER BY bi.Id;";

                command.Parameters.AddWithValue("@billId", billId);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    lines.Add(new ReceiptLine
                    {
                        ProductName = reader.GetString(0),
                        Quantity = reader.GetDecimal(1),
                        UnitPrice = reader.GetDecimal(2)
                    });
                }

                return lines;
            }
            catch (Exception ex)
            {
                throw new Exception("Failed to load receipt lines. " + ex.Message, ex);
            }
        }

        // Takes one line off an open bill for good: it stops counting everywhere (bill total, receipt, kitchen,
        // reports, history) and its stock goes back. Refused when the customer has already paid more than the
        // bill would be without it (that would need a refund).
        public void CancelItem(int billItemId)
        {
            try
            {
                using var connection = DatabaseHelper.GetConnection();
                connection.Open();
                using var transaction = connection.BeginTransaction();

                int billId;
                decimal lineTotal;
                using (var look = connection.CreateCommand())
                {
                    look.Transaction = transaction;
                    look.CommandText = @"
                        SELECT bi.BillId, bi.UnitPrice * bi.Quantity, bi.Status, b.Status
                        FROM BillItems bi
                        INNER JOIN Bills b ON b.Id = bi.BillId
                        WHERE bi.Id = @id;";
                    look.Parameters.AddWithValue("@id", billItemId);

                    using var reader = look.ExecuteReader();
                    if (!reader.Read())
                        throw new InvalidOperationException("That item was not found on the bill.");

                    billId = reader.GetInt32(0);
                    lineTotal = reader.GetDecimal(1);

                    // already removed: nothing more to do
                    if (reader.GetString(2) != "ACTIVE")
                        return;

                    if (reader.GetString(3) != "OPEN")
                        throw new InvalidOperationException("Items can only be removed from an open bill.");
                }

                decimal billTotal;
                decimal paid;
                using (var sums = connection.CreateCommand())
                {
                    sums.Transaction = transaction;
                    sums.CommandText = @"
                        SELECT
                            IFNULL((SELECT SUM(UnitPrice * Quantity) FROM BillItems WHERE BillId = @billId AND Status = 'ACTIVE'), 0),
                            IFNULL((SELECT SUM(Amount) FROM Payments WHERE BillId = @billId), 0);";
                    sums.Parameters.AddWithValue("@billId", billId);

                    using var reader = sums.ExecuteReader();
                    reader.Read();
                    billTotal = reader.GetDecimal(0);
                    paid = reader.GetDecimal(1);
                }

                if (paid > billTotal - lineTotal + 0.01m)
                    throw new InvalidOperationException(
                        $"This item cannot be removed: {paid:F2} is already paid on this bill, and without it the bill would be {billTotal - lineTotal:F2}.");

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
            UPDATE BillItems
            SET Status = 'CANCELLED'
            WHERE Id = @id;";

                    command.Parameters.AddWithValue("@id", billItemId);
                    command.ExecuteNonQuery();
                }

                // Puts the stock back (does nothing for untracked products or an already-reversed line).
                _stockService.ReverseSale(connection, transaction, billItemId, BusinessDay.Today);

                transaction.Commit();
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception("Failed to cancel bill item. " + ex.Message, ex);
            }
        }

    }
}