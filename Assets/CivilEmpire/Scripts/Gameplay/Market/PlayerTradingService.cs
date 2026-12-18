using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Vehicles;
using UnityEngine;

namespace CivilEmpire.Market
{
    /// <summary>
    /// Phase 11E Player-to-Player Material Marketplace & Equipment Rental Coordinator.
    /// Reuses PlayerEconomyManager, MaterialsMarketManager, VehicleFleetManager,
    /// MultiplayerManager (Socket.IO) and BackendApiClient without duplicating inventory or wallets.
    /// </summary>
    public sealed class PlayerTradingService : MonoBehaviour
    {
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private OnlineAuthService authService;
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private MaterialsMarketManager market;
        [SerializeField] private VehicleFleetManager fleet;

        private readonly List<PlayerMaterialListingDto> _materialListings = new();
        private readonly List<EquipmentRentalListingDto> _rentalListings = new();
        private readonly List<PlayerTradeTransactionDto> _purchases = new();
        private readonly List<PlayerTradeTransactionDto> _sales = new();
        private readonly List<EquipmentRentalBookingDto> _rentals = new();
        private readonly List<PlayerOwnedEquipmentDto> _ownedEquipment = new();
        private readonly List<MarketplaceReviewDto> _simReviews = new();
        private readonly HashSet<string> _simIdem = new();
        private readonly Dictionary<string, int> _simOtherInv = new();

        private IMultiplayerProvider _boundProvider;

        public bool IsLiveBackendMode =>
            multiplayer != null && !multiplayer.IsSimulatedSession && apiClient != null && apiClient.HasAuthToken;

        public bool IsSimulatedSandbox => !IsLiveBackendMode;

        public IReadOnlyList<PlayerMaterialListingDto> MaterialListings => _materialListings;
        public IReadOnlyList<EquipmentRentalListingDto> RentalListings => _rentalListings;
        public IReadOnlyList<PlayerTradeTransactionDto> Purchases => _purchases;
        public IReadOnlyList<PlayerTradeTransactionDto> Sales => _sales;
        public IReadOnlyList<EquipmentRentalBookingDto> Rentals => _rentals;
        public IReadOnlyList<PlayerOwnedEquipmentDto> OwnedEquipment => _ownedEquipment;
        public SellerReputationDto CachedReputation { get; private set; }
        public string LastStatusMessage { get; private set; } = string.Empty;

        public string LocalPlayerId
        {
            get
            {
                if (IsLiveBackendMode && apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                if (authService != null && !string.IsNullOrEmpty(authService.CurrentProfile.playerId))
                    return authService.CurrentProfile.playerId;
                return "local-player";
            }
        }

        public string LocalPlayerName
        {
            get
            {
                if (authService != null && !string.IsNullOrWhiteSpace(authService.CurrentProfile.displayName))
                    return authService.CurrentProfile.displayName;
                return economy != null ? economy.CompanyName : "CivilBuilder";
            }
        }

        private void Awake()
        {
            ResolveDependencies();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            BindProviderEvents();
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            UnbindProviderEvents();
        }

        public void ConfigureForTests(
            MultiplayerManager mp,
            BackendApiClient api,
            OnlineAuthService auth,
            PlayerEconomyManager econ,
            MaterialsMarketManager mkt,
            VehicleFleetManager veh)
        {
            multiplayer = mp;
            apiClient = api;
            authService = auth;
            economy = econ;
            market = mkt;
            fleet = veh;

            _materialListings.Clear();
            _rentalListings.Clear();
            _purchases.Clear();
            _sales.Clear();
            _rentals.Clear();
            _ownedEquipment.Clear();
            _simReviews.Clear();
            _simIdem.Clear();
            _simOtherInv.Clear();
            CachedReputation = null;
            BindProviderEvents();
        }

        private void ResolveDependencies()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (market == null) market = FindAnyObjectByType<MaterialsMarketManager>();
            if (fleet == null) fleet = FindAnyObjectByType<VehicleFleetManager>();
        }

        public void SeedSimulatedMarketplace()
        {
            if (_materialListings.Exists(l => l.isSimulated)) return;
            _materialListings.Add(new PlayerMaterialListingDto
            {
                listingId = "SIM-LST-101",
                sellerId = "npc-vendor-sim-1",
                sellerName = "[SIM] Apex Builders Supply",
                materialType = "Cement",
                qualityGrade = "Premium",
                initialQuantity = 60,
                availableQuantity = 60,
                unitPrice = 340,
                location = "Harbor Industrial Zone",
                status = "Active",
                isSimulated = true
            });
            _materialListings.Add(new PlayerMaterialListingDto
            {
                listingId = "SIM-LST-102",
                sellerId = "npc-vendor-sim-2",
                sellerName = "[SIM] Metro Steel Works",
                materialType = "Steel",
                qualityGrade = "Standard",
                initialQuantity = 40,
                availableQuantity = 40,
                unitPrice = 810,
                location = "East Civic Depot",
                status = "Active",
                isSimulated = true
            });

            if (_rentalListings.Count == 0)
            {
                _rentalListings.Add(new EquipmentRentalListingDto
                {
                    rentalListingId = "SIM-RLST-201",
                    equipmentId = "SIM-EQ-EXC1",
                    ownerId = "npc-fleet-sim-1",
                    ownerName = "[SIM] Atlas Plant Hire",
                    equipmentType = "Excavator",
                    equipmentName = "Heavy Excavator CAT-320",
                    condition01 = 0.94f,
                    hourlyRate = 95,
                    dailyRate = 580,
                    projectRate = 3100,
                    location = "North Machinery Yard",
                    status = "Available",
                    isSimulated = true
                });
            }
        }

