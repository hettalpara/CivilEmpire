using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.UI;
using CivilEmpire.Workers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11COnlineHiringPlayTests
    {
        private const string TestAuthSlot = "test_phase11c_play_auth";
        private const string TestLandSlot = "test_phase11c_play_land";
        private const string TestWorkerSlot = "test_phase11c_play_workers";

        [UnityTest]
        public IEnumerator Phase11C_OnlineJobsUIAllSectionsHiringBiddingContractsAndOfflineNpcRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new WorkerSaveService().Delete(WorkerSaveService.DefaultSlotName);
            new WorkerSaveService().Delete(TestWorkerSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var auth = Object.FindAnyObjectByType<OnlineAuthService>();
            var onlineJobs = Object.FindAnyObjectByType<OnlineJobsMarketplaceService>();
            var workers = Object.FindAnyObjectByType<WorkerManager>();
            var land = Object.FindAnyObjectByType<LandManager>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(auth);
            Assert.IsNotNull(onlineJobs);
            Assert.IsNotNull(workers);
            Assert.IsNotNull(land);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);

            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            onlineJobs.EnsureSandboxReadyIfSimulated();
            Assert.IsTrue(onlineJobs.IsSimulatedSandbox);

            // Purchase plot -> publish job -> bid by simulated worker -> accept -> WorkerManager integrated
            var plot = land.GetPlotById("PLOT-RES-01");
            Assert.IsNotNull(plot);
            Assert.IsTrue(land.TryPurchasePlot(plot, land.LocalPlayerId, "PlayEmployer"));

            EmployerJobPostingDto posted = null;
            onlineJobs.CreateJobPosting("PlayMode Site Mason", "Exterior masonry walls", plot.PlotId, WorkerProfession.Mason, 1, 1, 1, "Daily", 430, 3,
                (ok, j, err) => { Assert.IsTrue(ok, err); posted = j; });
            Assert.IsNotNull(posted);

            JobBidApplicationDto bid = null;
            onlineJobs.SubmitBidAsActor("sim_player_alex", "Alex Rivera [SIM]", posted.jobId, 430, "Ready to build",
                (ok, b, err) => { Assert.IsTrue(ok, err); bid = b; });
            Assert.IsNotNull(bid);

            OnlineEmploymentContractDto ctr = null;
            onlineJobs.AcceptBid(bid.bidId, (ok, c, err) => { Assert.IsTrue(ok, err); ctr = c; });
            Assert.IsNotNull(ctr);
            Assert.IsNotNull(workers.GetWorkerById("sim_player_alex"));

            // Open Workers -> Online Jobs tab and exercise all 6 inner sections in live PlayMode UI
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Workers);
            hud.WorkerDashboard.OpenSubTab(WorkerMarketplaceDashboard.WorkerSubTab.OnlineJobs);
            yield return null;

            foreach (WorkerOnlineJobsTabView.OnlineSection sec in System.Enum.GetValues(typeof(WorkerOnlineJobsTabView.OnlineSection)))
            {
                hud.WorkerDashboard.OnlineJobsView.OpenSection(sec);
                yield return null;
                var modeTxt = GameObject.Find("ModeTxt")?.GetComponent<Text>();
                Assert.IsNotNull(modeTxt, $"Mode indicator missing in section {sec}");
                StringAssert.Contains("SIMULATED SANDBOX", modeTxt.text);
            }

            // Complete contract cleanly & confirm offline NPC hiring still works
            bool doneOk = false;
            onlineJobs.CompleteContract(ctr.contractId, 5, (ok, _) => doneOk = ok);
            Assert.IsTrue(doneOk);

            Assert.IsTrue(workers.TryHireWorker("npc_w_1", plot.PlotId, WorkerContractType.Daily, 2, out string npcErr), npcErr);

            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new WorkerSaveService().Delete(WorkerSaveService.DefaultSlotName);
        }
    }
}
