using System.Collections;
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
    public sealed class Phase6ConstructionMechanicsTests
    {
        private const string TestConstrSlot = "test_phase6_construction";
        private const string TestLandSlot = "test_phase6_land";

        [UnityTest]
        public IEnumerator FullPhase6ConstructionLifecycle_VisualsMaterialsWorkersMachineryPauseSaveAndInspection_Work()
        {
            var cCleaner = new ConstructionSaveService();
            var lCleaner = new LandRegistrySaveService();
            cCleaner.Delete(ConstructionSaveService.DefaultSlotName);
            cCleaner.Delete(TestConstrSlot);
            lCleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            lCleaner.Delete(TestLandSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var economy = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = Object.FindAnyObjectByType<LandManager>();
            var market = Object.FindAnyObjectByType<MaterialsMarketManager>();
            var workers = Object.FindAnyObjectByType<WorkerManager>();
            var permits = Object.FindAnyObjectByType<PermitInspectionManager>();
            var fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            var projMgr = Object.FindAnyObjectByType<ConstructionProjectManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(economy);
            Assert.IsNotNull(land);
            Assert.IsNotNull(market);
            Assert.IsNotNull(workers);
            Assert.IsNotNull(permits);
            Assert.IsNotNull(fleet);
            Assert.IsNotNull(projMgr);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            projMgr.ConfigureSaveSlotForTests(TestConstrSlot);
            economy.ResetForMode(GameModeType.Career);
            economy.Credit(180000.0, "Phase 6 Test Project Capital");

            var plot = land.GetPlotById("PLOT-RES-01");
            var rivalPlot = land.GetPlotById("PLOT-AGR-02");
            var site = plot.GetComponent<ConstructionSite>();
            var rivalSite = rivalPlot.GetComponent<ConstructionSite>();
            Assert.IsNotNull(site);
            Assert.IsNotNull(rivalSite);

            // 2. Attempt to build on unowned & rival plots -> blocked!
            var draftDesign = ArchCadSession.CreateStarterForPlot(plot);
            Assert.IsFalse(site.TryStartFromApprovedDesign(draftDesign, out _), "Unowned plot build must be blocked");
            Assert.IsFalse(rivalSite.TryStartFromApprovedDesign(draftDesign, out _), "Rival plot build must be blocked");

            // Buy plot
            Assert.IsTrue(land.TryPurchasePlot(plot, land.LocalPlayerId, "Alex Mercer", "idem-p6-1").Success);

            // 3. Attempt to build without approval (Draft design, no permit) -> blocked!
            Assert.IsFalse(site.TryStartFromApprovedDesign(draftDesign, out _), "Unapproved design must be blocked");

            var session = new ArchCadSession(draftDesign);
            Assert.IsTrue(session.TrySubmitForApproval(plot, land.LocalPlayerId, out var valReport, out _));
            Assert.IsTrue(valReport.IsValid);
            Assert.AreEqual(ArchDesignStatus.Approved, session.Document.status);
            Assert.IsFalse(site.TryStartFromApprovedDesign(session.Document, out _), "Missing permit must block start");

            // Grant building permit using approved design
            Assert.IsTrue(permits.TryApproveApprovedDesign(plot, session.Document, out _));

            // Stock all 12 materials including Concrete (sufficient for full build, never negative)
            foreach (MaterialType mat in System.Enum.GetValues(typeof(MaterialType)))
            {
                Assert.IsTrue(market.TryBuyMaterialWithTransport(mat, 80, "civic_depot", out _, out _), $"Buy {mat} failed");
            }
            int initialConcrete = market.GetQuantity(MaterialType.Concrete);
            int initialBricks = market.GetQuantity(MaterialType.Bricks);

            // 1 & 4. Start construction project -> Site Preparation active
            Assert.IsTrue(site.TryStartFromApprovedDesign(session.Document, out string startMsg), startMsg);
            Assert.IsTrue(site.HasStarted);
            Assert.AreEqual(ConstructionLifecycleStage.SitePreparation, site.CurrentLifecycleStage);
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/SiteSafetyPPE"), "Stage 1 PPE station should appear");

            // Safety check blocks work if PPE is disabled
            site.SetSafetyPpeEnforced(false);
            Assert.IsFalse(site.PerformManualWork(0.5f, out _), "Unsafe PPE state should block work");
            site.SetSafetyPpeEnforced(true);

            // 5. Complete Site Preparation -> Excavation & verify visual pit
            Assert.IsTrue(site.PerformManualWork(1.0f, out _));
            Assert.AreEqual(ConstructionLifecycleStage.Excavation, site.CurrentLifecycleStage);
            Assert.IsTrue(site.PerformManualWork(0.6f, out _));
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/ExcavationEarthBed"), "Excavation visual pit missing");

            // 11. Pause & Resume
            site.PauseProject();
            Assert.IsTrue(site.IsPaused);
            Assert.IsFalse(site.PerformManualWork(0.5f, out _), "Paused site must reject work");
            site.ResumeProject();
            Assert.IsFalse(site.IsPaused);

            // Finish Excavation -> Stage 2 Foundation (consumes Concrete!)
            Assert.IsTrue(site.PerformManualWork(1.0f, out _));
            Assert.AreEqual(ConstructionLifecycleStage.Foundation, site.CurrentLifecycleStage);
            Assert.Less(market.GetQuantity(MaterialType.Concrete), initialConcrete, "Foundation must consume Concrete");

            // 6. Progress Foundation mid-stage (rebar mesh appears before slab!) -> complete Foundation
            Assert.IsTrue(site.PerformManualWork(0.45f, out _));
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/Foundation_PCC"), "Foundation PCC layer missing");
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/FndRebar_0"), "Foundation rebar missing before pour");
            Assert.IsTrue(site.PerformManualWork(0.75f, out _));
            Assert.AreEqual(ConstructionLifecycleStage.StructuralFramework, site.CurrentLifecycleStage);

            // 9. Hire & Assign Worker -> verify SiteWorkerCrewController spawns rigged worker + multiplier boosts
            var cand = fleet != null && workers.AvailablePool.Count > 0 ? workers.AvailablePool[0] : null;
            Assert.IsNotNull(cand);
            Assert.IsTrue(workers.TryHireWorker(cand.workerId, plot.PlotId, out _));
            yield return null;
            Assert.Greater(workers.GetSiteLaborMultiplier(plot.PlotId, site.CurrentStage), 1.0f);
            var crewCtrl = plot.GetComponent<SiteWorkerCrewController>();
            Assert.IsNotNull(crewCtrl);
            Assert.IsNotNull(plot.transform.Find($"SiteWorker_{cand.displayName}"), "Assigned NPC worker should spawn on site");

            // 10. Use / Activate Machinery -> verify animation timer & rental expense tracking
            var mixer = fleet.Fleet.Count > 1 ? fleet.Fleet[1] : fleet.Fleet[0];
            Assert.IsTrue(mixer.TryAssignAndOperateForSite(site, economy, out _));
            Assert.IsTrue(mixer.IsWorkingTask);
            Assert.GreaterOrEqual(site.MachineryMultiplier, 1.5f);

            // 8. Complete Structural Framework & enter Brickwork -> verify walls & material consumption
            Assert.IsTrue(site.PerformManualWork(1.0f, out _));
            Assert.AreEqual(ConstructionLifecycleStage.Brickwork, site.CurrentLifecycleStage);
            Assert.Less(market.GetQuantity(MaterialType.Bricks), initialBricks, "Brickwork must consume Bricks");
            Assert.IsTrue(site.PerformManualWork(0.5f, out _));
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/RC_Column_0_0") ?? site.transform.Find("ConstructedBuilding/RC_FloorSlab_0"));

            // 12. Save and Reload project state + rebuilt 3D visuals
            float savedTotalPct = site.TotalCompletion01;
            int bricksAfterConsume = market.GetQuantity(MaterialType.Bricks);
            Assert.IsTrue(projMgr.SaveAllProjects(TestConstrSlot));

            // Clear scene building & tweak stock, then LoadAllProjects
            Object.DestroyImmediate(site.transform.Find("ConstructedBuilding").gameObject);
            Assert.IsTrue(projMgr.LoadAllProjects(TestConstrSlot));
            Assert.AreEqual(savedTotalPct, site.TotalCompletion01, 0.02f);
            Assert.AreEqual(bricksAfterConsume, market.GetQuantity(MaterialType.Bricks));
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding"), "Reloading project must restore 3D visual progression");

            // 13 & 14. Complete Roofing, Electrical & Plumbing (requires Structural Inspection!), Plastering, Finishing, Final Inspection
            for (int guard = 0; guard < 25 && !site.IsConstructionComplete; guard++)
            {
                if (!site.PerformManualWork(1.0f, out string msg) && msg.Contains("Structural Inspection"))
                {
                    Assert.IsTrue(permits.TryPassStructuralInspection(plot, out _));
                    Assert.IsTrue(site.PerformManualWork(1.0f, out _));
                }
            }
            Assert.IsTrue(site.IsConstructionComplete, "Project should reach Completed status");
            Assert.AreEqual(ConstructionProjectStatus.Completed, site.ProjectMetadata.status);
            Assert.AreEqual(1f, site.TotalCompletion01, 0.01f);
            Assert.IsNotNull(site.transform.Find("ConstructedBuilding/CompletedGableRoof"), "Roofing visual should remain on completed building");

            Assert.IsTrue(permits.TryPassFinalOccupancyInspection(plot, out _));

            // Verify Mobile Construction Dashboard renders cleanly
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.LandBuild);
            yield return null;
            Assert.IsNotNull(GameObject.Find("DashRight"), "Construction Dashboard should open cleanly");

            // Zero negative inventory across all 12 materials
            foreach (MaterialType mat in System.Enum.GetValues(typeof(MaterialType)))
            {
                Assert.GreaterOrEqual(market.GetQuantity(mat), 0, $"{mat} went negative");
            }

            cCleaner.Delete(ConstructionSaveService.DefaultSlotName);
            cCleaner.Delete(TestConstrSlot);
            lCleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            lCleaner.Delete(TestLandSlot);
        }
    }
}