        public void RefreshMarketplace(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            BindProviderEvents();
            if (!IsLiveBackendMode)
            {
                SeedSimulatedMarketplace();
                RefreshReputation(LocalPlayerId, null);
                LastStatusMessage = $"[SIMULATED SANDBOX] {_materialListings.Count} material listings, {_rentalListings.Count} equipment rentals.";
                EventBus.Publish(new PlayerTradingUpdatedEvent(LastStatusMessage));
                onDone?.Invoke(true, LastStatusMessage);
                return;
            }

            _materialListings.RemoveAll(x => x.isSimulated);
            _rentalListings.RemoveAll(x => x.isSimulated);
            _purchases.RemoveAll(x => x.isSimulated);
            _sales.RemoveAll(x => x.isSimulated);
            _rentals.RemoveAll(x => x.isSimulated);
            _ownedEquipment.RemoveAll(x => x.isSimulated);

            apiClient.GetJson("/trading/listings?includeInactive=true", (okL, jsonL) =>
            {
                if (okL && !string.IsNullOrEmpty(jsonL))
                {
                    var w = JsonUtility.FromJson<MaterialListingsWrapper>(jsonL);
                    if (w?.listings != null)
                    {
                        _materialListings.Clear();
                        _materialListings.AddRange(w.listings);
                    }
                }

                apiClient.GetJson("/trading/rentals", (okR, jsonR) =>
                {
                    if (okR && !string.IsNullOrEmpty(jsonR))
                    {
                        var rw = JsonUtility.FromJson<RentalListingsWrapper>(jsonR);
                        if (rw?.rentals != null)
                        {
                            _rentalListings.Clear();
                            _rentalListings.AddRange(rw.rentals);
                        }
                    }

                    apiClient.GetJson("/trading/history", (okH, jsonH) =>
                    {
                        if (okH && !string.IsNullOrEmpty(jsonH))
                        {
                            var hw = JsonUtility.FromJson<PlayerTradingHistoryDto>(jsonH);
                            if (hw != null)
                            {
                                _purchases.Clear();
                                if (hw.purchases != null) _purchases.AddRange(hw.purchases);
                                _sales.Clear();
                                if (hw.sales != null) _sales.AddRange(hw.sales);
                                _rentals.Clear();
                                if (hw.rentals != null) _rentals.AddRange(hw.rentals);
                                _ownedEquipment.Clear();
                                if (hw.ownedEquipment != null) _ownedEquipment.AddRange(hw.ownedEquipment);
                            }
                            SyncAuthoritativeInventoryFromHistoryJson(jsonH);
                        }

                        RefreshReputation(LocalPlayerId, _ =>
                        {
                            LastStatusMessage = $"[LIVE BACKEND] Loaded {_materialListings.Count} listings, {_rentalListings.Count} rentals.";
                            EventBus.Publish(new PlayerTradingUpdatedEvent(LastStatusMessage));
                            onDone?.Invoke(okL || okR || okH, LastStatusMessage);
                        });
                    });
                });
            });
        }

        public void CreateMaterialListing(
            MaterialType material,
            string qualityGrade,
            int quantity,
            double unitPrice,
            string location,
            Action<bool, string, PlayerMaterialListingDto> onDone = null)
        {
            ResolveDependencies();
            if (quantity <= 0 || unitPrice < 1)
            {
                onDone?.Invoke(false, "Quantity and unit price must be positive.", null);
                return;
            }

            if (IsLiveBackendMode)
            {
                string body = $"{{\"materialType\":\"{material}\",\"qualityGrade\":\"{Escape(qualityGrade)}\",\"quantity\":{quantity},\"unitPrice\":{unitPrice},\"location\":\"{Escape(location)}\"}}";
                apiClient.PostAction("/trading/listings", body, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var dto = JsonUtility.FromJson<PlayerMaterialListingDto>(resp);
                        if (dto != null && !string.IsNullOrEmpty(dto.listingId))
                        {
                            UpsertMaterialListing(dto);
                            SyncMarketConsumeLocal(material, quantity);
                            EventBus.Publish(new PlayerTradingUpdatedEvent($"Listed {quantity}x {material} at ${unitPrice:N0}/u"));
                            onDone?.Invoke(true, $"Listed {quantity}x {material} ({dto.listingId}).", dto);
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Create listing failed."), null);
                }, false);
                return;
            }

            if (market == null || market.GetWarehouseQuantity(material) < quantity)
            {
                int avail = market != null ? market.GetWarehouseQuantity(material) : 0;
                onDone?.Invoke(false, $"Insufficient warehouse inventory for {material} (have {avail}).", null);
                return;
            }

            SyncMarketConsumeLocal(material, quantity);
            var sim = new PlayerMaterialListingDto
            {
                listingId = $"SIM-LST-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                sellerId = LocalPlayerId,
                sellerName = LocalPlayerName,
                materialType = material.ToString(),
                qualityGrade = string.IsNullOrEmpty(qualityGrade) ? "Standard" : qualityGrade,
                initialQuantity = quantity,
                availableQuantity = quantity,
                unitPrice = Math.Round(unitPrice, 2),
                location = string.IsNullOrEmpty(location) ? "Player Depot" : location,
                status = "Active",
                isSimulated = true
            };
            UpsertMaterialListing(sim);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Listed {quantity}x {material}."));
            onDone?.Invoke(true, $"[SIM] Created listing {sim.listingId}.", sim);
        }

