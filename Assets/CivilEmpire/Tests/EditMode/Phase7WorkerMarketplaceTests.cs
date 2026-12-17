using System;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Workers;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase7WorkerMarketplaceTests
    {
        private const string TestWorkerSlot = "test_phase7_workers_edit";

        [TearDown]
        public void Cleanup()
        {
            new WorkerSaveService().Delete(TestWorkerSlot);
        }

        [Test]
        public void HireDismissCapacityAndRewardedSlot_EnforcedCleanly()
        {
            var host = new GameObject("EditWorkerHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var wm = host.AddComponent<WorkerManager>();
                wm.ConfigureSaveSlotForTests(TestWorkerSlot, false);

                Assert.AreEqual(4, wm.UnlockedSlots);
                Assert.GreaterOrEqual(wm.AvailablePool.Count, 10);

                // Verify all 10 professions exist in recruitment marketplace
                foreach (WorkerProfession prof in Enum.GetValues(typeof(WorkerProfession)))
                {
                    var matching = wm.QueryMarketPool(prof);
                    Assert.GreaterOrEqual(matching.Count, 1, $"Expected marketplace candidates for {prof}");
                }

                // Hire 4 workers up to free capacity
                for (int i = 0; i < 4; i++)
                {
                    string cid = wm.AvailablePool[0].workerId;
                    Assert.IsTrue(wm.TryHireWorker(cid, "PLOT-RES-01", WorkerContractType.Daily, 2, out string err), err);
                }
                Assert.AreEqual(4, wm.HiredWorkers.Count);

                // 5th hire blocked by capacity
                string blockedId = wm.AvailablePool[0].workerId;
                Assert.IsFalse(wm.TryHireWorker(blockedId, "PLOT-RES-01", out string capErr));
                StringAssert.Contains("slots", capErr);

                // Optional rewarded ad slot unlocks 5th slot
                Assert.IsTrue(wm.UnlockExtraSlotFromRewardedAd());
                Assert.AreEqual(5, wm.UnlockedSlots);
                Assert.IsTrue(wm.TryHireWorker(blockedId, "PLOT-RES-01", WorkerContractType.Weekly, 7, out string err5), err5);

                // Dismiss one worker -> slot frees and returns worker to pool
                Assert.IsTrue(wm.FireWorker(blockedId));
                Assert.AreEqual(4, wm.HiredWorkers.Count);
                Assert.IsNotNull(wm.AvailablePool);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ContractsWagesDuplicatePaymentPreventionAndNegativeWalletGuard_Work()
        {
            var host = new GameObject("EditWageHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var wm = host.AddComponent<WorkerManager>();
                wm.ConfigureSaveSlotForTests(TestWorkerSlot, false);

                string wid = wm.AvailablePool[0].workerId;
                // Invalid project contract without plot assignment rejected cleanly
                Assert.IsTrue(wm.TryHireWorker(wid, "PLOT-RES-01", WorkerContractType.Daily, 1, out _));
                var contract = wm.GetActiveContract(wid);
                Assert.IsNotNull(contract);
                Assert.IsFalse(wm.TryCreateContract(wid, WorkerContractType.ProjectBased, 14, string.Empty, out _, out _));

                // Renew contract extends days
                int oldEnd = contract.endDayIndex;
                Assert.IsTrue(wm.TryRenewContract(contract.contractId, 5, out _));
                Assert.AreEqual(oldEnd + 5, contract.endDayIndex);

                // Pay wage once -> succeeds and deducts exact daily wage
                double due = wm.CalculateWageDueForPeriod(contract);
                double cashBefore = eco.CashBalance;
                Assert.IsTrue(wm.TryPayWorkerPeriod(wid, "DAY-1", out _));
                Assert.AreEqual(cashBefore - due, eco.CashBalance, 0.01);
                Assert.AreEqual(1, wm.WageHistory.Count);

                // Duplicate payment for same period MUST be blocked
                Assert.IsFalse(wm.TryPayWorkerPeriod(wid, "DAY-1", out string dupMsg));
                StringAssert.Contains("duplicate", dupMsg.ToLowerInvariant());
                Assert.AreEqual(cashBefore - due, eco.CashBalance, 0.01);

                // Insufficient funds cannot cause negative wallet balance
                eco.TryDebit(eco.CashBalance - 10.0, "Drain test cash");
                Assert.IsFalse(wm.TryPayWorkerPeriod(wid, "DAY-2", out _));
                Assert.GreaterOrEqual(eco.CashBalance, 0.0);

                // Terminate contract clears assignment & ends contract
                Assert.IsTrue(wm.TryTerminateContract(contract.contractId, out _));
                Assert.AreEqual(WorkerContractStatus.Terminated, contract.status);
                Assert.IsFalse(wm.TryRenewContract(contract.contractId, 3, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SkillXpProgressionAndSaveReload_RestoreFullState()
        {
            var host = new GameObject("EditSaveHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var wm = host.AddComponent<WorkerManager>();
                wm.ConfigureSaveSlotForTests(TestWorkerSlot, false);

                string wid = wm.AvailablePool[0].workerId;
                Assert.IsTrue(wm.TryHireWorker(wid, "PLOT-COM-01", WorkerContractType.Weekly, 7, out _));
                var hired = wm.GetWorkerById(wid);
                int initialLv = hired.level;
                float initialSkill = hired.skillRating01;

                wm.AwardSiteWorkersXp("PLOT-COM-01", 450, "Brickwork");
                Assert.Greater(hired.level, initialLv);
                Assert.Greater(hired.skillRating01, initialSkill);
                Assert.IsTrue(wm.TryPayWorkerPeriod(wid, "DAY-1", out _));
                Assert.IsTrue(wm.UnlockExtraSlotFromRewardedAd());
                Assert.IsTrue(wm.SaveWorkerState(TestWorkerSlot));

                // Reload into fresh WorkerManager instance
                var host2 = new GameObject("EditSaveHost2");
                try
                {
                    host2.AddComponent<PlayerEconomyManager>().ResetForMode(GameModeType.Career);
                    var wm2 = host2.AddComponent<WorkerManager>();
                    Assert.IsTrue(wm2.LoadWorkerState(TestWorkerSlot));

                    Assert.AreEqual(5, wm2.UnlockedSlots);
                    Assert.AreEqual(1, wm2.HiredWorkers.Count);
                    var restored = wm2.GetWorkerById(wid);
                    Assert.AreEqual("PLOT-COM-01", restored.assignedPlotId);
                    Assert.AreEqual(hired.xp, restored.xp);
                    Assert.AreEqual(hired.level, restored.level);
                    Assert.AreEqual(1, wm2.Contracts.Count);
                    Assert.AreEqual(1, wm2.WageHistory.Count);
                    Assert.IsTrue(wm2.HasSettledPeriod(wm2.Contracts[0].contractId, "DAY-1"));
                    Assert.GreaterOrEqual(wm2.AttendanceHistory.Count, 2);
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
