using Microsoft.Data.Sqlite;
using POSGardenia.Data;
using POSGardenia.Models;
using System;
using System.Collections.Generic;

namespace POSGardenia.Services
{
    // What to delete. The first three are what HAPPENED (sales, expenses, stock history); the last three are the SETUP.
    public record ClearOptions(bool Sales, bool Expenses, bool StockHistory, bool Products, bool StockItems, bool Categories)
    {
        public bool Any => Sales || Expenses || StockHistory || Products || StockItems || Categories;

        // One choice needs another: products are used by bills, categories by products, stock items by the stock history.
        public ClearOptions WithDependencies()
        {
            bool products = Products || Categories;
            bool sales = Sales || products;
            bool history = StockHistory || StockItems;
            return this with { Products = products, Sales = sales, StockHistory = history };
        }

        public List<string> Describe()
        {
            var lines = new List<string>();
            if (Sales) lines.Add("All bills and payments");
            if (Expenses) lines.Add("All expenses");
            if (StockHistory) lines.Add("All stock movements and counts (stock goes to 0)");
            if (Products) lines.Add("All products");
            if (StockItems) lines.Add("All stock items");
            if (Categories) lines.Add("All categories");
            return lines;
        }
    }

    // Starts the program fresh before going live: deletes what was chosen and keeps the rest.
    // Tables, users and settings are never touched.
    public static class TestDataService
    {
        // All or nothing.
        public static void Clear(ClearOptions requested)
        {
            var o = requested.WithDependencies();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var emptied = new List<string>();

            // children before parents: the foreign keys are on
            if (o.StockHistory)
            {
                Run(connection, transaction, "DELETE FROM StockMovements;");
                Run(connection, transaction, "DELETE FROM StockOpeningCounts;");
                emptied.Add("StockMovements");
                emptied.Add("StockOpeningCounts");
            }

            if (o.Sales)
            {
                // the stock those sales took out goes back (when the whole history is not being cleared anyway)
                if (!o.StockHistory)
                    Run(connection, transaction, "DELETE FROM StockMovements WHERE BillItemId IS NOT NULL;");

                Run(connection, transaction, "DELETE FROM Payments;");
                Run(connection, transaction, "DELETE FROM BillItems;");
                Run(connection, transaction, "DELETE FROM Bills;");
                emptied.AddRange(new[] { "Payments", "BillItems", "Bills" });
            }

            if (o.Expenses)
            {
                Run(connection, transaction, "DELETE FROM Expenses;");
                emptied.Add("Expenses");
            }

            if (o.Products)
            {
                Run(connection, transaction, "DELETE FROM Products;");
                emptied.Add("Products");
            }

            if (o.StockItems)
            {
                // products that are kept simply stop being linked to a stock item
                Run(connection, transaction, "UPDATE Products SET StockItemId = NULL, UnitsPerSale = NULL;");
                Run(connection, transaction, "DELETE FROM StockItems;");
                emptied.Add("StockItems");
            }

            if (o.Categories)
            {
                Run(connection, transaction, "UPDATE StockItems SET CategoryId = NULL;");
                Run(connection, transaction, "DELETE FROM Categories;");
                emptied.Add("Categories");
            }

            // the quantity of each remaining stock item always equals its movements
            if ((o.Sales || o.StockHistory) && !o.StockItems)
            {
                Run(connection, transaction,
                    @"UPDATE StockItems
                      SET CurrentQuantity = IFNULL((SELECT SUM(m.QuantityChange) FROM StockMovements m WHERE m.StockItemId = StockItems.Id), 0);");
            }

            // ids start again from 1 in what was emptied
            if (emptied.Count > 0)
            {
                string names = "'" + string.Join("', '", emptied) + "'";
                Run(connection, transaction, $"DELETE FROM sqlite_sequence WHERE name IN ({names});");
            }

            transaction.Commit();
        }

        // Deletes chosen bills for good, as if they never happened: their items, payments and stock movements go,
        // and the stock they used comes back. All or nothing.
        public static void DeleteBills(IReadOnlyCollection<int> billIds)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var touchedStock = new HashSet<int>();

            foreach (int billId in billIds)
            {
                var movements = new List<(int StockItemId, string Date, decimal Change)>();
                using (var read = connection.CreateCommand())
                {
                    read.Transaction = transaction;
                    read.CommandText = @"
                        SELECT m.StockItemId, m.MovementDate, m.QuantityChange
                        FROM StockMovements m
                        INNER JOIN BillItems bi ON bi.Id = m.BillItemId
                        WHERE bi.BillId = @bill;";
                    read.Parameters.AddWithValue("@bill", billId);

                    using var reader = read.ExecuteReader();
                    while (reader.Read())
                        movements.Add((reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2)));
                }

                foreach (var movement in movements)
                {
                    touchedStock.Add(movement.StockItemId);
                    KeepLaterCountTrue(connection, transaction, movement.StockItemId, movement.Date, movement.Change);
                }

                Run(connection, transaction,
                    "DELETE FROM StockMovements WHERE BillItemId IN (SELECT Id FROM BillItems WHERE BillId = @bill);", ("@bill", billId));
                Run(connection, transaction, "DELETE FROM Payments WHERE BillId = @bill;", ("@bill", billId));
                Run(connection, transaction, "DELETE FROM BillItems WHERE BillId = @bill;", ("@bill", billId));
                Run(connection, transaction, "DELETE FROM Bills WHERE Id = @bill;", ("@bill", billId));
            }

            foreach (int stockItemId in touchedStock)
            {
                Run(connection, transaction,
                    "UPDATE StockItems SET CurrentQuantity = IFNULL((SELECT SUM(QuantityChange) FROM StockMovements WHERE StockItemId = @item), 0) WHERE Id = @item;",
                    ("@item", stockItemId));
            }

            transaction.Commit();
        }

        // A shelf counted by hand AFTER the deleted sale already showed what was really there. Removing the sale must
        // not change that: the first later count takes over the removed quantity, and its saved Difference follows.
        private static void KeepLaterCountTrue(
            SqliteConnection connection, SqliteTransaction transaction, int stockItemId, string movementDate, decimal change)
        {
            int countId;
            string countDate;

            using (var find = connection.CreateCommand())
            {
                find.Transaction = transaction;
                find.CommandText = @"
                    SELECT Id, CountDate FROM StockOpeningCounts
                    WHERE StockItemId = @item AND CountDate > @date
                    ORDER BY CountDate LIMIT 1;";
                find.Parameters.AddWithValue("@item", stockItemId);
                find.Parameters.AddWithValue("@date", movementDate);

                using var reader = find.ExecuteReader();
                if (!reader.Read())
                    return;

                countId = reader.GetInt32(0);
                countDate = reader.GetString(1);
            }

            Run(connection, transaction,
                @"INSERT INTO StockMovements (StockItemId, MovementDate, MovementType, QuantityChange, BillItemId, Note, CreatedAt)
                  VALUES (@item, @date, @type, @change, NULL, 'Deleted bill', @now);",
                ("@item", stockItemId), ("@date", countDate), ("@type", StockMovementTypes.OpeningCount),
                ("@change", change), ("@now", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));

            Run(connection, transaction,
                "UPDATE StockOpeningCounts SET PreviousClose = PreviousClose - @change, Difference = Difference + @change WHERE Id = @id;",
                ("@change", change), ("@id", countId));
        }

        private static void Run(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] values)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            foreach (var (name, value) in values)
                command.Parameters.AddWithValue(name, value);
            command.ExecuteNonQuery();
        }
    }
}
