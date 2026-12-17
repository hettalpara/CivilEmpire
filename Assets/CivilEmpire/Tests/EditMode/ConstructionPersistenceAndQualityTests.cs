using System;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using NUnit.Framework;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class ConstructionPersistenceAndQualityTests
    {
        private const string TestSlot = "unit_test_construction_v1";

        [SetUp]
        public void SetUp() => new ConstructionSaveService().Delete(TestSlot);

        [TearDown]
        public void TearDown() => new ConstructionSaveService().Delete(TestSlot);

        [Test]
        public void QualityService_FlagsUnsafePpeWhenStrictAndScoresCrew()
        {
            var doc = ArchCadSession.CreateStarterForPlot(null);
            var completed = new bool[10];
            completed[0] = true;
            completed[1] = true;
            completed[2] = true;

            var unsafeReport = ConstructionQualityService.Evaluate(
                ConstructionLifecycleStage.StructuralFramework, 0.5f, completed, doc, false, false, true);
            Assert.IsFalse(unsafeReport.IsSafeToProceed);
            Assert.IsFalse(unsafeReport.workerSafetyPpeCompliant);

            var safeReport = ConstructionQualityService.Evaluate(
                ConstructionLifecycleStage.StructuralFramework, 0.5f, completed, doc, true, true, true);
            Assert.IsTrue(safeReport.IsSafeToProceed);
            Assert.Greater(safeReport.overallQualityScore01, unsafeReport.overallQualityScore01);
        }

        [Test]
        public void ConstructionSaveService_RoundTripsProjectExpensesInventoryAndWorkers()
        {
            var svc = new ConstructionSaveService();
            var save = new ConstructionWorldSaveData { offlineWalletSnapshot = 98500.0 };
            save.inventory.Add(new ConstructionInventoryEntry { material = MaterialType.Concrete, quantity = 44 });
            save.inventory.Add(new ConstructionInventoryEntry { material = MaterialType.Bricks, quantity = 80 });
            save.workerAssignments.Add(new WorkerAssignmentSaveRecord { workerId = "npc_w_1", plotId = "PLOT-RES-01", xp = 240 });
            save.equipmentStates.Add(new EquipmentStateSaveRecord { vehicleName = "CAT-320 Excavator", isOwned = true, isActiveOnSite = true });

            var led = new ConstructionExpenseLedger();
            led.RecordCost(ConstructionExpenseCategory.Materials, 12000, "mat-1");
            led.RecordCost(ConstructionExpenseCategory.Materials, 12000, "mat-1"); // deduped!
            led.RecordCost(ConstructionExpenseCategory.Wages, 1400, "wage-1");
            Assert.AreEqual(13400.0, led.TotalExpenses, 0.01);

            save.projects.Add(new ConstructionProjectSaveRecord
            {
                metadata = new ConstructionProjectMetadata
                {
                    projectId = "PRJ-TEST",
                    ownerId = "local-player",
                    plotId = "PLOT-RES-01",
                    buildingId = "BLD-TEST",
                    projectName = "Oakwood Manor",
                    floors = 2,
                    status = ConstructionProjectStatus.Active,
                    completionPercentage = 45f
                },
                expenses = led,
                currentLifecycleStage = ConstructionLifecycleStage.Brickwork,
                stageProgress01 = 0.5f,
                designDocument = ArchCadSession.CreateStarterForPlot(null)
            });

            Assert.IsTrue(svc.Save(save, TestSlot));
            Assert.IsTrue(svc.TryLoad(out var loaded, TestSlot));
            Assert.AreEqual(ConstructionWorldSaveData.CurrentSchemaVersion, loaded.saveVersion);
            Assert.AreEqual(1, loaded.projects.Count);
            Assert.AreEqual(ConstructionLifecycleStage.Brickwork, loaded.projects[0].currentLifecycleStage);
            Assert.AreEqual(0.5f, loaded.projects[0].stageProgress01, 0.01f);
            Assert.AreEqual(13400.0, loaded.projects[0].expenses.TotalExpenses, 0.01);
            Assert.AreEqual(44, loaded.inventory[0].quantity);
        }
    }
}