        public void UpdateOrCancelListing(
            string listingId,
            string newStatus,
            double? newUnitPrice = null,
            Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                string pField = newUnitPrice.HasValue ? $",\"unitPrice\":{newUnitPrice.Value}" : string.Empty;
                string body = $"{{\"status\":\"{Escape(newStatus)}\"{pField}}}";
                apiClient.PatchJson($"/trading/listings/{listingId}", body, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var dto = JsonUtility.FromJson<PlayerMaterialListingDto>(resp);
                        if (dto != null) UpsertMaterialListing(dto);
                        RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Listing {listingId} updated ({newStatus})."));
                        return;
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Update listing failed."));
                });
                return;
            }

            var l = _materialListings.Find(x => x.listingId == listingId);
            if (l == null) { onDone?.Invoke(false, "Listing not found."); return; }
            if (l.sellerId != LocalPlayerId) { onDone?.Invoke(false, "Forbidden: only seller may edit listing."); return; }
            if (l.status == "Cancelled" || l.status == "SoldOut") { onDone?.Invoke(false, $"Cannot edit {l.status} listing."); return; }

            if (newUnitPrice.HasValue && newUnitPrice.Value >= 1) l.unitPrice = Math.Round(newUnitPrice.Value, 2);
            if (newStatus == "Cancelled")
            {
                int restore = Mathf.Max(0, l.availableQuantity);
                l.availableQuantity = 0;
                l.status = "Cancelled";
                if (restore > 0 && Enum.TryParse<MaterialType>(l.materialType, true, out var matEnum))
                    AddLocalWarehouseMaterial(matEnum, restore);
            }
            else if (newStatus == "Paused" || newStatus == "Active")
            {
                l.status = l.availableQuantity <= 0 ? "SoldOut" : newStatus;
            }

