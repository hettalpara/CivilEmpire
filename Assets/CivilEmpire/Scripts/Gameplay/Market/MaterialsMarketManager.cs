using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Market
{
    public readonly struct InventoryUpdatedEvent : IGameEvent { }
    public readonly struct MarketPricesUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class MaterialListing
    {
        public MaterialType material;
        public string unitName;
        public double baseUnitPrice;
        public double currentUnitPrice;
        public int marketStock;
    }

    [Serializable]
    public sealed class SupplierProfile
    {
        public string supplierId;
        public string name;
        public float priceMultiplier;
        public float bulkDiscountPercent;
        public int bulkThresholdUnits;
    }

    /// <summary>
    /// 11 construction materials marketplace with 4 suppliers, dynamic price ticks, and inventory ledger.
    /// </summary>
    public sealed class MaterialsMarketManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float priceRefreshSeconds = 45f;

        private readonly Dictionary<MaterialType, MaterialListing> _catalog = new();
        private readonly Dictionary<MaterialType, int> _inventory = new();
        private readonly List<SupplierProfile> _suppliers = new();
        private float _priceTimer;

        public IReadOnlyDictionary<MaterialType, MaterialListing> Catalog => _catalog;
        public IReadOnlyList<SupplierProfile> Suppliers => _suppliers;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            SeedMarket();
        }

        private void Update()
        {
            _priceTimer += Time.deltaTime;
            if (_priceTimer >= priceRefreshSeconds)
            {
                _priceTimer = 0f;
                FluctuatePrices();
            }
        }

        public int GetQuantity(MaterialType material)
        {
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return 9999;
            return _inventory.TryGetValue(material, out int qty) ? qty : 0;
        }

        public Dictionary<MaterialType, int> GetInventorySnapshot()
        {
            var copy = new Dictionary<MaterialType, int>();
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                copy[mat] = GetRawQuantity(mat);
            }
            return copy;
        }

        public bool TryBuyMaterialWithTransport(MaterialType material, int quantity, string supplierId, out double materialCost, out double transportFee)
        {
            materialCost = QuotePrice(material, quantity, supplierId);
            transportFee = quantity > 0 ? Math.Round(12.0 + quantity * 1.15, 2) : 0.0;
            if (quantity <= 0 || !_catalog.TryGetValue(material, out var listing) || economy == null) return false;
            double total = Math.Round(materialCost + transportFee, 2);
            if (!economy.TryDebit(total, $"Material + Transport: {quantity}x {material}")) return false;

            _inventory[material] = GetRawQuantity(material) + quantity;
            listing.marketStock = Math.Max(50, listing.marketStock - quantity);
            EventBus.Publish(new InventoryUpdatedEvent());
            return true;
        }

        public double QuotePrice(MaterialType material, int quantity, string supplierId = "civic_depot")
        {
            if (!_catalog.TryGetValue(material, out var listing) || quantity <= 0) return 0;
            SupplierProfile sup = GetSupplier(supplierId);
            float mult = sup != null ? sup.priceMultiplier : 1f;
            double unit = listing.currentUnitPrice * mult;
            if (sup != null && quantity >= sup.bulkThresholdUnits)
            {
                unit *= 1.0 - (sup.bulkDiscountPercent / 100.0);
            }
            return Math.Round(unit * quantity, 2);
        }

        public bool TryBuyMaterial(MaterialType material, int quantity, string supplierId = "civic_depot")
        {
            if (quantity <= 0 || !_catalog.TryGetValue(material, out var listing)) return false;
            if (economy == null) return false;

            double cost = QuotePrice(material, quantity, supplierId);
            if (!economy.TryDebit(cost, $"Material Purchase: {quantity}x {material}")) return false;

            _inventory[material] = GetRawQuantity(material) + quantity;
            listing.marketStock = Math.Max(50, listing.marketStock - quantity);
            EventBus.Publish(new InventoryUpdatedEvent());
            return true;
        }

        public void GrantInitialStarterStock()
        {
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                _inventory[mat] = GetRawQuantity(mat) + 25;
            }
            EventBus.Publish(new InventoryUpdatedEvent());
        }

        public bool HasMaterials(IReadOnlyDictionary<MaterialType, int> required)
        {
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return true;
            foreach (var kv in required)
            {
                if (GetRawQuantity(kv.Key) < kv.Value) return false;
            }
            return true;
        }

        public bool TryConsumeMaterials(IReadOnlyDictionary<MaterialType, int> required)
        {
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return true;
            if (!HasMaterials(required)) return false;
            foreach (var kv in required)
            {
                _inventory[kv.Key] = GetRawQuantity(kv.Key) - kv.Value;
            }
            EventBus.Publish(new InventoryUpdatedEvent());
            return true;
        }

        public void ApplyAuthoritativeInventory(Dictionary<MaterialType, int> serverStock)
        {
            if (serverStock == null) return;
            foreach (var kv in serverStock)
            {
                _inventory[kv.Key] = Math.Max(0, kv.Value);
            }
            EventBus.Publish(new InventoryUpdatedEvent());
        }

        public void FluctuatePrices()
        {
            foreach (var kv in _catalog)
            {
                double factor = 0.90 + UnityEngine.Random.value * 0.22;
                kv.Value.currentUnitPrice = Math.Round(kv.Value.baseUnitPrice * factor, 2);
            }
            EventBus.Publish(new MarketPricesUpdatedEvent());
        }

        private int GetRawQuantity(MaterialType mat) => _inventory.TryGetValue(mat, out int q) ? q : 0;

        private SupplierProfile GetSupplier(string supplierId)
        {
            for (int i = 0; i < _suppliers.Count; i++)
            {
                if (_suppliers[i].supplierId == supplierId) return _suppliers[i];
            }
            return _suppliers.Count > 0 ? _suppliers[0] : null;
        }

        private void SeedMarket()
        {
            _catalog.Clear();
            _inventory.Clear();
            _suppliers.Clear();

            AddListing(MaterialType.Cement, "Bag (50kg)", 12.0, 2000);
            AddListing(MaterialType.Sand, "Ton", 28.0, 1500);
            AddListing(MaterialType.Aggregate, "Ton", 34.0, 1500);
            AddListing(MaterialType.Steel, "Rebar Bundle", 95.0, 900);
            AddListing(MaterialType.Bricks, "Pallet (500)", 140.0, 800);
            AddListing(MaterialType.Wood, "Lumber Pack", 68.0, 1000);
            AddListing(MaterialType.Glass, "Tempered Panel", 115.0, 600);
            AddListing(MaterialType.Tiles, "Box (10 sqm)", 48.0, 1100);
            AddListing(MaterialType.Pipes, "PVC/Copper Set", 54.0, 950);
            AddListing(MaterialType.Wires, "Conduit Spool", 62.0, 900);
            AddListing(MaterialType.Paint, "Bucket (20L)", 42.0, 1200);
            AddListing(MaterialType.Concrete, "Cubic m (Ready-Mix)", 85.0, 700);

            _suppliers.AddRange(new[]
            {
                new SupplierProfile { supplierId = "civic_depot", name = "Civic Bulk Depot", priceMultiplier = 1.00f, bulkDiscountPercent = 8f, bulkThresholdUnits = 20 },
                new SupplierProfile { supplierId = "metro_steel", name = "Metro Steelworks", priceMultiplier = 0.96f, bulkDiscountPercent = 12f, bulkThresholdUnits = 30 },
                new SupplierProfile { supplierId = "timber_glass", name = "Timber & Glass Co.", priceMultiplier = 1.04f, bulkDiscountPercent = 10f, bulkThresholdUnits = 15 },
                new SupplierProfile { supplierId = "electro_flow", name = "ElectroFlow Supply", priceMultiplier = 0.98f, bulkDiscountPercent = 9f, bulkThresholdUnits = 25 }
            });
        }

        private void AddListing(MaterialType mat, string unit, double price, int stock)
        {
            _catalog[mat] = new MaterialListing
            {
                material = mat,
                unitName = unit,
                baseUnitPrice = price,
                currentUnitPrice = price,
                marketStock = stock
            };
            _inventory[mat] = 15; // starter yard stock
        }
    }
}
