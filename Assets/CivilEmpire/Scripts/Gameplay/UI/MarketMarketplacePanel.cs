using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Vehicles;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly 8-tab Phase 8 Marketplace UI:
    /// Suppliers, Materials, Shopping Cart, My Orders, Deliveries, Equipment, Warehouse, Price History.
    /// </summary>
    public sealed class MarketMarketplacePanel
    {
        public enum MarketSubTab
        {
            Suppliers = 0,
            Materials = 1,
            ShoppingCart = 2,
            MyOrders = 3,
            Deliveries = 4,
            Equipment = 5,
            Warehouse = 6,
            PriceHistory = 7
        }

        private enum MaterialSortMode
        {
            Category = 0,
            PriceAscending = 1,
            PriceDescending = 2,
            StockDescending = 3
        }

        private readonly MaterialsMarketManager _market;
        private readonly VehicleFleetManager _fleet;
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        private MarketSubTab _subTab = MarketSubTab.Materials;
        private MaterialCategory? _categoryFilter;
        private MaterialSortMode _sortMode = MaterialSortMode.Category;
        private string _searchQuery = string.Empty;
        private MaterialType _selectedMaterial = MaterialType.Cement;
        private MaterialQualityGrade _selectedGrade = MaterialQualityGrade.Standard;
        private string _selectedSupplierId = "civic_depot";
        private int _orderQuantity = 20;
        private DeliveryVehicleClass _selectedVehicle = DeliveryVehicleClass.MediumCargoTruck;
        private string _destinationTarget = "WAREHOUSE";
        private bool _confirmCheckoutPending;
        private VehicleType? _selectedEquipmentType;

        // Lightweight offscreen 3D material/equipment preview
        private GameObject _previewStage;
        private Camera _previewCam;
        private RenderTexture _previewRt;
        private GameObject _previewProp;
        private string _previewLoadedKey = string.Empty;

        public MarketMarketplacePanel(
            MaterialsMarketManager market,
            VehicleFleetManager fleet,
            LandManager land,
            PlayerEconomyManager economy,
            Action<string> setBanner,
            Action rebuildRequested)
        {
            _market = market;
            _fleet = fleet;
            _land = land;
            _economy = economy;
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
        }

        public void Cleanup()
        {
            if (_previewProp != null) UnityEngine.Object.Destroy(_previewProp);
            if (_previewStage != null) UnityEngine.Object.Destroy(_previewStage);
            if (_previewRt != null)
            {
                _previewRt.Release();
                UnityEngine.Object.Destroy(_previewRt);
            }
            _previewLoadedKey = string.Empty;
        }

        public void OpenSubTab(MarketSubTab tab)
        {
            _subTab = tab;
            _confirmCheckoutPending = false;
            _rebuildRequested?.Invoke();
        }

        public void BuildDashboard(Transform contentRoot, Text headerText)
        {
            if (headerText != null)
                headerText.text = "SUPPLIERS, MATERIALS, DELIVERIES, WAREHOUSE & EQUIPMENT MARKETPLACE";

            if (_market == null)
            {
                UIBuilderHelper.CreateText("NoMarket", contentRoot, "MaterialsMarketManager unavailable.", 18, Color.white);
                return;
            }

            // 1. 8-Tab Navigation Bar
            var strip = UIBuilderHelper.CreatePanel("MarketSubTabs", contentRoot, new Color(0.11f, 0.15f, 0.22f, 1f),
                new Vector2(0.01f, 0.88f), new Vector2(0.99f, 0.985f), Vector2.zero, Vector2.zero);
            var hlg = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(5, 5, 5, 5);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddTabBtn(strip, "Suppliers (10)", MarketSubTab.Suppliers);
            AddTabBtn(strip, "Materials (12)", MarketSubTab.Materials);
            AddTabBtn(strip, $"Cart ({_market.ShoppingCart.Count})", MarketSubTab.ShoppingCart);
            AddTabBtn(strip, $"Orders ({_market.Orders.Count})", MarketSubTab.MyOrders);
            AddTabBtn(strip, "Deliveries", MarketSubTab.Deliveries);
            AddTabBtn(strip, $"Equipment ({(_fleet != null ? _fleet.Catalog.Count : 10)})", MarketSubTab.Equipment);
            AddTabBtn(strip, "Warehouse", MarketSubTab.Warehouse);
            AddTabBtn(strip, "Price History", MarketSubTab.PriceHistory);

            switch (_subTab)
            {
                case MarketSubTab.Suppliers: BuildSuppliersTab(contentRoot); break;
                case MarketSubTab.Materials: BuildMaterialsTab(contentRoot); break;
                case MarketSubTab.ShoppingCart: BuildShoppingCartTab(contentRoot); break;
                case MarketSubTab.MyOrders: BuildMyOrdersTab(contentRoot); break;
                case MarketSubTab.Deliveries: BuildDeliveriesTab(contentRoot); break;
                case MarketSubTab.Equipment: BuildEquipmentTab(contentRoot); break;
                case MarketSubTab.Warehouse: BuildWarehouseTab(contentRoot); break;
                case MarketSubTab.PriceHistory: BuildPriceHistoryTab(contentRoot); break;
            }
        }

        private void BuildSuppliersTab(Transform root)
        {
            var left = UIBuilderHelper.CreateScrollColumn("SupList", root, new Vector2(0.01f, 0.02f), new Vector2(0.54f, 0.865f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("SupDetail", root, new Vector2(0.555f, 0.02f), new Vector2(0.99f, 0.865f), 6);

            for (int i = 0; i < _market.Suppliers.Count; i++)
            {
                var s = _market.Suppliers[i];
                bool sel = s.supplierId == _selectedSupplierId;
                AddBtn($"Sup_{s.supplierId}", left,
                    $"[{s.badgeCode}] {s.name}  •  ★ {s.rating:F1}  •  {s.specialtySummary}\n" +
                    $"Rate x{s.priceMultiplier:F2} | Bulk -{s.bulkDiscountPercent}% @{s.bulkThresholdUnits}+ | Min {s.minimumOrderQty} | Delivery ${s.deliveryChargeBase:N0}",
                    sel ? new Color(0.18f, 0.48f, 0.68f) : new Color(0.15f, 0.21f, 0.29f), () =>
                    {
                        _selectedSupplierId = s.supplierId;
                        _rebuildRequested?.Invoke();
                    }, 13, 52f);
            }

            var sup = _market.GetSupplierById(_selectedSupplierId);
            if (sup == null) return;

            var sb = new StringBuilder();
            sb.AppendLine($"<b>[{sup.badgeCode}] {sup.name}</b>");
            sb.AppendLine($"Specialty: {sup.specialtySummary}");
            sb.AppendLine($"Location: {sup.businessLocation}  |  Rating: ★ {sup.rating:F1}/5.0");
            sb.AppendLine($"Minimum Order: {sup.minimumOrderQty} units  |  Est. Transit: {sup.estimatedDeliverySeconds:F1}s");
            sb.AppendLine($"Base Delivery Charge: ${sup.deliveryChargeBase:N0}  |  Bulk Discount: {sup.bulkDiscountPercent}% @ {sup.bulkThresholdUnits}+ units");
            AddText("SupInfo", right, sb.ToString(), 14, Color.white, 130f);

            AddText("SupStockHdr", right, "Offered Material Unit Prices & Available Stock:", 14, new Color(0.95f, 0.84f, 0.35f), 26f);
            foreach (var kv in _market.Catalog)
            {
                double unit = _market.QuoteUnitPrice(kv.Key, MaterialQualityGrade.Standard, 1, sup.supplierId, out _);
                int stock = sup.GetStock(kv.Key);
                AddBtn($"SupMat_{kv.Key}", right,
                    $"{kv.Key}: ${unit:F2}/{kv.Value.unitName} (Stock: {stock}) — Order 20 -> Cart",
                    new Color(0.18f, 0.34f, 0.48f), () =>
                    {
                        _selectedMaterial = kv.Key;
                        _orderQuantity = Math.Max(20, sup.minimumOrderQty);
                        _market.AddToCart(kv.Key, _selectedGrade, _orderQuantity, sup.supplierId, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 13, 38f);
            }
        }

        private void BuildMaterialsTab(Transform root)
        {
            var topBar = UIBuilderHelper.CreatePanel("MatFilterBar", root, new Color(0.10f, 0.14f, 0.20f),
                new Vector2(0.01f, 0.77f), new Vector2(0.54f, 0.865f), Vector2.zero, Vector2.zero);
            var hlg = topBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(4, 4, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var search = UIBuilderHelper.CreateInputField("MatSearch", topBar, "Search material...", _searchQuery, 13);
            search.onEndEdit.AddListener(v =>
            {
                _searchQuery = v ?? string.Empty;
                _rebuildRequested?.Invoke();
            });

            UIBuilderHelper.CreateButton("CatFilterBtn", topBar,
                _categoryFilter.HasValue ? _categoryFilter.Value.ToString() : "All Categories",
                new Color(0.18f, 0.36f, 0.52f), () =>
                {
                    _categoryFilter = _categoryFilter.HasValue
                        ? (((int)_categoryFilter.Value + 1 >= 10) ? null : (MaterialCategory?)((int)_categoryFilter.Value + 1))
                        : MaterialCategory.BindersAndConcrete;
                    _rebuildRequested?.Invoke();
                }, 12);

            UIBuilderHelper.CreateButton("SortMatBtn", topBar, $"Sort: {_sortMode}",
                new Color(0.32f, 0.28f, 0.48f), () =>
                {
                    _sortMode = (MaterialSortMode)(((int)_sortMode + 1) % 4);
                    _rebuildRequested?.Invoke();
                }, 12);

            var listCol = UIBuilderHelper.CreateScrollColumn("MatList", root, new Vector2(0.01f, 0.02f), new Vector2(0.54f, 0.76f), 6);
            var detailCol = UIBuilderHelper.CreateScrollColumn("MatDetail", root, new Vector2(0.555f, 0.02f), new Vector2(0.99f, 0.865f), 6);

            var items = BuildFilteredMaterialList();
            for (int i = 0; i < items.Count; i++)
            {
                var l = items[i];
                bool isSel = l.material == _selectedMaterial;
                int owned = _market.GetQuantity(l.material);
                AddBtn($"Mat_{l.material}", listCol,
                    $"{l.displayName} ({l.materialId})  |  Stock: {owned} owned / {l.marketStock} mkt\n" +
                    $"${l.currentUnitPrice:F2}/{l.unitName}  •  {l.category}  •  Via {l.recommendedVehicle}",
                    isSel ? new Color(0.20f, 0.48f, 0.68f) : new Color(0.16f, 0.22f, 0.30f), () =>
                    {
                        _selectedMaterial = l.material;
                        _selectedVehicle = l.recommendedVehicle;
                        _rebuildRequested?.Invoke();
                    }, 13, 50f);
            }

            if (_market.Catalog.TryGetValue(_selectedMaterial, out var active))
            {
                Update3DPreview(MarketVisualCatalog.GetMaterialResourcePath(active.material), false);
                if (_previewRt != null)
                {
                    var holder = new GameObject("MatPreviewFrame", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
                    holder.transform.SetParent(detailCol, false);
                    holder.GetComponent<RawImage>().texture = _previewRt;
                    var le = holder.GetComponent<LayoutElement>();
                    le.minHeight = 132f;
                    le.preferredHeight = 132f;
                }

                double unit = _market.QuoteUnitPrice(active.material, _selectedGrade, _orderQuantity, _selectedSupplierId, out float discPct);
                var sup = _market.GetSupplierById(_selectedSupplierId);
                AddText("MatHdr", detailCol,
                    $"<b>{active.displayName}</b> [{active.materialId}]\n" +
                    $"Grade: {_selectedGrade} | Quote: <color=#FFD166>${unit:F2}</color>/{active.unitName} (Bulk -{discPct}%)\n" +
                    $"Total Line Est: ${unit * _orderQuantity:N2} | Warehouse: {_market.GetWarehouseQuantity(active.material)}",
                    13, Color.white, 74f);

                AddBtn("GradeCycleBtn", detailCol, $"Quality Grade: {_selectedGrade} (Tap to Switch Economy / Standard / Premium)",
                    new Color(0.26f, 0.34f, 0.48f), () =>
                    {
                        _selectedGrade = (MaterialQualityGrade)(((int)_selectedGrade + 1) % 3);
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                AddBtn("QtyCycleBtn", detailCol, $"Order Quantity: {_orderQuantity} units (Tap to Cycle +10 / +25)",
                    new Color(0.22f, 0.36f, 0.50f), () =>
                    {
                        _orderQuantity = _orderQuantity >= 100 ? 10 : (_orderQuantity + 15);
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                AddBtn("AddToCartBtn", detailCol,
                    $"ADD {_orderQuantity}x {active.material} FROM {(sup != null ? sup.name : _selectedSupplierId)} TO CART",
                    new Color(0.16f, 0.58f, 0.30f), () =>
                    {
                        bool ok = _market.AddToCart(active.material, _selectedGrade, _orderQuantity, _selectedSupplierId, out string msg);
                        _setBanner?.Invoke(msg);
                        if (ok) _rebuildRequested?.Invoke();
                    }, 14, 42f);

                AddText("CmpSupHdr", detailCol, "Supplier Price Comparison (Select Best Offer):", 14, new Color(0.95f, 0.84f, 0.35f), 26f);
                for (int i = 0; i < _market.Suppliers.Count; i++)
                {
                    var s = _market.Suppliers[i];
                    double q = _market.QuoteUnitPrice(active.material, _selectedGrade, _orderQuantity, s.supplierId, out float d);
                    int st = s.GetStock(active.material);
                    AddBtn($"Cmp_{s.supplierId}", detailCol,
                        $"{s.name} (★{s.rating:F1}): ${q:F2}/u (-{d}%) | Stock {st}",
                        s.supplierId == _selectedSupplierId ? new Color(0.20f, 0.48f, 0.68f) : new Color(0.16f, 0.22f, 0.30f), () =>
                        {
                            _selectedSupplierId = s.supplierId;
                            _rebuildRequested?.Invoke();
                        }, 12, 32f);
                }
            }
        }

        private void BuildShoppingCartTab(Transform root)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CartItems", root, new Vector2(0.01f, 0.02f), new Vector2(0.55f, 0.865f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("CheckoutCol", root, new Vector2(0.565f, 0.02f), new Vector2(0.99f, 0.865f), 6);

            if (_market.ShoppingCart.Count == 0)
            {
                AddText("CartEmpty", left, "Shopping Cart is empty. Add materials from Materials or Suppliers tabs.", 15, Color.gray, 44f);
            }
            else
            {
                for (int i = 0; i < _market.ShoppingCart.Count; i++)
                {
                    var item = _market.ShoppingCart[i];
                    double line = Math.Round(item.lockedUnitPrice * item.quantity, 2);
                    AddText($"CItem_{item.itemId}", left,
                        $"<b>{item.material} ({item.grade})</b> x{item.quantity} — <color=#FFD166>${line:N2}</color> ({item.supplierName})",
                        13, Color.white, 28f);

                    AddBtn($"CPlus_{item.itemId}", left, $"+10 {item.material} (Qty: {item.quantity})",
                        new Color(0.18f, 0.42f, 0.56f), () =>
                        {
                            _market.UpdateCartItemQuantity(item.itemId, item.quantity + 10);
                            _rebuildRequested?.Invoke();
                        }, 12, 30f);

                    AddBtn($"CDel_{item.itemId}", left, $"Remove {item.material} from Cart",
                        new Color(0.56f, 0.22f, 0.22f), () =>
                        {
                            _market.UpdateCartItemQuantity(item.itemId, 0);
                            _rebuildRequested?.Invoke();
                        }, 12, 30f);
                }
            }

            _market.CalculateCartBreakdown(_selectedVehicle, out double sub, out double disc, out double tax, out double trn, out double tot);
            AddText("BreakHdr", right,
                $"<b>Order Summary & Price Breakdown</b>\n" +
                $"Subtotal: ${sub:N2}  (Bulk Saved: ${disc:N2})\n" +
                $"Tax (5%): ${tax:N2}\n" +
                $"Transport ({_selectedVehicle}): ${trn:N2}\n" +
                $"<b>Total Payable: <color=#80ED99>${tot:N2}</color></b>",
                14, Color.white, 118f);

            AddBtn("DestBtn", right, $"Deliver To: {_destinationTarget} (Tap to Switch Warehouse / Owned Plots)",
                new Color(0.20f, 0.36f, 0.54f), () =>
                {
                    CycleDeliveryDestination();
                    _rebuildRequested?.Invoke();
                }, 13, 38f);

            AddBtn("TruckClassBtn", right, $"Delivery Vehicle: {_selectedVehicle} (Tap to Cycle)",
                new Color(0.28f, 0.34f, 0.48f), () =>
                {
                    _selectedVehicle = (DeliveryVehicleClass)(((int)_selectedVehicle + 1) % 5);
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            if (!_confirmCheckoutPending)
            {
                AddBtn("ReviewOrderBtn", right, $"PROCEED TO CONFIRMATION (${tot:N2})",
                    new Color(0.20f, 0.52f, 0.34f), () =>
                    {
                        if (_market.ShoppingCart.Count == 0)
                        {
                            _setBanner?.Invoke("Add materials to your cart first.");
                            return;
                        }
                        _confirmCheckoutPending = true;
                        _rebuildRequested?.Invoke();
                    }, 14, 42f);
            }
            else
            {
                AddText("ConfWarn", right, $"Confirm deducting ${tot:N2} and dispatching {_selectedVehicle} -> {_destinationTarget}?",
                    13, new Color(1f, 0.86f, 0.35f), 42f);
                AddBtn("ConfirmPayBtn", right, $"CONFIRM & PAY ${tot:N2}",
                    new Color(0.14f, 0.62f, 0.28f), () =>
                    {
                        _confirmCheckoutPending = false;
                        string key = $"CART-{DateTime.UtcNow.Ticks}";
                        bool ok = _market.TryConfirmCartOrder(_destinationTarget, _selectedVehicle, key, out _, out string msg);
                        _setBanner?.Invoke(msg);
                        if (ok) _subTab = MarketSubTab.MyOrders;
                        _rebuildRequested?.Invoke();
                    }, 14, 42f);
            }
        }

        private void BuildMyOrdersTab(Transform root)
        {
            var col = UIBuilderHelper.CreateScrollColumn("OrdersCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, 0.865f), 6);
            if (_market.Orders.Count == 0)
            {
                AddText("NoOrds", col, "No marketplace orders placed yet.", 15, Color.gray, 40f);
                return;
            }
            for (int i = _market.Orders.Count - 1; i >= 0; i--)
            {
                var o = _market.Orders[i];
                AddText($"Ord_{o.orderId}", col,
                    $"<b>{o.orderId}</b> [{o.invoiceNumber}] • Status: <b>{o.status}</b> • Total: ${o.totalCharged:N2} • Dest: {o.targetPlotId} • {o.statusNote}",
                    13, o.status == MarketplaceOrderStatus.Cancelled ? Color.gray : Color.white, 30f);

                if (o.status < MarketplaceOrderStatus.Dispatched && o.status != MarketplaceOrderStatus.Cancelled)
                {
                    AddBtn($"Cancel_{o.orderId}", col, $"Cancel Order {o.orderId} & Refund (${o.totalCharged:N2})",
                        new Color(0.64f, 0.22f, 0.22f), () =>
                        {
                            _market.TryCancelOrder(o.orderId, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);
                }
            }
        }

        private void BuildDeliveriesTab(Transform root)
        {
            var col = UIBuilderHelper.CreateScrollColumn("DeliveriesCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, 0.865f), 6);
            if (_market.Orders.Count == 0)
            {
                AddText("NoDel", col, "No active or past deliveries.", 15, Color.gray, 40f);
                return;
            }
            for (int i = _market.Orders.Count - 1; i >= 0; i--)
            {
                var o = _market.Orders[i];
                if (o.status == MarketplaceOrderStatus.Cancelled) continue;
                AddText($"Del_{o.orderId}", col,
                    $"Truck: <b>{o.deliveryVehicle}</b> • Order {o.orderId} -> {o.targetPlotId} | Status: {o.status} | ETA: {o.remainingTransitSeconds:F1}s | Units: {o.TotalUnits}",
                    13, Color.white, 28f);

                if (o.status != MarketplaceOrderStatus.Delivered)
                {
                    AddBtn($"ArrNow_{o.orderId}", col, $"Confirm Arrival & Unload {o.orderId} Now",
                        new Color(0.18f, 0.54f, 0.34f), () =>
                        {
                            _market.TryCompleteDeliveryNow(o.orderId, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);
                }
            }
        }

        private void BuildEquipmentTab(Transform root)
        {
            var left = UIBuilderHelper.CreateScrollColumn("EqList", root, new Vector2(0.01f, 0.02f), new Vector2(0.54f, 0.865f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("EqDetail", root, new Vector2(0.555f, 0.02f), new Vector2(0.99f, 0.865f), 6);

            if (_fleet == null || _fleet.Fleet.Count == 0)
            {
                AddText("NoFleet", left, "Equipment fleet unavailable.", 15, Color.gray, 36f);
                return;
            }

            if (!_selectedEquipmentType.HasValue) _selectedEquipmentType = _fleet.Fleet[0].Type;

            for (int i = 0; i < _fleet.Fleet.Count; i++)
            {
                var v = _fleet.Fleet[i];
                if (v == null) continue;
                bool isSel = v.Type == _selectedEquipmentType.Value;
                string badge = v.IsOwned ? "OWNED" : (v.IsRented ? $"RENTED ({v.RentalDaysRemaining}d)" : $"Rent ${v.RentalRatePerDay:N0}/d | Buy ${v.PurchasePrice:N0}");
                AddBtn($"Eq_{v.Type}_{i}", left,
                    $"{v.DisplayName} [{v.Type}] — {badge}\n" +
                    $"Cond: {v.Condition01 * 100f:F0}% | Fuel: {v.FuelConsumptionPerHour:F1}L/h | Req Op: {v.RequiredProfession}",
                    isSel ? new Color(0.20f, 0.48f, 0.68f) : new Color(0.16f, 0.22f, 0.30f), () =>
                    {
                        _selectedEquipmentType = v.Type;
                        _rebuildRequested?.Invoke();
                    }, 12, 48f);
            }

            var sel = _fleet.Fleet.Find(x => x != null && x.Type == _selectedEquipmentType.Value);
            if (sel != null)
            {
                AddText("EqStats", right,
                    $"<b>{sel.DisplayName}</b> ({sel.Type})\n" +
                    $"Status: {(sel.IsOwned ? "Owned" : (sel.IsRented ? "Rented" : "Available for Purchase / Rental"))}\n" +
                    $"Purchase Price: ${sel.PurchasePrice:N0}  |  Rental: ${sel.RentalRatePerDay:N0}/day\n" +
                    $"Condition: {sel.Condition01 * 100f:F0}% ({sel.ConditionState}) | Durability: {sel.Durability01 * 100f:F0}%\n" +
                    $"Fuel: {sel.FuelConsumptionPerHour:F1} L/hr  |  Op Cost: ${sel.OperatingCostPerUse:N0}/use\n" +
                    $"Required Operator: {sel.RequiredProfession}  |  Plot: {(string.IsNullOrEmpty(sel.AssignedPlotId) ? "None" : sel.AssignedPlotId)}",
                    13, Color.white, 130f);

                string targetPlot = GetBestOwnedPlotId();
                if (!sel.IsOwned && !sel.IsRented)
                {
                    AddBtn("RentEqBtn", right, $"Rent {sel.DisplayName} (3 Days = ${sel.RentalRatePerDay * 3:N0}) -> {targetPlot}",
                        new Color(0.22f, 0.46f, 0.66f), () =>
                        {
                            _fleet.TryRentEquipment(sel, targetPlot, 3, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 38f);

                    AddBtn("BuyEqBtn", right, $"Purchase {sel.DisplayName} (${sel.PurchasePrice:N0})",
                        new Color(0.18f, 0.56f, 0.30f), () =>
                        {
                            bool ok = _fleet.TryPurchaseVehicle(sel);
                            _setBanner?.Invoke(ok ? $"Purchased {sel.DisplayName}!" : "Insufficient funds.");
                            _rebuildRequested?.Invoke();
                        }, 13, 38f);
                }

                AddBtn("OpEqBtn", right, $"Assign & Operate on {targetPlot}",
                    new Color(0.76f, 0.44f, 0.12f), () =>
                    {
                        var plot = _land != null ? _land.GetPlotById(targetPlot) : null;
                        var site = plot != null ? plot.GetComponent<ConstructionSite>() : null;
                        sel.TryAssignAndOperateForSite(site, _economy, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 13, 36f);

                AddBtn("MaintEqBtn", right, $"Service / Repair Equipment ({sel.Condition01 * 100f:F0}%)",
                    new Color(0.32f, 0.36f, 0.48f), () =>
                    {
                        _fleet.TryMaintainEquipment(sel, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                if (sel.IsRented)
                {
                    AddBtn("RetEqBtn", right, $"Return Rented {sel.DisplayName}",
                        new Color(0.62f, 0.24f, 0.24f), () =>
                        {
                            _fleet.TryReturnRentedEquipment(sel, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);
                }
            }
        }

        private void BuildWarehouseTab(Transform root)
        {
            var left = UIBuilderHelper.CreateScrollColumn("WhStock", root, new Vector2(0.01f, 0.02f), new Vector2(0.55f, 0.865f), 5);
            var right = UIBuilderHelper.CreateScrollColumn("WhLogs", root, new Vector2(0.565f, 0.02f), new Vector2(0.99f, 0.865f), 5);

            string targetPlot = GetBestOwnedPlotId();
            var lowAlerts = _market.GetLowStockAlerts(12);
            AddText("WhSummary", left,
                $"<b>Player Warehouse Capacity:</b> {_market.TotalWarehouseUnits} / {_market.WarehouseCapacity} units\n" +
                $"Target Owned Plot: <b>{targetPlot}</b>  |  Low Stock Alerts (<12): <color=#FFD166>{lowAlerts.Count}</color>",
                13, Color.white, 48f);

            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType)))
            {
                int wh = _market.GetWarehouseQuantity(mat);
                int siteQ = string.IsNullOrEmpty(targetPlot) ? 0 : _market.GetSiteQuantity(targetPlot, mat);
                int res = _market.GetReservedQuantity(mat);
                int used = _market.GetUsedQuantity(mat);
                int dmg = _market.GetDamagedQuantity(mat);

                AddBtn($"Xfer_{mat}", left,
                    $"{mat}: WH {wh} | Site {siteQ} | InTransit {_market.GetIncomingQuantity(mat)} | Used {used} (Dmg {dmg}, Res {res}) [Send +10 -> Site]",
                    wh <= 10 ? new Color(0.46f, 0.24f, 0.16f) : new Color(0.16f, 0.26f, 0.36f), () =>
                    {
                        _market.TryTransferWarehouseToPlot(targetPlot, mat, 10, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 12, 34f);
            }

            AddText("LogHdr", right, "Material Consumption & Spoilage Reports", 14, new Color(0.95f, 0.84f, 0.35f), 26f);
            if (_market.ConsumptionLogs.Count == 0)
            {
                AddText("NoLogs", right, "No stage consumptions recorded yet.", 13, Color.gray, 28f);
            }
            for (int i = _market.ConsumptionLogs.Count - 1; i >= 0 && i >= _market.ConsumptionLogs.Count - 24; i--)
            {
                var l = _market.ConsumptionLogs[i];
                AddText($"CLog_{l.logId}", right, $"{l.plotId}: -{l.quantity}x {l.material} ({l.reason})", 12, Color.white, 22f);
            }
        }

        private void BuildPriceHistoryTab(Transform root)
        {
            var col = UIBuilderHelper.CreateScrollColumn("PriceHistCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, 0.865f), 5);
            AddBtn("TickMarketBtn", col, $"Simulate Market Price Tick (Current: Tick #{_market.MarketTickIndex})",
                new Color(0.22f, 0.44f, 0.62f), () =>
                {
                    _market.FluctuatePrices();
                    _setBanner?.Invoke($"Market prices updated to Tick #{_market.MarketTickIndex}.");
                    _rebuildRequested?.Invoke();
                }, 14, 38f);

            for (int i = _market.PriceHistory.Count - 1; i >= 0 && i >= _market.PriceHistory.Count - 36; i--)
            {
                var pt = _market.PriceHistory[i];
                string colTag = pt.deltaPercent >= 0f ? "#FF8A80" : "#80ED99";
                AddText($"PH_{i}", col,
                    $"[{pt.timestampLabel}] <b>{pt.material}</b>: ${pt.unitPrice:F2}  (<color={colTag}>{(pt.deltaPercent >= 0 ? "+" : "")}{pt.deltaPercent:F1}%</color>)",
                    13, Color.white, 24f);
            }
        }

        private List<MaterialListing> BuildFilteredMaterialList()
        {
            var list = new List<MaterialListing>();
            foreach (var kv in _market.Catalog)
            {
                var l = kv.Value;
                if (_categoryFilter.HasValue && l.category != _categoryFilter.Value) continue;
                if (!string.IsNullOrWhiteSpace(_searchQuery) &&
                    !l.displayName.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) &&
                    !l.material.ToString().Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                list.Add(l);
            }
            list.Sort((a, b) => _sortMode switch
            {
                MaterialSortMode.PriceAscending => a.currentUnitPrice.CompareTo(b.currentUnitPrice),
                MaterialSortMode.PriceDescending => b.currentUnitPrice.CompareTo(a.currentUnitPrice),
                MaterialSortMode.StockDescending => b.marketStock.CompareTo(a.marketStock),
                _ => ((int)a.category).CompareTo((int)b.category)
            });
            return list;
        }

        private void CycleDeliveryDestination()
        {
            var opts = new List<string> { "WAREHOUSE" };
            if (_land != null)
            {
                for (int i = 0; i < _land.Plots.Count; i++)
                {
                    if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) opts.Add(_land.Plots[i].PlotId);
                }
            }
            int idx = opts.IndexOf(_destinationTarget);
            _destinationTarget = opts[(idx + 1) % opts.Count];
        }

        private string GetBestOwnedPlotId()
        {
            if (_land?.SelectedPlot != null && _land.SelectedPlot.IsOwnedBy(_land.LocalPlayerId))
                return _land.SelectedPlot.PlotId;
            if (_land != null)
            {
                for (int i = 0; i < _land.Plots.Count; i++)
                    if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) return _land.Plots[i].PlotId;
            }
            return "PLOT-RES-01";
        }

        private void Update3DPreview(string resourcePath, bool tallFrame)
        {
            if (_previewStage == null)
            {
                _previewStage = new GameObject("MarketPreviewStage");
                _previewStage.transform.position = new Vector3(40f, -60f, 0f);
                var camGo = new GameObject("MarketPreviewCamera", typeof(Camera));
                camGo.transform.SetParent(_previewStage.transform, false);
                camGo.transform.localPosition = new Vector3(2.1f, 1.55f, 2.3f);
                camGo.transform.LookAt(_previewStage.transform.position + new Vector3(0f, 0.45f, 0f));

                var lightGo = new GameObject("MarketPreviewLight", typeof(Light));
                lightGo.transform.SetParent(_previewStage.transform, false);
                lightGo.transform.localRotation = Quaternion.Euler(42f, -135f, 0f);
                var l = lightGo.GetComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.2f;

                _previewCam = camGo.GetComponent<Camera>();
                _previewCam.clearFlags = CameraClearFlags.SolidColor;
                _previewCam.backgroundColor = new Color(0.11f, 0.15f, 0.21f, 1f);
                _previewCam.fieldOfView = 34f;

                _previewRt = new RenderTexture(340, 180, 16);
                _previewCam.targetTexture = _previewRt;
            }

            if (_previewLoadedKey == resourcePath && _previewProp != null) return;
            _previewLoadedKey = resourcePath;
            if (_previewProp != null) UnityEngine.Object.Destroy(_previewProp);

            var prefab = Resources.Load<GameObject>(resourcePath);
            if (prefab != null)
            {
                _previewProp = UnityEngine.Object.Instantiate(prefab, _previewStage.transform);
                _previewProp.transform.localPosition = Vector3.zero;
                _previewProp.transform.localRotation = Quaternion.Euler(0f, 25f, 0f);
            }
            if (_previewCam != null) _previewCam.Render();
        }

        private void AddTabBtn(Transform parent, string label, MarketSubTab tab)
        {
            Color col = _subTab == tab ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.16f, 0.22f, 0.30f);
            UIBuilderHelper.CreateButton($"MTab_{tab}", parent, label, col, () =>
            {
                _subTab = tab;
                _confirmCheckoutPending = false;
                _rebuildRequested?.Invoke();
            }, 12);
        }

        private static Button AddBtn(string name, Transform parent, string label, Color col, UnityEngine.Events.UnityAction onClick, int fontSize, float height)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, fontSize);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return btn;
        }

        private static Text AddText(string name, Transform parent, string text, int fontSize, Color col, float height)
        {
            var txt = UIBuilderHelper.CreateText(name, parent, text, fontSize, col);
            var le = txt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return txt;
        }
    }

    internal static class FleetUiExt
    {
        public static ConstructionVehicle Find(this IReadOnlyList<ConstructionVehicle> list, Predicate<ConstructionVehicle> pred)
        {
            for (int i = 0; i < list.Count; i++)
                if (pred(list[i])) return list[i];
            return null;
        }
    }
}