            EventBus.Publish(new PlayerTradingUpdatedEvent($"Listing {listingId} -> {l.status}"));
            onDone?.Invoke(true, $"Listing {listingId} updated to {l.status}.");
        }

        public void PurchaseListing(
            string listingId,
            int quantity,
            string targetPlotId,
            string explicitIdempotencyKey = null,
            Action<bool, string, PlayerTradeTransactionDto> onDone = null)
        {
            ResolveDependencies();
            if (quantity <= 0)
            {
                onDone?.Invoke(false, "Purchase quantity must be positive.", null);
                return;
            }

            string idem = string.IsNullOrEmpty(explicitIdempotencyKey)
                ? $"buy-{listingId}-{quantity}-{Guid.NewGuid().ToString("N").Substring(0, 8)}"
                : explicitIdempotencyKey;

            if (IsLiveBackendMode)
            {
                string plot = string.IsNullOrEmpty(targetPlotId) ? "WAREHOUSE" : targetPlotId;
                string body = $"{{\"quantity\":{quantity},\"targetPlotId\":\"{Escape(plot)}\"}}";
                apiClient.PostActionWithIdempotency($"/trading/listings/{listingId}/purchase", body, idem, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var tx = JsonUtility.FromJson<PlayerTradeTransactionDto>(resp);
                        if (tx != null && !string.IsNullOrEmpty(tx.transactionId))
                        {
                            UpsertTrade(_purchases, tx);
                            economy?.TryDebit(tx.totalBuyerCharged, $"Trade: {tx.quantity}x {tx.materialType}", out _, tx.targetPlotId, idem);
                            RefreshMarketplace((_, __) =>
                            {
                                EventBus.Publish(new PlayerTradingNotificationEvent("trading_purchase_completed",
                                    $"Purchased {tx.quantity}x {tx.materialType} (${tx.totalBuyerCharged:N0})."));
                                onDone?.Invoke(true, $"Order {tx.transactionId} placed.", tx);
                            });
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Purchase failed."), null);
                });
                return;
            }

            // Local Simulation sandbox with full atomic rollback + idempotency checks
            if (_simIdem.Contains(idem))
            {
                var dup = _purchases.Find(t => t.idempotencyKey == idem);
                onDone?.Invoke(dup != null, dup != null ? $"Idempotent replay prevented ({dup.transactionId})." : "Duplicate blocked.", dup);
                return;
            }

            var listing = _materialListings.Find(x => x.listingId == listingId);
            if (listing == null || listing.status != "Active")
            {
                onDone?.Invoke(false, "Listing not available.", null);
                return;
            }
            if (listing.sellerId == LocalPlayerId)
            {
                onDone?.Invoke(false, "Seller cannot purchase own listing.", null);
                return;
            }
            if (quantity > listing.availableQuantity)
            {
                onDone?.Invoke(false, $"Only {listing.availableQuantity} units available.", null);
                return;
            }

            double sub = Math.Round(listing.unitPrice * quantity, 2);
            double tax = Math.Round(sub * 0.05, 2);
            double fee = Math.Round(sub * 0.03, 2);
            double total = Math.Round(sub + tax, 2);
            if (economy == null || !economy.TryDebit(total, $"[SIM] P2P Trade {quantity}x {listing.materialType}", out _, targetPlotId, idem))
            {
                onDone?.Invoke(false, $"Insufficient funds (need ${total:N0}).", null);
                return;
            }

            listing.availableQuantity -= quantity;
            listing.reservedQuantity += quantity;
            if (listing.availableQuantity == 0) listing.status = "SoldOut";

            var simTx = new PlayerTradeTransactionDto
            {
                transactionId = $"SIM-TRD-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                listingId = listing.listingId,
                sellerId = listing.sellerId,
                sellerName = listing.sellerName,
                buyerId = LocalPlayerId,
                buyerName = LocalPlayerName,
                materialType = listing.materialType,
                qualityGrade = listing.qualityGrade,
                quantity = quantity,
                unitPrice = listing.unitPrice,
                subtotal = sub,
                taxAmount = tax,
                platformFee = fee,
                totalBuyerCharged = total,
                netSellerPayout = Math.Round(sub - fee, 2),
                targetPlotId = string.IsNullOrEmpty(targetPlotId) ? "WAREHOUSE" : targetPlotId,
                deliveryStatus = "PendingDispatch",
                idempotencyKey = idem,
                isSimulated = true
            };
            _simIdem.Add(idem);
            UpsertTrade(_purchases, simTx);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Purchased {quantity}x {listing.materialType}."));
            onDone?.Invoke(true, $"[SIM] Order {simTx.transactionId} pending delivery.", simTx);
        }

        public void DispatchTradeOrder(string transactionId, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/orders/{transactionId}/dispatch", "{}", (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var tx = JsonUtility.FromJson<PlayerTradeTransactionDto>(resp);
                        if (tx != null) UpsertTrade(_sales, tx);
                        RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Dispatched {transactionId}."));
                        return;
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Dispatch failed."));
                }, false);
                return;
            }

            var simTx = _purchases.Find(t => t.transactionId == transactionId) ?? _sales.Find(t => t.transactionId == transactionId);
            if (simTx == null || simTx.deliveryStatus != "PendingDispatch")
            {
                onDone?.Invoke(false, "Order cannot be dispatched.");
                return;
            }
            simTx.deliveryStatus = "Dispatched";
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Order {transactionId} dispatched."));
            onDone?.Invoke(true, $"[SIM] Order {transactionId} dispatched.");
        }

        public void ConfirmTradeDelivery(string transactionId, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/orders/{transactionId}/deliver", "{}", (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var res = JsonUtility.FromJson<TradeConfirmDeliveryResponse>(resp);
                        if (res?.transaction != null)
                        {
                            UpsertTrade(_purchases, res.transaction);
                            if (Enum.TryParse<MaterialType>(res.transaction.materialType, true, out var mat))
                            {
                                AddLocalWarehouseMaterial(mat, res.transaction.quantity);
                            }
                        }
                        RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Delivery confirmed for {transactionId}."));
                        return;
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Delivery confirmation failed."));
                }, false);
                return;
            }

            var simTx = _purchases.Find(t => t.transactionId == transactionId);
            if (simTx == null) { onDone?.Invoke(false, "Purchase not found."); return; }
            if (simTx.deliveryStatus == "Delivered") { onDone?.Invoke(false, "Duplicate delivery confirmation blocked."); return; }
            simTx.deliveryStatus = "Delivered";
            var lst = _materialListings.Find(l => l.listingId == simTx.listingId);
            if (lst != null) lst.reservedQuantity = Mathf.Max(0, lst.reservedQuantity - simTx.quantity);
            if (Enum.TryParse<MaterialType>(simTx.materialType, true, out var matEnum))
                AddLocalWarehouseMaterial(matEnum, simTx.quantity);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Received {simTx.quantity}x {simTx.materialType}."));
            onDone?.Invoke(true, $"[SIM] Delivered {simTx.quantity}x {simTx.materialType} into inventory.");
        }

        public void CancelAndRefundTrade(string transactionId, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/orders/{transactionId}/cancel-refund", "{}", (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var tx = JsonUtility.FromJson<PlayerTradeTransactionDto>(resp);
                        if (tx != null)
                        {
                            UpsertTrade(_purchases, tx);
                            if (tx.buyerId == LocalPlayerId)
                                economy?.Credit(tx.totalBuyerCharged, $"Trade Refund: {tx.transactionId}", tx.targetPlotId);
                        }
                        RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Cancelled & refunded {transactionId}."));
                        return;
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Refund failed."));
                }, false);
                return;
            }

            var simTx = _purchases.Find(t => t.transactionId == transactionId);
            if (simTx == null || simTx.deliveryStatus != "PendingDispatch")
            {
                onDone?.Invoke(false, "Order can only be refunded before dispatch.");
                return;
            }
            simTx.deliveryStatus = "CancelledRefunded";
            var lst = _materialListings.Find(l => l.listingId == simTx.listingId);
            if (lst != null)
            {
                lst.reservedQuantity = Mathf.Max(0, lst.reservedQuantity - simTx.quantity);
                if (lst.status != "Cancelled") { lst.availableQuantity += simTx.quantity; lst.status = "Active"; }
            }
            economy?.Credit(simTx.totalBuyerCharged, $"[SIM] Trade Refund {simTx.transactionId}", simTx.targetPlotId);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Refunded ${simTx.totalBuyerCharged:N0}."));
            onDone?.Invoke(true, $"[SIM] Cancelled {transactionId} & refunded ${simTx.totalBuyerCharged:N0}.");
        }

        // ===== EQUIPMENT OWNERSHIP & RENTALS =====

        public void AcquireEquipmentForTrading(string equipmentType, Action<bool, string, PlayerOwnedEquipmentDto> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/trading/equipment/acquire", $"{{\"equipmentType\":\"{Escape(equipmentType)}\"}}", (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var eq = JsonUtility.FromJson<PlayerOwnedEquipmentDto>(resp);
                        if (eq != null && !string.IsNullOrEmpty(eq.equipmentId))
                        {
                            _ownedEquipment.RemoveAll(x => x.equipmentId == eq.equipmentId);
                            _ownedEquipment.Add(eq);
                            economy?.TryDebit(eq.purchasePrice, $"Acquire {eq.displayName}", out _, "FLEET");
                            RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Acquired {eq.displayName} ({eq.equipmentId}).", eq));
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Equipment purchase failed."), null);
                }, false);
                return;
            }

            if (fleet == null) { onDone?.Invoke(false, "VehicleFleetManager unavailable.", null); return; }
            fleet.EnsureInitialized();
            ConstructionVehicle found = null;
            for (int i = 0; i < fleet.Fleet.Count; i++)
            {
                if (fleet.Fleet[i] != null && string.Equals(fleet.Fleet[i].Type.ToString(), equipmentType, StringComparison.OrdinalIgnoreCase))
                {
                    found = fleet.Fleet[i];
                    break;
                }
            }
            if (found == null)
            {
                for (int i = 0; i < fleet.Catalog.Count; i++)
                {
                    var cat = fleet.Catalog[i];
                    if (string.Equals(cat.type.ToString(), equipmentType, StringComparison.OrdinalIgnoreCase))
                    {
                        var vGo = new GameObject(cat.name);
                        vGo.transform.SetParent(fleet.transform, false);
                        found = vGo.AddComponent<ConstructionVehicle>();
                        found.Configure(cat.type, cat.name, cat.price, false);
                        fleet.RefreshSceneFleet();
                        break;
                    }
                }
            }
            if (found == null) { onDone?.Invoke(false, $"Equipment '{equipmentType}' not found.", null); return; }
            if (!found.IsOwned && !fleet.TryPurchaseVehicle(found))
            {
                onDone?.Invoke(false, "Insufficient funds or purchase failed.", null);
                return;
            }
            var simEq = new PlayerOwnedEquipmentDto
            {
                equipmentId = found.EquipmentId,
                ownerId = LocalPlayerId,
                ownerName = LocalPlayerName,
                equipmentType = found.Type.ToString(),
                displayName = found.DisplayName,
                purchasePrice = found.PurchasePrice,
                condition01 = found.Condition01,
                isSimulated = true
            };
            _ownedEquipment.RemoveAll(x => x.equipmentId == simEq.equipmentId);
            _ownedEquipment.Add(simEq);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Owned {simEq.displayName} ready."));
            onDone?.Invoke(true, $"[SIM] Owned {simEq.displayName}.", simEq);
        }

        public void CreateEquipmentRentalListing(
            string equipmentId,
            double hourlyRate,
            double dailyRate,
            double projectRate,
            string location,
            Action<bool, string, EquipmentRentalListingDto> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                string body = $"{{\"equipmentId\":\"{Escape(equipmentId)}\",\"hourlyRate\":{hourlyRate},\"dailyRate\":{dailyRate},\"projectRate\":{projectRate},\"location\":\"{Escape(location)}\"}}";
                apiClient.PostAction("/trading/rentals", body, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var dto = JsonUtility.FromJson<EquipmentRentalListingDto>(resp);
                        if (dto != null && !string.IsNullOrEmpty(dto.rentalListingId))
                        {
                            UpsertRentalListing(dto);
                            RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Listed {dto.equipmentName} for rent.", dto));
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Rental listing failed."), null);
                }, false);
                return;
            }

            var eq = _ownedEquipment.Find(e => e.equipmentId == equipmentId);
            if (eq == null || eq.ownerId != LocalPlayerId)
            {
                onDone?.Invoke(false, "Only verified equipment owner can list for rent.", null);
                return;
            }
            if (_rentalListings.Exists(r => r.equipmentId == equipmentId && r.status != "Cancelled"))
            {
                onDone?.Invoke(false, "Already listed for rent.", null);
                return;
            }

            eq.isListedForRent = true;
            var simR = new EquipmentRentalListingDto
            {
                rentalListingId = $"SIM-RLST-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                equipmentId = eq.equipmentId,
                ownerId = LocalPlayerId,
                ownerName = LocalPlayerName,
                equipmentType = eq.equipmentType,
                equipmentName = eq.displayName,
                condition01 = eq.condition01,
                hourlyRate = hourlyRate,
                dailyRate = dailyRate,
                projectRate = projectRate,
                location = string.IsNullOrEmpty(location) ? "City Yard" : location,
                status = "Available",
                isSimulated = true
            };
            UpsertRentalListing(simR);
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Listed {eq.displayName} for rent."));
            onDone?.Invoke(true, $"[SIM] Listed {eq.displayName}.", simR);
        }

        public void RequestEquipmentRental(
            string rentalListingId,
            string pricingMode,
            int durationUnits,
            string targetPlotId,
            Action<bool, string, EquipmentRentalBookingDto> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                string body = $"{{\"pricingMode\":\"{Escape(pricingMode)}\",\"durationUnits\":{Mathf.Max(1, durationUnits)},\"targetPlotId\":\"{Escape(targetPlotId)}\"}}";
                string idem = $"rent-{rentalListingId}-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
                apiClient.PostActionWithIdempotency($"/trading/rentals/{rentalListingId}/request", body, idem, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var booking = JsonUtility.FromJson<EquipmentRentalBookingDto>(resp);
                        if (booking != null && !string.IsNullOrEmpty(booking.rentalId))
                        {
                            UpsertRentalBooking(booking);
                            RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Requested rental {booking.rentalId}.", booking));
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Rental request failed."), null);
                });
                return;
            }

            var rList = _rentalListings.Find(r => r.rentalListingId == rentalListingId);
            if (rList == null || rList.status != "Available") { onDone?.Invoke(false, "Equipment not available.", null); return; }
            if (rList.ownerId == LocalPlayerId) { onDone?.Invoke(false, "Owner cannot rent own equipment.", null); return; }

            double rate = pricingMode == "Hourly" ? rList.hourlyRate : (pricingMode == "ProjectBased" ? rList.projectRate : rList.dailyRate);
            int units = Mathf.Clamp(durationUnits, 1, 30);
            double fee = Math.Round(rate * units, 2);
            if (economy == null || economy.CashBalance < fee)
            {
                onDone?.Invoke(false, $"Insufficient balance for rental (${fee:N0}).", null);
                return;
            }

            var simBooking = new EquipmentRentalBookingDto
            {
                rentalId = $"SIM-RENT-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                rentalListingId = rList.rentalListingId,
                equipmentId = rList.equipmentId,
                ownerId = rList.ownerId,
                ownerName = rList.ownerName,
                renterId = LocalPlayerId,
                renterName = LocalPlayerName,
                equipmentName = rList.equipmentName,
                pricingMode = pricingMode,
                durationUnits = units,
                rateApplied = rate,
                totalFee = fee,
                targetPlotId = string.IsNullOrEmpty(targetPlotId) ? "WAREHOUSE" : targetPlotId,
                status = "Requested",
                requestedAtUtc = DateTime.UtcNow.ToString("o"),
                isSimulated = true
            };
            UpsertRentalBooking(simBooking);
            // In sandbox, auto-approve NPC rental request immediately so player can test Active -> Return loop!
            if (simBooking.ownerId.StartsWith("npc-", StringComparison.OrdinalIgnoreCase))
            {
                simBooking.ownerId = LocalPlayerId; // allow sandbox resolution cleanly
                RespondToRentalBooking(simBooking.rentalId, true, (ok2, msg2) =>
                {
                    simBooking.ownerId = rList.ownerId;
                    onDone?.Invoke(ok2, msg2, simBooking);
                });
                return;
            }
            onDone?.Invoke(true, $"[SIM] Requested {rList.equipmentName}.", simBooking);
        }

        public void RespondToRentalBooking(string rentalId, bool accept, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/rentals/bookings/{rentalId}/respond",
                    $"{{\"accept\":{(accept ? "true" : "false")}}}", (ok, resp) =>
                    {
                        if (ok && !string.IsNullOrEmpty(resp))
                        {
                            var b = JsonUtility.FromJson<EquipmentRentalBookingDto>(resp);
                            if (b != null) UpsertRentalBooking(b);
                            RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Rental {rentalId} {(accept ? "accepted" : "rejected")}."));
                            return;
                        }
                        onDone?.Invoke(false, ExtractErr(resp, "Rental response failed."));
                    }, false);
                return;
            }

            var simB = _rentals.Find(r => r.rentalId == rentalId);
            if (simB == null || simB.status != "Requested") { onDone?.Invoke(false, "Invalid rental request."); return; }
            if (!accept) { simB.status = "Rejected"; onDone?.Invoke(true, "Rental rejected."); return; }

            if (_rentals.Exists(x => x.equipmentId == simB.equipmentId && x.status == "Active"))
            {
                onDone?.Invoke(false, "Double booking blocked: equipment already Active.");
                return;
            }

            if (simB.renterId == LocalPlayerId && economy != null &&
                !economy.TryDebit(simB.totalFee, $"[SIM] Rental {simB.equipmentName}", out _, simB.targetPlotId))
            {
                onDone?.Invoke(false, "Insufficient funds.");
                return;
            }
            simB.status = "Active";
            simB.startedAtUtc = DateTime.UtcNow.ToString("o");
            var lst = _rentalListings.Find(l => l.rentalListingId == simB.rentalListingId);
            if (lst != null) lst.status = "Rented";
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Rental {simB.equipmentName} is Active."));
            onDone?.Invoke(true, $"[SIM] Rental {simB.rentalId} active.");
        }

        public void ReturnRentedEquipment(string rentalId, float simulateLateHours = 0f, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/rentals/bookings/{rentalId}/return",
                    $"{{\"simulateLateHours\":{simulateLateHours}}}", (ok, resp) =>
                    {
                        if (ok && !string.IsNullOrEmpty(resp))
                        {
                            var b = JsonUtility.FromJson<EquipmentRentalBookingDto>(resp);
                            if (b != null)
                            {
                                UpsertRentalBooking(b);
                                if (b.latePenaltyFee > 0 && b.renterId == LocalPlayerId)
                                    economy?.TryDebit(b.latePenaltyFee, $"Late Return Penalty: {b.equipmentName}", out _, b.targetPlotId);
                            }
                            RefreshMarketplace((_, __) => onDone?.Invoke(true, $"Returned {rentalId} (penalty ${b?.latePenaltyFee ?? 0:N0})."));
                            return;
                        }
                        onDone?.Invoke(false, ExtractErr(resp, "Return failed."));
                    }, false);
                return;
            }

            var simB = _rentals.Find(r => r.rentalId == rentalId);
            if (simB == null || simB.status != "Active") { onDone?.Invoke(false, "Only Active rentals can be returned."); return; }

            double penalty = 0;
            if (simulateLateHours > 0.1f)
            {
                penalty = Math.Min(simB.totalFee, Math.Round(Math.Max(50, (simB.rateApplied * 0.25) * Mathf.CeilToInt(simulateLateHours / 4f)), 2));
                if (simB.renterId == LocalPlayerId)
                    economy?.TryDebit(penalty, $"[SIM] Late Penalty {simB.equipmentName}", out _, simB.targetPlotId);
            }
            simB.latePenaltyFee = penalty;
            simB.returnedAtUtc = DateTime.UtcNow.ToString("o");
            simB.status = penalty > 0 ? "LateReturned" : "Returned";

            var lst = _rentalListings.Find(l => l.rentalListingId == simB.rentalListingId);
            if (lst != null) { lst.status = "Available"; lst.condition01 = Mathf.Max(0.25f, lst.condition01 - 0.03f); }
            EventBus.Publish(new PlayerTradingUpdatedEvent($"[SIM] Returned {simB.equipmentName} ({simB.status})."));
            onDone?.Invoke(true, $"[SIM] Returned {simB.equipmentName} (Late penalty: ${penalty:N0}).");
        }

        public void SubmitReview(string referenceType, string referenceId, int rating, string comment, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                string body = $"{{\"referenceType\":\"{Escape(referenceType)}\",\"referenceId\":\"{Escape(referenceId)}\",\"rating\":{Mathf.Clamp(rating, 1, 5)},\"comment\":\"{Escape(comment)}\"}}";
                apiClient.PostAction("/trading/reviews", body, (ok, resp) =>
                {
                    RefreshReputation(LocalPlayerId, _ => onDone?.Invoke(ok, ok ? "Review submitted." : ExtractErr(resp, "Review rejected.")));
                }, false);
                return;
            }

            if (_simReviews.Exists(r => r.referenceId == referenceId && r.reviewerId == LocalPlayerId))
            {
                onDone?.Invoke(false, "Already reviewed this transaction.");
                return;
            }
            if (referenceType == "Trade")
            {
                var tx = _purchases.Find(t => t.transactionId == referenceId);
                if (tx == null || tx.deliveryStatus != "Delivered")
                {
                    onDone?.Invoke(false, "Reviews only permitted after verified delivery.");
                    return;
                }
            }
            else
            {
                var rb = _rentals.Find(r => r.rentalId == referenceId);
                if (rb == null || (rb.status != "Returned" && rb.status != "LateReturned"))
                {
                    onDone?.Invoke(false, "Reviews only permitted after completed rental return.");
                    return;
                }
            }

            _simReviews.Add(new MarketplaceReviewDto
            {
                reviewId = $"SIM-REV-{Guid.NewGuid().ToString("N").Substring(0, 5)}",
                referenceType = referenceType,
                referenceId = referenceId,
                reviewerId = LocalPlayerId,
                reviewerName = LocalPlayerName,
                rating = Mathf.Clamp(rating, 1, 5),
                comment = comment,
                createdAt = DateTime.UtcNow.ToString("o")
            });
            RefreshReputation(LocalPlayerId, _ => onDone?.Invoke(true, "[SIM] Review posted."));
        }

        public void OpenDispute(string transactionId, string reason, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/trading/orders/{transactionId}/dispute", $"{{\"reason\":\"{Escape(reason)}\"}}", (ok, resp) =>
                {
                    RefreshMarketplace((_, __) => onDone?.Invoke(ok, ok ? "Dispute logged." : ExtractErr(resp, "Dispute failed.")));
                }, false);
                return;
            }
            var tx = _purchases.Find(t => t.transactionId == transactionId) ?? _sales.Find(t => t.transactionId == transactionId);
            if (tx == null) { onDone?.Invoke(false, "Trade not found."); return; }
            tx.disputeStatus = "Open";
            tx.disputeReason = reason;
            onDone?.Invoke(true, $"[SIM] Dispute opened on {transactionId}.");
        }

        public void RefreshReputation(string sellerId, Action<SellerReputationDto> onDone)
        {
            if (IsLiveBackendMode)
            {
                apiClient.GetJson($"/trading/reputation/{sellerId}", (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                        CachedReputation = JsonUtility.FromJson<SellerReputationDto>(resp);
                    onDone?.Invoke(CachedReputation);
                });
                return;
            }

            float avg = _simReviews.Count > 0 ? 0f : 5f;
            if (_simReviews.Count > 0)
            {
                foreach (var r in _simReviews) avg += r.rating;
                avg /= _simReviews.Count;
            }
            CachedReputation = new SellerReputationDto
            {
                playerId = LocalPlayerId,
                username = LocalPlayerName,
                averageRating = avg,
                reviewCount = _simReviews.Count,
                completedSalesCount = _sales.FindAll(s => s.deliveryStatus == "Delivered").Count,
                completedRentalsCount = _rentals.FindAll(r => r.status == "Returned" || r.status == "LateReturned").Count,
                reviews = _simReviews.ToArray()
            };
            onDone?.Invoke(CachedReputation);
        }

        // ===== SOCKET BINDING & INVENTORY SYNC =====

        private void OnSessionChanged(MultiplayerSessionChangedEvent _) => BindProviderEvents();

        private void BindProviderEvents()
        {
            var provider = multiplayer != null ? multiplayer.ActiveProvider : null;
            if (_boundProvider == provider) return;
            UnbindProviderEvents();
            _boundProvider = provider;
            if (_boundProvider != null)
                _boundProvider.OnCustomSocketEvent += HandleCustomSocketEvent;
        }

        private void UnbindProviderEvents()
        {
            if (_boundProvider != null)
            {
                _boundProvider.OnCustomSocketEvent -= HandleCustomSocketEvent;
                _boundProvider = null;
            }
        }

        private void HandleCustomSocketEvent(string evtName, string payloadJson)
        {
            if (string.IsNullOrEmpty(evtName)) return;
            if (evtName == "trading_listing_created" ||
                evtName == "trading_listing_updated" ||
                evtName == "trading_purchase_completed" ||
                evtName == "trading_delivery_updated" ||
                evtName == "trading_rental_requested" ||
                evtName == "trading_rental_updated")
            {
                LastStatusMessage = $"[LIVE] {evtName}";
                RefreshMarketplace(null);
                EventBus.Publish(new PlayerTradingNotificationEvent(evtName, $"Marketplace update: {evtName}"));
            }
        }

        private void SyncMarketConsumeLocal(MaterialType material, int qty)
        {
            if (market == null || qty <= 0) return;
            var snap = new Dictionary<MaterialType, int>(market.GetInventorySnapshot());
            snap.TryGetValue(material, out int cur);
            snap[material] = Mathf.Max(0, cur - qty);
            market.ApplyAuthoritativeInventory(snap);
        }

        private void AddLocalWarehouseMaterial(MaterialType material, int qty)
        {
            if (market == null || qty <= 0) return;
            var snap = new Dictionary<MaterialType, int>(market.GetInventorySnapshot());
            snap.TryGetValue(material, out int cur);
            snap[material] = cur + qty;
            market.ApplyAuthoritativeInventory(snap);
        }

        private void SyncAuthoritativeInventoryFromHistoryJson(string historyJson)
        {
            if (market == null || string.IsNullOrEmpty(historyJson)) return;
            int idx = historyJson.IndexOf("\"inventory\":{", StringComparison.Ordinal);
            if (idx < 0) return;
            int openBrace = historyJson.IndexOf('{', idx + 10);
            int closeBrace = openBrace >= 0 ? historyJson.IndexOf('}', openBrace) : -1;
            if (openBrace < 0 || closeBrace <= openBrace) return;

            string inner = historyJson.Substring(openBrace + 1, closeBrace - openBrace - 1);
            var map = new Dictionary<MaterialType, int>(market.GetInventorySnapshot());
            var pairs = inner.Split(',');
            foreach (string pair in pairs)
            {
                var kv = pair.Split(':');
                if (kv.Length != 2) continue;
                string key = kv[0].Trim().Trim('"');
                if (Enum.TryParse<MaterialType>(key, true, out var mat) && int.TryParse(kv[1].Trim(), out int val))
                {
                    map[mat] = Mathf.Max(0, val);
                }
            }
            market.ApplyAuthoritativeInventory(map);
        }

        private void UpsertMaterialListing(PlayerMaterialListingDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.listingId)) return;
            int i = _materialListings.FindIndex(x => x.listingId == dto.listingId);
            if (i >= 0) _materialListings[i] = dto;
            else _materialListings.Insert(0, dto);
        }

        private void UpsertRentalListing(EquipmentRentalListingDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.rentalListingId)) return;
            int i = _rentalListings.FindIndex(x => x.rentalListingId == dto.rentalListingId);
            if (i >= 0) _rentalListings[i] = dto;
            else _rentalListings.Insert(0, dto);
        }

        private void UpsertTrade(List<PlayerTradeTransactionDto> target, PlayerTradeTransactionDto tx)
        {
            if (tx == null || string.IsNullOrEmpty(tx.transactionId)) return;
            int i = target.FindIndex(x => x.transactionId == tx.transactionId);
            if (i >= 0) target[i] = tx;
            else target.Insert(0, tx);
        }

        private void UpsertRentalBooking(EquipmentRentalBookingDto b)
        {
            if (b == null || string.IsNullOrEmpty(b.rentalId)) return;
            int i = _rentals.FindIndex(x => x.rentalId == b.rentalId);
            if (i >= 0) _rentals[i] = b;
            else _rentals.Insert(0, b);
        }

        private static string Escape(string s) => (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

        public void ResetModeScopedState()
        {
            _materialListings.Clear();
            _rentalListings.Clear();
            _purchases.Clear();
            _sales.Clear();
            _rentals.Clear();
            _ownedEquipment.Clear();
            _simReviews.Clear();
            _simIdem.Clear();
            CachedReputation = null;
            if (IsLiveBackendMode) RefreshMarketplace();
            else SeedSimulatedMarketplace();
            EventBus.Publish(new PlayerTradingUpdatedEvent("Reset mode trading cache"));
        }

        private static string ExtractErr(string raw, string fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            int idx = raw.IndexOf("\"message\":\"", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int start = idx + 11;
                int end = raw.IndexOf('"', start);
                if (end > start) return raw.Substring(start, end - start);
            }
            return raw.Length > 140 ? raw.Substring(0, 140) : raw;
        }
    }
}
