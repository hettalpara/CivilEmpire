using System;
using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11ANetworkingPlayTests
    {
        private const string TestAuthSlot = "test_phase11a_play_auth";
        private const string TestLandSlot = "test_phase11a_play_land";

        [UnityTest]
        public IEnumerator Phase11A_AuthProvidersSessionBrowserDisconnectReconnectAndOfflineRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = UnityEngine.Object.FindAnyObjectByType<MultiplayerManager>();
            var auth = UnityEngine.Object.FindAnyObjectByType<OnlineAuthService>();
            var econ = UnityEngine.Object.FindAnyObjectByType<PlayerEconomyManager>();
            var land = UnityEngine.Object.FindAnyObjectByType<LandManager>();
            var hud = UnityEngine.Object.FindAnyObjectByType<CivilEmpireHUD>();

            NUnit.Framework.Assert.IsNotNull(mp);
            NUnit.Framework.Assert.IsNotNull(auth);
            NUnit.Framework.Assert.IsNotNull(econ);
            NUnit.Framework.Assert.IsNotNull(land);
            NUnit.Framework.Assert.IsNotNull(hud);

            auth.ConfigureForTests(TestAuthSlot);
            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            econ.ResetForMode(GameModeType.Career);

            // 1. Photon Fusion without SDK reports unconfigured honestly
            NUnit.Framework.Assert.IsFalse(mp.SelectProvider(MultiplayerProviderKind.PhotonFusion, out string phMsg));
            NUnit.Framework.Assert.IsTrue(phMsg.Contains("not installed") || phMsg.Contains("FUSION_WEAVER"));

            // 2. Switch to LocalSimulation provider cleanly & authenticate
            NUnit.Framework.Assert.IsTrue(mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _));
            bool authDone = false;
            mp.ConnectOnlineSession(null, (ok, _) => authDone = ok);
            NUnit.Framework.Assert.IsTrue(authDone);
            NUnit.Framework.Assert.IsTrue(mp.IsSimulatedSession, "Simulated playtest must explicitly flag IsSimulatedSession=true");
            NUnit.Framework.Assert.IsTrue(auth.IsAuthenticated);

            // 3. Profile edit persists cleanly
            NUnit.Framework.Assert.IsTrue(auth.UpdateLocalProfileAndSync("Alex Phase11A", "CivilTech", WorkerProfession.Mason, "Online foundation check", true));

            // 4. Create & join private room, sync snapshot, disconnect, reconnect
            MultiplayerSessionRoom createdRoom = null;
            mp.CreateSessionRoom("Phase11A Test Site", true, "SAFE99", 6, "global", (_, r, __) => createdRoom = r);
            NUnit.Framework.Assert.IsNotNull(createdRoom);
            NUnit.Framework.Assert.IsTrue(mp.IsInMultiplayerSession);
            NUnit.Framework.Assert.AreEqual(NetworkConnectionPhase.JoinedRoom, mp.ConnectionPhase);

            mp.SyncLocalPlayerSnapshot(new Vector3(4f, 0f, 12f), 45f, "PLOT-RES-01");
            NUnit.Framework.Assert.IsNotNull(mp.ActiveProvider.LatestSnapshot);

            mp.SimulateDisconnect("Test drop");
            NUnit.Framework.Assert.AreEqual(NetworkConnectionPhase.Reconnecting, mp.ConnectionPhase);
            mp.TryReconnectSession();
            NUnit.Framework.Assert.AreEqual(NetworkConnectionPhase.JoinedRoom, mp.ConnectionPhase);

            // 5. Cycle all 4 Phase 11A Multiplayer HUD subtabs cleanly
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Multiplayer);
            foreach (MultiplayerSessionPanel.MultiSubTab st in Enum.GetValues(typeof(MultiplayerSessionPanel.MultiSubTab)))
            {
                hud.MultiplayerDashboard.OpenSubTab(st);
                yield return null;
            }

            // 6. Leave room & confirm offline single-player mode still operates cleanly
            mp.LeaveSession();
            NUnit.Framework.Assert.IsFalse(mp.IsInMultiplayerSession);
            var plot = land.GetPlotById("PLOT-RES-01");
            NUnit.Framework.Assert.IsTrue(land.TryPurchasePlot(plot), "Single-player land purchase must stay functional alongside Phase 11A");

            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
        }
    }
}
