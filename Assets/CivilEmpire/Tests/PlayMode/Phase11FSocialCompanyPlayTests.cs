using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Multiplayer;
using CivilEmpire.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11FSocialCompanyPlayTests
    {
        [UnityTest]
        public IEnumerator Phase11F_SocialCompanies8TabUIChatNotificationsAndOfflineRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var social = Object.FindAnyObjectByType<SocialAndCompanyService>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(social);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);

            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            Assert.IsTrue(social.IsSimulatedSandbox);
            social.RefreshAll();

            // 1. Create simulated company, send team chat & check unread alerts
            bool cmpOk = false;
            social.CreateCompany("PlayTest Constructors", "PTC-1", "Infrastructure", "PlayMode Co.", (ok, _) => cmpOk = ok);
            Assert.IsTrue(cmpOk);
            Assert.IsNotNull(social.MyCompany);

            bool chatOk = false;
            social.SendChatMessage("Company", social.MyCompany.companyId, "Foundation crew standing by.", (ok, _) => chatOk = ok);
            Assert.IsTrue(chatOk);
            Assert.GreaterOrEqual(social.ActiveChatMessages.Count, 1);

            bool reqOk = false;
            social.SendFriendRequest("sim-peer-aria", (ok, _) => reqOk = ok);
            Assert.IsTrue(reqOk);
            Assert.Greater(social.UnreadNotificationCount, 0);

            // 2. Open HUD -> Multiplayer -> SocialCompanies and step through ALL 8 inner tabs
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Multiplayer);
            hud.MultiplayerDashboard.OpenSubTab(MultiplayerSessionPanel.MultiSubTab.SocialCompanies);
            yield return null;

            Assert.IsNotNull(hud.MultiplayerDashboard.SocialView);

            foreach (SocialCompanyDashboardView.SocialInnerTab tab in System.Enum.GetValues(typeof(SocialCompanyDashboardView.SocialInnerTab)))
            {
                hud.MultiplayerDashboard.SocialView.OpenInnerTab(tab);
                yield return null;
                var modeTxt = GameObject.Find("SocialModeTxt")?.GetComponent<Text>();
                Assert.IsNotNull(modeTxt, $"SocialModeTxt missing on SocialInnerTab.{tab}");
                StringAssert.Contains("SIMULATED SANDBOX", modeTxt.text);
            }

            // 3. Offline single-player economy regression check
            Assert.Greater(econ.CashBalance, 0);
        }
    }
}
