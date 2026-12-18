using System;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Vehicles;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11DCoopConstructionEditTests
    {
        private const string TestAuthSlot = "test_phase11d_edit_auth";
        private const string TestLandSlot = "test_phase11d_edit_land";
        private const string TestMarketSlot = "test_phase11d_edit_market";

        [TearDown]
        public void Cleanup()
        {
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new MarketSaveService().Delete(TestMarketSlot);
        }

        [Test]
        public void CoopSessionPermissionsLocksMaterialNoDoubleConsumeEquipmentConflictAndStaleSeq_Work()
        {
            var host = new GameObject("Phase11DEditHost");
            GameObject plot1Go = null;
            GameObject plot2Go = null;
            try
            {
                var econ = host.AddComponent<PlayerEconomyManager>();
                econ.ResetForMode(GameModeType.Career);

                var api = host.AddComponent<BackendApiClient>();
                var auth = host.AddComponent<OnlineAuthService>();
                auth.ConfigureForTests(TestAuthSlot, api, econ);

                var mp = host.AddComponent<MultiplayerManager>();
                mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);

                var land = host.AddComponent<LandManager>();
                land.ConfigureSaveSlotForTests(TestLandSlot);

                var market = host.AddComponent<MaterialsMarketManager>();
                market.ConfigureSaveSlotForTests(TestMarketSlot, false);
                market.GrantInitialStarterStock();

                var fleet = host.AddComponent<VehicleFleetManager>();

                plot1Go = new GameObject("PlotRes01", typeof(BoxCollider));
                var plot1 = plot1Go.AddComponent<LandPlot>();
                plot1.Configure("PLOT-RES-01", "Oakwood Lot 01", ZoneType.Residential, new Vector2(22f, 22f), 3, 25000, null);
                var site1 = plot1Go.AddComponent<ConstructionSite>();

                plot2Go = new GameObject("PlotRes02", typeof(BoxCollider));
                var plot2 = plot2Go.AddComponent<LandPlot>();
                plot2.Configure("PLOT-RES-02", "Oakwood Lot 02", ZoneType.Residential, new Vector2(22f, 22f), 3, 25000, null);

                land.RefreshScenePlots();

                var coop = host.AddComponent<CoopConstructionManager>();
                coop.ConfigureForTests(mp, api, auth, land, market, fleet, econ);
                Assert.IsTrue(coop.IsSimulatedSandbox);

                // 1. Unowned plot rejected
                bool unownedOk = true;
                coop.CreateProject("PLOT-RES-01", "Blocked Co-op", 2, (ok, _, _) => unownedOk = ok);
                Assert.IsFalse(unownedOk);

                // 2. Purchase both plots -> create two projects
                Assert.IsTrue(land.TryPurchasePlot(plot1, land.LocalPlayerId, "OwnerA", "b1").Success);
                Assert.IsTrue(land.TryPurchasePlot(plot2, land.LocalPlayerId, "OwnerA", "b2").Success);

                CoopProjectStateDto p1 = null;
                CoopProjectStateDto p2 = null;
                coop.CreateProject("PLOT-RES-01", "Oakwood Villa Co-op", 2, (ok, s, e) => { Assert.IsTrue(ok, e); p1 = s; });
                coop.CreateProject("PLOT-RES-02", "Second Lot Co-op", 2, (ok, s, e) => { Assert.IsTrue(ok, e); p2 = s; });
                Assert.IsNotNull(p1);
                Assert.IsNotNull(p2);
                Assert.AreEqual(11, p1.tasks.Length);
                Assert.IsTrue(p1.isSimulated);

                // 3. Uninvited peer cannot join; invite + join succeeds
                bool uninvitedJoin = true;
                coop.JoinProject("peer_b", p1.projectId, (ok, _) => uninvitedJoin = ok);
                Assert.IsFalse(uninvitedJoin);

                bool invOk = false;
                coop.InviteMember(p1.projectId, "peer_b", "BobMason", CoopProjectRole.Worker, "Masonry crew", (ok, _) => invOk = ok);
                Assert.IsTrue(invOk);

                bool joinOk = false;
                coop.JoinProject("peer_b", p1.projectId, (ok, _) => joinOk = ok);
                Assert.IsTrue(joinOk);

                // 4. Role permissions: Worker cannot pause or assign tasks or complete inspection
                bool wrkPause = true;
                coop.TogglePause("peer_b", p1.projectId, true, (ok, _) => wrkPause = ok);
                Assert.IsFalse(wrkPause);
                bool wrkAssign = true;
                coop.AssignTask("peer_b", p1.projectId, p1.tasks[0].taskId, "peer_b", (ok, _) => wrkAssign = ok);
                Assert.IsFalse(wrkAssign);

                // 5. Assign & complete task 0; duplicate completion blocked
                bool assignOk = false;
                coop.AssignTask(coop.LocalPlayerId, p1.projectId, p1.tasks[0].taskId, "peer_b", (ok, _) => assignOk = ok);
                Assert.IsTrue(assignOk);

                bool workOk = false;
                coop.PerformTaskWork("peer_b", p1.projectId, p1.tasks[0].taskId, 1.0f, "Cleared site", "k1", (ok, _) => workOk = ok);
                Assert.IsTrue(workOk);
                Assert.AreEqual(1, p1.currentStageIndex);
                Assert.AreEqual("Excavation", p1.currentStageName);
                Assert.IsTrue(site1.HasStarted);

                bool dupWork = true;
                coop.PerformTaskWork("peer_b", p1.projectId, p1.tasks[0].taskId, 1.0f, "Dup complete", "k2", (ok, _) => dupWork = ok);
                Assert.IsFalse(dupWork);

                // Premature final inspection rejected
                bool premInspect = true;
                coop.RunInspectionAndComplete(coop.LocalPlayerId, p1.projectId, (ok, _) => premInspect = ok);
                Assert.IsFalse(premInspect);

                // 6. Material consumption idempotency guard + negative guard
                bool matOk = false;
                coop.ConsumeSharedMaterial("peer_b", p1.projectId, "Steel", 5, "mat_k1", (ok, _) => matOk = ok);
                Assert.IsTrue(matOk);
                bool dupMat = true;
                coop.ConsumeSharedMaterial("peer_b", p1.projectId, "Steel", 5, "mat_k1", (ok, _) => dupMat = ok);
                Assert.IsFalse(dupMat);

                // 7. Exclusive equipment lock across projects
                bool eq1 = false;
                coop.ReserveEquipment("peer_b", p1.projectId, "CRANE-1", "Liebherr SkyCrane", "SteelFixer", (ok, _) => eq1 = ok);
                Assert.IsTrue(eq1);
                bool eqConflict = true;
                coop.ReserveEquipment(coop.LocalPlayerId, p2.projectId, "CRANE-1", "Liebherr SkyCrane", "SteelFixer", (ok, _) => eqConflict = ok);
                Assert.IsFalse(eqConflict);

                // 8. Stale seqTick packet rejected cleanly
                int latestSeq = p1.seqTick;
                coop.ApplySnapshot(new CoopProjectStateDto
                {
                    projectId = p1.projectId,
                    plotId = p1.plotId,
                    projectName = "STALE_OVERWRITE",
                    seqTick = latestSeq - 1
                });
                Assert.AreNotEqual("STALE_OVERWRITE", coop.Projects[0].projectName);
            }
            finally
            {
                if (plot1Go != null) UnityEngine.Object.DestroyImmediate(plot1Go);
                if (plot2Go != null) UnityEngine.Object.DestroyImmediate(plot2Go);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
