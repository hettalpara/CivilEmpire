using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11COnlineHiringEditTests
    {
        private const string TestAuthSlot = "test_phase11c_edit_auth";
        private const string TestWorkerSlot = "test_phase11c_edit_workers";
        private const string TestLandSlot = "test_phase11c_edit_land";

        [TearDown]
        public void Cleanup()
        {
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new WorkerSaveService().Delete(TestWorkerSlot);
            new LandRegistrySaveService().Delete(TestLandSlot);
        }

        [Test]
        public void OnlineProfileSearchJobOwnershipGuardsDuplicateConflictingBidsAndPayrollLedger_Work()
        {
            var host = new GameObject("Phase11CEditHost");
            GameObject plotGo = null;
            try
            {
                var econ = host.AddComponent<PlayerEconomyManager>();
                econ.ResetForMode(GameModeType.Career);

                var api = host.AddComponent<BackendApiClient>();
                var auth = host.AddComponent<OnlineAuthService>();
                auth.ConfigureForTests(TestAuthSlot, api, econ);

                var mp = host.AddComponent<MultiplayerManager>();
                mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);

                var wm = host.AddComponent<WorkerManager>();
                wm.ConfigureSaveSlotForTests(TestWorkerSlot, false);

                var land = host.AddComponent<LandManager>();
                land.ConfigureSaveSlotForTests(TestLandSlot);

                plotGo = new GameObject("PlotRes01", typeof(BoxCollider));
                var plot = plotGo.AddComponent<LandPlot>();
                plot.Configure("PLOT-RES-01", "Oakwood Lot 01", ZoneType.Residential, new Vector2(22f, 22f), 3, 30000, null);
                land.RefreshScenePlots();

                var onlineJobs = host.AddComponent<OnlineJobsMarketplaceService>();
                onlineJobs.ConfigureForTests(mp, api, auth, wm, land, econ);
                onlineJobs.EnsureSandboxReadyIfSimulated();

                Assert.IsTrue(onlineJobs.IsSimulatedSandbox);

                // 1. Publish own online worker profile + search directory filters
                bool pubOk = false;
                onlineJobs.PublishMyWorkerProfile(
                    WorkerProfession.CivilEngineer,
                    new[] { "QA", "Structural" },
                    4,
                    375,
                    "Daily",
                    "Available",
                    "Portfolio entry",
                    (ok, _, _) => pubOk = ok);
                Assert.IsTrue(pubOk);

                var masons = onlineJobs.FilterCachedWorkers(null, "Mason", 4.5, 500, "Available");
                Assert.IsTrue(masons.Exists(m => m.playerId == "sim_player_alex" && m.isSimulated));

                // 2. Unowned plot cannot publish job
                bool unownedJobOk = true;
                onlineJobs.CreateJobPosting("Unauthorized Job", "Should fail unowned", "PLOT-RES-01", WorkerProfession.Mason, 1, 1, 1, "Daily", 400, 3,
                    (ok, _, _) => unownedJobOk = ok);
                Assert.IsFalse(unownedJobOk);

                // 3. Purchase plot -> publish jobs cleanly
                var buyRes = land.TryPurchasePlot(plot, land.LocalPlayerId, "Employer", "buy_11c_edit");
                Assert.IsTrue(buyRes.Success, buyRes.Message);
                EmployerJobPostingDto job1 = null;
                EmployerJobPostingDto job2 = null;
                onlineJobs.CreateJobPosting("Structural Masonry", "Build exterior walls", "PLOT-RES-01", WorkerProfession.Mason, 1, 2, 1, "Daily", 420, 4,
                    (ok, j, err) => { Assert.IsTrue(ok, err); job1 = j; });
                onlineJobs.CreateJobPosting("Second Lot Masonry", "Build garden wall", "PLOT-RES-01", WorkerProfession.Mason, 1, 2, 1, "Daily", 410, 4,
                    (ok, j, err) => { Assert.IsTrue(ok, err); job2 = j; });
                Assert.IsNotNull(job1);
                Assert.IsNotNull(job2);

                // 4. Employer cannot self-bid
                bool selfBidOk = true;
                onlineJobs.SubmitBid(job1.jobId, 420, "Self", (ok, _, _) => selfBidOk = ok);
                Assert.IsFalse(selfBidOk);

                // 5. Simulated peer worker bids; duplicate bid blocked
                JobBidApplicationDto bid1 = null;
                onlineJobs.SubmitBidAsActor("sim_player_alex", "Alex Rivera [SIM]", job1.jobId, 460, "Experienced mason",
                    (ok, b, err) => { Assert.IsTrue(ok, err); bid1 = b; });
                Assert.IsNotNull(bid1);

                bool dupBidOk = true;
                onlineJobs.SubmitBidAsActor("sim_player_alex", "Alex Rivera [SIM]", job1.jobId, 440, "Dup",
                    (ok, _, _) => dupBidOk = ok);
                Assert.IsFalse(dupBidOk);

                JobBidApplicationDto bid2 = null;
                onlineJobs.SubmitBidAsActor("sim_player_alex", "Alex Rivera [SIM]", job2.jobId, 410, "Second job bid",
                    (ok, b, _) => bid2 = b);
                Assert.IsNotNull(bid2);

                // 6. Employer sends counteroffer -> worker accepts -> contract active & integrated into WorkerManager without duplicate
                bool ctrOk = false;
                onlineJobs.SendCounterOffer(bid1.bidId, 440, "Final offer", (ok, _, _) => ctrOk = ok);
                Assert.IsTrue(ctrOk);

                OnlineEmploymentContractDto contract = null;
                onlineJobs.RespondToCounterOffer("sim_player_alex", bid1.bidId, true, (ok, c, err) =>
                {
                    Assert.IsTrue(ok, err);
                    contract = c;
                });
                Assert.IsNotNull(contract);
                Assert.AreEqual(440, contract.agreedWage, 0.01);
                Assert.AreEqual("Filled", job1.status);
                Assert.IsNotNull(wm.HiredWorkers.Count == 1 ? wm.GetWorkerById("sim_player_alex") : null);

                // 7. Conflicting active contract prevents accepting bid2 for the same busy worker
                bool conflictAcceptOk = true;
                onlineJobs.AcceptBid(bid2.bidId, (ok, _, _) => conflictAcceptOk = ok);
                Assert.IsFalse(conflictAcceptOk);

                // 8. Worker logs attendance -> non-employer cannot approve; employer approval debits wallet once (idempotent)
                EmploymentWorkRecordDto wrec = null;
                onlineJobs.LogWorkRecord("sim_player_alex", contract.contractId, 8.0, "Laid ground walls", (ok, r, err) =>
                {
                    Assert.IsTrue(ok, err);
                    wrec = r;
                });
                Assert.IsNotNull(wrec);
                Assert.AreEqual("PendingApproval", wrec.approvalStatus);

                double cashBefore = econ.CashBalance;
                bool payOk = false;
                onlineJobs.ApproveWorkRecord(wrec.recordId, true, (ok, _) => payOk = ok);
                Assert.IsTrue(payOk);
                Assert.AreEqual(cashBefore - 440.0, econ.CashBalance, 0.01);

                bool dupPayOk = true;
                onlineJobs.ApproveWorkRecord(wrec.recordId, true, (ok, _) => dupPayOk = ok);
                Assert.IsFalse(dupPayOk);

                // 9. Complete contract & verify NPC hiring still works uninterrupted
                bool compOk = false;
                onlineJobs.CompleteContract(contract.contractId, 5, (ok, _) => compOk = ok);
                Assert.IsTrue(compOk);
                Assert.AreEqual("Completed", contract.status);

                string npcId = wm.AvailablePool.Count > 0 ? wm.AvailablePool[0].workerId : null;
                Assert.IsNotNull(npcId);
                Assert.IsTrue(wm.TryHireWorker(npcId, "PLOT-RES-01", WorkerContractType.Daily, 2, out string npcErr), npcErr);
            }
            finally
            {
                if (plotGo != null) UnityEngine.Object.DestroyImmediate(plotGo);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
