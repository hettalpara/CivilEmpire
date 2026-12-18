using System.Collections;
using CivilEmpire.Ads;
using CivilEmpire.Architecture;
using CivilEmpire.Banking;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Property;
using CivilEmpire.Workers;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class ConstructionGameplayTests
    {
        [UnityTest]
        public IEnumerator FullGameplayLoop_LandLoanMarketPermit10StagesAndSell_Succeeds()
        {
            foreach (var rootGo in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (rootGo != null) Object.DestroyImmediate(rootGo);
            }
            yield return null;

            new LandRegistrySaveService().Delete();
            var saveSetup = new LocalSaveService();
            saveSetup.DeleteSlot("autosave");
            saveSetup.DeleteSlot("construction_projects_v1_workers");
            saveSetup.DeleteSlot("construction_projects_v1_banking");
            saveSetup.DeleteSlot("construction_projects_v1_market");
            saveSetup.DeleteSlot("construction_projects_v1");
            var host = new GameObject("TestBootstrap");
            var boot = host.AddComponent<CityWorldBootstrap>();
            yield return null;

            var economy = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = Object.FindAnyObjectByType<LandManager>();
            var bank = Object.FindAnyObjectByType<BankingManager>();
            var market = Object.FindAnyObjectByType<MaterialsMarketManager>();
            var workers = Object.FindAnyObjectByType<WorkerManager>();
            var permits = Object.FindAnyObjectByType<PermitInspectionManager>();
            var props = Object.FindAnyObjectByType<PropertyPortfolioManager>();
            var ads = Object.FindAnyObjectByType<RewardedAdsService>();

            Assert.IsNotNull(economy);
            Assert.GreaterOrEqual(land.Plots.Count, 9);
            Assert.AreEqual(6, bank.Banks.Count);
            Assert.AreEqual(12, market.Catalog.Count);
            Assert.AreEqual(4, workers.UnlockedSlots);

            // Unlock 5th slot via Rewarded Ad bridge
            bool adOk = false;
            ads.ShowRewardedSlotAd((ok, _) => adOk = ok);
            Assert.IsTrue(adOk);
            Assert.AreEqual(5, workers.UnlockedSlots);

            // Take a loan from Apex Civic Bank
            Assert.IsTrue(bank.TryTakeLoan("apex_civic", 150_000, 24, out var loan, out _));
            Assert.IsNotNull(loan);

            // Buy residential plot
            var plot = land.GetPlotById("PLOT-RES-01");
            Assert.IsTrue(land.TryPurchasePlot(plot));
            Assert.IsTrue(plot.IsOwned);

            // Buy sufficient quantities of all 12 materials for a 2-floor residential build
            foreach (MaterialType mat in System.Enum.GetValues(typeof(MaterialType)))
            {
                Assert.IsTrue(market.TryBuyMaterial(mat, 120), $"Failed buying material {mat}");
            }

            // Design 2-floor blueprint & approve government permit
            var bp = new FloorPlanBlueprint();
            bp.GenerateStarterLayout(ZoneType.Residential, 2);
            Assert.IsTrue(permits.TryApprovePermit(plot, bp, out _));

            // Execute all 10 construction stages + structural & final inspections
            var site = plot.GetComponent<ConstructionSite>();
            Assert.IsTrue(site.TryStartProject(bp, out _));

            for (int guard = 0; guard < 25 && !site.IsConstructionComplete; guard++)
            {
                if (!site.PerformManualWork(1.0f, out string msg) && msg.Contains("Structural Inspection"))
                {
                    Assert.IsTrue(permits.TryPassStructuralInspection(plot, out _));
                    Assert.IsTrue(site.PerformManualWork(1.0f, out _));
                }
            }
            Assert.IsTrue(site.IsConstructionComplete);
            Assert.IsTrue(permits.TryPassFinalOccupancyInspection(plot, out _));

            // Sell completed property
            Assert.IsTrue(props.TrySellProperty(site, out double proceeds, out _));
            Assert.Greater(proceeds, 50_000);

            new LandRegistrySaveService().Delete();
            var saveCleanup = new LocalSaveService();
            saveCleanup.DeleteSlot("autosave");
            saveCleanup.DeleteSlot("construction_projects_v1_workers");
            saveCleanup.DeleteSlot("construction_projects_v1_banking");
            saveCleanup.DeleteSlot("construction_projects_v1_market");
            saveCleanup.DeleteSlot("construction_projects_v1");
            Object.Destroy(host);
        }
    }
}
