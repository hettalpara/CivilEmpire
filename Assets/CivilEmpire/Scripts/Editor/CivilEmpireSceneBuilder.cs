using System.IO;
using CivilEmpire.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CivilEmpire.Editor
{
    public static class CivilEmpireSceneBuilder
    {
        private const string ScenePath = "Assets/CivilEmpire/Scenes/CivilCity.unity";

        [MenuItem("CivilEmpire/1. Build Playable CivilCity Scene")]
        public static void BuildCivilCityScene()
        {
            string dir = Path.GetDirectoryName(ScenePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var bootGo = new GameObject("CityWorldBootstrap");
            var bootstrap = bootGo.AddComponent<CityWorldBootstrap>();

            // Wire Blender-generated FBX models if imported
            var so = new SerializedObject(bootstrap);
            AssignAsset(so, "workerAvatarPrefab", "Assets/CivilEmpire/Models/Characters/WorkerAvatar.fbx");
            AssignAsset(so, "excavatorPrefab", "Assets/CivilEmpire/Models/Vehicles/Excavator.fbx");
            AssignAsset(so, "concreteMixerPrefab", "Assets/CivilEmpire/Models/Vehicles/ConcreteMixer.fbx");
            AssignAsset(so, "dumpTruckPrefab", "Assets/CivilEmpire/Models/Vehicles/DumpTruck.fbx");
            AssignAsset(so, "towerCranePrefab", "Assets/CivilEmpire/Models/Vehicles/TowerCrane.fbx");
            AssignAsset(so, "cityHallPrefab", "Assets/CivilEmpire/Models/City/CityHall.fbx");
            AssignAsset(so, "bankBuildingPrefab", "Assets/CivilEmpire/Models/City/BankBuilding.fbx");
            AssignAsset(so, "supplyDepotPrefab", "Assets/CivilEmpire/Models/City/SupplyDepot.fbx");
            AssignAsset(so, "streetLampPrefab", "Assets/CivilEmpire/Models/City/StreetLamp.fbx");
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);

            // Set CivilCity.unity as the primary scene in Build Settings
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            Debug.Log($"[CivilEmpireSceneBuilder] Built & registered {ScenePath}");
        }

        [MenuItem("CivilEmpire/2. Configure Android Release PlayerSettings")]
        public static void ConfigureAndroidSettings()
        {
            PlayerSettings.companyName = "CivilEmpireStudios";
            PlayerSettings.productName = "Civil Empire";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.civilempire.simulator");
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            AssetDatabase.SaveAssets();
            Debug.Log("[CivilEmpireSceneBuilder] Configured Android IL2CPP ARM64 Landscape release settings.");
        }

        private static void AssignAsset(SerializedObject so, string propName, string assetPath)
        {
            var prop = so.FindProperty(propName);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prop != null && asset != null)
            {
                prop.objectReferenceValue = asset;
            }
        }
    }
}
