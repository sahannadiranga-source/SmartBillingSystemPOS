using System;

namespace POSGardenia.Models
{
    public class Expense
    {
        [System.ComponentModel.Browsable(false)]
        public int Id { get; set; }
        public string ExpenseDate { get; set; } = "";
        [System.ComponentModel.Browsable(false)]
        public string Description { get; set; } = "";

        // What the table shows: without the "Stock purchase:" wording, since the Type column already says it.
        public string ShownDescription =>
            IsStockPurchase && Description.StartsWith("Stock purchase:", StringComparison.OrdinalIgnoreCase)
                ? Description.Substring("Stock purchase:".Length).Trim()
                : Description;

        // Shown in the Expenses table: normal expenses and stock purchases are told apart here.
        public string Type => IsStockPurchase ? "Stock purchase" : "Expense";

        public decimal Amount { get; set; }
        public DateTime CreatedAt { get; set; }

        // True for the money spent buying stock: shown with the day's expenses, not deducted from Net Sales.
        [System.ComponentModel.Browsable(false)]
        public bool IsStockPurchase { get; set; }
    }
}