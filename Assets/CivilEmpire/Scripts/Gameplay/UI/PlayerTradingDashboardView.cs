using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Market;
using CivilEmpire.Vehicles;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 11E Player Trading & Equipment Rentals UI inside MultiplayerSessionPanel.
    /// Includes all 8 views:
    /// Materials for Sale, Equipment Rentals, My Listings, My Purchases, My Sales,
    /// Rental Management, Transaction History, and Seller Reputation.
    /// Displays explicit [LIVE BACKEND] vs [SIMULATED SANDBOX] indicators.
    /// </summary>
    public sealed class PlayerTradingDashboardView
    {
        public enum TradingInnerTab
        {
            MaterialsForSale = 0,
            EquipmentRentals = 1,
            MyListings = 2,
            MyPurchases = 3,
            MySales = 4,
            RentalManagement = 5,
            TransactionHistory = 6,
            SellerReputation = 7
        }

        private readonly PlayerTradingService _trading;
        private readonly MaterialsMarketManager _market;
        private readonly VehicleFleetManager _fleet;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildParent;

        private TradingInnerTab _innerTab = TradingInnerTab.MaterialsForSale;
        private string _searchFilter = string.Empty;
        private string _qualityFilter = string.Empty;
        private int _buyQty = 5;

        // Create listing form state
        private MaterialType _sellMaterial = MaterialType.Cement;
        private string _sellQuality = "Standard";
        private int _sellQty = 10;
        private double _sellUnitPrice = 350;
        private string _sellLocation = "Central Civic Depot";

        // Rental form state
        private string _rentalPricingMode = "Daily";
        private int _rentalUnits = 2;

        public TradingInnerTab ActiveInnerTab => _innerTab;

        public PlayerTradingDashboardView(
            PlayerTradingService trading,
            MaterialsMarketManager market,
            VehicleFleetManager fleet,
            Action<string> setBanner,
            Action rebuildParent)
        {
            _trading = trading;
            _market = market;
            _fleet = fleet;
            _setBanner = setBanner;
            _rebuildParent = rebuildParent;
        }

        public void OpenInnerTab(TradingInnerTab tab)
        {
            _innerTab = tab;
            _rebuildParent?.Invoke();
        }

        public void BuildTradingUI(Transform body)
        {
            if (_trading == null)
            {
                UIBuilderHelper.CreateText("NoTradingSvc", body, "PlayerTradingService unavailable.", 15, new Color(1f, 0.55f, 0.55f));
                return;
            }

            if (_trading.IsSimulatedSandbox && _trading.MaterialListings.Count == 0)
            {
                _trading.SeedSimulatedMarketplace();
            }

            // Mode indicator bar
            var modeBar = UIBuilderHelper.CreatePanel("TradeModeStrip", body,
                _trading.IsSimulatedSandbox ? new Color(0.38f, 0.25f, 0.08f, 0.96f) : new Color(0.08f, 0.30f, 0.24f, 0.96f),
                new Vector2(0.005f, 0.90f), new Vector2(0.995f, 0.99f), Vector2.zero, Vector2.zero);
            string modeTxt = _trading.IsSimulatedSandbox
                ? "[SIMULATED SANDBOX] Player Trading & Rentals run locally with isolated simulated escrow & NPC listings."
                : $"[LIVE BACKEND] Verified P2P Market & Escrow as {_trading.LocalPlayerName} — Atomic Server Transactions Active";
            var mTxt = UIBuilderHelper.CreateText("TradeModeTxt", modeBar, modeTxt, 12, Color.white);
            var mRt = mTxt.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.01f, 0f);
            mRt.anchorMax = new Vector2(0.84f, 1f);
            mRt.offsetMin = Vector2.zero;
            mRt.offsetMax = Vector2.zero;

            var syncBtn = UIBuilderHelper.CreateButton("SyncTradeBtn", modeBar, "Sync Market", new Color(0.18f, 0.44f, 0.68f), () =>
            {
                _trading.RefreshMarketplace((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12);
            var sRt = syncBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.85f, 0.1f);
            sRt.anchorMax = new Vector2(0.99f, 0.9f);
            sRt.offsetMin = Vector2.zero;
            sRt.offsetMax = Vector2.zero;

            // 8-Tab bar
            var tabs = UIBuilderHelper.CreatePanel("TradeInnerTabs", body, new Color(0.12f, 0.16f, 0.22f, 1f),
                new Vector2(0.005f, 0.80f), new Vector2(0.995f, 0.89f), Vector2.zero, Vector2.zero);
            var hlg = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 3;
            hlg.padding = new RectOffset(4, 4, 3, 3);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddInnerBtn(tabs, $"Materials ({_trading.MaterialListings.Count})", TradingInnerTab.MaterialsForSale);
            AddInnerBtn(tabs, $"Rentals ({_trading.RentalListings.Count})", TradingInnerTab.EquipmentRentals);
            AddInnerBtn(tabs, "My Listings", TradingInnerTab.MyListings);
            AddInnerBtn(tabs, $"Purchases ({_trading.Purchases.Count})", TradingInnerTab.MyPurchases);
            AddInnerBtn(tabs, $"Sales ({_trading.Sales.Count})", TradingInnerTab.MySales);
            AddInnerBtn(tabs, $"Rental Mgmt ({_trading.Rentals.Count})", TradingInnerTab.RentalManagement);
            AddInnerBtn(tabs, "History", TradingInnerTab.TransactionHistory);
            AddInnerBtn(tabs, "Reputation", TradingInnerTab.SellerReputation);

            var content = UIBuilderHelper.CreatePanel("TradeInnerBody", body, new Color(0.08f, 0.11f, 0.16f, 0.7f),
                new Vector2(0.005f, 0.01f), new Vector2(0.995f, 0.79f), Vector2.zero, Vector2.zero);

            switch (_innerTab)
            {
                case TradingInnerTab.MaterialsForSale: BuildMaterialsForSale(content); break;
                case TradingInnerTab.EquipmentRentals: BuildEquipmentRentals(content); break;
                case TradingInnerTab.MyListings: BuildMyListings(content); break;
                case TradingInnerTab.MyPurchases: BuildMyPurchases(content); break;
                case TradingInnerTab.MySales: BuildMySales(content); break;
                case TradingInnerTab.RentalManagement: BuildRentalManagement(content); break;
                case TradingInnerTab.TransactionHistory: BuildTransactionHistory(content); break;
                case TradingInnerTab.SellerReputation: BuildSellerReputation(content); break;
            }
        }

        private void BuildMaterialsForSale(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("TrMatLeft", content, new Vector2(0.005f, 0.01f), new Vector2(0.37f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("TrMatRight", content, new Vector2(0.38f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "SEARCH & FILTERS");
            var searchIn = AddInput(left, "Material or depot...", _searchFilter);
            searchIn.onValueChanged.AddListener(v => _searchFilter = v);

            AddBtn("QualFilterBtn", left, $"Quality: {(string.IsNullOrEmpty(_qualityFilter) ? "All Grades" : _qualityFilter)}",
                new Color(0.20f, 0.34f, 0.52f), () =>
                {
                    _qualityFilter = _qualityFilter == "" ? "Economy" : (_qualityFilter == "Economy" ? "Standard" : (_qualityFilter == "Standard" ? "Premium" : ""));
                    _rebuildParent?.Invoke();
                });

            AddBtn("BuyQtyCycle", left, $"Order Quantity: {_buyQty} units", new Color(0.22f, 0.38f, 0.58f), () =>
            {
                _buyQty = _buyQty == 5 ? 10 : (_buyQty == 10 ? 25 : 5);
                _rebuildParent?.Invoke();
            });

            AddBtn("ApplyTradeFilter", left, "Apply Filter & Refresh", new Color(0.16f, 0.52f, 0.36f), () =>
            {
                _trading.RefreshMarketplace((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            });

            AddHdr(right, "PLAYER MATERIALS MARKETPLACE");
            string q = (_searchFilter ?? string.Empty).Trim().ToLowerInvariant();
            int shown = 0;
            foreach (var l in _trading.MaterialListings)
            {
                if (l.status != "Active") continue;
                if (!string.IsNullOrEmpty(_qualityFilter) && !string.Equals(l.qualityGrade, _qualityFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(q) &&
                    !l.materialType.ToLowerInvariant().Contains(q) &&
                    !l.location.ToLowerInvariant().Contains(q) &&
                    !l.sellerName.ToLowerInvariant().Contains(q)) continue;

                shown++;
                int qtyBuy = Mathf.Min(_buyQty, l.availableQuantity);
                double totalEst = Math.Round(l.unitPrice * qtyBuy * 1.05, 2);
                string tag = l.isSimulated ? "[SIM]" : "[LIVE]";
                bool isOwn = l.sellerId == _trading.LocalPlayerId;
                AddText($"LstTxt_{l.listingId}", right,
                    $"{tag} <b>{l.materialType}</b> [{l.qualityGrade}] • Seller: {l.sellerName} ({l.location})\nAvail: {l.availableQuantity} units @ ${l.unitPrice:N0}/u | Tax 5% Est ({qtyBuy}u): ${totalEst:N0}",
                    12, Color.white, 38f);

                if (!isOwn && qtyBuy > 0)
                {
                    AddBtn($"Buy_{l.listingId}", right, $"Purchase {qtyBuy}x {l.materialType} (${totalEst:N0})",
                        new Color(0.18f, 0.58f, 0.32f), () =>
                        {
                            _trading.PurchaseListing(l.listingId, qtyBuy, "WAREHOUSE", null, (ok, msg, _) =>
                            {
                                _setBanner?.Invoke(msg);
                                _rebuildParent?.Invoke();
                            });
                        }, 12, 30f);
                }
            }

            if (shown == 0)
                AddText("NoMatLst", right, "No active material listings match your filter.", 13, Color.gray, 32f);
        }

        private void BuildEquipmentRentals(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("TrRentList", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "EQUIPMENT RENTAL MARKETPLACE");

            AddBtn("ModeToggle", col, $"Pricing Mode: {_rentalPricingMode} (x{_rentalUnits} units) — Tap to Cycle",
                new Color(0.20f, 0.38f, 0.58f), () =>
                {
                    _rentalPricingMode = _rentalPricingMode == "Daily" ? "Hourly" : (_rentalPricingMode == "Hourly" ? "ProjectBased" : "Daily");
                    _rebuildParent?.Invoke();
                }, 12, 32f);

            foreach (var r in _trading.RentalListings)
            {
                if (r.status == "Cancelled") continue;
                string tag = r.isSimulated ? "[SIM]" : "[LIVE]";
                AddText($"RL_{r.rentalListingId}", col,
                    $"{tag} <b>{r.equipmentName}</b> [{r.status}] • Cond: {r.condition01 * 100f:F0}% • Owner: {r.ownerName} ({r.location})\nRates: ${r.hourlyRate:N0}/hr | ${r.dailyRate:N0}/day | ${r.projectRate:N0}/project",
                    12, Color.white, 38f);

                if (r.status == "Available" && r.ownerId != _trading.LocalPlayerId)
                {
                    AddBtn($"ReqR_{r.rentalListingId}", col, $"Request Rental ({_rentalPricingMode} x{_rentalUnits})",
                        new Color(0.18f, 0.56f, 0.34f), () =>
                        {
                            _trading.RequestEquipmentRental(r.rentalListingId, _rentalPricingMode, _rentalUnits, "WAREHOUSE", (_, msg, __) =>
                            {
                                _setBanner?.Invoke(msg);
                                _rebuildParent?.Invoke();
                            });
                        }, 12, 30f);
                }
            }
        }

        private void BuildMyListings(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("MyListLeft", content, new Vector2(0.005f, 0.01f), new Vector2(0.45f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("MyListRight", content, new Vector2(0.46f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "PUBLISH MATERIAL FOR SALE");
            int have = _market != null ? _market.GetWarehouseQuantity(_sellMaterial) : 0;
            AddBtn("CycleMat", left, $"Material: {_sellMaterial} (Warehouse: {have})", new Color(0.20f, 0.36f, 0.56f), () =>
            {
                int next = ((int)_sellMaterial + 1) % 6; // common materials Cement..Glass
                _sellMaterial = (MaterialType)next;
                _rebuildParent?.Invoke();
            });
            AddBtn("CycleGrade", left, $"Quality Grade: {_sellQuality}", new Color(0.22f, 0.36f, 0.54f), () =>
            {
                _sellQuality = _sellQuality == "Economy" ? "Standard" : (_sellQuality == "Standard" ? "Premium" : "Economy");
                _rebuildParent?.Invoke();
            });
            AddBtn("CycleQty", left, $"Quantity: {_sellQty} units", new Color(0.22f, 0.36f, 0.54f), () =>
            {
                _sellQty = _sellQty == 5 ? 10 : (_sellQty == 10 ? 25 : 5);
                _rebuildParent?.Invoke();
            });
            var priceIn = AddInput(left, "Unit Price ($)", _sellUnitPrice.ToString("F0"));
            priceIn.onValueChanged.AddListener(v => { if (double.TryParse(v, out double p)) _sellUnitPrice = p; });
            var locIn = AddInput(left, "Pickup Depot", _sellLocation);
            locIn.onValueChanged.AddListener(v => _sellLocation = v);

            AddBtn("PublishMatBtn", left, "Publish Material Listing", new Color(0.16f, 0.58f, 0.32f), () =>
            {
                _trading.CreateMaterialListing(_sellMaterial, _sellQuality, _sellQty, _sellUnitPrice, _sellLocation, (_, msg, __) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildParent?.Invoke();
                });
            }, 12, 34f);

            AddHdr(right, "MY ACTIVE & PAUSED LISTINGS");
            foreach (var l in _trading.MaterialListings)
            {
                if (l.sellerId != _trading.LocalPlayerId) continue;
                AddText($"ML_{l.listingId}", right,
                    $"{l.listingId} • {l.materialType} [{l.qualityGrade}] • {l.availableQuantity}/{l.initialQuantity} avail @ ${l.unitPrice:N0}/u [{l.status}]",
                    12, Color.white, 30f);
                if (l.status == "Active" || l.status == "Paused")
                {
                    string nextSt = l.status == "Active" ? "Paused" : "Active";
                    AddBtn($"Pause_{l.listingId}", right, nextSt == "Paused" ? "Pause Listing" : "Resume Listing",
                        new Color(0.42f, 0.38f, 0.16f), () =>
                        {
                            _trading.UpdateOrCancelListing(l.listingId, nextSt, null, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                        }, 11, 26f);
                    AddBtn($"Cancel_{l.listingId}", right, "Cancel & Restore Stock", new Color(0.62f, 0.22f, 0.22f), () =>
                    {
                        _trading.UpdateOrCancelListing(l.listingId, "Cancelled", null, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
            }
        }

        private void BuildMyPurchases(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("MyPurchCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "MY INCOMING PURCHASES & DELIVERIES");
            if (_trading.Purchases.Count == 0) { AddText("NoP", col, "No material purchases yet.", 13, Color.gray, 30f); return; }

            foreach (var tx in _trading.Purchases)
            {
                AddText($"Pur_{tx.transactionId}", col,
                    $"<b>{tx.transactionId}</b> • {tx.quantity}x {tx.materialType} ({tx.qualityGrade}) from {tx.sellerName}\nCharged: ${tx.totalBuyerCharged:N0} (Tax ${tx.taxAmount:N0}) | Delivery: <b>{tx.deliveryStatus}</b> | Dispute: {tx.disputeStatus}",
                    12, Color.white, 38f);

                if (tx.deliveryStatus == "PendingDispatch")
                {
                    AddBtn($"CancelTx_{tx.transactionId}", col, "Cancel Order & Full Refund", new Color(0.62f, 0.26f, 0.20f), () =>
                    {
                        _trading.CancelAndRefundTrade(tx.transactionId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
                }
                if (tx.deliveryStatus == "PendingDispatch" || tx.deliveryStatus == "Dispatched")
                {
                    AddBtn($"ConfirmDel_{tx.transactionId}", col, "Confirm Delivery Receipt (+Inventory)", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _trading.ConfirmTradeDelivery(tx.transactionId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
                }
                if (tx.deliveryStatus == "Delivered")
                {
                    AddBtn($"RevTx_{tx.transactionId}", col, "Leave 5-Star Seller Review", new Color(0.20f, 0.44f, 0.68f), () =>
                    {
                        _trading.SubmitReview("Trade", tx.transactionId, 5, "Verified quality & smooth delivery", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
                }
                if (tx.disputeStatus == "None" && tx.deliveryStatus != "CancelledRefunded")
                {
                    AddBtn($"Disp_{tx.transactionId}", col, "Open Trade Dispute", new Color(0.50f, 0.28f, 0.20f), () =>
                    {
                        _trading.OpenDispute(tx.transactionId, "Delivery delay / grade inspection requested", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
            }
        }

        private void BuildMySales(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("MySalesCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "MY OUTGOING SALES & DISPATCH");
            if (_trading.Sales.Count == 0) { AddText("NoS", col, "No incoming player orders yet.", 13, Color.gray, 30f); return; }

            foreach (var tx in _trading.Sales)
            {
                AddText($"Sal_{tx.transactionId}", col,
                    $"<b>{tx.transactionId}</b> • Buyer: {tx.buyerName} • {tx.quantity}x {tx.materialType} | Net Payout: ${tx.netSellerPayout:N0} | Status: <b>{tx.deliveryStatus}</b>",
                    12, Color.white, 34f);
                if (tx.deliveryStatus == "PendingDispatch")
                {
                    AddBtn($"DispBtn_{tx.transactionId}", col, "Confirm Dispatch to Buyer", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _trading.DispatchTradeOrder(tx.transactionId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 12, 30f);
                }
            }
        }

        private void BuildRentalManagement(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("RentMgrL", content, new Vector2(0.005f, 0.01f), new Vector2(0.45f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("RentMgrR", content, new Vector2(0.46f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "OWNED EQUIPMENT & LISTING");
            AddBtn("AcqExcBtn", left, "Acquire Excavator for Rental Fleet", new Color(0.20f, 0.44f, 0.68f), () =>
            {
                _trading.AcquireEquipmentForTrading("Excavator", (_, msg, __) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);
            AddBtn("AcqCraneBtn", left, "Acquire Tower Crane for Rental Fleet", new Color(0.20f, 0.44f, 0.68f), () =>
            {
                _trading.AcquireEquipmentForTrading("TowerCrane", (_, msg, __) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);

            foreach (var eq in _trading.OwnedEquipment)
            {
                AddText($"Eq_{eq.equipmentId}", left,
                    $"{eq.displayName} ({eq.equipmentId}) • Cond: {eq.condition01 * 100f:F0}% | Listed: {eq.isListedForRent}",
                    12, Color.white, 28f);
                if (!eq.isListedForRent)
                {
                    AddBtn($"ListEq_{eq.equipmentId}", left, "List For Rent ($90/hr | $500/day | $2800/proj)", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _trading.CreateEquipmentRentalListing(eq.equipmentId, 90, 500, 2800, "CivilCity Yard", (_, msg, __) =>
                        {
                            _setBanner?.Invoke(msg);
                            _rebuildParent?.Invoke();
                        });
                    }, 11, 28f);
                }
            }

            AddHdr(right, "ACTIVE & PENDING RENTAL BOOKINGS");
            foreach (var b in _trading.Rentals)
            {
                AddText($"Bk_{b.rentalId}", right,
                    $"<b>{b.rentalId}</b> • {b.equipmentName} • {b.pricingMode} x{b.durationUnits} (${b.totalFee:N0}) | Status: <b>{b.status}</b> | Penalty: ${b.latePenaltyFee:N0}",
                    12, Color.white, 34f);

                if (b.status == "Requested" && b.ownerId == _trading.LocalPlayerId)
                {
                    AddBtn($"Acc_{b.rentalId}", right, "Approve Rental Request", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _trading.RespondToRentalBooking(b.rentalId, true, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                    AddBtn($"Rej_{b.rentalId}", right, "Reject Rental Request", new Color(0.60f, 0.24f, 0.24f), () =>
                    {
                        _trading.RespondToRentalBooking(b.rentalId, false, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
                if (b.status == "Active")
                {
                    AddBtn($"RetOk_{b.rentalId}", right, "Return Equipment (On Time)", new Color(0.20f, 0.46f, 0.68f), () =>
                    {
                        _trading.ReturnRentedEquipment(b.rentalId, 0f, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
                }
            }
        }

        private void BuildTransactionHistory(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("TxHistCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "VERIFIED TRADING & RENTAL LEDGER");
            foreach (var tx in _trading.Purchases)
                AddText($"H_P_{tx.transactionId}", col, $"[PURCHASE] {tx.transactionId}: {tx.quantity}x {tx.materialType} | -${tx.totalBuyerCharged:N0} | {tx.deliveryStatus}", 12, new Color(0.88f, 0.95f, 1f), 26f);
            foreach (var tx in _trading.Sales)
                AddText($"H_S_{tx.transactionId}", col, $"[SALE] {tx.transactionId}: {tx.quantity}x {tx.materialType} to {tx.buyerName} | +${tx.netSellerPayout:N0} | {tx.deliveryStatus}", 12, new Color(0.82f, 1f, 0.85f), 26f);
            foreach (var r in _trading.Rentals)
                AddText($"H_R_{r.rentalId}", col, $"[RENTAL] {r.rentalId}: {r.equipmentName} ({r.pricingMode} x{r.durationUnits}) | ${r.totalFee:N0} | Late Penalty: ${r.latePenaltyFee:N0} | {r.status}", 12, new Color(1f, 0.92f, 0.72f), 26f);
        }

        private void BuildSellerReputation(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("RepCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "SELLER REPUTATION & MARKETPLACE STATS");
            var rep = _trading.CachedReputation;
            if (rep == null)
            {
                AddBtn("LoadRep", col, "Load My Reputation Profile", new Color(0.20f, 0.44f, 0.68f), () =>
                {
                    _trading.RefreshReputation(_trading.LocalPlayerId, _ => _rebuildParent?.Invoke());
                }, 12, 32f);
                return;
            }

            AddText("RepSummary", col,
                $"<b>{rep.username}</b> ({rep.playerId})\nRating: <b>{rep.averageRating:F2} / 5.0</b> ({rep.reviewCount} verified reviews)\nCompleted Sales: {rep.completedSalesCount} | Completed Rentals: {rep.completedRentalsCount}\nTrade Revenue: ${rep.totalTradeRevenue:N0} | Disputes: {rep.disputedCount} | Fraud Flags: {rep.fraudFlagsCount}",
                13, Color.white, 74f);

            AddHdr(col, "VERIFIED BUYER & RENTER REVIEWS");
            if (rep.reviews != null)
            {
                foreach (var rv in rep.reviews)
                {
                    AddText($"RV_{rv.reviewId}", col, $"[{rv.rating}/5] ({rv.referenceType} {rv.referenceId}) {rv.reviewerName}: \"{rv.comment}\"", 12, new Color(0.92f, 0.96f, 1f), 28f);
                }
            }
        }

        private void AddInnerBtn(Transform parent, string label, TradingInnerTab tab)
        {
            bool active = _innerTab == tab;
            var btn = UIBuilderHelper.CreateButton($"TrTab_{tab}", parent, label,
                active ? new Color(0.16f, 0.50f, 0.72f) : new Color(0.16f, 0.22f, 0.30f),
                () => OpenInnerTab(tab), 10);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
        }

        private static void AddHdr(Transform p, string t)
        {
            var txt = UIBuilderHelper.CreateText($"H_{t}", p, t, 13, new Color(0.95f, 0.84f, 0.35f));
            txt.gameObject.AddComponent<LayoutElement>().minHeight = 22f;
        }

        private static void AddText(string name, Transform p, string t, int size, Color c, float h)
        {
            var txt = UIBuilderHelper.CreateText(name, p, t, size, c);
            txt.gameObject.AddComponent<LayoutElement>().minHeight = h;
        }

        private static Button AddBtn(string name, Transform p, string label, Color col, UnityEngine.Events.UnityAction onClick, int size = 12, float h = 30f)
        {
            var b = UIBuilderHelper.CreateButton(name, p, label, col, onClick, size);
            b.gameObject.AddComponent<LayoutElement>().minHeight = h;
            return b;
        }

        private static InputField AddInput(Transform p, string placeholder, string val)
        {
            var f = UIBuilderHelper.CreateInputField($"In_{placeholder}", p, placeholder, val, 12);
            f.gameObject.AddComponent<LayoutElement>().minHeight = 28f;
            return f;
        }
    }
}
