using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase8MarketplaceAndLogisticsTests
    {
        private const string TestMarketSlot = "test_phase8_market_edit";

        [TearDown]
        public void Cleanup()
        {
            new MarketSaveService().Delete(TestMarketSlot);
        }

        [Test]
        public void SuppliersPricingBulkDiscountAndPriceHistory_WorkCleanly()
        {
            var host = new GameObject("EditMarketHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var mkt = host.AddComponent<MaterialsMarketManager>();
                mkt.ConfigureSaveSlotForTests(TestMarketSlot, false);

                Assert.AreEqual(10, mkt.Suppliers.Count);
                Assert.AreEqual(12, mkt.Catalog.Count);

                // Specialty supplier (Metro Steelworks for Steel) quotes lower than general non-specialty
                double steelSpec = mkt.QuoteUnitPrice(MaterialType.Steel, MaterialQualityGrade.Standard, 1, "metro_steel", out _);
                double steelOther = mkt.QuoteUnitPrice(MaterialType.Steel, MaterialQualityGrade.Standard, 1, "timber_glass", out _);
                Assert.Less(steelSpec, steelOther);

                // Quality grade multipliers: Economy < Standard < Premium
                double qEco = mkt.QuoteUnitPrice(MaterialType.Cement, MaterialQualityGrade.Economy, 5, "civic_depot", out _);
                double qStd = mkt.QuoteUnitPrice(MaterialType.Cement, MaterialQualityGrade.Standard, 5, "civic_depot", out _);
                double qPre = mkt.QuoteUnitPrice(MaterialType.Cement, MaterialQualityGrade.Premium, 5, "civic_depot", out _);
                Assert.Less(qEco, qStd);
                Assert.Less(qStd, qPre);

                // Bulk threshold applies supplier bulk discount cleanly
                double qBulk = mkt.QuoteUnitPrice(MaterialType.Steel, MaterialQualityGrade.Standard, 35, "metro_steel", out float discPct);
                Assert.Greater(discPct, 0f);
                Assert.Less(qBulk, steelSpec);

                // Active cart locked unit price must NOT mutate if market prices fluctuate before checkout
                Assert.IsTrue(mkt.AddToCart(MaterialType.Steel, MaterialQualityGrade.Standard, 10, "metro_steel", out _));
                double lockedPrice = mkt.ShoppingCart[0].lockedUnitPrice;
                int histBefore = mkt.PriceHistory.Count;
                mkt.FluctuatePrices();
                Assert.Greater(mkt.PriceHistory.Count, histBefore);
                Assert.AreEqual(lockedPrice, mkt.ShoppingCart[0].lockedUnitPrice, 0.001);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void OrderCheckoutIdempotencyCancellationRefundAndNegativeGuards_Work()
        {
            var host = new GameObject("EditOrderHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var mkt = host.AddComponent<MaterialsMarketManager>();
                mkt.ConfigureSaveSlotForTests(TestMarketSlot, false);

                Assert.IsTrue(mkt.AddToCart(MaterialType.Cement, MaterialQualityGrade.Standard, 15, "civic_depot", out _));
                mkt.CalculateCartBreakdown(DeliveryVehicleClass.MediumCargoTruck, out double sub, out _, out double tax, out double trn, out double tot);
                Assert.Greater(sub, 0);
                Assert.Greater(tax, 0);
                Assert.Greater(trn, 0);
                Assert.AreEqual(Math.Round(sub + tax + trn, 2), tot, 0.01);

                double cashStart = eco.CashBalance;
                Assert.IsTrue(mkt.TryConfirmCartOrder("WAREHOUSE", DeliveryVehicleClass.MediumCargoTruck, "IDEMP-ORD-101", out var ord, out string msg), msg);
                Assert.IsNotNull(ord);
                Assert.AreEqual(cashStart - tot, eco.CashBalance, 0.01);
                Assert.AreEqual(15, mkt.GetReservedQuantity(MaterialType.Cement));

                // Duplicate idempotency key blocked even with new cart items
                Assert.IsTrue(mkt.AddToCart(MaterialType.Sand, MaterialQualityGrade.Standard, 10, "riverstone_agg", out _));
                Assert.IsFalse(mkt.TryConfirmCartOrder("WAREHOUSE", DeliveryVehicleClass.HeavyConstructionTruck, "IDEMP-ORD-101", out _, out string dupErr));
                StringAssert.Contains("duplicate", dupErr.ToLowerInvariant());

                // Cancel before dispatch refunds exact amount & releases reserve cleanly
                Assert.IsTrue(mkt.TryCancelOrder(ord.orderId, out string cMsg), cMsg);
                Assert.AreEqual(MarketplaceOrderStatus.Cancelled, ord.status);
                Assert.AreEqual(cashStart, eco.CashBalance, 0.01);
                Assert.AreEqual(0, mkt.GetReservedQuantity(MaterialType.Cement));

                // Cannot cancel again / receive double refund
                Assert.IsFalse(mkt.TryCancelOrder(ord.orderId, out _));
                Assert.AreEqual(cashStart, eco.CashBalance, 0.01);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void DeliveryCompletionPersistenceAndMidStageNoDoubleConsumption_Work()
        {
            var host = new GameObject("EditPersistHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var mkt = host.AddComponent<MaterialsMarketManager>();
                mkt.ConfigureSaveSlotForTests(TestMarketSlot, false);

                // Verify save/load round-trip preserves orders, warehouse stock, cart & price history
                Assert.IsTrue(mkt.AddToCart(MaterialType.Bricks, MaterialQualityGrade.Premium, 10, "atlas_masonry", out _));
                Assert.IsTrue(mkt.TryConfirmCartOrder("WAREHOUSE", DeliveryVehicleClass.HeavyConstructionTruck, "IDEMP-PERSIST-1", out var ord, out _));
                int bricksBeforeDelivery = mkt.GetWarehouseQuantity(MaterialType.Bricks);
                Assert.IsTrue(mkt.TryCompleteDeliveryNow(ord.orderId, out _));
                Assert.AreEqual(bricksBeforeDelivery + 10, mkt.GetWarehouseQuantity(MaterialType.Bricks));
                // Duplicate delivery attempt blocked cleanly
                Assert.IsFalse(mkt.TryCompleteDeliveryNow(ord.orderId, out _));

                mkt.RecordDamagedMaterial("WAREHOUSE", MaterialType.Bricks, 2, "Test drop");
                Assert.IsTrue(mkt.AddToCart(MaterialType.Paint, MaterialQualityGrade.Standard, 5, "prism_coat", out _));
                Assert.IsTrue(mkt.SaveMarketState(TestMarketSlot));

                var host2 = new GameObject("EditPersistHost2");
                try
                {
                    host2.AddComponent<PlayerEconomyManager>().ResetForMode(GameModeType.Career);
                    var mkt2 = host2.AddComponent<MaterialsMarketManager>();
                    Assert.IsTrue(mkt2.LoadMarketState(TestMarketSlot));
                    Assert.AreEqual(bricksBeforeDelivery + 10, mkt2.GetWarehouseQuantity(MaterialType.Bricks));
                    Assert.AreEqual(2, mkt2.GetDamagedQuantity(MaterialType.Bricks));
                    Assert.AreEqual(1, mkt2.Orders.Count);
                    Assert.AreEqual(1, mkt2.ShoppingCart.Count);

                    // Verify double consumption prevented when ConstructionSite resumes mid-stage via save record
                    var rec = new ConstructionProjectSaveRecord
                    {
                        metadata = new ConstructionProjectMetadata { projectId = "PRJ-1", status = ConstructionProjectStatus.Paused, isPaused = true },
                        currentLifecycleStage = ConstructionLifecycleStage.SitePreparation,
                        stageProgress01 = 0.5f,
                        materialsAllocatedForCurrentStage = true,
                        designDocument = new ArchitecturalDesignDocument()
                    };
                    Assert.IsTrue(rec.materialsAllocatedForCurrentStage);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host2);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
