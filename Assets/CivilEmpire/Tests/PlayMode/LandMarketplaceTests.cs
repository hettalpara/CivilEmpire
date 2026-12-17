using System.Collections;
using System.IO;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Player;
using CivilEmpire.UI;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class LandMarketplaceTests
    {
        private const string TestLandSlot = "test_phase4_land_registry";

        [UnityTest]
        public IEnumerator CivilCity_FullLandExplorationPurchaseCertificatePersistenceAndGuards_Pass()
        {
            var cleaner = new LandRegistrySaveService();
            cleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            cleaner.Delete(TestLandSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var land = Object.FindAnyObjectByType<LandManager>();
            var economy = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();
            var permits = Object.FindAnyObjectByType<PermitInspectionManager>();

            Assert.IsNotNull(land);
            Assert.IsNotNull(economy);
            Assert.IsNotNull(player);
            Assert.IsNotNull(hud);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            economy.ResetForMode(GameModeType.Career); // $150,000 initial wallet

            // Verify all 5 plot categories & 4 visual states exist in city
            Assert.GreaterOrEqual(land.Plots.Count, 13, "Expected 13 categorized plots in CivilCity");
            var resPlot = land.GetPlotById("PLOT-RES-01"); // $42,000 Available (Green)
            var agrPlot = land.GetPlotById("PLOT-AGR-01"); // $32,000 Available (Green)
            var comPlot = land.GetPlotById("PLOT-COM-02"); // $115,000 Available (Green)
            var reservedPlot = land.GetPlotById("PLOT-IND-03"); // Reserved (Yellow)
            var rivalOwnedPlot = land.GetPlotById("PLOT-AGR-02"); // Owned by rival (Red)
            var unavailPlot = land.GetPlotById("PLOT-MIX-02"); // Unavailable (Grey)

            Assert.IsNotNull(resPlot);
            Assert.IsNotNull(agrPlot);
            Assert.IsNotNull(comPlot);
            Assert.AreEqual(PlotOwnershipStatus.Available, resPlot.OwnershipStatus);
            Assert.AreEqual(PlotOwnershipStatus.Reserved, reservedPlot.OwnershipStatus);
            Assert.AreEqual(PlotOwnershipStatus.Owned, rivalOwnedPlot.OwnershipStatus);
            Assert.AreEqual(PlotOwnershipStatus.Unavailable, unavailPlot.OwnershipStatus);

            // 1 & 2. Inspect available plot & open plot details via interaction
            resPlot.Interact(player.gameObject);
            yield return null;
            Assert.IsTrue(resPlot.IsHighlighted, "Interacting with plot should highlight boundary");
            Assert.AreEqual(resPlot, land.SelectedPlot);

            // 3, 4, 5, 6. Purchase plot with sufficient funds ($150k -> $108k), verify wallet deduction, ownership & certificate
            double startCash = economy.CashBalance;
            var buyRes = land.TryPurchasePlot(resPlot, land.LocalPlayerId, "Alex Mercer", "idem-buy-res-01");
            Assert.IsTrue(buyRes.Success, buyRes.Message);
            Assert.AreEqual(startCash - resPlot.MarketPrice, economy.CashBalance, 0.01);
            Assert.AreEqual(PlotOwnershipStatus.Owned, resPlot.OwnershipStatus);
            Assert.IsTrue(resPlot.IsOwnedBy(land.LocalPlayerId));
            Assert.IsNotNull(buyRes.Certificate);
            Assert.IsTrue(buyRes.Certificate.certificateNumber.StartsWith("CERT-CE-"));
            Assert.AreEqual("VERIFIED (IN-GAME)", buyRes.Certificate.verificationStatus);
            Assert.GreaterOrEqual(economy.TransactionHistory.Count, 1);

            // 6b. Export Ownership Certificate to real PDF file
            string pdfDir = Path.Combine(Application.temporaryCachePath, "PlayModeCertTests");
            Assert.IsTrue(CertificatePdfExporter.ExportCertificatePdf(buyRes.Certificate, out string pdfPath, pdfDir));
            Assert.IsTrue(File.Exists(pdfPath));
            if (Directory.Exists(pdfDir)) Directory.Delete(pdfDir, true);

            // 9. Attempt to purchase an already owned plot (both player-owned and rival-owned)
            double cashBeforeDuplicate = economy.CashBalance;
            var dupOwned = land.TryPurchasePlot(resPlot, land.LocalPlayerId, "Alex Mercer", "idem-dup-1");
            Assert.IsFalse(dupOwned.Success, "Buying an already owned plot must fail");
            var rivalBuy = land.TryPurchasePlot(rivalOwnedPlot, land.LocalPlayerId, "Alex Mercer", "idem-rival-1");
            Assert.IsFalse(rivalBuy.Success, "Buying a rival-owned plot must fail");
            Assert.IsFalse(land.CanPlayerBuildOnPlot(rivalOwnedPlot), "Must not allow building on rival's plot");
            var reservedBuy = land.TryPurchasePlot(reservedPlot, land.LocalPlayerId, "Alex Mercer", "idem-res-1");
            Assert.IsFalse(reservedBuy.Success, "Buying a Reserved plot must fail");
            var unavailBuy = land.TryPurchasePlot(unavailPlot, land.LocalPlayerId, "Alex Mercer", "idem-unavail-1");
            Assert.IsFalse(unavailBuy.Success, "Buying an Unavailable plot must fail");
            Assert.AreEqual(cashBeforeDuplicate, economy.CashBalance, 0.01);

            // 11. Rapid repeated purchase taps with same idempotency key blocked on available plot
            var tap1 = land.TryPurchasePlot(agrPlot, land.LocalPlayerId, "Alex Mercer", "idem-rapid-tap-1");
            Assert.IsTrue(tap1.Success, "First tap should buy PLOT-AGR-01");
            double cashAfterAgr = economy.CashBalance; // $108k - $32k = $76k
            var tap2 = land.TryPurchasePlot(comPlot, land.LocalPlayerId, "Alex Mercer", "idem-rapid-tap-1");
            Assert.IsFalse(tap2.Success, "Replayed idempotency key must be rejected");
            Assert.AreEqual(cashAfterAgr, economy.CashBalance, 0.01);

            // 10. Attempt purchase with insufficient money ($76k < $115k for PLOT-COM-02)
            var poorAttempt = land.TryPurchasePlot(comPlot, land.LocalPlayerId, "Alex Mercer", "idem-poor-1");
            Assert.IsFalse(poorAttempt.Success, "Insufficient money purchase must fail");
            Assert.IsTrue(poorAttempt.Message.ToLowerInvariant().Contains("insufficient"));
            Assert.AreEqual(cashAfterAgr, economy.CashBalance, 0.01);

            // 12. Multiple plot selections, query filtering, sorting & owned portfolio metrics
            var sortedByPriceDesc = land.QueryPlots(LandFilterBucket.Available, "", "All Districts", null, LandSortOption.PriceDesc);
            Assert.GreaterOrEqual(sortedByPriceDesc.Count, 2);
            Assert.GreaterOrEqual(sortedByPriceDesc[0].MarketPrice, sortedByPriceDesc[1].MarketPrice);

            var agrSearch = land.QueryPlots(LandFilterBucket.All, "PLOT-AGR-01", "All Districts", ZoneType.Agricultural, LandSortOption.PlotIdAsc);
            Assert.AreEqual(1, agrSearch.Count);
            Assert.AreEqual("PLOT-AGR-01", agrSearch[0].PlotId);

            land.SelectPlot(agrPlot);
            Assert.IsFalse(resPlot.IsHighlighted);
            Assert.IsTrue(agrPlot.IsHighlighted);

            land.GetOwnedPortfolioMetrics(land.LocalPlayerId, out int ownedCount, out double totalSqm, out double totalValue);
            Assert.AreEqual(2, ownedCount);
            Assert.AreEqual(resPlot.AreaSqm + agrPlot.AreaSqm, totalSqm, 0.5);
            Assert.AreEqual(resPlot.MarketPrice + agrPlot.MarketPrice, totalValue, 0.01);

            // 7 & 8. Save, reset runtime state (simulating restart), reload registry and verify persistence
            Assert.IsTrue(land.SaveRegistry(TestLandSlot));
            resPlot.SetStatus(PlotOwnershipStatus.Available);
            agrPlot.SetStatus(PlotOwnershipStatus.Available);
            economy.ResetForMode(GameModeType.Career);
            Assert.AreEqual(150000.0, economy.CashBalance, 0.01);

            Assert.IsTrue(land.LoadRegistry(TestLandSlot));
            Assert.AreEqual(cashAfterAgr, economy.CashBalance, 0.01);
            Assert.IsTrue(resPlot.IsOwnedBy(land.LocalPlayerId), "Persisted ownership for PLOT-RES-01 must restore");
            Assert.IsTrue(agrPlot.IsOwnedBy(land.LocalPlayerId), "Persisted ownership for PLOT-AGR-01 must restore");
            Assert.IsNotNull(resPlot.Certificate);
            Assert.IsNotNull(land.GetCertificateForPlot("PLOT-RES-01"));

            // Also verify Construction blocked on rival plot via PermitInspectionManager & ConstructionSite
            var bp = new FloorPlanBlueprint();
            bp.GenerateStarterLayout(ZoneType.Agricultural, 1);
            Assert.IsFalse(permits.TryApprovePermit(rivalOwnedPlot, bp, out string rivalPermitMsg));
            Assert.IsTrue(rivalPermitMsg.ToLowerInvariant().Contains("owned") || rivalPermitMsg.ToLowerInvariant().Contains("blocked"));

            // 13. Mobile UI Responsiveness & Marketplace/Modal/Owned Dashboard navigation checks
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.LandMarket);
            yield return null;
            var modals = Object.FindAnyObjectByType<LandSystemModals>();
            Assert.IsNotNull(modals);
            modals.OpenPurchaseConfirm(comPlot, land.LocalPlayerId, "Alex Mercer");
            yield return null;
            Assert.IsTrue(modals.IsConfirmOpen);
            modals.OpenCertificate(resPlot.Certificate);
            yield return null;
            Assert.IsTrue(modals.IsCertificateOpen);
            modals.CloseAll();

            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.OwnedLand);
            yield return null;
            var kpiStrip = GameObject.Find("OwnedKpiStrip");
            Assert.IsNotNull(kpiStrip, "Owned Land Dashboard KPI strip should render");

            cleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            cleaner.Delete(TestLandSlot);
        }
    }
}
