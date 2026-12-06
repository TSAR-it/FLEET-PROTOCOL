using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class ShipyardDefinition
    {
        public string id;
        public int budget;
        public int warehouse;
        public int cycleMinutes;
    }

    [Serializable]
    public sealed class ShipyardStockEntry
    {
        public string id;
        public int quantity;
        public int sales;
        public float price;
        public float demand;
        public float supply;

        internal ShipyardStockEntry Copy() => (ShipyardStockEntry)MemberwiseClone();
    }

    public sealed partial class Campaign
    {
        private Dictionary<string, MarketArticle> shipyardArticles;
        public int ProductionCycle => state.productionCycle;
        public int ProductionMinutesRemaining =>
            catalog.yard.cycleMinutes - state.productionMinutes;
        public bool HasProduction => catalog?.yard != null;

        public int ShipStock(FleetHull hull) =>
            HasProduction ? Stock(hull.id).quantity : int.MaxValue;

        public int ModuleStock(ModuleOption module) =>
            HasProduction ? Stock(module.id).quantity : int.MaxValue;

        public int ShipPrice(FleetHull hull) => GetMarketPrice(hull.id, hull.price);

        public int ModulePrice(ModuleOption module) => GetMarketPrice(module.id, module.price);

        public bool WaitForProduction()
        {
            if (!HasProduction || active != null)
                return false;
            RunProduction(ProductionMinutesRemaining);
            return true;
        }

        private void InitializeProduction()
        {
            if (!HasProduction)
                return;
            shipyardArticles = catalog
                .variants.Where(hull => hull.sold)
                .ToDictionary(
                    hull => hull.id,
                    hull => new MarketArticle(hull.price, hull.productionCost)
                );
            foreach (ModuleOption module in catalog.variants.SelectMany(hull => hull.refit.modules))
                if (module.market)
                    shipyardArticles.TryAdd(
                        module.id,
                        new MarketArticle(module.price, module.productionCost)
                    );
            var existing = (state.yardStock ?? Array.Empty<ShipyardStockEntry>())
                .Where(entry => entry != null && shipyardArticles.ContainsKey(entry.id))
                .ToDictionary(entry => entry.id);
            state.yardStock = shipyardArticles
                .Select(item =>
                    existing.TryGetValue(item.Key, out var saved)
                        ? saved
                        : new ShipyardStockEntry { id = item.Key, price = item.Value.Price }
                )
                .ToArray();

            if (existing.Count == 0)
                StockOpeningWarehouse();
        }

        private void StockOpeningWarehouse()
        {
            int remaining = catalog.yard.warehouse;
            // Inventory carried over when an older campaign first opens the shipyard.
            foreach (ShipyardStockEntry entry in state.yardStock)
            {
                MarketArticle article = shipyardArticles[entry.id];
                int initial =
                    catalog.Find(entry.id) == null ? 12
                    : article.Price <= 30 ? 3
                    : 1;
                entry.quantity = Math.Min(initial, remaining / article.Cost);
                remaining -= entry.quantity * article.Cost;
            }
        }

        private ShipyardStockEntry Stock(string id) =>
            Array.Find(state.yardStock, entry => entry.id == id);

        private int GetMarketPrice(string id, int basePrice) =>
            HasProduction && Stock(id) is ShipyardStockEntry item
                ? Math.Max(1, (int)MathF.Round(item.price))
                : basePrice;

        private void CompletePurchase(string id)
        {
            if (!HasProduction)
                return;
            var entry = Stock(id);
            entry.quantity--;
            entry.sales++;
        }

        private void RunProduction(int elapsedMinutes)
        {
            if (!HasProduction)
                return;

            state.productionMinutes += elapsedMinutes;
            while (state.productionMinutes >= catalog.yard.cycleMinutes)
            {
                state.productionMinutes -= catalog.yard.cycleMinutes;
                state.productionCycle++;
                int warehouse = catalog.yard.warehouse;
                foreach (ShipyardStockEntry entry in state.yardStock)
                {
                    MarketArticle article = shipyardArticles[entry.id];
                    entry.demand = (entry.demand + entry.sales) * 0.5f;
                    entry.supply = (entry.supply + entry.quantity) * 0.5f;
                    float imbalance =
                        (entry.demand - entry.supply) / (entry.demand + entry.supply + 0.01f);
                    float target = article.Price * (1 + 0.30f * imbalance);
                    entry.price += 0.15f * (target - entry.price);
                    entry.sales = 0;
                    warehouse -= entry.quantity * article.Cost;
                }

                int budget = catalog.yard.budget;
                uint random = unchecked(0xd0e9c48fu + (uint)state.productionCycle * 0x9e3779b9u);
                while (budget > 0 && warehouse > 0)
                {
                    var available = state
                        .yardStock.Where(entry =>
                            shipyardArticles[entry.id].Cost <= Math.Min(budget, warehouse)
                        )
                        .ToArray();
                    if (available.Length == 0)
                        break;
                    random = unchecked(random * 1664525u + 1013904223u);
                    var chosen = available[(int)((random >> 8) % (uint)available.Length)];
                    int cost = shipyardArticles[chosen.id].Cost;
                    chosen.quantity++;
                    budget -= cost;
                    warehouse -= cost;
                }
            }
        }

        private readonly struct MarketArticle
        {
            internal MarketArticle(int price, int cost)
            {
                Price = price;
                Cost = Math.Max(1, cost);
            }

            internal int Price { get; }
            internal int Cost { get; }
        }
    }
}
