using System;
using System.Collections;
using System.Linq;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.UI;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase8SupplyDeliveryEquipmentTests
    {
        private const string TestMarketSlot = "test_phase8_market_play";
        private const string TestLandSlot = "test_phase8_land_play";
        private const string TestConSlot = "test_phase8_con_play";

        [UnityTest]
        public IEnumerator FullMarketplace_DeliveriesToPlotTransfersEquipmentRentalNoDoubleConsumeAnd8TabUI_Work()
        {
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new MarketSaveService().Delete(MarketSaveService.DefaultSlotName);
            new MarketSaveService().Delete(TestMarketSlot);
            new ConstructionSaveService().Delete(ConstructionSaveService.DefaultSlotName);
            new ConstructionSaveService().Delete(TestConSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var economy = UnityEngine.Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = UnityEngine.Object.FindAnyObjectByType<LandManager>();
            var market = UnityEngine.Object.FindAnyObjectByType<MaterialsMarketManager>();
            var logistics = UnityEngine.Object.FindAnyObjectByType<DeliveryLogisticsController>();
            var fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            var permits = UnityEngine.Object.FindAnyObjectByType<PermitInspectionManager>();
            var projectMgr = UnityEngine.Object.FindAnyObjectByType<ConstructionProjectManager>();
            var hud = UnityEngine.Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(economy);
            Assert.IsNotNull(land);
            Assert.IsNotNull(market);
            Assert.IsNotNull(logistics);
            Assert.IsNotNull(fleet);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            market.ConfigureSaveSlotForTests(TestMarketSlot, false);
            projectMgr.ConfigureSaveSlotForTests(TestConSlot);
            economy.ResetForMode(GameModeType.Career);
            economy.Credit(180000, "Phase 8 test capital");

            // 1. Purchase owned plot & verify delivery to UNOWNED rival plot is blocked cleanly
            var ownedPlot = land.GetPlotById("PLOT-RES-01");
            Assert.IsTrue(land.TryPurchasePlot(ownedPlot));
            land.SelectPlot(ownedPlot);

            Assert.IsTrue(market.AddToCart(MaterialType.Steel, MaterialQualityGrade.Premium, 10, "metro_steel", out _));
            Assert.IsFalse(market.TryConfirmCartOrder("PLOT-AGR-02", DeliveryVehicleClass.FlatbedSteelTransporter, "UNOWNED-TEST", out _, out string unownedErr));
            StringAssert.Contains("own", unownedErr.ToLowerInvariant());

            // 2. Confirm order to owned PLOT-RES-01 -> DeliveryLogisticsController spawns live truck -> unload updates site inventory & 3D piles
            Assert.IsTrue(market.TryConfirmCartOrder(ownedPlot.PlotId, DeliveryVehicleClass.FlatbedSteelTransporter, "OWNED-DELIV-1", out var ord, out string ordErr), ordErr);
            yield return null;
            Assert.GreaterOrEqual(logistics.ActiveTruckCount, 1, "In-transit order must spawn a 3D delivery truck");

            Assert.IsTrue(market.TryCompleteDeliveryNow(ord.orderId, out _));
            yield return null;
            Assert.AreEqual(10, market.GetSiteQuantity(ownedPlot.PlotId, MaterialType.Steel));
            Assert.IsNotNull(ownedPlot.transform.Find($"DeliveredMaterials_{ownedPlot.PlotId}/SiteStock_Steel"),
                "Delivered Steel material pile should appear on the owned plot");

            // 3. Warehouse -> Owned Plot Transfer & negative guard
            Assert.IsFalse(market.TryTransferWarehouseToPlot("PLOT-AGR-02", MaterialType.Wood, 5, out _));
            Assert.IsTrue(market.TryTransferWarehouseToPlot(ownedPlot.PlotId, MaterialType.Wood, 5, out _));
            Assert.AreEqual(5, market.GetSiteQuantity(ownedPlot.PlotId, MaterialType.Wood));
            Assert.AreEqual(10, market.GetWarehouseQuantity(MaterialType.Wood));

            // 4. Expanded 10-Machine Equipment Catalog, Rental & Maintenance
            Assert.AreEqual(10, fleet.Catalog.Count);
            Assert.GreaterOrEqual(fleet.Fleet.Count, 9);
            var forklift = fleet.Fleet.FirstOrDefault(v => v != null && v.Type == VehicleType.Forklift);
            Assert.IsNotNull(forklift);
            Assert.IsTrue(fleet.TryRentEquipment(forklift, ownedPlot.PlotId, 2, out string rentMsg), rentMsg);
            Assert.IsTrue(forklift.IsRented);

            // 5. Verify Mid-Stage Construction Save & Reload prevents Double Material Consumption
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType))) market.TryBuyMaterial(mat, 80);
            var doc = new ArchitecturalDesignDocument();
            doc.GenerateTemplate(ownedPlot.PlotId, ownedPlot.Zone, ownedPlot.WidthMeters, ownedPlot.LengthMeters, 2);
            doc.status = ArchDesignStatus.Approved;
            Assert.IsTrue(permits.TryApprovePermit(ownedPlot, doc.ToFloorPlanBlueprint(), out _));

            var site = ownedPlot.GetComponent<ConstructionSite>();
            Assert.IsTrue(site.TryStartFromApprovedDesign(doc, out _));
            int woodAfterStart = market.GetQuantity(MaterialType.Wood);
            Assert.IsTrue(site.PerformManualWork(0.30f, out _));
            site.PauseProject();
            var savedSiteRec = site.ExportSaveRecord();
            Assert.IsTrue(savedSiteRec.materialsAllocatedForCurrentStage);

            site.ApplySaveRecord(savedSiteRec);
            site.ResumeProject();
            Assert.IsTrue(site.PerformManualWork(0.25f, out _));
            Assert.AreEqual(woodAfterStart, market.GetQuantity(MaterialType.Wood),
                "Resuming paused/saved stage must never consume stage materials twice");

            // 6. Verify all 8 Marketplace UI sub-tabs build cleanly inside CivilEmpireHUD
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Market);
            foreach (MarketMarketplacePanel.MarketSubTab subTab in Enum.GetValues(typeof(MarketMarketplacePanel.MarketSubTab)))
            {
                hud.MarketDashboard.OpenSubTab(subTab);
                yield return null;
            }

            new LandRegistrySaveService().Delete(TestLandSlot);
            new MarketSaveService().Delete(TestMarketSlot);
            new ConstructionSaveService().Delete(TestConSlot);
        }
    }
}
