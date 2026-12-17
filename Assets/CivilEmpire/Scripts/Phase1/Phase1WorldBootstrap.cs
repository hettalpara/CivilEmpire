using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Ensures Phase 1 runtime managers (GraphicsQualityService, CameraRig, HUD) are initialized
    /// cleanly in Phase1_ConstructionSite.unity.
    /// </summary>
    public sealed class Phase1WorldBootstrap : MonoBehaviour
    {
        [SerializeField] private Phase1PlayerController player;
        [SerializeField] private Phase1CameraRig cameraRig;

        private void Awake()
        {
            if (FindAnyObjectByType<GraphicsQualityService>() == null)
            {
                var gfxHost = new GameObject("GraphicsQualityService");
                gfxHost.AddComponent<GraphicsQualityService>();
            }

            player ??= FindAnyObjectByType<Phase1PlayerController>();
            cameraRig ??= FindAnyObjectByType<Phase1CameraRig>();

            if (cameraRig == null)
            {
                var rigGo = new GameObject("Phase1CameraRig");
                cameraRig = rigGo.AddComponent<Phase1CameraRig>();
            }
            if (player != null)
            {
                cameraRig.BindTarget(player.transform, Camera.main);
            }

            if (FindAnyObjectByType<Phase1HUD>() == null)
            {
                var uiGo = new GameObject("Phase1HUD");
                uiGo.AddComponent<Phase1HUD>();
            }
        }
    }
}
