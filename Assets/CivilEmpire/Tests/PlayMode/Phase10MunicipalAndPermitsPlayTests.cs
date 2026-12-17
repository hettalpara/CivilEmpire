using System;
using System.Collections;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Property;
using CivilEmpire.UI;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase10MunicipalAndPermitsPlayTests
    {
        private const string TestGovtSlot = "test_phase10_govt_play";
        private const string TestLandSlot = "test_phase10_land_play";
        private const string TestConSlot = "test_phase10_con_play";

        [UnityTest]
        public IEnumerator MunicipalOfficeNpcsStrictCheckpointsViolationsOccupancyAnd8TabGovtUI_Work()
        {
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new GovernmentSaveService().Delete(GovernmentSaveService.DefaultSlotName);
            new GovernmentSaveService().Delete(TestGovtSlot);
            new ConstructionSaveService().Delete(ConstructionSaveService.DefaultSlotName);
            new ConstructionSaveService().Delete(TestConSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var economy = UnityEngine.Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = UnityEngine.Object.FindAnyObjectByType<LandManager>();
            var permits = UnityEngine.Object.FindAnyObjectByType<PermitInspectionManager>();
            var props = UnityEngine.Object.FindAnyObjectByType<PropertyPortfolioManager>();
            var market = UnityEngine.Object.FindAnyObjectByType<MaterialsMarketManager>();
            var projectMgr = UnityEngine.Object.FindAnyObjectByType<ConstructionProjectManager>();
            var hud = UnityEngine.Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(economy);
            Assert.IsNotNull(land);
            Assert.IsNotNull(permits);
            Assert.IsNotNull(props);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            permits.ConfigureSaveSlotForTests(TestGovtSlot, false);
            projectMgr.ConfigureSaveSlotForTests(TestConSlot);
            economy.ResetForMode(GameModeType.Career);
            economy.Credit(220_000, "Phase 10 test capital");

            // 1. Verify MunicipalGovernmentOffice & all 6 GovernmentOfficerNpc interactions
            var office = GameObject.Find("MunicipalGovernmentOffice");
            Assert.IsNotNull(office, "MunicipalGovernmentOffice must be present in CivilCity");
            var officers = UnityEngine.Object.FindObjectsByType<GovernmentOfficerNpc>(FindObjectsSortMode.None);
            Assert.AreEqual(6, officers.Length, "Expected all 6 uniformed Government Officer NPCs");

            var planner = Array.Find(officers, o => o.Role == GovernmentOfficerRole.CityPlanningOfficer);
            Assert.IsNotNull(planner);
            planner.Interact(GameObject.Find("PlayerAvatar"));
            yield return null;
            Assert.IsTrue(planner.IsTalking, "Government officer NPC should play talking animation upon interaction");

            // 2. Submit permit with Strict 7-Checkpoint enforcement
            var plot = land.GetPlotById("PLOT-RES-01");
            Assert.IsTrue(land.TryPurchasePlot(plot));
            land.SelectPlot(plot);
            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType))) market.TryBuyMaterial(mat, 110);

            var doc = new ArchitecturalDesignDocument();
            doc.GenerateTemplate(plot.PlotId, plot.Zone, plot.WidthMeters, plot.LengthMeters, 2);
            doc.buildingName = "Oakwood Municipal Showcase";
            Assert.IsTrue(permits.TrySubmitAndReviewPermitApplication(
                plot, doc, new[] { "dept_urban_planning", "dept_building_permission", "dept_land_zoning", "dept_fire_safety" },
                "PLAY-PRM-10", true, out var app, out string appMsg), appMsg);
            Assert.AreEqual(PermitApplicationStatus.Approved, app.status);

            var site = plot.GetComponent<ConstructionSite>();
            Assert.IsTrue(site.TryStartFromApprovedDesign(doc, out _));

            // 3. Test Failed Checkpoint when PPE disabled -> issues Safety Violation Notice & blocks work
            site.SetSafetyPpeEnforced(false);
            Assert.IsFalse(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.SitePreparationInspection, false, out var badRep, out _));
            Assert.AreEqual(CheckpointOutcome.CorrectionsRequested, badRep.outcome);
            Assert.IsTrue(permits.HasUnresolvedViolations(plot.PlotId));
            Assert.IsFalse(site.PerformManualWork(1.0f, out _), "Work must remain blocked while PPE/Violation is unresolved");

            // Fix PPE, pay fine, request reinspection, and pass strict checkpoints sequentially
            site.SetSafetyPpeEnforced(true);
            var openV = permits.Violations[0];
            Assert.IsTrue(permits.TryPayViolationPenalty(openV.noticeId, out _));
            Assert.IsTrue(permits.TryRequestReinspectionAndResolve(openV.noticeId, plot, out _));

            // Advance stages passing all gated checkpoints cleanly
            Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.SitePreparationInspection, false, out _, out _));
            for (int guard = 0; guard < 30 && !site.IsConstructionComplete; guard++)
            {
                if (!site.PerformManualWork(1.0f, out string wmsg))
                {
                    if (wmsg.Contains("Foundation Inspection"))
                        Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.FoundationInspection, false, out _, out _));
                    else if (wmsg.Contains("Reinforcement Inspection"))
                        Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.ReinforcementInspection, false, out _, out _));
                    else if (wmsg.Contains("Structural Inspection"))
                        Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.StructuralInspection, false, out _, out _));
                    else if (wmsg.Contains("Electrical & Plumbing Inspection"))
                        Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.ElectricalAndPlumbingInspection, false, out _, out _));
                    else if (wmsg.Contains("Fire Safety Inspection"))
                        Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.FireSafetyInspection, false, out _, out _));
                }
            }
            Assert.IsTrue(site.IsConstructionComplete);

            // Cannot sell or lease BEFORE FinalCompletionInspection & Occupancy Certificate
            Assert.IsFalse(props.TrySellProperty(site, out _, out _));
            Assert.IsFalse(props.TryLeaseProperty(site, out _, out _));

            Assert.IsTrue(permits.TryRunCheckpointInspection(plot, ConstructionCheckpointType.FinalCompletionInspection, false, out _, out _));
            Assert.IsNotNull(permits.GetOccupancyCertificate(plot.PlotId));

            // Now leasing & selling work!
            Assert.IsTrue(props.TryLeaseProperty(site, out double mRent, out _));
            Assert.Greater(mRent, 0);

            // 4. Cycle all 8 Government Dashboard UI sub-tabs cleanly
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Government);
            foreach (GovernmentServicesPanel.GovtSubTab st in Enum.GetValues(typeof(GovernmentServicesPanel.GovtSubTab)))
            {
                hud.GovernmentDashboard.OpenSubTab(st);
                yield return null;
            }

            Assert.IsTrue(permits.SaveGovernmentState(TestGovtSlot));
            Assert.IsTrue(permits.LoadGovernmentState(TestGovtSlot));

            new LandRegistrySaveService().Delete(TestLandSlot);
            new GovernmentSaveService().Delete(TestGovtSlot);
            new ConstructionSaveService().Delete(TestConSlot);
        }
    }
}
