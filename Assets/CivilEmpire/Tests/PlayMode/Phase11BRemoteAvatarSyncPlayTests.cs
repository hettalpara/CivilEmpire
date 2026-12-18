using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Player;
using CivilEmpire.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11BRemoteAvatarSyncPlayTests
    {
        private const string TestAuthSlot = "test_phase11b_auth";
        private const string TestLandSlot = "test_phase11b_land";

        [UnityTest]
        public IEnumerator Phase11B_RemoteAvatarSpawnInterpolationAnimSyncNoDuplicatesReconnectAndOfflineRegression_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var sync = Object.FindAnyObjectByType<NetworkPlayerSyncController>();
            var auth = Object.FindAnyObjectByType<OnlineAuthService>();
            var localPlayer = Object.FindAnyObjectByType<PlayerController>();
            var land = Object.FindAnyObjectByType<LandManager>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(sync);
            Assert.IsNotNull(auth);
            Assert.IsNotNull(localPlayer);
            Assert.IsNotNull(land);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);

            auth.ConfigureForTests(TestAuthSlot);
            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            econ.ResetForMode(GameModeType.Career);

            // Use LocalSimulation explicitly (never claims live cloud transport)
            Assert.IsTrue(mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _));
            Assert.IsTrue(mp.IsSimulatedSession);
            var sim = mp.ActiveProvider as LocalSimulationMultiplayerProvider;
            Assert.IsNotNull(sim);

            mp.ConnectOnlineSession();
            mp.JoinSessionRoom("CivilCity-Global-01");
            yield return null;

            // Default simulated hub has 1 host peer -> 1 remote avatar spawned
            Assert.AreEqual(1, sync.ActiveRemoteAvatarCount, "Existing room host peer should spawn on join");

            // Spawn second peer & verify duplicate-spawn prevention
            var peer = new RoomMemberPresence
            {
                playerId = "peer_mason_02",
                username = "tariq_m",
                displayName = "Tariq Mason",
                profession = "Mason",
                level = 4,
                x = 2.0f,
                y = 0.25f,
                z = -2.0f,
                rotY = 0f,
                grounded = true,
                animState = "Idle"
            };
            sim.SimulatePeerJoin(peer);
            sim.SimulatePeerJoin(peer); // Duplicate join event
            yield return null;

            Assert.AreEqual(2, sync.ActiveRemoteAvatarCount, "Duplicate peer joins must not create duplicate avatars");
            var avatar = sync.GetRemoteAvatar("peer_mason_02");
            Assert.IsNotNull(avatar);
            Assert.IsNotNull(avatar.GetComponentInChildren<Animator>(), "Remote avatar should reuse Humanoid Animator prefab");
            Assert.IsNotNull(avatar.transform.Find("Nameplate"), "Remote avatar must display overhead nameplate");

            // Spoofed remote transform carrying local playerId must NOT overwrite local player position!
            Vector3 localStartPos = localPlayer.transform.position;
            sim.SimulatePeerTransform(new RoomAvatarTransformDto
            {
                roomId = mp.ActiveRoom.roomId,
                playerId = auth.CurrentProfile.playerId,
                x = 99f,
                y = 20f,
                z = -88f,
                seqTick = 99
            });
            yield return null;
            Assert.Less(Vector3.Distance(localStartPos, localPlayer.transform.position), 2.5f, "Remote packet must never overwrite local player");

            // Verify smooth position interpolation + Walk -> Jump -> Work animation updates
            Vector3 startAvatarPos = avatar.transform.position;
            sim.SimulatePeerTransform(new RoomAvatarTransformDto
            {
                roomId = mp.ActiveRoom.roomId,
                playerId = "peer_mason_02",
                x = 7.5f,
                y = 0.25f,
                z = 2.5f,
                rotY = 120f,
                vx = 4.5f,
                vz = 2.0f,
                speed = 5.0f,
                grounded = false,
                animState = "Jump",
                seqTick = 2
            });

            // Smooth multi-frame interpolation moves avatar toward target without instant teleport
            for (int f = 0; f < 3; f++) yield return null;
            float distAfterFrames = Vector3.Distance(startAvatarPos, avatar.transform.position);
            Assert.Greater(distAfterFrames, 0.01f, "Interpolation must move avatar smoothly toward snapshot");
            float remaining = Vector3.Distance(avatar.transform.position, new Vector3(7.5f, 0.25f, 2.5f));
            Assert.Less(remaining, 5.8f);
            Assert.Greater(remaining, 1.0f, "Avatar should interpolate progressively rather than teleporting instantaneously");
            Assert.AreEqual("Jump", avatar.CurrentAnimState);

            // Settle onto Work animation over several frames
            sim.SimulatePeerTransform(new RoomAvatarTransformDto
            {
                roomId = mp.ActiveRoom.roomId,
                playerId = "peer_mason_02",
                x = 7.5f,
                y = 0.25f,
                z = 2.5f,
                rotY = 120f,
                speed = 0f,
                grounded = true,
                animState = "Work",
                seqTick = 3
            });
            for (int f = 0; f < 10; f++) yield return null;
            Assert.AreEqual("Work", avatar.CurrentAnimState);
            Assert.Less(Vector3.Distance(avatar.transform.position, new Vector3(7.5f, 0.25f, 2.5f)), 1.5f);

            // Disconnect & reconnect cleans up stale avatars and re-populates cleanly without duplicates
            mp.SimulateDisconnect("Lost signal");
            yield return null;
            Assert.AreEqual(NetworkConnectionPhase.Reconnecting, mp.ConnectionPhase);

            mp.TryReconnectSession();
            yield return null;
            Assert.AreEqual(NetworkConnectionPhase.JoinedRoom, mp.ConnectionPhase);
            Assert.AreEqual(2, sync.ActiveRemoteAvatarCount, "Reconnect must restore room avatars without duplicates");

            // Peer leaves -> avatar despawned cleanly
            sim.SimulatePeerLeave("peer_mason_02");
            yield return null;
            Assert.IsNull(sync.GetRemoteAvatar("peer_mason_02"));
            Assert.AreEqual(1, sync.ActiveRemoteAvatarCount);

            // Open Phase 11B HUD & toggle Sync Rate
            hud.OpenDrawerTab(CivilEmpireHUD.ConsoleTab.Multiplayer);
            hud.MultiplayerDashboard.OpenSubTab(MultiplayerSessionPanel.MultiSubTab.MultiSettings);
            yield return null;
            sync.SyncRateHz = 20;
            Assert.AreEqual(20, sync.SyncRateHz);

            // Leave session -> all remote avatars removed + offline single-player intact
            mp.LeaveSession();
            yield return null;
            Assert.AreEqual(0, sync.ActiveRemoteAvatarCount);
            Assert.IsTrue(land.TryPurchasePlot(land.GetPlotById("PLOT-RES-01")));

            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);
            new LandRegistrySaveService().Delete(TestLandSlot);
            new LandRegistrySaveService().Delete(LandRegistrySaveService.DefaultSlotName);
        }
    }
}
