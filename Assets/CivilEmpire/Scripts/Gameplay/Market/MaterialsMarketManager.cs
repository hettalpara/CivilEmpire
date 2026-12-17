using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using UnityEngine;

namespace CivilEmpire.Market
{
    public readonly struct InventoryUpdatedEvent : IGameEvent { }
    public readonly struct MarketPricesUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class MaterialListing
    {
        public MaterialType material;
        public string materialId;
        public string displayName;
        public MaterialCategory category;
        public string unitName;
        public double baseUnitPrice;
        public double currentUnitPrice;
        public int marketStock;
        public DeliveryVehicleClass recommendedVehicle = DeliveryVehicleClass.MediumCargoTruck;
    }

    [Serializable]
    public sealed class SupplierProfile
    {
        public string supplierId;
        public string name;
        public string badgeCode = "SUP";
        public string logoColorHex = "#3B82F6";
        public string specialtySummary = "General Construction Supplies";
        public string businessLocation = "Central Industrial Park";
        public float rating = 4.5f;
        public int minimumOrderQty = 1;
        public double deliveryChargeBase = 45.0;
        public float estimatedDeliverySeconds = 7.0f;
        public float priceMultiplier = 1.0f;
        public float bulkDiscountPercent = 8f;
        public int bulkThresholdUnits = 20;
        public List<MaterialCategory> categories = new();
        public List<SupplierStockEntry> stockEntries = new();

        public bool SupportsCategory(MaterialCategory cat) => categories != null && categories.Contains(cat);

        public int GetStock(MaterialType mat)
        {
            if (stockEntries == null) return 0;
            for (int i = 0; i < stockEntries.Count; i++)
            {
                if (stockEntries[i].material == mat) return stockEntries[i].stock;
            }
            return 0;
        }

        public void AdjustStock(MaterialType mat, int delta)
        {
            stockEntries ??= new List<SupplierStockEntry>();
            for (int i = 0; i < stockEntries.Count; i++)
            {
                if (stockEntries[i].material == mat)
                {
                    stockEntries[i].stock = Math.Max(0, stockEntries[i].stock + delta);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Centralized Phase 8 Materials, 10-Supplier Marketplace, Shopping Cart, Orders, Invoices,
    /// Controlled Dynamic Pricing & History, Delivery Progression, and Warehouse/Site Inventory Manager.
    /// </summary>
    public sealed class MaterialsMarketManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float priceRefreshSeconds = 45f;
        [SerializeField] private bool autoSaveChanges;

        private readonly Dictionary<MaterialType, MaterialListing> _catalog = new();
        private readonly Dictionary<MaterialType, int> _inventory = new(); // Player Warehouse stock
        private readonly Dictionary<string, Dictionary<MaterialType, int>> _siteInventory = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<MaterialType, int> _reservedInventory = new();
        private readonly Dictionary<MaterialType, int> _usedInventory = new();
        private readonly Dictionary<MaterialType, int> _damagedInventory = new();
        private readonly List<SupplierProfile> _suppliers = new();
        private readonly List<CartItem> _shoppingCart = new();
        private readonly List<MarketOrder> _orders = new();
        private readonly List<MaterialPricePoint> _priceHistory = new();
        private readonly List<MaterialConsumptionLog> _consumptionLogs = new();
        private readonly HashSet<string> _processedOrderKeys = new();

        private MarketSaveService _saveService;
        private string _activeSaveSlot = MarketSaveService.DefaultSlotName;
        private float _priceTimer;
        private int _marketTickIndex = 1;
        private bool _initialized;

        public int WarehouseCapacity { get; private set; } = 2400;
        public int MarketTickIndex => _marketTickIndex;
        public IReadOnlyDictionary<MaterialType, MaterialListing> Catalog { get { EnsureInitialized(); return _catalog; } }
        public IReadOnlyList<SupplierProfile> Suppliers { get { EnsureInitialized(); return _suppliers; } }
        public IReadOnlyList<CartItem> ShoppingCart => _shoppingCart;
        public IReadOnlyList<MarketOrder> Orders => _orders;
        public IReadOnlyList<MaterialPricePoint> PriceHistory => _priceHistory;
        public IReadOnlyList<MaterialConsumptionLog> ConsumptionLogs => _consumptionLogs;

        public int TotalWarehouseUnits
        {
            get
            {
                int total = 0;
                foreach (var kv in _inventory) total += Math.Max(0, kv.Value);
                return total;
            }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            _saveService ??= new MarketSaveService();
            if (!_initialized)
            {
                _initialized = true;
                SeedMarket();
            }
        }

        private void Update()
        {
            EnsureInitialized();
            _priceTimer += Time.deltaTime;
            if (_priceTimer >= priceRefreshSeconds)
            {
                _priceTimer = 0f;
                FluctuatePrices();
            }

            AdvanceDeliveries(Time.deltaTime);
        }

        public void ConfigureSaveSlotForTests(string slotName, bool enableAutoSave = false)
        {
            EnsureInitialized();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSaveSlot = slotName;
            autoSaveChanges = enableAutoSave;
        }

        public int GetQuantity(MaterialType material)
        {
            EnsureInitialized();
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return 9999;
            int warehouse = GetRawQuantity(material);
            int siteTotal = 0;
            foreach (var plotMap in _siteInventory.Values)
            {
                if (plotMap.TryGetValue(material, out int sq)) siteTotal += Math.Max(0, sq);
            }
            return warehouse + siteTotal;
        }

        public int GetWarehouseQuantity(MaterialType material)
        {
            EnsureInitialized();
            return GetRawQuantity(material);
        }

        public int GetSiteQuantity(string plotId, MaterialType material)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(plotId)) return 0;
            return _siteInventory.TryGetValue(plotId, out var map) && map.TryGetValue(material, out int q) ? q : 0;
        }

        public int GetIncomingQuantity(MaterialType material)
        {
            int incoming = 0;
            for (int i = 0; i < _orders.Count; i++)
            {
                var o = _orders[i];
                if (o.status == MarketplaceOrderStatus.Cancelled || o.status == MarketplaceOrderStatus.Delivered) continue;
                for (int j = 0; j < o.lines.Count; j++)
                {
                    if (o.lines[j].material == material) incoming += o.lines[j].quantity;
                }
            }
            return incoming;
        }

        public int GetReservedQuantity(MaterialType material) => _reservedInventory.TryGetValue(material, out int q) ? q : 0;
        public int GetUsedQuantity(MaterialType material) => _usedInventory.TryGetValue(material, out int q) ? q : 0;
        public int GetDamagedQuantity(MaterialType material) => _damagedInventory.TryGetValue(material, out int q) ? q : 0;

        public Dictionary<MaterialType, int> GetInventorySnapshot()
        {
            EnsureInitialized();
            var copy = new Dictionary<MaterialType, int>();
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                copy[mat] = GetRawQuantity(mat);
            }
            return copy;
        }

