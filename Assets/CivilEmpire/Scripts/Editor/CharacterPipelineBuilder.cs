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
        public const string WorkerAiControllerPath = "Assets/CivilEmpire/Animations/CivilEmpireWorkerAI.controller";
        public const string BankNpcControllerPath = "Assets/CivilEmpire/Animations/CivilEmpireBankNPC.controller";
        public const string CharPrefabDir = "Assets/CivilEmpire/Prefabs/Characters";
        public const string WorkersPrefabDir = "Assets/CivilEmpire/Prefabs/Workers";
        public const string Phase1PlayerPrefabPath = "Assets/CivilEmpire/Prefabs/Phase1/EngineerPlayer.prefab";

        private static readonly string[] Phase9BankNpcIds =
        {
            "BankNPC_Receptionist",
            "BankNPC_LoanOfficer",
            "BankNPC_Manager",
            "BankNPC_Cashier"
        };

        private static readonly string[] Phase10GovtNpcIds =
        {
            "GovtNPC_CityPlanner",
            "GovtNPC_BuildingInspector",
            "GovtNPC_ZoningOfficer",
            "GovtNPC_FireInspector",
            "GovtNPC_EnvironmentalOfficer",
            "GovtNPC_MunicipalOfficer"
        };

        private static readonly string[] Phase7ProfessionIds =
        {
            "Worker_CivilEngineer",
            "Worker_SiteSupervisor",
            "Worker_Mason",
            "Worker_Carpenter",
            "Worker_Electrician",
            "Worker_Plumber"
        };

        private static readonly string[] Phase7ToolIds =
        {
            "Tool_Hammer",
            "Tool_Trowel",
            "Tool_Wrench",
            "Tool_WireTester",
            "Tool_PaintRoller",
            "Tool_Clipboard"
        };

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

            BuildPhase7WorkerPrefabsAndTools();
            BuildPhase9BankNpcsAndFurniture();
            BuildPhase10GovernmentNpcsAndOffice();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[CharacterPipelineBuilder] Built AnimatorController + Humanoid Engineer & Worker prefabs ({playableEng.name}).");
        }

        [MenuItem("CivilEmpire/Phase 7/Build Profession Worker Prefabs, Animator & Tools")]
        public static void BuildPhase7WorkerPrefabsAndTools()
        {
            EnsureDir("Assets/CivilEmpire/Animations");
            EnsureDir(WorkersPrefabDir);
            EnsureDir("Assets/CivilEmpire/Resources/Workers");
            EnsureDir("Assets/CivilEmpire/Resources/Tools");

            foreach (string id in Phase7ProfessionIds)
            {
                ConfigureHumanoidFbx($"Assets/CivilEmpire/Models/Characters/{id}.fbx");
            }

            string refFbx = $"Assets/CivilEmpire/Models/Characters/{Phase7ProfessionIds[0]}.fbx";
            var workerAiCtrl = BuildWorkerAiAnimatorController(refFbx, WorkerAiControllerPath);

            foreach (string id in Phase7ProfessionIds)
            {
                string fbxPath = $"Assets/CivilEmpire/Models/Characters/{id}.fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (model == null) continue;

                var root = (GameObject)PrefabUtility.InstantiatePrefab(model);
                root.name = $"PFB_{id}";
                var anim = root.GetComponent<Animator>() ?? root.AddComponent<Animator>();
                anim.runtimeAnimatorController = workerAiCtrl;
                anim.applyRootMotion = false;

                string prefabPath = $"{WorkersPrefabDir}/PFB_{id}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                string resPath = $"Assets/CivilEmpire/Resources/Workers/PFB_{id}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(resPath) != null)
                    AssetDatabase.DeleteAsset(resPath);
                AssetDatabase.CopyAsset(prefabPath, resPath);
                Object.DestroyImmediate(root);
            }

            foreach (string toolId in Phase7ToolIds)
            {
                string fbxPath = $"Assets/CivilEmpire/Models/Tools/{toolId}.fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (model == null) continue;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
                go.name = $"PFB_{toolId}";
                string resPath = $"Assets/CivilEmpire/Resources/Tools/PFB_{toolId}.prefab";
                PrefabUtility.SaveAsPrefabAsset(go, resPath);
                Object.DestroyImmediate(go);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CharacterPipelineBuilder] Built Phase 7 profession Worker AI controller, 6 Humanoid prefabs & 6 Tool prefabs.");
        }

        [MenuItem("CivilEmpire/Phase 9/Build Bank NPCs & Interior Furniture Prefabs")]
        public static void BuildPhase9BankNpcsAndFurniture()
        {
            EnsureDir("Assets/CivilEmpire/Animations");
            EnsureDir("Assets/CivilEmpire/Resources/Banking");

            foreach (string id in Phase9BankNpcIds)
            {
                ConfigureHumanoidFbx($"Assets/CivilEmpire/Models/Characters/{id}.fbx");
            }

            string refFbx = $"Assets/CivilEmpire/Models/Characters/{Phase9BankNpcIds[0]}.fbx";
            var bankCtrl = BuildBankNpcAnimatorController(refFbx, BankNpcControllerPath);

            var roleMap = new (string fbxId, BankNpcRole role, string displayName, string greeting)[]
            {
                ("BankNPC_Receptionist", BankNpcRole.Receptionist, "Sophia Lane", "Welcome to Apex Civic Bank! I can guide you to our Loan Officer, Manager, or Cashier."),
                ("BankNPC_LoanOfficer", BankNpcRole.LoanOfficer, "Evelyn Brooks", "Hello! Bring your project estimates—I review Land, Construction, and Equipment loans."),
                ("BankNPC_Manager", BankNpcRole.BankManager, "Victor Sterling", "Good day. Speak with me to appeal rejected loans or review business expansion credit."),
                ("BankNPC_Cashier", BankNpcRole.Cashier, "Daniel Choi", "At the teller counter! Ready to process EMI payments, prepayments, or statements.")
            };

            foreach (var (fbxId, role, npcName, greet) in roleMap)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/CivilEmpire/Models/Characters/{fbxId}.fbx");
                if (model == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
                go.name = $"PFB_{fbxId}";
                var anim = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
                anim.runtimeAnimatorController = bankCtrl;
                anim.applyRootMotion = false;

                var col = go.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 0.9f, 0f);
                col.radius = 0.42f;
                col.height = 1.8f;

                var npc = go.AddComponent<CivilEmpire.Banking.BankStaffNpc>();
                npc.Configure(role, npcName, "apex_civic", greet);

                string outPath = $"Assets/CivilEmpire/Resources/Banking/PFB_{fbxId}.prefab";
                PrefabUtility.SaveAsPrefabAsset(go, outPath);
                Object.DestroyImmediate(go);
            }

            foreach (string furn in new[] { "BankTellerCounter", "BankLoanDesk", "BankLobbyBooth" })
            {
                var fbx = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/CivilEmpire/Models/Banking/{furn}.fbx");
                if (fbx == null) continue;
                var go = new GameObject($"PFB_{furn}");
                var mod = (GameObject)PrefabUtility.InstantiatePrefab(fbx, go.transform);
                mod.name = "Model";
                var bc = go.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, 0.6f, 0f);
                bc.size = new Vector3(2.8f, 1.2f, 1.2f);
                PrefabUtility.SaveAsPrefabAsset(go, $"Assets/CivilEmpire/Resources/Banking/PFB_{furn}.prefab");
                Object.DestroyImmediate(go);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CharacterPipelineBuilder] Built Phase 9 Bank NPC Animator, 4 Humanoid Bank Staff prefabs & 3 Interior Furniture prefabs.");
        }

        [MenuItem("CivilEmpire/Phase 10/Build Government Officer NPCs & Office Prefabs")]
        public static void BuildPhase10GovernmentNpcsAndOffice()
        {
            EnsureDir("Assets/CivilEmpire/Animations");
            EnsureDir("Assets/CivilEmpire/Resources/Government");

            foreach (string id in Phase10GovtNpcIds)
            {
                ConfigureHumanoidFbx($"Assets/CivilEmpire/Models/Characters/{id}.fbx");
            }

            string refFbx = $"Assets/CivilEmpire/Models/Characters/{Phase10GovtNpcIds[0]}.fbx";
            var govtCtrl = BuildBankNpcAnimatorController(refFbx, "Assets/CivilEmpire/Animations/CivilEmpireGovtNPC.controller");

            var roleMap = new (string fbxId, GovernmentOfficerRole role, string npcName, string deptId, string greeting)[]
            {
                ("GovtNPC_CityPlanner", GovernmentOfficerRole.CityPlanningOfficer, "Arthur Pendelton", "dept_urban_planning",
                    "City Planning Desk: let's verify height limits, skyline fit & approve your building permit."),
                ("GovtNPC_BuildingInspector", GovernmentOfficerRole.BuildingInspector, "Marcus Sterling", "dept_building_permission",
                    "Building Inspection Unit: request foundation, structural, MEP & final completion sign-offs here."),
                ("GovtNPC_ZoningOfficer", GovernmentOfficerRole.ZoningOfficer, "Devon Brooks", "dept_land_zoning",
                    "Land & Zoning Desk: check FAR/FSI, road access, coverage & front/rear/side setbacks by district."),
                ("GovtNPC_FireInspector", GovernmentOfficerRole.FireSafetyInspector, "Chief Lucas Hale", "dept_fire_safety",
                    "Fire & Safety Marshall: verifying egress staircases, fire truck access lanes & extinguisher readiness."),
                ("GovtNPC_EnvironmentalOfficer", GovernmentOfficerRole.EnvironmentalOfficer, "Dr. Aria Lin", "dept_environmental",
                    "Environmental Review: ensuring open green yard ratios, drainage, and industrial dust filtration."),
                ("GovtNPC_MunicipalOfficer", GovernmentOfficerRole.MunicipalOfficer, "Nora Alvarez", "dept_municipal_inspection",
                    "Municipal Registry Counter: pay compliance fines, resolve violation notices, and collect Occupancy Certificates.")
            };

            foreach (var (fbxId, role, npcName, deptId, greet) in roleMap)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/CivilEmpire/Models/Characters/{fbxId}.fbx");
                if (model == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
                go.name = $"PFB_{fbxId}";
                var anim = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
                anim.runtimeAnimatorController = govtCtrl;
                anim.applyRootMotion = false;

                var col = go.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 0.9f, 0f);
                col.radius = 0.42f;
                col.height = 1.8f;

                var npc = go.AddComponent<CivilEmpire.Construction.GovernmentOfficerNpc>();
                npc.Configure(role, npcName, deptId, greet);

                string outPath = $"Assets/CivilEmpire/Resources/Government/PFB_{fbxId}.prefab";
                PrefabUtility.SaveAsPrefabAsset(go, outPath);
                Object.DestroyImmediate(go);
            }

            foreach (string furn in new[] { "GovtDocumentCounter", "GovtWorkstationDesk", "GovtWaitingBenchKiosk", "GovtSignagePylon" })
            {
                var fbx = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/CivilEmpire/Models/Government/{furn}.fbx");
                if (fbx == null) continue;
                var go = new GameObject($"PFB_{furn}");
                var mod = (GameObject)PrefabUtility.InstantiatePrefab(fbx, go.transform);
                mod.name = "Model";
                var bc = go.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, 0.65f, 0f);
                bc.size = furn == "GovtSignagePylon" ? new Vector3(1.6f, 3.0f, 0.7f) : new Vector3(2.8f, 1.3f, 1.2f);
                PrefabUtility.SaveAsPrefabAsset(go, $"Assets/CivilEmpire/Resources/Government/PFB_{furn}.prefab");
                Object.DestroyImmediate(go);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CharacterPipelineBuilder] Built Phase 10 Government Animator, 6 Uniformed Officer NPCs & 4 Municipal Office prefabs.");
        }

        private static AnimatorController BuildBankNpcAnimatorController(string clipSourceFbx, string outPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(outPath);
            if (existing != null) AssetDatabase.DeleteAsset(outPath);

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(outPath);
            ctrl.AddParameter("IsTalking", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("IsAtDesk", AnimatorControllerParameterType.Bool);

            AnimationClip idleClip = FindClipBySuffix(clipSourceFbx, "Idle");
            AnimationClip talkClip = FindClipBySuffix(clipSourceFbx, "Talk");
            AnimationClip deskClip = FindClipBySuffix(clipSourceFbx, "DeskWork");

            var sm = ctrl.layers[0].stateMachine;
            var idleState = sm.AddState("Idle");
            idleState.motion = idleClip;
            sm.defaultState = idleState;

            var talkState = sm.AddState("Talk");
            talkState.motion = talkClip != null ? talkClip : idleClip;

            var deskState = sm.AddState("DeskWork");
            deskState.motion = deskClip != null ? deskClip : idleClip;

            var toTalk = idleState.AddTransition(talkState);
            toTalk.hasExitTime = false; toTalk.duration = 0.15f;
            toTalk.AddCondition(AnimatorConditionMode.If, 0f, "IsTalking");

            var fromTalk = talkState.AddTransition(idleState);
            fromTalk.hasExitTime = false; fromTalk.duration = 0.18f;
            fromTalk.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsTalking");

            var toDesk = idleState.AddTransition(deskState);
            toDesk.hasExitTime = false; toDesk.duration = 0.18f;
            toDesk.AddCondition(AnimatorConditionMode.If, 0f, "IsAtDesk");

            var fromDesk = deskState.AddTransition(idleState);
            fromDesk.hasExitTime = false; fromDesk.duration = 0.15f;
            fromDesk.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsAtDesk");

            var deskToTalk = deskState.AddTransition(talkState);
            deskToTalk.hasExitTime = false; deskToTalk.duration = 0.12f;
            deskToTalk.AddCondition(AnimatorConditionMode.If, 0f, "IsTalking");

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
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
                bool loop = n.EndsWith("Idle") || n.EndsWith("Walk") || n.EndsWith("Run") || n.EndsWith("Turn")
                            || n.EndsWith("WorkHammer") || n.EndsWith("WorkInspect")
                            || n.EndsWith("Talk") || n.EndsWith("DeskWork");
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

        private static AnimatorController BuildWorkerAiAnimatorController(string clipSourceFbx, string outPath)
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
            ctrl.AddParameter("IsWorking", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("WorkVariant", AnimatorControllerParameterType.Int);

            AnimationClip idleClip = FindClipBySuffix(clipSourceFbx, "Idle");
            AnimationClip walkClip = FindClipBySuffix(clipSourceFbx, "Walk");
            AnimationClip runClip = FindClipBySuffix(clipSourceFbx, "Run");
            AnimationClip hammerClip = FindClipBySuffix(clipSourceFbx, "WorkHammer");
            AnimationClip inspectClip = FindClipBySuffix(clipSourceFbx, "WorkInspect");

            var sm = ctrl.layers[0].stateMachine;
            var locoTree = new BlendTree
            {
                name = "WorkerLocomotionTree",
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

            var hammerState = sm.AddState("WorkHammer");
            hammerState.motion = hammerClip != null ? hammerClip : idleClip;

            var inspectState = sm.AddState("WorkInspect");
            inspectState.motion = inspectClip != null ? inspectClip : idleClip;

            var toHammer = locoState.AddTransition(hammerState);
            toHammer.hasExitTime = false;
            toHammer.duration = 0.14f;
            toHammer.AddCondition(AnimatorConditionMode.If, 0f, "IsWorking");
            toHammer.AddCondition(AnimatorConditionMode.Equals, 0f, "WorkVariant");

            var toInspect = locoState.AddTransition(inspectState);
            toInspect.hasExitTime = false;
            toInspect.duration = 0.14f;
            toInspect.AddCondition(AnimatorConditionMode.If, 0f, "IsWorking");
            toInspect.AddCondition(AnimatorConditionMode.Equals, 1f, "WorkVariant");

            var fromHammer = hammerState.AddTransition(locoState);
            fromHammer.hasExitTime = false;
            fromHammer.duration = 0.14f;
            fromHammer.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsWorking");

            var fromInspect = inspectState.AddTransition(locoState);
            fromInspect.hasExitTime = false;
            fromInspect.duration = 0.14f;
            fromInspect.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsWorking");

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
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

        private static AnimationClip FindClipBySuffix(string fbxPath, string suffix)
        {
            var exact = FindClip(fbxPath, suffix);
            if (exact != null) return exact;
            var assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is AnimationClip clip && !clip.name.StartsWith("__preview__") && clip.name.EndsWith(suffix))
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
