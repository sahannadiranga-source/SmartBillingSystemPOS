using System;
using System.Globalization;

namespace POSGardenia.Models
{
    // One main item that is at or below its low-stock alert level.
    public class LowStockItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Left { get; set; } = "";    // "1 bottle + 120 ml"
        public string Level { get; set; } = "";   // "2 bottles"

        public override string ToString() => $"{Name} ({Left} left)";
    }

    // Writes stock amounts the way people say them.
    public static class LowStockText
    {
        // An amount in the item's own unit: "8 bottles + 20 ml", or "50 bottles" / "177 units" when there is no bottle / pack size.
        public static string Amount(decimal quantity, string unit, string? packName, decimal? packSize)
        {
            string packed = PackFormatter.Describe(quantity, unit, packName, packSize);
            if (packed != "" && packSize is > 0 && !PackFormatter.IsCountedInBottles(unit))
                return packed;

            return $"{quantity.ToString("0.##", CultureInfo.InvariantCulture)} {PackFormatter.Plural(unit, quantity)}";
        }

        // The alert level, in bottles / packs when the item has a size ("2 bottles"), else in its own unit ("1000 ml").
        public static string Level(decimal level, string unit, string? packName, decimal? packSize)
        {
            if (packSize is > 0 && !PackFormatter.IsCountedInBottles(unit))
            {
                decimal packs = level / packSize.Value;
                string name = string.IsNullOrWhiteSpace(packName) ? PackFormatter.PackNameFor(unit) : packName.Trim();
                return $"{packs.ToString("0.##", CultureInfo.InvariantCulture)} {PackFormatter.Plural(name, packs)}";
            }

            return $"{level.ToString("0.##", CultureInfo.InvariantCulture)} {PackFormatter.Plural(unit, level)}";
        }

        public static LowStockItem ToLowStockItem(StockItem item) => new()
        {
            Id = item.Id,
            Name = item.Name,
            Left = Amount(item.CurrentQuantity, item.TrackingUnit, item.PackName, item.PackSize),
            Level = Level(item.LowStockLevel ?? 0, item.TrackingUnit, item.PackName, item.PackSize)
        };
    }
}
