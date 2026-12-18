using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.UI;
using CivilEmpire.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11EPlayerTradingPlayTests
    {
        [UnityTest]
        public IEnumerator Phase11E_PlayerTrading8TabUIFlowsInventorySyncAndOfflineRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new MarketSaveService().Delete(MarketSaveService.DefaultSlotName);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var trading = Object.FindAnyObjectByType<PlayerTradingService>();
            var market = Object.FindAnyObjectByType<MaterialsMarketManager>();
            var fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(trading);
            Assert.IsNotNull(market);
            Assert.IsNotNull(fleet);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);

            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            Assert.IsTrue(trading.IsSimulatedSandbox);
            trading.RefreshMarketplace();

            // 1. Purchase simulated listing -> confirm delivery -> confirm warehouse inventory increases
            Assert.Greater(trading.MaterialListings.Count, 0);
            var targetListing = trading.MaterialListings[0];
            int cementBefore = market.GetWarehouseQuantity(MaterialType.Cement);

            PlayerTradeTransactionDto tx = null;
            trading.PurchaseListing(targetListing.listingId, 5, "WAREHOUSE", "play-buy-1", (ok, msg, dto) =>
            {
                Assert.IsTrue(ok, msg);
                tx = dto;
            });
            Assert.IsNotNull(tx);
            trading.ConfirmTradeDelivery(tx.transactionId, (ok, msg) => Assert.IsTrue(ok, msg));
            Assert.AreEqual(cementBefore + 5, market.GetWarehouseQuantity(MaterialType.Cement));

            // 2. Open HUD -> Multi -> Trading & Rentals -> verify ALL 8 inner tabs render cleanly!
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Multiplayer);
            hud.MultiplayerDashboard.OpenSubTab(MultiplayerSessionPanel.MultiSubTab.PlayerTrading);
            yield return null;

            foreach (PlayerTradingDashboardView.TradingInnerTab tab in System.Enum.GetValues(typeof(PlayerTradingDashboardView.TradingInnerTab)))
            {
                hud.MultiplayerDashboard.TradingView.OpenInnerTab(tab);
                yield return null;
                var modeTxt = GameObject.Find("TradeModeTxt")?.GetComponent<Text>();
                Assert.IsNotNull(modeTxt, $"TradeModeTxt missing on TradingInnerTab.{tab}");
                StringAssert.Contains("SIMULATED SANDBOX", modeTxt.text);
            }

            // 3. Offline single-player MaterialsMarketManager & VehicleFleetManager regression
            Assert.Greater(fleet.Fleet.Count, 0);
            ConstructionVehicle unownedVeh = null;
            for (int i = 0; i < fleet.Fleet.Count; i++)
            {
                if (fleet.Fleet[i] != null && !fleet.Fleet[i].IsOwned)
                {
                    unownedVeh = fleet.Fleet[i];
                    break;
                }
            }
            Assert.IsNotNull(unownedVeh, "Expected at least one unowned vehicle in VehicleFleetManager.Fleet");
            double balBeforeOffline = econ.CashBalance;
            Assert.IsTrue(fleet.TryRentEquipment(unownedVeh, string.Empty, 1, out string rentMsg) || fleet.TryPurchaseVehicle(unownedVeh), rentMsg);
            Assert.Less(econ.CashBalance, balBeforeOffline);
        }
    }
}