        public SupplierProfile GetSupplierById(string supplierId)
        {
            EnsureInitialized();
            return GetSupplier(supplierId);
        }

        public double QuoteUnitPrice(
            MaterialType material,
            MaterialQualityGrade grade,
            int quantityForBulk,
            string supplierId,
            out float discountPercent)
        {
            EnsureInitialized();
            discountPercent = 0f;
            if (!_catalog.TryGetValue(material, out var listing)) return 0.0;

            SupplierProfile sup = GetSupplier(supplierId);
            float mult = sup != null ? sup.priceMultiplier : 1f;
            // Specialty suppliers offer an extra 4% efficiency advantage on their core categories
            if (sup != null && sup.SupportsCategory(listing.category))
            {
                mult *= 0.96f;
            }
            double unit = listing.currentUnitPrice * mult * MarketVisualCatalog.GetGradePriceMultiplier(grade);

            if (sup != null && quantityForBulk >= sup.bulkThresholdUnits)
            {
                discountPercent = sup.bulkDiscountPercent;
                unit *= 1.0 - (discountPercent / 100.0);
            }
            return Math.Round(unit, 2);
        }

        public double QuotePrice(MaterialType material, int quantity, string supplierId = "civic_depot")
        {
            EnsureInitialized();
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

        public bool TryBuyMaterialWithTransport(MaterialType material, int quantity, string supplierId, out double materialCost, out double transportFee)
        {
            EnsureInitialized();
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

        public bool TryBuyMaterial(MaterialType material, int quantity, string supplierId = "civic_depot")
        {
            EnsureInitialized();
            if (quantity <= 0 || !_catalog.TryGetValue(material, out var listing)) return false;
            if (economy == null) return false;

            double cost = QuotePrice(material, quantity, supplierId);
            if (!economy.TryDebit(cost, $"Material Purchase: {quantity}x {material}")) return false;

            _inventory[material] = GetRawQuantity(material) + quantity;
            listing.marketStock = Math.Max(50, listing.marketStock - quantity);
            EventBus.Publish(new InventoryUpdatedEvent());
            return true;
        }

        public bool AddToCart(MaterialType material, MaterialQualityGrade grade, int quantity, string supplierId, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            if (quantity <= 0)
            {
                message = "Quantity must be at least 1.";
                return false;
            }
            if (!_catalog.TryGetValue(material, out var listing))
            {
                message = "Unknown material.";
                return false;
            }

            var sup = GetSupplier(supplierId);
            if (sup == null)
            {
                message = "Supplier not found.";
                return false;
            }
            if (quantity < sup.minimumOrderQty)
            {
                message = $"{sup.name} requires a minimum order of {sup.minimumOrderQty} units.";
                return false;
            }
            int availableStock = Math.Min(listing.marketStock, sup.GetStock(material));
            if (availableStock < quantity)
            {
                message = $"{sup.name} only has {availableStock} units of {material} left in stock.";
                return false;
            }

            double unit = QuoteUnitPrice(material, grade, quantity, sup.supplierId, out float discPct);
            var existing = _shoppingCart.Find(c => c.material == material && c.grade == grade && c.supplierId == sup.supplierId);
            if (existing != null)
            {
                int newQty = existing.quantity + quantity;
                if (newQty > availableStock)
                {
                    message = $"Cannot exceed supplier stock ({availableStock}).";
                    return false;
                }
                existing.quantity = newQty;
                existing.lockedUnitPrice = QuoteUnitPrice(material, grade, newQty, sup.supplierId, out float newDisc);
                existing.bulkDiscountPercent = newDisc;
            }
            else
            {
                _shoppingCart.Add(new CartItem
                {
                    itemId = $"CRT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                    material = material,
                    grade = grade,
                    supplierId = sup.supplierId,
                    supplierName = sup.name,
                    quantity = quantity,
                    lockedUnitPrice = unit,
                    bulkDiscountPercent = discPct
                });
            }

            EventBus.Publish(new OrdersUpdatedEvent());
            message = $"Added {quantity}x {material} ({grade}) from {sup.name} to cart.";
            return true;
        }

        public bool UpdateCartItemQuantity(string itemId, int newQuantity)
        {
            var item = _shoppingCart.Find(c => c.itemId == itemId);
            if (item == null) return false;
            if (newQuantity <= 0)
            {
                _shoppingCart.Remove(item);
                EventBus.Publish(new OrdersUpdatedEvent());
                return true;
            }
            var sup = GetSupplier(item.supplierId);
            int maxStock = sup != null ? sup.GetStock(item.material) : 9999;
            item.quantity = Mathf.Clamp(newQuantity, 1, Math.Max(1, maxStock));
            item.lockedUnitPrice = QuoteUnitPrice(item.material, item.grade, item.quantity, item.supplierId, out float disc);
            item.bulkDiscountPercent = disc;
            EventBus.Publish(new OrdersUpdatedEvent());
            return true;
        }

        public void ClearCart()
        {
            _shoppingCart.Clear();
            EventBus.Publish(new OrdersUpdatedEvent());
        }

        public void CalculateCartBreakdown(
            DeliveryVehicleClass vehicle,
            out double subtotal,
            out double bulkDiscountSavings,
            out double taxAmount,
            out double transportCharge,
            out double total)
        {
            subtotal = 0.0;
            bulkDiscountSavings = 0.0;
            int totalUnits = 0;

            for (int i = 0; i < _shoppingCart.Count; i++)
            {
                var c = _shoppingCart[i];
                double lineTotal = Math.Round(c.lockedUnitPrice * c.quantity, 2);
                subtotal += lineTotal;
                totalUnits += c.quantity;
                if (c.bulkDiscountPercent > 0f)
                {
                    double undiscounted = lineTotal / (1.0 - c.bulkDiscountPercent / 100.0);
                    bulkDiscountSavings += Math.Round(undiscounted - lineTotal, 2);
                }
            }

            subtotal = Math.Round(subtotal, 2);
            bulkDiscountSavings = Math.Round(bulkDiscountSavings, 2);
            taxAmount = _shoppingCart.Count > 0 ? Math.Round(subtotal * 0.05, 2) : 0.0;
            transportCharge = _shoppingCart.Count > 0
                ? Math.Round(MarketVisualCatalog.GetDeliveryBaseFee(vehicle) + totalUnits * 0.95, 2)
                : 0.0;
            total = Math.Round(subtotal + taxAmount + transportCharge, 2);
        }

        public bool TryConfirmCartOrder(
            string targetPlotId,
            DeliveryVehicleClass vehicle,
            string idempotencyKey,
            out MarketOrder createdOrder,
            out string message)
        {
            EnsureInitialized();
            createdOrder = null;
            message = string.Empty;

            if (_shoppingCart.Count == 0)
            {
                message = "Shopping cart is empty.";
                return false;
            }

            string normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"ORD-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
                : idempotencyKey.Trim();

            if (_processedOrderKeys.Contains(normalizedKey))
            {
                message = $"Duplicate checkout blocked for order key '{normalizedKey}'.";
                return false;
            }

            bool deliverToPlot = !string.IsNullOrWhiteSpace(targetPlotId) &&
                                 !string.Equals(targetPlotId, "WAREHOUSE", StringComparison.OrdinalIgnoreCase);
            string ownerId = "local-player";

            if (deliverToPlot)
            {
                var land = FindAnyObjectByType<LandManager>();
                if (land != null)
                {
                    ownerId = land.LocalPlayerId;
                    var plot = land.GetPlotById(targetPlotId);
                    if (plot == null)
                    {
                        message = $"Plot '{targetPlotId}' does not exist.";
                        return false;
                    }
                    if (!plot.IsOwnedBy(ownerId))
                    {
                        message = $"Unauthorized delivery blocked: you do not own {plot.PlotId}.";
                        return false;
                    }
                }
            }

            // Verify supplier stock & warehouse capacity before billing
            int totalUnits = 0;
            for (int i = 0; i < _shoppingCart.Count; i++)
            {
                var c = _shoppingCart[i];
                totalUnits += c.quantity;
                var sup = GetSupplier(c.supplierId);
                if (sup == null || sup.GetStock(c.material) < c.quantity)
                {
                    message = $"Insufficient supplier stock for {c.material} at {c.supplierName}.";
                    return false;
                }
            }

            if (!deliverToPlot && TotalWarehouseUnits + totalUnits > WarehouseCapacity)
            {
                message = $"Warehouse capacity exceeded ({TotalWarehouseUnits + totalUnits}/{WarehouseCapacity}). Transfer stock to a site or reduce order.";
                return false;
            }

            CalculateCartBreakdown(vehicle, out double sub, out double discSave, out double tax, out double transport, out double grandTotal);

            WalletTransactionRecord tx = null;
            if (economy != null && !economy.TryDebit(grandTotal, $"Marketplace Order ({_shoppingCart.Count} items)", out tx,
                    deliverToPlot ? targetPlotId : "WAREHOUSE", normalizedKey))
            {
                message = $"Insufficient funds (${grandTotal:N0} required).";
                return false;
            }

            _processedOrderKeys.Add(normalizedKey);
            var orderLines = new List<MarketOrderLine>();
            float eta = MarketVisualCatalog.GetDeliveryTransitSeconds(vehicle);

            for (int i = 0; i < _shoppingCart.Count; i++)
            {
                var c = _shoppingCart[i];
                var sup = GetSupplier(c.supplierId);
                sup?.AdjustStock(c.material, -c.quantity);
                if (_catalog.TryGetValue(c.material, out var cat))
                    cat.marketStock = Math.Max(0, cat.marketStock - c.quantity);

                _reservedInventory[c.material] = GetReservedQuantity(c.material) + c.quantity;

                orderLines.Add(new MarketOrderLine
                {
                    material = c.material,
                    grade = c.grade,
                    supplierId = c.supplierId,
                    supplierName = c.supplierName,
                    quantity = c.quantity,
                    unitPrice = c.lockedUnitPrice,
                    discountPercent = c.bulkDiscountPercent,
                    lineSubtotal = Math.Round(c.lockedUnitPrice * c.quantity, 2)
                });
            }

            string ordId = $"ORD-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            createdOrder = new MarketOrder
            {
                orderId = ordId,
                invoiceNumber = $"INV-2026-{_orders.Count + 101:D4}",
                idempotencyKey = normalizedKey,
                buyerPlayerId = ownerId,
                targetPlotId = deliverToPlot ? targetPlotId : "WAREHOUSE",
                deliverToPlot = deliverToPlot,
                deliveryVehicle = vehicle,
                status = MarketplaceOrderStatus.Confirmed,
                subtotal = sub,
                bulkDiscountSavings = discSave,
                taxAmount = tax,
                transportCharge = transport,
                totalCharged = grandTotal,
                isPaid = true,
                paymentTransactionId = tx != null ? tx.transactionId : $"LOC-{ordId}",
                createdUtc = DateTime.UtcNow.ToString("O"),
                totalTransitSeconds = eta,
                remainingTransitSeconds = eta,
                statusNote = "Order confirmed & queued at supplier yard",
                lines = orderLines
            };

            _orders.Add(createdOrder);
            _shoppingCart.Clear();

            if (autoSaveChanges) SaveMarketState();
            EventBus.Publish(new OrdersUpdatedEvent());
            EventBus.Publish(new DeliveriesUpdatedEvent());
            message = $"Order {createdOrder.orderId} confirmed (${grandTotal:N0}) via {vehicle}.";
            return true;
        }

        public bool TryCancelOrder(string orderId, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var ord = _orders.Find(o => o.orderId == orderId);
            if (ord == null)
            {
                message = "Order not found.";
                return false;
            }
            if (ord.status == MarketplaceOrderStatus.Cancelled)
            {
                message = "Order is already cancelled.";
                return false;
            }
            if (ord.status >= MarketplaceOrderStatus.Dispatched)
            {
                message = $"Order {orderId} cannot be cancelled after dispatch (Status: {ord.status}).";
                return false;
            }

            // Release reserved stock back to supplier & refund exactly once
            for (int i = 0; i < ord.lines.Count; i++)
            {
                var line = ord.lines[i];
                _reservedInventory[line.material] = Math.Max(0, GetReservedQuantity(line.material) - line.quantity);
                var sup = GetSupplier(line.supplierId);
                sup?.AdjustStock(line.material, line.quantity);
                if (_catalog.TryGetValue(line.material, out var cat)) cat.marketStock += line.quantity;
            }

            if (ord.isPaid && ord.refundedAmount <= 0 && economy != null)
            {
                ord.refundedAmount = ord.totalCharged;
                economy.Credit(ord.totalCharged, $"Order Refund: {ord.orderId}", ord.deliverToPlot ? ord.targetPlotId : string.Empty);
            }

            ord.status = MarketplaceOrderStatus.Cancelled;
            ord.statusNote = $"Cancelled & refunded ${ord.refundedAmount:N0}";
            if (autoSaveChanges) SaveMarketState();
            EventBus.Publish(new OrdersUpdatedEvent());
            EventBus.Publish(new DeliveriesUpdatedEvent());
            message = $"Order {ord.orderId} cancelled; ${ord.refundedAmount:N0} refunded.";
            return true;
        }

        public void AdvanceDeliveries(float deltaSeconds)
        {
            if (deltaSeconds <= 0f || _orders.Count == 0) return;
            bool anyChanged = false;

            for (int i = 0; i < _orders.Count; i++)
            {
                var o = _orders[i];
                if (o.status == MarketplaceOrderStatus.Cancelled || o.status == MarketplaceOrderStatus.Delivered || o.status == MarketplaceOrderStatus.Cart)
                    continue;

                o.remainingTransitSeconds = Mathf.Max(0f, o.remainingTransitSeconds - deltaSeconds);
                float ratio = 1f - (o.remainingTransitSeconds / Mathf.Max(0.5f, o.totalTransitSeconds));

                MarketplaceOrderStatus nextStatus = ratio switch
                {
                    >= 1.0f => MarketplaceOrderStatus.Delivered,
                    >= 0.55f => MarketplaceOrderStatus.InTransit,
                    >= 0.35f => MarketplaceOrderStatus.Dispatched,
                    >= 0.15f => MarketplaceOrderStatus.Preparing,
                    _ => MarketplaceOrderStatus.Confirmed
                };

                if (nextStatus != o.status)
                {
                    o.status = nextStatus;
                    if (nextStatus == MarketplaceOrderStatus.Delivered)
                    {
                        FinalizeOrderDelivery(o);
                    }
                    else
                    {
                        o.statusNote = nextStatus switch
                        {
                            MarketplaceOrderStatus.Preparing => "Supplier loading cargo onto delivery vehicle",
                            MarketplaceOrderStatus.Dispatched => $"{o.deliveryVehicle} departed supplier depot",
                            MarketplaceOrderStatus.InTransit => $"En route to {o.targetPlotId} (ETA {o.remainingTransitSeconds:F0}s)",
                            _ => o.statusNote
                        };
                    }
                    anyChanged = true;
                }
            }

            if (anyChanged) EventBus.Publish(new DeliveriesUpdatedEvent());
        }

        public bool TryCompleteDeliveryNow(string orderId, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var o = _orders.Find(x => x.orderId == orderId);
            if (o == null)
            {
                message = "Order not found.";
                return false;
            }
            if (o.status == MarketplaceOrderStatus.Cancelled)
            {
                message = "Cannot deliver a cancelled order.";
                return false;
            }
            if (o.status == MarketplaceOrderStatus.Delivered)
            {
                message = "Order already delivered (duplicate delivery blocked).";
                return false;
            }

            o.remainingTransitSeconds = 0f;
            o.status = MarketplaceOrderStatus.Delivered;
            FinalizeOrderDelivery(o);
            if (autoSaveChanges) SaveMarketState();
            EventBus.Publish(new DeliveriesUpdatedEvent());
            message = $"Delivered {o.orderId} ({o.TotalUnits} units) to {o.targetPlotId}.";
            return true;
        }

        private void FinalizeOrderDelivery(MarketOrder o)
        {
            for (int i = 0; i < o.lines.Count; i++)
            {
                var line = o.lines[i];
                _reservedInventory[line.material] = Math.Max(0, GetReservedQuantity(line.material) - line.quantity);
                if (o.deliverToPlot && !string.IsNullOrEmpty(o.targetPlotId))
                {
                    AddSiteStock(o.targetPlotId, line.material, line.quantity);
                }
                else
                {
                    _inventory[line.material] = GetRawQuantity(line.material) + line.quantity;
                }
            }
            o.statusNote = $"Delivered & unloaded at {o.targetPlotId}";
            EventBus.Publish(new InventoryUpdatedEvent());
            EventBus.Publish(new OrdersUpdatedEvent());
        }

        public bool TryTransferWarehouseToPlot(string plotId, MaterialType material, int quantity, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            if (quantity <= 0)
            {
                message = "Transfer quantity must be positive.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(plotId))
            {
                message = "Invalid target construction plot.";
                return false;
            }

            var land = FindAnyObjectByType<LandManager>();
            if (land != null)
            {
                var plot = land.GetPlotById(plotId);
                if (plot == null || !plot.IsOwnedBy(land.LocalPlayerId))
                {
                    message = $"Cannot transfer stock to unowned or missing plot '{plotId}'.";
                    return false;
                }
            }

            int have = GetRawQuantity(material);
            if (have < quantity)
            {
                message = $"Insufficient warehouse stock of {material} ({have}/{quantity}).";
                return false;
            }

            _inventory[material] = have - quantity;
            AddSiteStock(plotId, material, quantity);
            if (autoSaveChanges) SaveMarketState();
            EventBus.Publish(new InventoryUpdatedEvent());
            message = $"Transferred {quantity}x {material} from Warehouse to {plotId}.";
            return true;
        }

        public void GrantInitialStarterStock()
        {
            EnsureInitialized();
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                _inventory[mat] = GetRawQuantity(mat) + 25;
            }
            EventBus.Publish(new InventoryUpdatedEvent());
        }

        public bool HasMaterials(IReadOnlyDictionary<MaterialType, int> required, string plotId = null)
        {
            EnsureInitialized();
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return true;
            foreach (var kv in required)
            {
                int avail = GetRawQuantity(kv.Key) + (!string.IsNullOrEmpty(plotId) ? GetSiteQuantity(plotId, kv.Key) : 0);
                if (avail < kv.Value) return false;
            }
            return true;
        }

        public bool TryConsumeMaterials(IReadOnlyDictionary<MaterialType, int> required)
        {
            return TryConsumeMaterialsForSite(null, required, "Stage Allocation");
        }

        public bool TryConsumeMaterialsForSite(string plotId, IReadOnlyDictionary<MaterialType, int> required, string reason = "Construction Stage")
        {
            EnsureInitialized();
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return true;
            if (!HasMaterials(required, plotId)) return false;

            foreach (var kv in required)
            {
                int rem = kv.Value;
                if (!string.IsNullOrEmpty(plotId))
                {
                    int siteHave = GetSiteQuantity(plotId, kv.Key);
                    int takeSite = Math.Min(siteHave, rem);
                    if (takeSite > 0)
                    {
                        _siteInventory[plotId][kv.Key] = siteHave - takeSite;
                        rem -= takeSite;
                    }
                }
                if (rem > 0)
                {
                    _inventory[kv.Key] = Math.Max(0, GetRawQuantity(kv.Key) - rem);
                }

                _usedInventory[kv.Key] = GetUsedQuantity(kv.Key) + kv.Value;
                _consumptionLogs.Add(new MaterialConsumptionLog
                {
                    logId = $"CON-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                    plotId = string.IsNullOrEmpty(plotId) ? "WAREHOUSE" : plotId,
                    material = kv.Key,
                    quantity = kv.Value,
                    reason = reason,
                    timestampUtc = DateTime.UtcNow.ToString("O")
                });
                if (_consumptionLogs.Count > 150) _consumptionLogs.RemoveAt(0);
            }

            if (autoSaveChanges) SaveMarketState();
            EventBus.Publish(new InventoryUpdatedEvent());
            return true;
        }

        public void RecordDamagedMaterial(string plotId, MaterialType mat, int quantity, string reason = "Site spoilage")
        {
            if (quantity <= 0) return;
            _damagedInventory[mat] = GetDamagedQuantity(mat) + quantity;
            _consumptionLogs.Add(new MaterialConsumptionLog
            {
                logId = $"DMG-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = plotId ?? "WAREHOUSE",
                material = mat,
                quantity = quantity,
                reason = $"Damaged/Wasted: {reason}",
                timestampUtc = DateTime.UtcNow.ToString("O")
            });
            EventBus.Publish(new InventoryUpdatedEvent());
        }

        public List<MaterialType> GetLowStockAlerts(int threshold = 10)
        {
            EnsureInitialized();
            var low = new List<MaterialType>();
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                if (GetQuantity(mat) <= threshold) low.Add(mat);
            }
            return low;
        }

        public void ApplyAuthoritativeInventory(Dictionary<MaterialType, int> serverStock)
        {
            EnsureInitialized();
            if (serverStock == null) return;
            foreach (var kv in serverStock)
            {
                _inventory[kv.Key] = Math.Max(0, kv.Value);
            }
            EventBus.Publish(new InventoryUpdatedEvent());
        }

        public void FluctuatePrices()
        {
            EnsureInitialized();
            _marketTickIndex++;
            foreach (var kv in _catalog)
            {
                double prev = kv.Value.currentUnitPrice;
                double factor = 0.88 + UnityEngine.Random.value * 0.26;
                double next = Math.Round(kv.Value.baseUnitPrice * factor, 2);
                kv.Value.currentUnitPrice = next;
                float deltaPct = prev > 0.01 ? (float)Math.Round(((next - prev) / prev) * 100.0, 1) : 0f;

                _priceHistory.Add(new MaterialPricePoint
                {
                    timestampLabel = $"Tick #{_marketTickIndex}",
                    material = kv.Key,
                    unitPrice = next,
                    deltaPercent = deltaPct
                });
            }
            while (_priceHistory.Count > 240) _priceHistory.RemoveAt(0);
            EventBus.Publish(new MarketPricesUpdatedEvent());
        }

        public MarketSystemSaveData ExportSystemSaveData()
        {
            EnsureInitialized();
            var data = new MarketSystemSaveData
            {
                warehouseCapacity = WarehouseCapacity,
                marketTickIndex = _marketTickIndex
            };
            foreach (var kv in _catalog)
            {
                data.catalogPrices.Add(new PriceEntrySaveRecord
                {
                    material = kv.Key,
                    currentUnitPrice = kv.Value.currentUnitPrice,
                    marketStock = kv.Value.marketStock
                });
            }
            for (int i = 0; i < _suppliers.Count; i++)
            {
                data.supplierStocks.Add(new SupplierSaveRecord
                {
                    supplierId = _suppliers[i].supplierId,
                    stocks = new List<SupplierStockEntry>(_suppliers[i].stockEntries)
                });
            }
            data.priceHistory.AddRange(_priceHistory);
            foreach (var kv in _inventory) data.warehouseInventory.Add(new PlotMaterialStockRecord { plotId = "WAREHOUSE", material = kv.Key, quantity = kv.Value });
            foreach (var plotMap in _siteInventory)
            {
                foreach (var kv in plotMap.Value)
                    data.siteInventory.Add(new PlotMaterialStockRecord { plotId = plotMap.Key, material = kv.Key, quantity = kv.Value });
            }
            foreach (var kv in _reservedInventory) data.reservedInventory.Add(new PlotMaterialStockRecord { plotId = "RESERVED", material = kv.Key, quantity = kv.Value });
            foreach (var kv in _usedInventory) data.usedInventory.Add(new PlotMaterialStockRecord { plotId = "USED", material = kv.Key, quantity = kv.Value });
            foreach (var kv in _damagedInventory) data.damagedInventory.Add(new PlotMaterialStockRecord { plotId = "DAMAGED", material = kv.Key, quantity = kv.Value });
            data.shoppingCart.AddRange(_shoppingCart);
            data.orders.AddRange(_orders);
            foreach (var k in _processedOrderKeys) data.processedOrderKeys.Add(k);
            data.consumptionLogs.AddRange(_consumptionLogs);
            return data;
        }

        public void ApplySystemSaveData(MarketSystemSaveData data)
        {
            EnsureInitialized();
            if (data == null) return;
            WarehouseCapacity = Math.Max(400, data.warehouseCapacity);
            _marketTickIndex = Math.Max(1, data.marketTickIndex);

            if (data.catalogPrices != null)
            {
                for (int i = 0; i < data.catalogPrices.Count; i++)
                {
                    var p = data.catalogPrices[i];
                    if (_catalog.TryGetValue(p.material, out var listing))
                    {
                        listing.currentUnitPrice = Math.Max(1.0, p.currentUnitPrice);
                        listing.marketStock = Math.Max(0, p.marketStock);
                    }
                }
            }

            if (data.supplierStocks != null)
            {
                for (int i = 0; i < data.supplierStocks.Count; i++)
                {
                    var sRec = data.supplierStocks[i];
                    var sup = GetSupplier(sRec.supplierId);
                    if (sup != null && sRec.stocks != null && sRec.stocks.Count > 0)
                        sup.stockEntries = new List<SupplierStockEntry>(sRec.stocks);
                }
            }

            _priceHistory.Clear();
            if (data.priceHistory != null) _priceHistory.AddRange(data.priceHistory);

            if (data.warehouseInventory != null && data.warehouseInventory.Count > 0)
            {
                _inventory.Clear();
                for (int i = 0; i < data.warehouseInventory.Count; i++)
                    _inventory[data.warehouseInventory[i].material] = Math.Max(0, data.warehouseInventory[i].quantity);
            }

            _siteInventory.Clear();
            if (data.siteInventory != null)
            {
                for (int i = 0; i < data.siteInventory.Count; i++)
                    AddSiteStock(data.siteInventory[i].plotId, data.siteInventory[i].material, data.siteInventory[i].quantity);
            }

            _reservedInventory.Clear();
            if (data.reservedInventory != null)
                for (int i = 0; i < data.reservedInventory.Count; i++) _reservedInventory[data.reservedInventory[i].material] = Math.Max(0, data.reservedInventory[i].quantity);

            _usedInventory.Clear();
            if (data.usedInventory != null)
                for (int i = 0; i < data.usedInventory.Count; i++) _usedInventory[data.usedInventory[i].material] = Math.Max(0, data.usedInventory[i].quantity);

            _damagedInventory.Clear();
            if (data.damagedInventory != null)
                for (int i = 0; i < data.damagedInventory.Count; i++) _damagedInventory[data.damagedInventory[i].material] = Math.Max(0, data.damagedInventory[i].quantity);

            _shoppingCart.Clear();
            if (data.shoppingCart != null) _shoppingCart.AddRange(data.shoppingCart);

            _orders.Clear();
            if (data.orders != null) _orders.AddRange(data.orders);

            _processedOrderKeys.Clear();
            if (data.processedOrderKeys != null)
                for (int i = 0; i < data.processedOrderKeys.Count; i++) _processedOrderKeys.Add(data.processedOrderKeys[i]);

            _consumptionLogs.Clear();
            if (data.consumptionLogs != null) _consumptionLogs.AddRange(data.consumptionLogs);

            EventBus.Publish(new InventoryUpdatedEvent());
            EventBus.Publish(new OrdersUpdatedEvent());
            EventBus.Publish(new DeliveriesUpdatedEvent());
        }

        public bool SaveMarketState(string slotName = null)
        {
            _saveService ??= new MarketSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            return _saveService.Save(ExportSystemSaveData(), slot);
        }

        public bool LoadMarketState(string slotName = null)
        {
            _saveService ??= new MarketSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            if (!_saveService.TryLoad(out var data, slot)) return false;
            ApplySystemSaveData(data);
            return true;
        }

        private void AddSiteStock(string plotId, MaterialType mat, int qty)
        {
            if (string.IsNullOrEmpty(plotId) || qty <= 0) return;
            if (!_siteInventory.TryGetValue(plotId, out var map))
            {
                map = new Dictionary<MaterialType, int>();
                _siteInventory[plotId] = map;
            }
            map[mat] = (map.TryGetValue(mat, out int cur) ? cur : 0) + qty;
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
            _priceHistory.Clear();

            AddListing(MaterialType.Cement, "MAT-CEM", "Portland Cement (OPC)", MaterialCategory.BindersAndConcrete, "Bag (50kg)", 12.0, 2000, DeliveryVehicleClass.MediumCargoTruck);
            AddListing(MaterialType.Sand, "MAT-SND", "Washed River Sand", MaterialCategory.Aggregates, "Ton", 28.0, 1500, DeliveryVehicleClass.HeavyConstructionTruck);
            AddListing(MaterialType.Aggregate, "MAT-AGG", "Crushed 20mm Aggregate", MaterialCategory.Aggregates, "Ton", 34.0, 1500, DeliveryVehicleClass.HeavyConstructionTruck);
            AddListing(MaterialType.Steel, "MAT-STL", "Fe-500D TMT Steel Rebar", MaterialCategory.StructuralMetals, "Rebar Bundle", 95.0, 900, DeliveryVehicleClass.FlatbedSteelTransporter);
            AddListing(MaterialType.Bricks, "MAT-BRK", "Clay Masonry Bricks", MaterialCategory.Masonry, "Pallet (500)", 140.0, 800, DeliveryVehicleClass.HeavyConstructionTruck);
            AddListing(MaterialType.Wood, "MAT-WOD", "Marine Plywood & Timber", MaterialCategory.TimberAndBoards, "Lumber Pack", 68.0, 1000, DeliveryVehicleClass.FlatbedSteelTransporter);
            AddListing(MaterialType.Glass, "MAT-GLS", "Tempered Double Glazing", MaterialCategory.GlazingAndAluminium, "Tempered Panel", 115.0, 600, DeliveryVehicleClass.MediumCargoTruck);
            AddListing(MaterialType.Tiles, "MAT-TIL", "Vitrified Floor Tiles", MaterialCategory.FlooringAndTiles, "Box (10 sqm)", 48.0, 1100, DeliveryVehicleClass.MediumCargoTruck);
            AddListing(MaterialType.Pipes, "MAT-PIP", "CPVC & Copper Pipe Set", MaterialCategory.Plumbing, "PVC/Copper Set", 54.0, 950, DeliveryVehicleClass.SmallPickupTruck);
            AddListing(MaterialType.Wires, "MAT-WIR", "Copper Conduit & Cable", MaterialCategory.Electrical, "Conduit Spool", 62.0, 900, DeliveryVehicleClass.SmallPickupTruck);
            AddListing(MaterialType.Paint, "MAT-PNT", "Weatherproof Primer & Paint", MaterialCategory.FinishingPaints, "Bucket (20L)", 42.0, 1200, DeliveryVehicleClass.SmallPickupTruck);
            AddListing(MaterialType.Concrete, "MAT-CON", "M25 Ready-Mix Concrete", MaterialCategory.BindersAndConcrete, "Cubic m (Ready-Mix)", 85.0, 700, DeliveryVehicleClass.ConcreteMixerTruck);

            // Seed 10 specialized fictional supplier companies (preserving legacy IDs first)
            SeedSupplier("civic_depot", "Civic Bulk Depot", "CBD", "#2563EB", "Cement & Ready-Mix Concrete",
                "Civic Docklands Yard", 4.7f, 2, 45, 6.0f, 1.00f, 8f, 20, MaterialCategory.BindersAndConcrete);
            SeedSupplier("metro_steel", "Metro Steelworks", "MSW", "#475569", "Steel & Reinforcement Bars",
                "Ironworks Sector 4", 4.8f, 2, 65, 7.0f, 0.96f, 12f, 30, MaterialCategory.StructuralMetals);
            SeedSupplier("timber_glass", "Timber & Plywood Co.", "TPC", "#B45309", "Wood, Formwork & Plywood",
                "North Lumber Wharf", 4.6f, 2, 55, 6.5f, 1.04f, 10f, 15, MaterialCategory.TimberAndBoards);
            SeedSupplier("electro_flow", "ElectroFlow Supply", "EFS", "#EAB308", "Electrical Conduits & Panels",
                "Midtown Tech Park", 4.7f, 1, 35, 5.0f, 0.98f, 9f, 25, MaterialCategory.Electrical);
            SeedSupplier("atlas_masonry", "Atlas Brick & Block", "ABB", "#DC2626", "Bricks, AAC Blocks & Mortar",
                "Redclay Kiln Road", 4.5f, 3, 75, 7.5f, 0.97f, 11f, 20, MaterialCategory.Masonry);
            SeedSupplier("riverstone_agg", "Riverstone Aggregates", "RSA", "#78716C", "River Sand & Crushed Stone",
                "Quarry Basin West", 4.4f, 4, 85, 8.0f, 0.95f, 12f, 25, MaterialCategory.Aggregates);
            SeedSupplier("horizon_glazing", "Horizon Glass & Alum.", "HGA", "#0EA5E9", "Tempered Glass & Frames",
                "Harbor Business Hub", 4.8f, 1, 50, 6.0f, 1.03f, 9f, 15, MaterialCategory.GlazingAndAluminium);
            SeedSupplier("veneer_tiles", "Veneer Tiles & Floors", "VTF", "#9333EA", "Ceramic Tiles & Flooring",
                "Design District Blvd", 4.6f, 2, 48, 5.5f, 0.99f, 10f, 20, MaterialCategory.FlooringAndTiles);
            SeedSupplier("hydroline_pipes", "HydroLine Plumbing", "HLP", "#0D9488", "Pipes, Valves & Drainage",
                "Crosstown Utility Park", 4.7f, 1, 38, 5.0f, 0.98f, 8f, 18, MaterialCategory.Plumbing);
            SeedSupplier("prism_coat", "Prism Coat & Finishes", "PCF", "#EC4899", "Interior/Exterior Paints",
                "Eastgate Chemical Depot", 4.9f, 1, 30, 4.5f, 1.01f, 10f, 16, MaterialCategory.FinishingPaints);

            // Seed initial Tick #1 price history snapshot
            foreach (var kv in _catalog)
            {
                _priceHistory.Add(new MaterialPricePoint
                {
                    timestampLabel = "Tick #1",
                    material = kv.Key,
                    unitPrice = kv.Value.currentUnitPrice,
                    deltaPercent = 0f
                });
            }
        }

        private void SeedSupplier(
            string id,
            string name,
            string badge,
            string colorHex,
            string specialty,
            string location,
            float rating,
            int minQty,
            double deliveryBase,
            float etaSeconds,
            float mult,
            float bulkDisc,
            int bulkThresh,
            MaterialCategory primaryCat)
        {
            var sup = new SupplierProfile
            {
                supplierId = id,
                name = name,
                badgeCode = badge,
                logoColorHex = colorHex,
                specialtySummary = specialty,
                businessLocation = location,
                rating = rating,
                minimumOrderQty = minQty,
                deliveryChargeBase = deliveryBase,
                estimatedDeliverySeconds = etaSeconds,
                priceMultiplier = mult,
                bulkDiscountPercent = bulkDisc,
                bulkThresholdUnits = bulkThresh,
                categories = new List<MaterialCategory> { primaryCat }
            };

            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                bool core = MarketVisualCatalog.GetCategory(mat) == primaryCat;
                int baseStock = core ? 450 : 120;
                sup.stockEntries.Add(new SupplierStockEntry
                {
                    material = mat,
                    stock = baseStock,
                    customUnitPrice = _catalog.TryGetValue(mat, out var l) ? l.baseUnitPrice : 50.0
                });
            }
            _suppliers.Add(sup);
        }

        private void AddListing(
            MaterialType mat,
            string id,
            string displayName,
            MaterialCategory category,
            string unit,
            double price,
            int stock,
            DeliveryVehicleClass recVehicle)
        {
            _catalog[mat] = new MaterialListing
            {
                material = mat,
                materialId = id,
                displayName = displayName,
                category = category,
                unitName = unit,
                baseUnitPrice = price,
                currentUnitPrice = price,
                marketStock = stock,
                recommendedVehicle = recVehicle
            };
            _inventory[mat] = 15; // starter yard stock
        }
    }
}
