using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.World
{
    /// <summary>
    /// World-space IInteractable portal allowing the player to travel between CivilCity and Phase1_ConstructionSite.
    /// </summary>
    public sealed class ScenePortalSign : MonoBehaviour, IInteractable
    {
        [SerializeField] private string targetSceneName = CitySceneLoader.Phase1SceneName;
        [SerializeField] private string promptText = "Press F / Interact: Travel to Construction Site (Phase 1)";

        public string InteractionPrompt => promptText;

        public void Configure(string targetScene, string prompt)
        {
            targetSceneName = targetScene;
            promptText = prompt;
        }

        public void Interact(GameObject interactor)
        {
            CitySceneLoader.LoadScene(targetSceneName);
        }
    }
}
