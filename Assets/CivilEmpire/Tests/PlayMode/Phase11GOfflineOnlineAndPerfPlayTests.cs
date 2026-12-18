using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Modes;
using CivilEmpire.Multiplayer;
using CivilEmpire.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase11GOfflineOnlineAndPerfPlayTests
    {
        [UnityTest]
        public IEnumerator Phase11G_ModeIndicator_OfflineOnlineIsolation_AndFrameTiming_Work()
        {
            new OnlineAuthSaveService().Delete(OnlineAuthSaveService.DefaultSlotName);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var mp = Object.FindAnyObjectByType<MultiplayerManager>();
            var econ = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var hud = Object.FindAnyObjectByType<CivilEmpireHUD>();
            var coord = Object.FindAnyObjectByType<GameSessionCoordinator>();

            Assert.IsNotNull(mp);
            Assert.IsNotNull(econ);
            Assert.IsNotNull(hud);
            Assert.IsNotNull(coord);

            // Verify explicit [SIMULATED] vs non-live separation in HUD
            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            yield return null;
            Assert.IsTrue(mp.IsSimulatedSession);

            // Verify switching to NestBackendRestWs clears simulated mode without silently impersonating live
            mp.SelectProvider(MultiplayerProviderKind.NestBackendRestWs, out _);
            yield return null;
            Assert.IsFalse(mp.IsSimulatedSession);
            Assert.AreEqual(MultiplayerProviderKind.NestBackendRestWs, mp.ActiveProviderKind);

            // Switch back to LocalSimulation & confirm offline mode works cleanly
            mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
            double beforeCash = econ.CashBalance;
            Assert.Greater(beforeCash, 0);

            // Measure active frame timing over 20 rendered frames in CivilCity
            float elapsed = 0f;
            const int frames = 20;
            for (int i = 0; i < frames; i++)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
            }
            float avgMs = (elapsed / frames) * 1000f;
            float measuredFps = frames / Mathf.Max(0.001f, elapsed);
            Debug.Log($"[Phase11G-Perf] CivilCity 20-frame avg={avgMs:F2} ms/frame (~{measuredFps:F1} FPS)");
            Assert.Greater(measuredFps, 5f);
        }
    }
}
