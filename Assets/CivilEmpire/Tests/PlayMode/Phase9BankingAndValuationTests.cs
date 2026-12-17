using System;
using System.Collections;
using CivilEmpire.Architecture;
using CivilEmpire.Banking;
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
    public sealed class Phase9BankingAndValuationTests
    {
        private const string TestBankSlot = "test_phase9_banking_play";
        private const string TestLandSlot = "test_phase9_land_play";
        private const string TestConSlot = "test_phase9_con_play";

        [UnityTest]
        public IEnumerator BankNpcLobbyCollateralSaleRestrictionValuationRentalAnd9TabUI_Work()
        {
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new BankingFinanceSaveService().Delete(BankingFinanceSaveService.DefaultSlotName);
            new BankingFinanceSaveService().Delete(TestBankSlot);
            new ConstructionSaveService().Delete(ConstructionSaveService.DefaultSlotName);
            new ConstructionSaveService().Delete(TestConSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var economy = UnityEngine.Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = UnityEngine.Object.FindAnyObjectByType<LandManager>();
            var bank = UnityEngine.Object.FindAnyObjectByType<BankingManager>();
            var props = UnityEngine.Object.FindAnyObjectByType<PropertyPortfolioManager>();
            var market = UnityEngine.Object.FindAnyObjectByType<MaterialsMarketManager>();
            var permits = UnityEngine.Object.FindAnyObjectByType<PermitInspectionManager>();
            var projectMgr = UnityEngine.Object.FindAnyObjectByType<ConstructionProjectManager>();
            var hud = UnityEngine.Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(economy);
            Assert.IsNotNull(land);
            Assert.IsNotNull(bank);
            Assert.IsNotNull(props);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            bank.ConfigureSaveSlotForTests(TestBankSlot, false);
            projectMgr.ConfigureSaveSlotForTests(TestConSlot);
            economy.ResetForMode(GameModeType.Career);
            economy.Credit(180_000, "Phase 9 test working capital");

            // 1. Verify BankBranchLobby & all 4 Bank Staff NPCs exist and interact properly
            var lobby = GameObject.Find("BankBranchLobby");
            Assert.IsNotNull(lobby, "BankBranchLobby should exist in CivilCity");
            var npcs = UnityEngine.Object.FindObjectsByType<BankStaffNpc>(FindObjectsSortMode.None);
            Assert.AreEqual(4, npcs.Length, "Expected Receptionist, LoanOfficer, BankManager & Cashier NPCs");

            var loanOfficer = System.Array.Find(npcs, n => n.Role == BankNpcRole.LoanOfficer);
            Assert.IsNotNull(loanOfficer);
            loanOfficer.Interact(GameObject.Find("PlayerAvatar"));
            yield return null;
            Assert.IsTrue(loanOfficer.IsTalking, "Bank NPC should enter talking animation upon interaction");

            // 2. Buy plot & attach collateral loan -> verify sale blocked until collateral loan is closed
            var plot = land.GetPlotById("PLOT-RES-01");
            Assert.IsTrue(land.TryPurchasePlot(plot));
            land.SelectPlot(plot);

            Assert.IsTrue(bank.TrySubmitAndReviewApplication(
                "apex_civic", LoanProductType.ConstructionLoan, 60_000, 24, plot.PlotId, "PLAY-LOAN-1",
                out _, out var loan, out _));
            Assert.IsTrue(bank.HasActiveLoanForPlot(plot.PlotId));

            foreach (MaterialType mat in Enum.GetValues(typeof(MaterialType))) market.TryBuyMaterial(mat, 100);
            var doc = new ArchitecturalDesignDocument();
            doc.GenerateTemplate(plot.PlotId, plot.Zone, plot.WidthMeters, plot.LengthMeters, 2);
            doc.buildingName = "Meridian Phase 9 Villa";
            doc.status = ArchDesignStatus.Approved;
            Assert.IsTrue(permits.TryApprovePermit(plot, doc.ToFloorPlanBlueprint(), out _));

            var site = plot.GetComponent<ConstructionSite>();
            Assert.IsTrue(site.TryStartFromApprovedDesign(doc, out _));

            // Incomplete project cannot be sold
            Assert.IsFalse(props.TrySellProperty(site, out _, out _));

            for (int guard = 0; guard < 25 && !site.IsConstructionComplete; guard++)
            {
                if (!site.PerformManualWork(1.0f, out string wmsg) && wmsg.Contains("Structural Inspection"))
                {
                    Assert.IsTrue(permits.TryPassStructuralInspection(plot, out _));
                    Assert.IsTrue(site.PerformManualWork(1.0f, out _));
                }
            }
            Assert.IsTrue(site.IsConstructionComplete);
            Assert.IsTrue(permits.TryPassFinalOccupancyInspection(plot, out _));

            // Completed building with active collateral loan is STILL restricted from selling
            Assert.IsFalse(props.CanSellProperty(site, out string collMsg));
            StringAssert.Contains("loan", collMsg.ToLowerInvariant());

            // Valuation history & NPC Tenant Rental + duplicate rent cycle prevention
            var valSnap = props.EvaluatePropertyDetails(site);
            Assert.IsNotNull(valSnap);
            Assert.Greater(valSnap.totalEstimatedValue, plot.LandPrice);

            Assert.IsTrue(props.TryLeasePropertyToTenant(site, "Oakwood Tech LLC", "Tech Studio", out double mRent, out _));
            Assert.Greater(mRent, 0);
            double beforeRent = economy.CashBalance;
            Assert.IsTrue(props.CollectRentalYieldsForCycle(99, out double paidRent));
            Assert.AreEqual(mRent, paidRent, 0.01);
            Assert.IsFalse(props.CollectRentalYieldsForCycle(99, out _), "Duplicate rent cycle collection must be blocked");
            Assert.AreEqual(beforeRent + mRent, economy.CashBalance, 0.01);

            // Close collateral loan early -> now property sale succeeds!
            Assert.IsTrue(bank.TryCloseLoanEarly(loan.loanId, "PLAY-CLOSE-1", out _));
            Assert.IsTrue(props.TrySellProperty(site, out double proceeds, out _));
            Assert.Greater(proceeds, plot.LandPrice);

            // 3. Cycle all 9 Financial Dashboard UI sub-tabs cleanly
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Bank);
            foreach (FinancialBankingPanel.FinanceSubTab st in Enum.GetValues(typeof(FinancialBankingPanel.FinanceSubTab)))
            {
                hud.FinancialDashboard.OpenSubTab(st);
                yield return null;
            }

            // 4. Save & reload verification
            Assert.IsTrue(bank.SaveFinanceState(TestBankSlot));
            Assert.IsTrue(bank.LoadFinanceState(TestBankSlot));

            new LandRegistrySaveService().Delete(TestLandSlot);
            new BankingFinanceSaveService().Delete(TestBankSlot);
            new ConstructionSaveService().Delete(TestConSlot);
        }
    }
}
