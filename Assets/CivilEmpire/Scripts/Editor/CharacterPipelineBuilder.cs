using System.IO;
using CivilEmpire.Core;
using CivilEmpire.Phase1;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace CivilEmpire.Editor
{
    /// <summary>
    /// Configures Humanoid FBX rigs, generates CivilEmpireCharacter.controller (Idle, Walk, Run,
    /// Jump, Land, Turn), and builds reusable Engineer & Worker player prefabs.
    /// </summary>
    public static class CharacterPipelineBuilder
    {
        public const string EngineerFbxPath = "Assets/CivilEmpire/Models/Characters/ConstructionEngineer.fbx";
        public const string WorkerFbxPath = "Assets/CivilEmpire/Models/Characters/ConstructionWorker.fbx";
        public const string ControllerPath = "Assets/CivilEmpire/Animations/CivilEmpireCharacter.controller";
        public const string CharPrefabDir = "Assets/CivilEmpire/Prefabs/Characters";
        public const string Phase1PlayerPrefabPath = "Assets/CivilEmpire/Prefabs/Phase1/EngineerPlayer.prefab";

        [MenuItem("CivilEmpire/Phase 3/Build Humanoid Characters, Animator & Prefabs")]
        public static void BuildAllCharacterAssets()
        {
            EnsureDir("Assets/CivilEmpire/Animations");
            EnsureDir(CharPrefabDir);
            EnsureDir("Assets/CivilEmpire/Resources/Characters");
            EnsureDir("Assets/CivilEmpire/Prefabs/Phase1");

            ConfigureHumanoidFbx(EngineerFbxPath);
            ConfigureHumanoidFbx(WorkerFbxPath);

            var controller = BuildAnimatorController(EngineerFbxPath, ControllerPath);
            var engModel = AssetDatabase.LoadAssetAtPath<GameObject>(EngineerFbxPath);
            var wrkModel = AssetDatabase.LoadAssetAtPath<GameObject>(WorkerFbxPath);

            // Build reusable visual prefabs
            var engVisualPrefab = BuildVisualPrefab("PFB_EngineerVisual", engModel, controller);
            var wrkVisualPrefab = BuildVisualPrefab("PFB_WorkerVisual", wrkModel, controller);
            string workerResPath = "Assets/CivilEmpire/Resources/Characters/PFB_WorkerVisual.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(workerResPath) != null)
                AssetDatabase.DeleteAsset(workerResPath);
            AssetDatabase.CopyAsset($"{CharPrefabDir}/PFB_WorkerVisual.prefab", workerResPath);

            // Build playable Engineer prefab (Phase 1 / Phase 3)
            var playableEng = BuildPlayableEngineerPrefab("PFB_ConstructionEngineer", engModel, engVisualPrefab, wrkVisualPrefab, controller);
            if (AssetDatabase.LoadAssetAtPath<GameObject>(Phase1PlayerPrefabPath) != null)
                AssetDatabase.DeleteAsset(Phase1PlayerPrefabPath);
            AssetDatabase.CopyAsset($"{CharPrefabDir}/PFB_ConstructionEngineer.prefab", Phase1PlayerPrefabPath);

            // Build standalone Worker prefab for city/NPC/player switching
            BuildVisualPrefab("PFB_ConstructionWorker", wrkModel, controller);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[CharacterPipelineBuilder] Built AnimatorController + Humanoid Engineer & Worker prefabs ({playableEng.name}).");
        }

        public static void ConfigureHumanoidFbx(string fbxPath)
        {
            var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null)
            {
                Debug.LogWarning($"[CharacterPipelineBuilder] Missing ModelImporter at {fbxPath}");
                return;
            }

            imp.animationType = ModelImporterAnimationType.Human;
            imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;

            var clips = imp.defaultClipAnimations;
            for (int i = 0; i < clips.Length; i++)
            {
                string n = clips[i].name;
                bool loop = n == "Idle" || n == "Walk" || n == "Run" || n == "Turn";
                clips[i].loopTime = loop;
                clips[i].loopPose = loop;
                clips[i].lockRootRotation = true;
                clips[i].lockRootHeightY = true;
                clips[i].lockRootPositionXZ = true;
                clips[i].keepOriginalOrientation = true;
                clips[i].keepOriginalPositionY = true;
                clips[i].keepOriginalPositionXZ = true;
            }
            imp.clipAnimations = clips;
            imp.SaveAndReimport();
        }

        public static AnimatorController BuildAnimatorController(string clipSourceFbx, string outPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(outPath);
            if (existing != null) AssetDatabase.DeleteAsset(outPath);

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(outPath);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("SpeedNorm", AnimatorControllerParameterType.Float);
            ctrl.AddParameter(new AnimatorControllerParameter
            {
                name = "IsGrounded",
                type = AnimatorControllerParameterType.Bool,
                defaultBool = true
            });
            ctrl.AddParameter("VerticalVelocity", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("TurnRate", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter("Land", AnimatorControllerParameterType.Trigger);

            AnimationClip idleClip = FindClip(clipSourceFbx, "Idle");
            AnimationClip walkClip = FindClip(clipSourceFbx, "Walk");
            AnimationClip runClip = FindClip(clipSourceFbx, "Run");
            AnimationClip jumpClip = FindClip(clipSourceFbx, "Jump");
            AnimationClip landClip = FindClip(clipSourceFbx, "Land");
            AnimationClip turnClip = FindClip(clipSourceFbx, "Turn");

            var sm = ctrl.layers[0].stateMachine;

            // 1. Locomotion 1D BlendTree (Idle -> Walk -> Run)
            var locoTree = new BlendTree
            {
                name = "LocomotionBlendTree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "SpeedNorm",
                useAutomaticThresholds = false
            };
            AssetDatabase.AddObjectToAsset(locoTree, ctrl);
            var locoState = sm.AddState("Locomotion");
            locoState.motion = locoTree;
            if (idleClip != null) locoTree.AddChild(idleClip, 0.0f);
            if (walkClip != null) locoTree.AddChild(walkClip, 0.50f);
            if (runClip != null) locoTree.AddChild(runClip, 1.0f);
            sm.defaultState = locoState;

            // 2. Turn State (in-place rotation)
            var turnState = sm.AddState("Turn");
            turnState.motion = turnClip;

            var toTurnPos = locoState.AddTransition(turnState);
            toTurnPos.hasExitTime = false;
            toTurnPos.duration = 0.12f;
            toTurnPos.AddCondition(AnimatorConditionMode.Less, 0.12f, "SpeedNorm");
            toTurnPos.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
            toTurnPos.AddCondition(AnimatorConditionMode.Greater, 0.25f, "TurnRate");

            var toTurnNeg = locoState.AddTransition(turnState);
            toTurnNeg.hasExitTime = false;
            toTurnNeg.duration = 0.12f;
            toTurnNeg.AddCondition(AnimatorConditionMode.Less, 0.12f, "SpeedNorm");
            toTurnNeg.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
            toTurnNeg.AddCondition(AnimatorConditionMode.Less, -0.25f, "TurnRate");

            var turnToLocoMove = turnState.AddTransition(locoState);
            turnToLocoMove.hasExitTime = false;
            turnToLocoMove.duration = 0.12f;
            turnToLocoMove.AddCondition(AnimatorConditionMode.Greater, 0.15f, "SpeedNorm");

            var turnToLocoStop = turnState.AddTransition(locoState);
            turnToLocoStop.hasExitTime = false;
            turnToLocoStop.duration = 0.16f;
            turnToLocoStop.AddCondition(AnimatorConditionMode.Greater, -0.15f, "TurnRate");
            turnToLocoStop.AddCondition(AnimatorConditionMode.Less, 0.15f, "TurnRate");

            // 3. Jump & Land States
            var jumpState = sm.AddState("Jump");
            jumpState.motion = jumpClip;

            var landState = sm.AddState("Land");
            landState.motion = landClip;

            var anyToJump = sm.AddAnyStateTransition(jumpState);
            anyToJump.hasExitTime = false;
            anyToJump.duration = 0.08f;
            anyToJump.canTransitionToSelf = false;
            anyToJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump");

            var jumpToLand = jumpState.AddTransition(landState);
            jumpToLand.hasExitTime = false;
            jumpToLand.duration = 0.08f;
            jumpToLand.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");

            var landToLocoExit = landState.AddTransition(locoState);
            landToLocoExit.hasExitTime = true;
            landToLocoExit.exitTime = 0.72f;
            landToLocoExit.duration = 0.15f;

            var landToLocoMove = landState.AddTransition(locoState);
            landToLocoMove.hasExitTime = false;
            landToLocoMove.duration = 0.10f;
            landToLocoMove.AddCondition(AnimatorConditionMode.Greater, 0.25f, "SpeedNorm");

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        private static GameObject BuildVisualPrefab(string prefabName, GameObject modelAsset, RuntimeAnimatorController controller)
        {
            var root = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
            root.name = prefabName;
            var anim = root.GetComponent<Animator>() ?? root.AddComponent<Animator>();
            anim.runtimeAnimatorController = controller;
            anim.applyRootMotion = false;

            string path = $"{CharPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildPlayableEngineerPrefab(string prefabName, GameObject engModel, GameObject engVisualPrefab,
            GameObject wrkVisualPrefab, RuntimeAnimatorController controller)
        {
            var root = new GameObject(prefabName);
            var cc = root.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 0.94f, 0f);
            cc.height = 1.88f;
            cc.radius = 0.36f;
            cc.stepOffset = 0.35f;

            var visual = (GameObject)PrefabUtility.InstantiatePrefab(engModel, root.transform);
            visual.name = "VisualRig";
            var anim = visual.GetComponent<Animator>() ?? visual.AddComponent<Animator>();
            anim.runtimeAnimatorController = controller;
            anim.applyRootMotion = false;

            var bridge = root.AddComponent<PlayerAnimatorBridge>();
            var soBridge = new SerializedObject(bridge);
            soBridge.FindProperty("targetAnimator").objectReferenceValue = anim;
            soBridge.FindProperty("defaultController").objectReferenceValue = controller;
            soBridge.ApplyModifiedPropertiesWithoutUndo();
            bridge.RefreshHeadRenderers();

            var pc = root.AddComponent<Phase1PlayerController>();
            var soPc = new SerializedObject(pc);
            soPc.FindProperty("animatorBridge").objectReferenceValue = bridge;
            soPc.FindProperty("visualRoot").objectReferenceValue = visual;
            soPc.FindProperty("engineerRigPrefab").objectReferenceValue = engVisualPrefab;
            soPc.FindProperty("workerRigPrefab").objectReferenceValue = wrkVisualPrefab;
            soPc.FindProperty("characterAnimatorController").objectReferenceValue = controller;
            soPc.ApplyModifiedPropertiesWithoutUndo();

            string path = $"{CharPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static AnimationClip FindClip(string fbxPath, string clipName)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is AnimationClip clip && clip.name == clipName)
                {
                    return clip;
                }
            }
            return null;
        }

        private static void EnsureDir(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }
    }
}
