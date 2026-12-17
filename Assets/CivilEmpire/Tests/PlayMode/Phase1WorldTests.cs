using System.Collections;
using CivilEmpire.Core;
using CivilEmpire.Phase1;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class Phase1WorldTests
    {
        private const string PlayModeSaveSlot = "playmode_test_player_profile";

        [SetUp]
        public void SetUp()
        {
            PlayerProfileSaveService.Delete();
            PlayerProfileSaveService.Delete(PlayModeSaveSlot);
        }

        [TearDown]
        public void TearDown()
        {
            PlayerProfileSaveService.Delete();
            PlayerProfileSaveService.Delete(PlayModeSaveSlot);
        }

        [UnityTest]
        public IEnumerator Phase1Scene_Locomotion_Animation_CameraSwitch_SaveAndInteraction_Work()
        {
            yield return SceneManager.LoadSceneAsync(CitySceneLoader.Phase1SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var player = Object.FindAnyObjectByType<Phase1PlayerController>();
            var cameraRig = Object.FindAnyObjectByType<Phase1CameraRig>();
            var hud = Object.FindAnyObjectByType<Phase1HUD>();
            var bridge = player != null ? player.GetComponent<PlayerAnimatorBridge>() : null;

            Assert.IsNotNull(player, "Phase1PlayerController missing in Phase1_ConstructionSite");
            Assert.IsNotNull(cameraRig, "Phase1CameraRig missing");
            Assert.IsNotNull(hud, "Phase1HUD missing");
            Assert.IsNotNull(bridge, "PlayerAnimatorBridge missing on PlayerCharacter");
            Assert.IsNotNull(bridge.TargetAnimator, "Humanoid Animator missing on PlayerCharacter");
            Assert.IsTrue(bridge.TargetAnimator.isHuman, "Character Animator Avatar is not Humanoid");
            Assert.IsNotNull(bridge.TargetAnimator.runtimeAnimatorController, "AnimatorController not assigned");

            // 1. Test Walking & Running + Animator SpeedNorm synchronization
            Vector3 startPos = player.transform.position;
            player.SetVirtualMove(new Vector2(0f, 1f));
            for (int i = 0; i < 14; i++) yield return null;
            float walkSpeed = player.CurrentHorizontalSpeed;
            Assert.Greater(walkSpeed, 2.5f, "Player did not accelerate to walking speed");
            Assert.Greater(bridge.TargetAnimator.GetFloat("SpeedNorm"), 0.25f, "Animator SpeedNorm did not increase on walk");

            player.SetRunToggled(true);
            for (int i = 0; i < 14; i++) yield return null;
            float runSpeed = player.CurrentHorizontalSpeed;
            Assert.Greater(runSpeed, walkSpeed + 1.5f, "Run toggle did not increase speed");
            Assert.Greater(bridge.TargetAnimator.GetFloat("SpeedNorm"), 0.70f, "Animator SpeedNorm did not reflect running");

            // 2. Test Jump, Animator & Grounded detection
            player.RequestJump();
            yield return null;
            yield return null;
            Assert.Greater(player.transform.position.y, startPos.y + 0.05f, "Player did not jump upward");
            Assert.IsFalse(player.IsGrounded, "Player should be airborne during jump");

            var animator = player.GetComponentInChildren<Animator>();
            Assert.IsNotNull(animator, "Player Animator missing");
            Assert.IsNotNull(animator.runtimeAnimatorController, "Player AnimatorController missing");
            Assert.IsFalse(animator.GetBool("IsGrounded"), "Animator IsGrounded should be false while jumping");

            player.SetVirtualMove(Vector2.zero);
            player.SetRunToggled(false);
            float deadline = Time.realtimeSinceStartup + 2.5f;
            while (!player.IsGrounded && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForSeconds(0.05f);
            }
            Assert.IsTrue(player.IsGrounded, "Player did not land back on ground");
            yield return null;
            Assert.IsTrue(animator.GetBool("IsGrounded"), "Animator IsGrounded should return true after landing");

            // 3. Test Camera Switching (ThirdPerson <-> FirstPerson) & Head Hiding
            Assert.AreEqual(CameraViewMode.ThirdPerson, cameraRig.Mode);
            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.FirstPerson, cameraRig.Mode);
            Vector3 fpCamPos = cameraRig.TargetCamera.transform.position;
            Assert.Less(Vector3.Distance(fpCamPos, player.transform.position + new Vector3(0f, 1.66f, 0.1f)), 0.8f);

            // Verify head mesh switches to ShadowsOnly in First-Person so it never obstructs camera
            var headRenderer = player.transform.Find("VisualRig/Engineer_Head")?.GetComponent<Renderer>();
            if (headRenderer != null)
            {
                Assert.AreEqual(ShadowCastingMode.ShadowsOnly, headRenderer.shadowCastingMode, "Head renderer should be ShadowsOnly in FirstPerson");
            }

            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.ThirdPerson, cameraRig.Mode);
            if (headRenderer != null)
            {
                Assert.AreEqual(ShadowCastingMode.On, headRenderer.shadowCastingMode, "Head renderer should restore to On in ThirdPerson");
            }

            // 4. Test Second Character Switch (Engineer <-> Worker)
            player.ToggleCharacterRole();
            yield return null;
            Assert.AreEqual(PlayerRole.Worker, player.CurrentRole);
            Assert.IsNotNull(bridge.TargetAnimator, "Animator missing after switching to Worker rig");
            Assert.IsTrue(bridge.TargetAnimator.isHuman, "Switched Worker rig is not Humanoid");

            // 5. Test Proximity Interaction with Player Empty Land Plot + XP Gain
            var plots = Object.FindObjectsByType<InteractableObject>();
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

            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = playerPlot.transform.position + new Vector3(0f, 0.15f, 0f);
            cc.enabled = true;
            yield return null;
            yield return null;

            Assert.IsTrue(player.TriggerInteract(), "Expected TriggerInteract to succeed near Empty Land Plot");
            Assert.GreaterOrEqual(player.InspectedObjectsCount, 1);
            Assert.GreaterOrEqual(player.PlayerXp, 25, "Expected XP award after inspecting plot");

            // 6. Test Versioned Save & Load
            player.SetPlayerName("Site Chief");
            player.AwardXp(100);
            int savedXp = player.PlayerXp;
            Vector3 savedPos = player.transform.position;
            Assert.IsTrue(player.SavePlayerProfile(PlayModeSaveSlot));

            cc.enabled = false;
            player.transform.position = new Vector3(-5f, 0.2f, -5f);
            cc.enabled = true;
            player.SetPlayerName("TempName");

            Assert.IsTrue(player.LoadPlayerProfile(PlayModeSaveSlot));
            Assert.AreEqual("Site Chief", player.PlayerName);
            Assert.AreEqual(savedXp, player.PlayerXp);
            Assert.Less(Vector3.Distance(player.transform.position, savedPos), 0.1f);
        }

        [UnityTest]
        public IEnumerator CivilCity_LoadsCleanly_WithRiggedPlayer_Plots_Vehicles_HUD_And_SceneLoading()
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

            var bridge = player.GetComponent<PlayerAnimatorBridge>();
            Assert.IsNotNull(bridge, "PlayerAnimatorBridge missing in CivilCity");
            Assert.IsNotNull(bridge.TargetAnimator, "Humanoid Animator missing in CivilCity");
            Assert.IsTrue(bridge.TargetAnimator.isHuman);

            // Test movement + camera toggle in CivilCity
            player.SetVirtualMove(new Vector2(0f, 1f));
            for (int i = 0; i < 8; i++) yield return null;
            Assert.Greater(player.CurrentHorizontalSpeed, 1.5f);
            player.SetVirtualMove(Vector2.zero);

            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.FirstPerson, cameraRig.Mode);
            cameraRig.ToggleFirstThirdPerson();
            yield return null;
            Assert.AreEqual(CameraViewMode.ThirdPerson, cameraRig.Mode);

            // Test transitioning back to Phase1_ConstructionSite via CitySceneLoader
            Assert.IsTrue(CitySceneLoader.LoadPhase1Site());
            yield return null;
            yield return null;
            Assert.AreEqual(CitySceneLoader.Phase1SceneName, SceneManager.GetActiveScene().name);
        }
    }
}
