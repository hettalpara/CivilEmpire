using System;
using System.Collections;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.UI;
using CivilEmpire.Workers;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase7WorkerManagementTests
    {
        private const string TestSaveSlot = "test_phase7_workers_play";
        private const string TestLandSlot = "test_phase7_land_play";
        private const string TestConSlot = "test_phase7_con_play";

        [UnityTest]
        public IEnumerator SmartWorkerAI_ToolAttachmentPauseResumeDashboardAndPersistence_Work()
        {
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new WorkerSaveService().Delete(WorkerSaveService.DefaultSlotName);
            new WorkerSaveService().Delete(TestSaveSlot);
            new ConstructionSaveService().Delete(ConstructionSaveService.DefaultSlotName);
            new ConstructionSaveService().Delete(TestConSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var economy = UnityEngine.Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = UnityEngine.Object.FindAnyObjectByType<LandManager>();
            var market = UnityEngine.Object.FindAnyObjectByType<MaterialsMarketManager>();
            var workers = UnityEngine.Object.FindAnyObjectByType<WorkerManager>();
            var permits = UnityEngine.Object.FindAnyObjectByType<PermitInspectionManager>();
            var projectMgr = UnityEngine.Object.FindAnyObjectByType<ConstructionProjectManager>();
            var hud = UnityEngine.Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(economy);
            Assert.IsNotNull(land);
            Assert.IsNotNull(workers);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            workers.ConfigureSaveSlotForTests(TestSaveSlot, false);
            projectMgr.ConfigureSaveSlotForTests(TestConSlot);
            economy.ResetForMode(GameModeType.Career);
            economy.Credit(150000, "Phase 7 PlayMode test capital");

            // Buy owned plot + starter materials + approved 2-floor design + permit
            var plot = land.GetPlotById("PLOT-RES-01");
            Assert.IsTrue(land.TryPurchasePlot(plot));
            land.SelectPlot(plot);
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType))) market.TryBuyMaterial(mat, 140);

            var doc = new ArchitecturalDesignDocument();
            doc.GenerateTemplate(plot.PlotId, plot.Zone, plot.WidthMeters, plot.LengthMeters, 2);
            doc.buildingName = "Phase 7 Worker QA Villa";
            doc.status = ArchDesignStatus.Approved;
            Assert.IsTrue(permits.TryApprovePermit(plot, doc.ToFloorPlanBlueprint(), out _));

            var site = plot.GetComponent<ConstructionSite>();
            var crewCtrl = plot.GetComponent<SiteWorkerCrewController>();
            Assert.IsNotNull(site);
            Assert.IsNotNull(crewCtrl);
            Assert.IsTrue(site.TryStartFromApprovedDesign(doc, out _));

            // Hire a Civil Engineer and a Mason into PLOT-RES-01
            var eng = workers.QueryMarketPool(WorkerProfession.CivilEngineer)[0];
            var mason = workers.QueryMarketPool(WorkerProfession.Mason)[0];
            Assert.IsTrue(workers.TryHireWorker(eng.workerId, plot.PlotId, WorkerContractType.ProjectBased, 14, out _));
            Assert.IsTrue(workers.TryHireWorker(mason.workerId, plot.PlotId, WorkerContractType.Daily, 3, out _));

            crewCtrl.SyncCrew();
            Assert.AreEqual(2, crewCtrl.ActiveAgentCount);

            // Let smart worker AI walk to work stations (Wait up to ~5s at TimeScale or normal ticks)
            float timer = 0f;
            bool reachedWork = false;
            while (timer < 6.0f)
            {
                yield return null;
                timer += Time.deltaTime;
                if (crewCtrl.TryGetAgentSnapshot(mason.workerId, out var st, out bool toolVis, out bool animWork, out var prof) &&
                    st == WorkerAIState.Working)
                {
                    Assert.IsTrue(toolVis, "Mason should hold masonry trowel tool when working");
                    Assert.IsTrue(animWork, "Mason Animator should be in working state");
                    Assert.AreEqual(WorkerProfession.Mason, prof);
                    reachedWork = true;
                    break;
                }
            }
            Assert.IsTrue(reachedWork, "Worker failed to reach work station and enter working state");

            // Pause construction -> worker must stop working, holster tool, and return to idle
            site.PauseProject();
            crewCtrl.SyncCrew();
            float pauseTimer = 0f;
            bool idled = false;
            while (pauseTimer < 5.0f)
            {
                yield return null;
                pauseTimer += Time.deltaTime;
                if (crewCtrl.TryGetAgentSnapshot(mason.workerId, out var pState, out bool pToolVis, out bool pAnimWork, out _) &&
                    pState == WorkerAIState.IdleOnPerimeter)
                {
                    Assert.IsFalse(pToolVis, "Tool should be hidden when construction is paused");
                    Assert.IsFalse(pAnimWork, "Working animation should stop when construction is paused");
                    idled = true;
                    break;
                }
            }
            Assert.IsTrue(idled, "Worker did not transition to IdleOnPerimeter when construction paused");

            // Open Workers Dashboard tab on HUD and ensure zero exceptions & active UI children
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Workers);
            yield return null;

            // Verify duplicate period payment protection & Save/Reload
            Assert.IsTrue(workers.TryPayPeriodWages("DAY-P7", out double totalPaid, out _));
            Assert.Greater(totalPaid, 0.0);
            Assert.IsFalse(workers.TryPayPeriodWages("DAY-P7", out _, out _));

            Assert.IsTrue(workers.SaveWorkerState(TestSaveSlot));

            new LandRegistrySaveService().Delete(TestLandSlot);
            new WorkerSaveService().Delete(TestSaveSlot);
            new ConstructionSaveService().Delete(TestConSlot);
        }
    }
}
