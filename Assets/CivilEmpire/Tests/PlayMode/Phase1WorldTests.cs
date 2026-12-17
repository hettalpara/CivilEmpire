using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Phase1;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase1WorldTests
    {
        [UnityTest]
        public IEnumerator Phase1Scene_Locomotion_CameraSwitch_And_Interaction_Work()
        {
            yield return SceneManager.LoadSceneAsync("Phase1_ConstructionSite", LoadSceneMode.Single);
            yield return null;

            var player = Object.FindAnyObjectByType<Phase1PlayerController>();
            var cameraRig = Object.FindAnyObjectByType<Phase1CameraRig>();
            var hud = Object.FindAnyObjectByType<Phase1HUD>();

            Assert.IsNotNull(player, "Phase1PlayerController missing in Phase1_ConstructionSite");
            Assert.IsNotNull(cameraRig, "Phase1CameraRig missing");
            Assert.IsNotNull(hud, "Phase1HUD missing");

            // 1. Test Walking & Running via virtual joystick input
            Vector3 startPos = player.transform.position;
            player.SetVirtualMove(new Vector2(0f, 1f));
            for (int i = 0; i < 8; i++) yield return null;
            float walkSpeed = player.CurrentHorizontalSpeed;
            Assert.Greater(walkSpeed, 2.0f, "Player did not walk forward");

            player.SetRunToggled(true);
            for (int i = 0; i < 8; i++) yield return null;
            float runSpeed = player.CurrentHorizontalSpeed;
            Assert.Greater(runSpeed, walkSpeed + 1.5f, "Run toggle did not increase speed");

            // 2. Test Jump
            player.RequestJump();
            yield return null;
            yield return null;
            Assert.Greater(player.transform.position.y, startPos.y + 0.05f, "Player did not jump upward");
            player.SetVirtualMove(Vector2.zero);
            player.SetRunToggled(false);

            // 3. Test Camera Switching (ThirdPerson <-> FirstPerson)
            Assert.AreEqual(CameraViewMode.ThirdPerson, cameraRig.Mode);
            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.FirstPerson, cameraRig.Mode);
            Vector3 fpCamPos = cameraRig.TargetCamera.transform.position;
            Assert.Less(Vector3.Distance(fpCamPos, player.transform.position + new Vector3(0f, 1.66f, 0.1f)), 0.8f);

            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.ThirdPerson, cameraRig.Mode);

            // 4. Test Proximity Interaction with Player Empty Land Plot
            var plots = Object.FindObjectsByType<InteractableObject>(FindObjectsSortMode.None);
            InteractableObject playerPlot = null;
            foreach (var obj in plots)
            {
                if (obj.ObjectName.Contains("Player Plot #01"))
                {
                    playerPlot = obj;
                    break;
                }
            }
            Assert.IsNotNull(playerPlot, "Player Empty Land Plot InteractableObject not found");

            // Move player near plot center & trigger interaction
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = playerPlot.transform.position + new Vector3(0f, 0.1f, 0f);
            cc.enabled = true;
            yield return null;
            yield return null;

            Assert.IsTrue(player.TriggerInteract(), "Expected TriggerInteract to succeed near Empty Land Plot");
            Assert.GreaterOrEqual(player.InspectedObjectsCount, 1);
        }

        [UnityTest]
        public IEnumerator CivilCity_LoadsCleanly_WithPlots_Vehicles_HUD_And_BidirectionalSceneLoading()
        {
            Assert.IsTrue(CitySceneLoader.CanLoad(CitySceneLoader.CivilCitySceneName), "CivilCity missing from Build Settings");
            Assert.IsTrue(CitySceneLoader.CanLoad(CitySceneLoader.Phase1SceneName), "Phase1_ConstructionSite missing from Build Settings");

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var landMgr = Object.FindAnyObjectByType<CivilEmpire.Land.LandManager>();
            var fleetMgr = Object.FindAnyObjectByType<CivilEmpire.Vehicles.VehicleFleetManager>();
            var player = Object.FindAnyObjectByType<CivilEmpire.Player.PlayerController>();
            var cameraRig = Object.FindAnyObjectByType<CivilEmpire.Player.CameraRigController>();
            var hud = Object.FindAnyObjectByType<CivilEmpire.UI.CivilEmpireHUD>();
            var portal = Object.FindAnyObjectByType<CivilEmpire.World.ScenePortalSign>();

            Assert.IsNotNull(landMgr, "LandManager missing in CivilCity");
            Assert.GreaterOrEqual(landMgr.Plots.Count, 9, "Expected at least 9 interactive LandPlots in CivilCity");
            Assert.IsNotNull(fleetMgr, "VehicleFleetManager missing in CivilCity");
            Assert.GreaterOrEqual(fleetMgr.Fleet.Count, 4, "Expected 4 ConstructionVehicles in CivilCity");
            Assert.IsNotNull(player, "PlayerController missing in CivilCity");
            Assert.IsNotNull(cameraRig, "CameraRigController missing in CivilCity");
            Assert.IsNotNull(hud, "CivilEmpireHUD missing in CivilCity");
            Assert.IsNotNull(portal, "ScenePortalSign missing in CivilCity");

            // Test transitioning back to Phase1_ConstructionSite via CitySceneLoader
            Assert.IsTrue(CitySceneLoader.LoadPhase1Site());
            yield return null;
            yield return null;
            Assert.AreEqual(CitySceneLoader.Phase1SceneName, SceneManager.GetActiveScene().name);
        }
    }
}
