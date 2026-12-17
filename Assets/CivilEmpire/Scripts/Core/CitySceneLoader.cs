using UnityEngine;
using UnityEngine.SceneManagement;

namespace CivilEmpire.Core
{
    public readonly struct SceneTransitionRequestedEvent : IGameEvent
    {
        public readonly string TargetScene;
        public SceneTransitionRequestedEvent(string targetScene) => TargetScene = targetScene;
    }

    /// <summary>
    /// Shared scene navigation service across Phase 1 Construction Site and CivilCity open-world scenes.
    /// </summary>
    public static class CitySceneLoader
    {
        public const string Phase1SceneName = "Phase1_ConstructionSite";
        public const string CivilCitySceneName = "CivilCity";

        public static string ActiveSceneName => SceneManager.GetActiveScene().name;

        public static bool CanLoad(string sceneName)
        {
            return !string.IsNullOrEmpty(sceneName) && Application.CanStreamedLevelBeLoaded(sceneName);
        }

        public static bool LoadScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogWarning($"[CitySceneLoader] Scene '{sceneName}' is not in Build Settings.");
                return false;
            }

            EventBus.Publish(new SceneTransitionRequestedEvent(sceneName));
            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            return true;
        }

        public static bool LoadCivilCity() => LoadScene(CivilCitySceneName);
        public static bool LoadPhase1Site() => LoadScene(Phase1SceneName);
    }
}
