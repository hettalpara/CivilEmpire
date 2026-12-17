using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase10GovernmentPermitsTests
    {
        private const string TestGovtSlot = "test_phase10_govt_edit";

        [TearDown]
        public void Cleanup()
        {
            new GovernmentSaveService().Delete(TestGovtSlot);
        }

        private static LandPlot MakeOwnedPlot(GameObject host, string id, ZoneType zone, string district, int maxFloors)
        {
            var plot = host.AddComponent<LandPlot>();
            plot.ConfigureDetailed(id, $"{id} Lot", district, zone, new Vector2(24, 24), maxFloors, 45000, 45000,
                PlotOwnershipStatus.Owned, "local-player", "Alex Mercer", "2-Lane Avenue", "District rules", null);
            return plot;
        }

        [Test]
        public void DepartmentsDistrictZoningValidationPermitApprovalRejectionAndDuplicateFeeGuard_Work()
        {
            var host = new GameObject("EditGovtHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var permits = host.AddComponent<PermitInspectionManager>();
                permits.ConfigureSaveSlotForTests(TestGovtSlot, false);

                Assert.AreEqual(7, permits.Departments.Count);

                var plotObj = new GameObject("TestPlot");
                var plot = MakeOwnedPlot(plotObj, "PLOT-IND-99", ZoneType.Industrial, "Ironworks Industrial Park", 3);

                // Validate district & zoning regulations
                var indRegs = ArchZoningRegulations.ForDistrictAndZone(plot.DistrictName, ZoneType.Industrial, 3);
                Assert.AreEqual(2.0f, indRegs.setbackMeters);
                Assert.IsTrue(indRegs.requireEnvironmentalClearance);
                Assert.AreEqual(12.0f, indRegs.minRoadWidthMeters);

                // Valid Industrial design missing Environmental Dept sign-off -> RevisionRequired
                var design = new ArchitecturalDesignDocument();
                design.GenerateTemplate(plot.PlotId, ZoneType.Industrial, plot.WidthMeters, plot.LengthMeters, 2);

                Assert.IsFalse(permits.TrySubmitAndReviewPermitApplication(
                    plot, design, new[] { "dept_urban_planning", "dept_building_permission" },
                    "PRM-ENV-MISS-1", true, out var revApp, out string revMsg));
                Assert.AreEqual(PermitApplicationStatus.RevisionRequired, revApp.status);
                StringAssert.Contains("environmental", revMsg.ToLowerInvariant());

                // Unowned plot rejection
                var unownedGo = new GameObject("UnownedPlot");
                var unowned = unownedGo.AddComponent<LandPlot>();
                unowned.ConfigureDetailed("PLOT-UN-1", "Rival", "Oakwood", ZoneType.Residential, new Vector2(22, 22), 3, 40000, 40000,
                    PlotOwnershipStatus.Available, string.Empty, string.Empty, "Road", "Std", null);
                Assert.IsFalse(permits.TrySubmitAndReviewPermitApplication(
                    unowned, design, new[] { "dept_urban_planning" }, "PRM-UNOWNED-1", true, out _, out _));

                // Complete valid submission with Environmental dept -> Approved + Permit issued once
                double cashBefore = eco.CashBalance;
                var fullDepts = new List<string> { "dept_urban_planning", "dept_building_permission", "dept_environmental" };
                Assert.IsTrue(permits.TrySubmitAndReviewPermitApplication(
                    plot, design, fullDepts, "PRM-OK-1", true, out var okApp, out string okMsg), okMsg);
                Assert.AreEqual(PermitApplicationStatus.Approved, okApp.status);
                Assert.IsFalse(string.IsNullOrEmpty(okApp.permitNumber));
                Assert.AreEqual(cashBefore - okApp.applicationFee, eco.CashBalance, 0.01);

                // Duplicate idempotency fee key blocked cleanly
                Assert.IsFalse(permits.TrySubmitAndReviewPermitApplication(
                    plot, design, fullDepts, "PRM-OK-1", true, out _, out string dupErr));
                StringAssert.Contains("duplicate", dupErr.ToLowerInvariant());
                Assert.AreEqual(cashBefore - okApp.applicationFee, eco.CashBalance, 0.01);

                UnityEngine.Object.DestroyImmediate(unownedGo);
                UnityEngine.Object.DestroyImmediate(plotObj);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ViolationsPenaltiesDuplicatePaymentGuardOccupancyCertAndPersistence_Work()
        {
            var host = new GameObject("EditPenaltyHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var permits = host.AddComponent<PermitInspectionManager>();
                permits.ConfigureSaveSlotForTests(TestGovtSlot, false);

                var plotObj = new GameObject("PermPlot");
                var plot = MakeOwnedPlot(plotObj, "PLOT-RES-88", ZoneType.Residential, "Oakwood Residential District", 3);
                var site = plotObj.AddComponent<ConstructionSite>();

                // Inspecting without an approved permit triggers a NoPermit Violation Notice
                Assert.IsFalse(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.SitePreparationInspection, false, out _, out _));
                Assert.AreEqual(1, permits.Violations.Count);
                Assert.AreEqual(GovernmentViolationCategory.NoPermit, permits.Violations[0].category);
                var vNotice = permits.Violations[0];

                // Cannot resolve without paying penalty
                Assert.IsFalse(permits.TryRequestReinspectionAndResolve(vNotice.noticeId, plot, out _));

                // Pay penalty once -> second tap blocked cleanly
                double cashBefore = eco.CashBalance;
                Assert.IsTrue(permits.TryPayViolationPenalty(vNotice.noticeId, out _));
                Assert.AreEqual(cashBefore - vNotice.penaltyAmount, eco.CashBalance, 0.01);
                Assert.IsFalse(permits.TryPayViolationPenalty(vNotice.noticeId, out _));
                Assert.AreEqual(cashBefore - vNotice.penaltyAmount, eco.CashBalance, 0.01);

                // Approve permit now, pass reinspection + final checkpoint -> single Occupancy Certificate issued
                var design = new ArchitecturalDesignDocument();
                design.GenerateTemplate(plot.PlotId, ZoneType.Residential, 24, 24, 2);
                Assert.IsTrue(permits.TrySubmitAndReviewPermitApplication(
                    plot, design, new[] { "dept_urban_planning", "dept_building_permission" },
                    "PRM-RES88", true, out _, out _));
                Assert.IsTrue(permits.TryRequestReinspectionAndResolve(vNotice.noticeId, plot, out _));
                Assert.IsTrue(vNotice.isResolved);

                Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.FinalCompletionInspection, false, out var finalRep, out _));
                Assert.AreEqual(CheckpointOutcome.Passed, finalRep.outcome);
                var occ = permits.GetOccupancyCertificate(plot.PlotId);
                Assert.IsNotNull(occ);
                Assert.IsFalse(string.IsNullOrEmpty(occ.verificationCode));

                // Duplicate certificate issuance returns same certificate without duplicating list entry
                var rec = permits.GetRecord(plot.PlotId);
                Assert.IsTrue(permits.IssueOccupancyCertificate(plot, site, rec, out var occ2));
                Assert.AreEqual(occ.certificateId, occ2.certificateId);
                Assert.AreEqual(1, permits.OccupancyCertificates.Count);

                Assert.IsTrue(permits.SaveGovernmentState(TestGovtSlot));

                // Reload into fresh manager & verify round-trip
                var host2 = new GameObject("EditPenaltyHost2");
                try
                {
                    host2.AddComponent<PlayerEconomyManager>().ResetForMode(GameModeType.Career);
                    var permits2 = host2.AddComponent<PermitInspectionManager>();
                    Assert.IsTrue(permits2.LoadGovernmentState(TestGovtSlot));
                    Assert.AreEqual(1, permits2.Applications.Count);
                    Assert.AreEqual(1, permits2.Violations.Count);
                    Assert.AreEqual(1, permits2.OccupancyCertificates.Count);
                    Assert.IsNotNull(permits2.GetOccupancyCertificate("PLOT-RES-88"));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host2);
                }

                UnityEngine.Object.DestroyImmediate(plotObj);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
