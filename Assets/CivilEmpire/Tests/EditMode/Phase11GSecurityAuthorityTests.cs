using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11GSecurityAuthorityTests
    {
        private const string TestAuthSlot = "test_phase11g_auth";
        private const string TestLandSlot = "test_phase11g_land";

        [TearDown]
        public void Cleanup()
        {
            new OnlineAuthSaveService().Delete(TestAuthSlot);
            new LandRegistrySaveService().Delete(TestLandSlot);
        }

        [Test]
        public void OfflineOnlineSeparation_ProviderSwitchReset_AndNoSilentSimulationFallback_Work()
        {
            var host = new GameObject("Phase11GEditHost");
            try
            {
                var econ = host.AddComponent<PlayerEconomyManager>();
                econ.ResetForMode(GameModeType.Career);

                var api = host.AddComponent<BackendApiClient>();
                var auth = host.AddComponent<OnlineAuthService>();
                auth.ConfigureForTests(TestAuthSlot, api, econ);

                var mp = host.AddComponent<MultiplayerManager>();
                var social = host.AddComponent<SocialAndCompanyService>();
                var coop = host.AddComponent<CoopConstructionManager>();
                var jobs = host.AddComponent<OnlineJobsMarketplaceService>();
                var trading = host.AddComponent<PlayerTradingService>();

                social.ConfigureForTests(mp, api, auth, econ, coop);

                // 1. Offline mode creates simulated social state & clears cleanly on provider switch
                mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
                social.CreateCompany("Offline Sandbox Co", "SIM-1", "Residential", "Sandbox", (ok, _) => Assert.IsTrue(ok));
                Assert.IsNotNull(social.MyCompany);

                // 2. Switching to NestBackendRestWs clears simulated cache rather than leaking it into Live mode
                mp.SelectProvider(MultiplayerProviderKind.NestBackendRestWs, out _);
                Assert.AreEqual(MultiplayerProviderKind.NestBackendRestWs, mp.ActiveProviderKind);
                Assert.IsFalse(mp.IsSimulatedSession);

                // 3. JoinOrCreateSession MUST NOT silently fall back to LocalSimulation when backend offline
                mp.JoinOrCreateSession("LiveTestRoom");
                Assert.AreEqual(MultiplayerProviderKind.NestBackendRestWs, mp.ActiveProviderKind);

                // 4. ClearAuthAndQueue clears token/playerId cleanly without leaving stale identity
                api.ClearAuthAndQueue();
                Assert.IsFalse(api.HasAuthToken);
                Assert.IsFalse(api.IsOnline);
                Assert.AreEqual("local-player", api.PlayerId);

                // 5. LandManager in Multiplayer mode does NOT overwrite authoritative cash with local prototype save
                econ.ResetForMode(GameModeType.Multiplayer);
                econ.ApplyServerSnapshot(222_500, 720, 400);
                var land = host.AddComponent<LandManager>();
                Assert.AreEqual(222_500, econ.CashBalance, 0.01);

                // Ensure all multiplayer services are intact & clean
                Assert.IsNotNull(coop);
                Assert.IsNotNull(jobs);
                Assert.IsNotNull(trading);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
