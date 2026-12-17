using CivilEmpire.Core;
using CivilEmpire.Multiplayer;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11ANetworkingAuthTests
    {
        private const string TestAuthSlot = "test_phase11a_auth";

        [Test]
        public void Providers_DistinguishSimulatedVsUnconfiguredPhoton_AndEnforceRoomPrivacyDisconnectReconnect()
        {
            var photon = new PhotonFusionMultiplayerProvider();
            Assert.IsTrue(photon.RequiresConfiguration, "Photon Fusion must honestly report missing SDK/AppID when FUSION_WEAVER is undefined");
            bool photonOk = true;
            photon.ConnectAndAuthenticate(new PlayerOnlineProfile(), string.Empty, (ok, _) => photonOk = ok);
            Assert.IsFalse(photonOk);

            var sim = new LocalSimulationMultiplayerProvider();
            Assert.IsFalse(sim.IsLiveNetworkProvider, "Local simulation provider must not claim live network transport");
            Assert.IsFalse(sim.RequiresConfiguration);

            var prof = new PlayerOnlineProfile
            {
                playerId = "test_p_01",
                username = "AlexSim",
                displayName = "Alex Mercer",
                primaryProfession = WorkerProfession.CivilEngineer
            };

            bool connected = false;
            sim.ConnectAndAuthenticate(prof, string.Empty, (ok, _) => connected = ok);
            Assert.IsTrue(connected);
            Assert.AreEqual(NetworkConnectionPhase.ConnectedOnline, sim.ConnectionPhase);

            // Create private room requiring passcode
            MultiplayerSessionRoom created = null;
            bool createdOk = false;
            sim.CreateRoom("Alpha Private Yard", true, "CODE77", 4, "global", (ok, room, _) => { createdOk = ok; created = room; });
            Assert.IsTrue(createdOk);
            Assert.IsNotNull(created);
            Assert.IsTrue(created.isPrivate);
            Assert.AreEqual(NetworkConnectionPhase.JoinedRoom, sim.ConnectionPhase);

            // Wrong passcode rejected cleanly
            bool badJoin = true;
            sim.JoinRoom(created.roomId, "BAD", (ok, _, __) => badJoin = ok);
            Assert.IsFalse(badJoin);

            // Session browser filters public vs private
            int pubCount = 0, allCount = 0;
            sim.RefreshSessionBrowser(string.Empty, false, string.Empty, (_, list) => pubCount = list.Count);
            sim.RefreshSessionBrowser(string.Empty, true, string.Empty, (_, list) => allCount = list.Count);
            Assert.Greater(allCount, pubCount);

            // Disconnect & reconnect recovery + presence restoration
            sim.SimulateOrHandleDisconnect("Cell drop");
            Assert.AreEqual(NetworkConnectionPhase.Reconnecting, sim.ConnectionPhase);

            bool reconOk = false;
            sim.TryReconnect((ok, _) => reconOk = ok);
            Assert.IsTrue(reconOk);
            Assert.AreEqual(NetworkConnectionPhase.JoinedRoom, sim.ConnectionPhase);
            Assert.AreEqual(1, sim.Telemetry.reconnectAttempts);

            // Sync state snapshot & telemetry
            var snap = new NetworkStateSnapshot { roomId = created.roomId, senderPlayerId = prof.playerId, tick = 1, posX = 12f, posZ = -4f };
            bool ack = false;
            sim.SendHeartbeatAndSyncState(snap, ok => ack = ok);
            Assert.IsTrue(ack);
            Assert.GreaterOrEqual(sim.Telemetry.packetsSent, 2);

            sim.LeaveRoom((_, __) => { });
            Assert.AreEqual(NetworkConnectionPhase.ConnectedOnline, sim.ConnectionPhase);
        }

        [Test]
        public void OnlineAuthSaveService_RoundTripsProfileWithoutPasswords_AndValidatesChecksum()
        {
            var svc = new OnlineAuthSaveService();
            svc.Delete(TestAuthSlot);

            var data = new OnlineAuthSaveData
            {
                preferredProvider = MultiplayerProviderKind.LocalSimulation.ToString(),
                serverBaseUrl = "http://127.0.0.1:4000/api/v1",
                lastAccountEmail = "builder@civilempire.test",
                authProvider = "registered",
                cachedProfile = new PlayerOnlineProfile
                {
                    playerId = "reg_abc123",
                    username = "ElenaR",
                    displayName = "Elena Rostova",
                    companyName = "Apex Steel Builders",
                    primaryProfession = WorkerProfession.SteelFixer,
                    level = 4,
                    xp = 320,
                    isPublicProfile = true
                }
            };

            Assert.IsTrue(svc.Save(data, TestAuthSlot));
            Assert.IsTrue(svc.TryLoad(out var loaded, TestAuthSlot));
            Assert.AreEqual("reg_abc123", loaded.cachedProfile.playerId);
            Assert.AreEqual("Elena Rostova", loaded.cachedProfile.displayName);
            Assert.AreEqual(WorkerProfession.SteelFixer, loaded.cachedProfile.primaryProfession);
            Assert.AreEqual(MultiplayerProviderKind.LocalSimulation.ToString(), loaded.preferredProvider);

            svc.Delete(TestAuthSlot);
        }
    }
}
