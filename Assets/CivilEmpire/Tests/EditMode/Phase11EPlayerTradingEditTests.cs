using System;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Vehicles;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11EPlayerTradingEditTests
    {
        private const string TestAuthSlot = "test_phase11e_edit_auth";
        private const string TestMarketSlot = "test_phase11e_edit_market";

        [TearDown]
        public void Cleanup()
        {
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new MarketSaveService().Delete(TestMarketSlot);
        }

        [Test]
        public void MaterialListingPurchaseDeliveryCancelRefundIdempotencyAndEquipmentRentals_Work()
        {
            var host = new GameObject("Phase11EEditHost");
            try
            {
                var econ = host.AddComponent<PlayerEconomyManager>();
                econ.ResetForMode(GameModeType.Career);

                var api = host.AddComponent<BackendApiClient>();
                var auth = host.AddComponent<OnlineAuthService>();
                auth.ConfigureForTests(TestAuthSlot, api, econ);

                var mp = host.AddComponent<MultiplayerManager>();
                mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);

                var market = host.AddComponent<MaterialsMarketManager>();
                market.ConfigureSaveSlotForTests(TestMarketSlot, false);
                market.GrantInitialStarterStock();

                var fleet = host.AddComponent<VehicleFleetManager>();
                var trading = host.AddComponent<PlayerTradingService>();
                trading.ConfigureForTests(mp, api, auth, econ, market, fleet);
                trading.SeedSimulatedMarketplace();

                Assert.IsTrue(trading.IsSimulatedSandbox);

                // 1. Create material listing from starter warehouse Cement & test cancel-restore
                int beforeCement = market.GetWarehouseQuantity(MaterialType.Cement);
                Assert.GreaterOrEqual(beforeCement, 15);

                PlayerMaterialListingDto ownListing = null;
                trading.CreateMaterialListing(MaterialType.Cement, "Premium", 10, 380, "North Yard", (ok, msg, dto) =>
                {
                    Assert.IsTrue(ok, msg);
                    ownListing = dto;
                });
                Assert.IsNotNull(ownListing);
                Assert.AreEqual(beforeCement - 10, market.GetWarehouseQuantity(MaterialType.Cement));

                // Cannot purchase own listing
                bool selfOk = true;
                trading.PurchaseListing(ownListing.listingId, 2, "WAREHOUSE", "self-key", (ok, _, _) => selfOk = ok);
                Assert.IsFalse(selfOk);

                // Cancel own listing restores unsold warehouse inventory
                trading.UpdateOrCancelListing(ownListing.listingId, "Cancelled", null, (ok, msg) => Assert.IsTrue(ok, msg));
                Assert.AreEqual(beforeCement, market.GetWarehouseQuantity(MaterialType.Cement));

                // 2. Purchase simulated NPC listing, prevent idempotency duplicate, confirm delivery adds inventory without duplicate
                PlayerMaterialListingDto npcListing = null;
                for (int i = 0; i < trading.MaterialListings.Count; i++)
                {
                    if (trading.MaterialListings[i].listingId.StartsWith("SIM-LST-10"))
                    {
                        npcListing = trading.MaterialListings[i];
                        break;
                    }
                }
                Assert.IsNotNull(npcListing);
                double cashBefore = econ.CashBalance;
                PlayerTradeTransactionDto tx = null;
                trading.PurchaseListing(npcListing.listingId, 5, "WAREHOUSE", "idem-edit-1", (ok, msg, dto) =>
                {
                    Assert.IsTrue(ok, msg);
                    tx = dto;
                });
                Assert.IsNotNull(tx);
                Assert.Less(econ.CashBalance, cashBefore);

                // Replay with identical idempotency key does NOT double-charge
                double cashAfterFirst = econ.CashBalance;
                trading.PurchaseListing(npcListing.listingId, 5, "WAREHOUSE", "idem-edit-1", (ok, _, dup) =>
                {
                    Assert.IsTrue(ok);
                    Assert.AreEqual(tx.transactionId, dup.transactionId);
                });
                Assert.AreEqual(cashAfterFirst, econ.CashBalance, 0.01);

                // Review blocked before delivery receipt
                bool revEarly = true;
                trading.SubmitReview("Trade", tx.transactionId, 5, "Early", (ok, _) => revEarly = ok);
                Assert.IsFalse(revEarly);

                // Dispatch & Confirm Delivery -> credits warehouse inventory once
                int matBeforeDelivery = market.GetWarehouseQuantity(MaterialType.Cement);
                trading.DispatchTradeOrder(tx.transactionId, (ok, msg) => Assert.IsTrue(ok, msg));
                trading.ConfirmTradeDelivery(tx.transactionId, (ok, msg) => Assert.IsTrue(ok, msg));
                Assert.AreEqual(matBeforeDelivery + 5, market.GetWarehouseQuantity(MaterialType.Cement));

                // Duplicate delivery blocked
                bool dupDel = true;
                trading.ConfirmTradeDelivery(tx.transactionId, (ok, _) => dupDel = ok);
                Assert.IsFalse(dupDel);
                Assert.AreEqual(matBeforeDelivery + 5, market.GetWarehouseQuantity(MaterialType.Cement));

                // Verified review succeeds after delivery
                trading.SubmitReview("Trade", tx.transactionId, 5, "Verified trade", (ok, msg) => Assert.IsTrue(ok, msg));
                Assert.AreEqual(1, trading.CachedReputation.reviewCount);

                // 3. Cancel & refund pre-dispatch works cleanly
                PlayerTradeTransactionDto refundTx = null;
                double preRefundBal = econ.CashBalance;
                trading.PurchaseListing(npcListing.listingId, 5, "WAREHOUSE", "refund-key-1", (ok, _, dto) => { Assert.IsTrue(ok); refundTx = dto; });
                trading.CancelAndRefundTrade(refundTx.transactionId, (ok, msg) => Assert.IsTrue(ok, msg));
                Assert.AreEqual(preRefundBal, econ.CashBalance, 0.01);

                // 4. Equipment ownership, rental booking, double-booking check & late penalty return
                PlayerOwnedEquipmentDto ownedEq = null;
                trading.AcquireEquipmentForTrading("Excavator", (ok, msg, eq) => { Assert.IsTrue(ok, msg); ownedEq = eq; });
                Assert.IsNotNull(ownedEq);

                EquipmentRentalListingDto eqList = null;
                trading.CreateEquipmentRentalListing(ownedEq.equipmentId, 95, 520, 2900, "Yard A", (ok, msg, rl) =>
                {
                    Assert.IsTrue(ok, msg);
                    eqList = rl;
                });
                Assert.IsNotNull(eqList);

                // Book simulated NPC Excavator (not our own listing) -> becomes Active -> return with 16h late penalty
                EquipmentRentalListingDto npcRental = null;
                for (int i = 0; i < trading.RentalListings.Count; i++)
                {
                    if (trading.RentalListings[i].ownerId.StartsWith("npc-"))
                    {
                        npcRental = trading.RentalListings[i];
                        break;
                    }
                }
                Assert.IsNotNull(npcRental);
                EquipmentRentalBookingDto activeRent = null;
                trading.RequestEquipmentRental(npcRental.rentalListingId, "Daily", 2, "PLOT-RES-01", (ok, msg, b) =>
                {
                    Assert.IsTrue(ok, msg);
                    activeRent = b;
                });
                Assert.IsNotNull(activeRent);
                Assert.AreEqual("Active", activeRent.status);

                // Second concurrent request while Rented is rejected
                bool secondRentOk = true;
                trading.RequestEquipmentRental(npcRental.rentalListingId, "Hourly", 4, "PLOT-RES-02", (ok, _, __) => secondRentOk = ok);
                Assert.IsFalse(secondRentOk);

                double balBeforeLateReturn = econ.CashBalance;
                trading.ReturnRentedEquipment(activeRent.rentalId, 16f, (ok, msg) => Assert.IsTrue(ok, msg));
                Assert.AreEqual("LateReturned", activeRent.status);
                Assert.Greater(activeRent.latePenaltyFee, 0);
                Assert.Less(econ.CashBalance, balBeforeLateReturn);
                Assert.AreEqual("Available", npcRental.status);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
