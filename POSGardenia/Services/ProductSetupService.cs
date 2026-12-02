using Microsoft.Data.Sqlite;
using POSGardenia.Data;
using POSGardenia.Models;
using System;

namespace POSGardenia.Services
{
    // Products and their "main item" (stock item). Products that share a main item share one stock:
    // a 750 ml bottle and its 100 / 50 / 25 ml shots all draw from the one "Arrack" main item (in ml).
    // A product and its main item are saved in ONE transaction, so a half-saved product can never
    // be left behind. Quantities are added on Inventory > Stock Items, not here.
    // (The kitchen flag is not set here: a product takes it from its category.
    //  The main item's bottle / pack size is set here with the product when the form asks for it.)
    public class ProductSetupService
    {
        private readonly StockService _stockService = new();
        private readonly StockItemRepository _stockItemRepository = new();
        private readonly ProductRepository _productRepository = new();

        // Creates a product linked to a main item (created if it does not exist yet, joined if it does).
        // A sub product such as "Arrack 50ml" -> main item "Arrack", 50 per sale.
        public void CreateTrackedProduct(
            string name, int categoryId, decimal price,
            string mainItemName, string unit, decimal unitsPerSale,
            bool setPackSize = false, decimal? packSize = null, bool allowUnitChange = false)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new Exception("Enter product name.");
            if (price < 0)
                throw new Exception("Prices cannot be negative.");
            if (unitsPerSale <= 0)
                throw new Exception("Stock used per sale must be greater than zero.");
            if (_productRepository.GetByName(name) != null)
                throw new Exception($"A product named '{name}' already exists.");

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            int stockItemId = ResolveMainItem(connection, transaction, mainItemName, unit, categoryId, allowUnitChange);
            ApplyPackSize(connection, transaction, stockItemId, unit, setPackSize, packSize);

            _productRepository.Add(connection, transaction, new Product
            {
                Name = name,
                CategoryId = categoryId,
                SellingPrice = price,
                IsActive = true,
                StockItemId = stockItemId,
                UnitsPerSale = unitsPerSale
            });

            transaction.Commit();
        }

        // Saves an edited product together with its stock link. mainItemName == null means
        // "not tracked": the link is removed and sales no longer touch stock.
        public void UpdateProduct(
            Product product, string? mainItemName, string unit, decimal unitsPerSale,
            bool setPackSize = false, decimal? packSize = null, bool allowUnitChange = false)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            if (mainItemName == null)
            {
                product.StockItemId = null;
                product.UnitsPerSale = null;
            }
            else
            {
                if (unitsPerSale <= 0)
                    throw new Exception("Stock used per sale must be greater than zero.");

                product.StockItemId = ResolveMainItem(connection, transaction, mainItemName, unit, product.CategoryId, allowUnitChange);
                product.UnitsPerSale = unitsPerSale;
                ApplyPackSize(connection, transaction, product.StockItemId.Value, unit, setPackSize, packSize);
            }

            _productRepository.Update(connection, transaction, product);

            transaction.Commit();
        }

        // Saves the main item's bottle / pack size (null removes it). Skipped when the form did not ask for it,
        // so a product saved without the field never changes the size. Items counted in bottles have none.
        private void ApplyPackSize(
            SqliteConnection connection, SqliteTransaction transaction,
            int stockItemId, string unit, bool setPackSize, decimal? packSize)
        {
            if (!setPackSize)
                return;

            if (packSize.HasValue && packSize.Value <= 0)
                throw new Exception("Per bottle/pack size must be greater than zero (or leave it blank).");

            if (packSize.HasValue && PackFormatter.IsCountedInBottles(unit))
                throw new Exception("Items counted in bottles do not need a bottle / pack size.");

            _stockItemRepository.UpdatePackSize(
                connection, transaction, stockItemId,
                packSize.HasValue ? PackFormatter.PackNameFor(unit.Trim()) : null,
                packSize);
        }

        // Finds the main item by name or creates it (with 0 stock). Joining an existing one requires
        // the same unit, otherwise quantities of different kinds would be mixed.
        private int ResolveMainItem(
            SqliteConnection connection, SqliteTransaction transaction,
            string mainItemName, string unit, int categoryId, bool allowUnitChange = false)
        {
            string name = mainItemName?.Trim() ?? "";
            if (name.Length == 0)
                throw new Exception("Enter the main item.");
            if (string.IsNullOrWhiteSpace(unit))
                throw new Exception("Enter the stock unit (for example ml, bottle, unit).");

            var existing = _stockItemRepository.GetByName(connection, transaction, name);
            if (existing != null)
            {
                string newUnit = unit.Trim();

                if (!string.Equals(existing.TrackingUnit, newUnit, StringComparison.OrdinalIgnoreCase))
                {
                    // only an administrator may change what an item is counted in
                    if (!allowUnitChange)
                        throw new Exception($"Main item '{existing.Name}' is counted in {existing.TrackingUnit}, not {newUnit}.");

                    _stockItemRepository.UpdateTrackingUnit(connection, transaction, existing.Id, newUnit);

                    // the bottle / pack size and the extra ml belong to the old unit: keep them only where they still make sense
                    bool bottles = PackFormatter.IsCountedInBottles(newUnit);
                    _stockItemRepository.UpdatePack(
                        connection, transaction, existing.Id,
                        bottles ? null : PackFormatter.PackNameFor(newUnit),
                        bottles ? null : existing.PackSize,
                        string.Equals(newUnit, "ml", StringComparison.OrdinalIgnoreCase) ? existing.ExtraPerPack : null);
                }

                return existing.Id;
            }

            return _stockService.CreateStockItem(
                connection, transaction,
                new StockItem { Name = name, CategoryId = categoryId, TrackingUnit = unit.Trim() },
                0, BusinessDay.Today);
        }
    }
}
