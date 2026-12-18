using System.Collections;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11DCoopConstructionPlayTests
    {
        private const string TestAuthSlot = "test_phase11d_play_auth";
        private const string TestLandSlot = "test_phase11d_play_land";

        [UnityTest]
        public IEnumerator Phase11D_CoopSessionSharedVisualProgressRolePermissionsUIDashboardAndOfflineRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var coop = Object.FindAnyObjectByType<CoopConstructionManager>();
            var land = Object.FindAnyObjectByType<LandManager>();
            var market = Object.FindAnyObjectByType<MaterialsMarketManager>();
            var permits = Object.FindAnyObjectByType<PermitInspectionManager>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(coop);
            Assert.IsNotNull(land);
            Assert.IsNotNull(market);
            Assert.IsNotNull(permits);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);

            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            Assert.IsTrue(coop.IsSimulatedSandbox);

            var plot1 = land.GetPlotById("PLOT-RES-01");
            var plot2 = land.GetPlotById("PLOT-RES-02");
            Assert.IsNotNull(plot1);
            Assert.IsNotNull(plot2);
            Assert.IsTrue(land.TryPurchasePlot(plot1, land.LocalPlayerId, "CoopOwner", "p1_buy").Success);
            Assert.IsTrue(land.TryPurchasePlot(plot2, land.LocalPlayerId, "CoopOwner", "p2_buy").Success);

            // Create co-op project on PLOT-RES-01
            CoopProjectStateDto proj = null;
            coop.CreateProject(plot1.PlotId, "PlayMode Co-op Residence", 2, (ok, s, err) =>
            {
                Assert.IsTrue(ok, err);
                proj = s;
            });
            Assert.IsNotNull(proj);

            // Invite & join peer, complete stage 0 -> 1 -> 2 and confirm ConstructionSite 3D visuals sync!
            coop.InviteMember(proj.projectId, "peer_sim_bob", "BobMason", CoopProjectRole.Worker, "Structural masonry", (ok, _) => Assert.IsTrue(ok));
            coop.JoinProject("peer_sim_bob", proj.projectId, (ok, _) => Assert.IsTrue(ok));
            coop.AssignTask(coop.LocalPlayerId, proj.projectId, proj.tasks[0].taskId, "peer_sim_bob", (ok, _) => Assert.IsTrue(ok));
            coop.PerformTaskWork("peer_sim_bob", proj.projectId, proj.tasks[0].taskId, 1.0f, "Prepared lot", "t0_done", (ok, _) => Assert.IsTrue(ok));
            coop.PerformTaskWork("peer_sim_bob", proj.projectId, proj.tasks[1].taskId, 1.0f, "Excavated footings", "t1_done", (ok, _) => Assert.IsTrue(ok));
            coop.PerformTaskWork("peer_sim_bob", proj.projectId, proj.tasks[2].taskId, 0.5f, "Foundation rebar half", "t2_half", (ok, _) => Assert.IsTrue(ok));

            var site1 = plot1.GetComponent<ConstructionSite>();
            Assert.IsNotNull(site1);
            Assert.IsTrue(site1.HasStarted);
            Assert.AreEqual(ConstructionLifecycleStage.Foundation, site1.CurrentLifecycleStage);
            Assert.Greater(site1.transform.Find("ConstructedBuilding").childCount, 0);

            // Open Multiplayer -> Co-op Projects tab and exercise all 4 inner sections
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Multiplayer);
            hud.MultiplayerDashboard.OpenSubTab(MultiplayerSessionPanel.MultiSubTab.CoopProjects);
            yield return null;

            foreach (CoopProjectDashboardView.CoopInnerTab tab in System.Enum.GetValues(typeof(CoopProjectDashboardView.CoopInnerTab)))
            {
                hud.MultiplayerDashboard.CoopView.OpenInnerTab(tab);
                yield return null;
                var modeTxt = GameObject.Find("CoopModeTxt")?.GetComponent<Text>();
                Assert.IsNotNull(modeTxt, $"CoopModeTxt missing in tab {tab}");
                StringAssert.Contains("SIMULATED SANDBOX", modeTxt.text);
            }

            // Offline single-player ConstructionSite on PLOT-RES-02 still starts & advances independently!
            market.GrantInitialStarterStock();
            var doc = new ArchitecturalDesignDocument();
            doc.GenerateTemplate(plot2.PlotId, ZoneType.Residential, 14f, 14f, 1);
            doc.status = ArchDesignStatus.Approved;
            permits.GetRecord(plot2.PlotId).permitStatus = PermitStatus.Approved;

            var site2 = plot2.GetComponent<ConstructionSite>();
            Assert.IsTrue(site2.TryStartFromApprovedDesign(doc, out string sErr), sErr);
            Assert.IsTrue(site2.PerformManualWork(0.5f, out string wErr), wErr);
            Assert.Greater(site2.StageProgress01, 0f);

            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
        }
    }
}
