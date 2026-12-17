using System.IO;
using CivilEmpire.Core;
using CivilEmpire.Phase1;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CivilEmpire.Editor
{
    /// <summary>
    /// Generates URP materials, procedural Terrain textures, reusable Phase 1 Prefabs,
    /// and the playable Phase1_ConstructionSite.unity scene.
    /// </summary>
    public static class Phase1SceneAndPrefabBuilder
    {
        private const string PrefabDir = "Assets/CivilEmpire/Prefabs/Phase1";
        private const string MatDir = "Assets/CivilEmpire/Materials/Phase1";
        private const string ScenePath = "Assets/CivilEmpire/Scenes/Phase1_ConstructionSite.unity";
        private const string TerrainAssetPath = "Assets/CivilEmpire/Scenes/Phase1_TerrainData.asset";

        [MenuItem("CivilEmpire/Phase 1/Build Phase 1 Prefabs & Construction Site Scene")]
        public static void BuildAll()
        {
            EnsureDir(PrefabDir);
            EnsureDir(MatDir);
            EnsureDir(Path.GetDirectoryName(ScenePath));

            // 1. Create optimized URP Materials & Textures
            Material matAsphalt = CreateUrpMaterial("MAT_P1_Asphalt", new Color(0.15f, 0.16f, 0.18f), 0.0f, 0.15f);
            Material matCurb = CreateUrpMaterial("MAT_P1_ConcreteCurb", new Color(0.68f, 0.68f, 0.66f), 0.0f, 0.25f);
            Material matLineYellow = CreateUrpMaterial("MAT_P1_RoadYellow", new Color(0.95f, 0.76f, 0.12f), 0.0f, 0.30f);
            Material matLineWhite = CreateUrpMaterial("MAT_P1_RoadWhite", new Color(0.92f, 0.92f, 0.92f), 0.0f, 0.30f);
            Material matPlotDirt = CreateUrpMaterial("MAT_P1_PlotGravel", new Color(0.46f, 0.39f, 0.30f), 0.0f, 0.10f);
            Material matStake = CreateUrpMaterial("MAT_P1_SurveyStake", new Color(0.96f, 0.42f, 0.05f), 0.0f, 0.35f);
            Material matTape = CreateUrpMaterial("MAT_P1_PlotTape", new Color(0.96f, 0.78f, 0.08f), 0.0f, 0.30f);

            // 2. Build Reusable Prefabs from Blender Models
            GameObject playerPrefab = BuildPlayerPrefab();
            GameObject broadleafPrefab = BuildSimplePrefab("BroadleafTree", "Assets/CivilEmpire/Models/Phase1/BroadleafTree.fbx", true,
                "Oak Tree", "Environment", "Mature broadleaf tree bordering the residential construction street.", "Height: ~6.2m | Foliage: Broadleaf");
            GameObject pinePrefab = BuildSimplePrefab("PineTree", "Assets/CivilEmpire/Models/Phase1/PineTree.fbx", true,
                "Pine Tree", "Environment", "Evergreen pine along the outer site perimeter.", "Height: ~6.6m | Foliage: Conifer");
            GameObject wallPrefab = BuildSimplePrefab("BoundaryWall", "Assets/CivilEmpire/Models/Phase1/BoundaryWall.fbx", true,
                "Site Perimeter Barrier", "Safety & Boundary", "Concrete plinth with steel site hoarding and hazard stripe.", "Span: 6.0m | Height: 2.45m");
            GameObject conePrefab = BuildSimplePrefab("TrafficCone", "Assets/CivilEmpire/Models/Phase1/TrafficCone.fbx", false,
                "Safety Cone", "Site Safety", "High-visibility construction zone delineation cone.", "Height: 0.75m | Reflective band");
            GameObject signPrefab = BuildSimplePrefab("InfoSignboard", "Assets/CivilEmpire/Models/Phase1/InfoSignboard.fbx", true,
                "Site Notice Board", "Site Info", "Displays active plot ownership & zoning information.", "Steel frame | Weatherproof panel");
            GameObject housePrefab = BuildSimplePrefab("NearbyHouse", "Assets/CivilEmpire/Models/Phase1/NearbyHouse.fbx", true,
                "Oakwood Residence #102", "Neighborhood Building", "Completed two-story residential home across the avenue.", "Type: Residential | Stories: 2");
            GameObject officePrefab = BuildSimplePrefab("NearbyOffice", "Assets/CivilEmpire/Models/Phase1/NearbyOffice.fbx", true,
                "Civic Engineering Annex", "Neighborhood Building", "Commercial office building adjacent to the construction district.", "Type: Commercial | Stories: 4");
            GameObject palletPrefab = BuildSimplePrefab("MaterialPallet", "Assets/CivilEmpire/Models/Construction/MaterialPallet.fbx", true,
                "Cement Bag Pallet", "Construction Materials", "Stacked 50kg Portland cement bags staged for foundation work.", "Stock: 6 Bags (300kg) | Grade: OPC 53");
            GameObject excavatorPrefab = BuildSimplePrefab("ExcavatorProp", "Assets/CivilEmpire/Models/Vehicles/Excavator.fbx", true,
                "CAT-320 Excavator", "Heavy Machinery", "Tracked hydraulic excavator staged on the construction yard.", "Engine: 162 HP | Bucket: 1.2 m3");
            GameObject emptyPlotPrefab = BuildEmptyPlotPrefab(matPlotDirt, matStake, matTape, signPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 3. Create & Populate Playable Phase 1 Scene
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ConfigureSkyAndLighting();

            // Terrain
            GameObject terrainGo = CreateRealisticTerrain();
            terrainGo.isStatic = true;

            // Roads & Curbs
            BuildRoadNetwork(matAsphalt, matCurb, matLineYellow, matLineWhite);

            // Empty Land Plot for Player (front & center inside construction yard)
            var playerPlot = (GameObject)PrefabUtility.InstantiatePrefab(emptyPlotPrefab);
            playerPlot.name = "PlayerEmptyLandPlot";
            playerPlot.transform.position = new Vector3(0f, 0.04f, 18f);

            // Construction Site Perimeter Boundary Walls & Entrance Gate
            BuildBoundaryPerimeter(wallPrefab, conePrefab);

            // Interactive Site Staging Props (Excavator + Material Pallets + Site Entrance Sign)
            var exc = (GameObject)PrefabUtility.InstantiatePrefab(excavatorPrefab);
            exc.transform.SetPositionAndRotation(new Vector3(-16f, 0.02f, 26f), Quaternion.Euler(0f, 132f, 0f));

            var pal1 = (GameObject)PrefabUtility.InstantiatePrefab(palletPrefab);
            pal1.transform.SetPositionAndRotation(new Vector3(15f, 0.02f, 14f), Quaternion.Euler(0f, 15f, 0f));
            var pal2 = (GameObject)PrefabUtility.InstantiatePrefab(palletPrefab);
            pal2.transform.SetPositionAndRotation(new Vector3(17.2f, 0.02f, 14.5f), Quaternion.Euler(0f, -10f, 0f));

            var gateSign = (GameObject)PrefabUtility.InstantiatePrefab(signPrefab);
            gateSign.name = "SiteEntranceSignboard";
            gateSign.transform.SetPositionAndRotation(new Vector3(-6.2f, 0.02f, 4.5f), Quaternion.Euler(0f, 180f, 0f));
            gateSign.GetComponent<InteractableObject>().Configure(
                "Civil Empire Construction Gate",
                "Site Notice",
                "Welcome to Oakwood Construction Zone! Walk inside to inspect your empty land plot, staged materials, and heavy machinery.",
                "Zone: Residential | PPE Required: Hard Hat & Vest",
                4.5f);

            // Nearby Neighborhood Buildings across the street & down the avenue
            var h1 = (GameObject)PrefabUtility.InstantiatePrefab(housePrefab);
            h1.transform.SetPositionAndRotation(new Vector3(-22f, 0.0f, -18f), Quaternion.Euler(0f, 0f, 0f));
            var h2 = (GameObject)PrefabUtility.InstantiatePrefab(housePrefab);
            h2.transform.SetPositionAndRotation(new Vector3(4f, 0.0f, -18f), Quaternion.Euler(0f, 0f, 0f));
            var off1 = (GameObject)PrefabUtility.InstantiatePrefab(officePrefab);
            off1.transform.SetPositionAndRotation(new Vector3(32f, 0.0f, -20f), Quaternion.Euler(0f, -15f, 0f));
            var off2 = (GameObject)PrefabUtility.InstantiatePrefab(officePrefab);
            off2.transform.SetPositionAndRotation(new Vector3(-36f, 0.0f, 22f), Quaternion.Euler(0f, 90f, 0f));

            // Trees along street & surrounding hillside
            PlaceTrees(broadleafPrefab, pinePrefab);

            // Player Character (spawned on sidewalk facing the construction site gate & empty plot)
            var playerGo = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            playerGo.name = "PlayerCharacter";
            playerGo.transform.SetPositionAndRotation(new Vector3(0f, 0.1f, -3.5f), Quaternion.identity);

            // Main Camera + Rig + Bootstrap
            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0f, 2.8f, -9f);
            camGo.GetComponent<Camera>().farClipPlane = 450f;

            var rigGo = new GameObject("Phase1CameraRig");
            var rig = rigGo.AddComponent<Phase1CameraRig>();
            rig.BindTarget(playerGo.transform, camGo.GetComponent<Camera>());

            var bootGo = new GameObject("Phase1Bootstrap");
            var boot = bootGo.AddComponent<Phase1WorldBootstrap>();
            var soBoot = new SerializedObject(boot);
            soBoot.FindProperty("player").objectReferenceValue = playerGo.GetComponent<Phase1PlayerController>();
            soBoot.FindProperty("cameraRig").objectReferenceValue = rig;
            soBoot.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            Debug.Log($"[Phase1SceneAndPrefabBuilder] Built Phase 1 prefabs & scene at {ScenePath}");
        }

        private static GameObject BuildPlayerPrefab()
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CivilEmpire/Models/Phase1/ArticulatedEngineer.fbx");
            var root = new GameObject("EngineerPlayer");
            var cc = root.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 0.94f, 0f);
            cc.height = 1.88f;
            cc.radius = 0.36f;
            cc.stepOffset = 0.35f;

            GameObject visual = fbx != null ? (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform) : GameObject.CreatePrimitive(PrimitiveType.Capsule);
            visual.name = "VisualRig";
            if (fbx == null)
            {
                Object.DestroyImmediate(visual.GetComponent<Collider>());
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = new Vector3(0f, 0.94f, 0f);
            }

            var anim = root.AddComponent<PlayerProceduralAnimator>();
            var pc = root.AddComponent<Phase1PlayerController>();
            var soPc = new SerializedObject(pc);
            soPc.FindProperty("proceduralAnimator").objectReferenceValue = anim;
            soPc.FindProperty("visualRoot").objectReferenceValue = visual;
            soPc.ApplyModifiedPropertiesWithoutUndo();

            string path = $"{PrefabDir}/EngineerPlayer.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildSimplePrefab(string prefabName, string fbxPath, bool addCollider,
            string title, string category, string desc, string specs)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
            }
            else
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.transform.SetParent(root.transform, false);
            }

            if (addCollider && root.GetComponentInChildren<Collider>() == null)
            {
                Bounds b = CalculateBounds(root);
                var col = root.AddComponent<BoxCollider>();
                col.center = b.center - root.transform.position;
                col.size = Vector3.Max(b.size, new Vector3(0.8f, 1.0f, 0.8f));
            }

            var inter = root.AddComponent<InteractableObject>();
            inter.Configure(title, category, desc, specs, 4.5f);

            string path = $"{PrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildEmptyPlotPrefab(Material dirtMat, Material stakeMat, Material tapeMat, GameObject signPrefab)
        {
            var root = new GameObject("EmptyLandPlot");

            // Graded gravel/soil pad (22m x 22m)
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "PlotSoilPad";
            pad.transform.SetParent(root.transform, false);
            pad.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            pad.transform.localScale = new Vector3(22f, 0.06f, 22f);
            pad.GetComponent<Renderer>().sharedMaterial = dirtMat;

            // 4 Survey corner stakes + hazard perimeter tape bars
            Vector3[] corners =
            {
                new(-10.8f, 0.45f, -10.8f),
                new(10.8f, 0.45f, -10.8f),
                new(10.8f, 0.45f, 10.8f),
                new(-10.8f, 0.45f, 10.8f)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                var stake = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                stake.name = $"CornerStake_{i}";
                stake.transform.SetParent(root.transform, false);
                stake.transform.localPosition = corners[i];
                stake.transform.localScale = new Vector3(0.12f, 0.45f, 0.12f);
                stake.GetComponent<Renderer>().sharedMaterial = stakeMat;
            }

            // Tape lines on sides (leaving front entrance open)
            CreateTapeBar("Tape_North", root.transform, new Vector3(0f, 0.72f, 10.8f), new Vector3(21.6f, 0.07f, 0.05f), tapeMat);
            CreateTapeBar("Tape_West", root.transform, new Vector3(-10.8f, 0.72f, 0f), new Vector3(0.05f, 0.07f, 21.6f), tapeMat);
            CreateTapeBar("Tape_East", root.transform, new Vector3(10.8f, 0.72f, 0f), new Vector3(0.05f, 0.07f, 21.6f), tapeMat);

            // Plot Deed Signboard at front-right corner of empty plot
            var sign = (GameObject)PrefabUtility.InstantiatePrefab(signPrefab, root.transform);
            sign.name = "PlotDeedSignboard";
            sign.transform.localPosition = new Vector3(5.2f, 0f, -10.6f);
            sign.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            Object.DestroyImmediate(sign.GetComponent<InteractableObject>());

            var trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1.4f, 0f);
            trigger.size = new Vector3(22f, 2.8f, 22f);

            var inter = root.AddComponent<InteractableObject>();
            inter.Configure(
                "Player Plot #01 — Oakwood Lot",
                "Owned Empty Land Plot",
                "Your cleared and surveyed construction plot ready for architectural design and Phase 2 building.",
                "Dimensions: 22m x 22m (484 m2) | Soil: Compacted Gravel | Status: Ready",
                12.5f);

            string path = $"{PrefabDir}/EmptyLandPlot.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static void CreateTapeBar(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name;
            Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.transform.SetParent(parent, false);
            bar.transform.localPosition = pos;
            bar.transform.localScale = scale;
            bar.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static GameObject CreateRealisticTerrain()
        {
            var td = new TerrainData
            {
                heightmapResolution = 129,
                size = new Vector3(240f, 18f, 240f)
            };

            // Create flat central graded construction valley with rolling outer hills
            int res = td.heightmapResolution;
            float[,] heights = new float[res, res];
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    float wx = (x / (float)(res - 1) - 0.5f) * 240f;
                    float wz = (y / (float)(res - 1) - 0.5f) * 240f;
                    float distFromCenter = Mathf.Max(Mathf.Abs(wx) - 52f, Mathf.Abs(wz) - 48f);
                    if (distFromCenter <= 0f)
                    {
                        heights[y, x] = 0f;
                    }
                    else
                    {
                        float blend = Mathf.Clamp01(distFromCenter / 40f);
                        float hill = Mathf.PerlinNoise(wx * 0.025f + 10f, wz * 0.025f + 10f) * 0.65f;
                        heights[y, x] = blend * blend * hill;
                    }
                }
            }
            td.SetHeights(0, 0, heights);

            // Procedural Terrain Layers (Grass & Earth)
            Texture2D grassTex = CreateNoiseTexture("Phase1_GrassTex", new Color(0.24f, 0.39f, 0.18f), new Color(0.18f, 0.32f, 0.13f));
            Texture2D earthTex = CreateNoiseTexture("Phase1_EarthTex", new Color(0.45f, 0.37f, 0.27f), new Color(0.36f, 0.29f, 0.21f));

            var grassLayer = new TerrainLayer { diffuseTexture = grassTex, tileSize = new Vector2(8f, 8f) };
            var earthLayer = new TerrainLayer { diffuseTexture = earthTex, tileSize = new Vector2(6f, 6f) };
            AssetDatabase.CreateAsset(grassLayer, $"{MatDir}/TerrainGrassLayer.terrainlayer");
            AssetDatabase.CreateAsset(earthLayer, $"{MatDir}/TerrainEarthLayer.terrainlayer");
            td.terrainLayers = new[] { grassLayer, earthLayer };

            // Paint construction yard earth vs outer grass
            int alphaRes = td.alphamapResolution;
            float[,,] splat = new float[alphaRes, alphaRes, 2];
            for (int y = 0; y < alphaRes; y++)
            {
                for (int x = 0; x < alphaRes; x++)
                {
                    float wx = (x / (float)(alphaRes - 1) - 0.5f) * 240f;
                    float wz = (y / (float)(alphaRes - 1) - 0.5f) * 240f;
                    bool inYard = wx >= -26f && wx <= 26f && wz >= 3f && wz <= 43f;
                    splat[y, x, 0] = inYard ? 0.12f : 0.94f;
                    splat[y, x, 1] = inYard ? 0.88f : 0.06f;
                }
            }
            td.SetAlphamaps(0, 0, splat);

            AssetDatabase.CreateAsset(td, TerrainAssetPath);
            var terrainGo = Terrain.CreateTerrainGameObject(td);
            terrainGo.name = "CityTerrain";
            terrainGo.transform.position = new Vector3(-120f, 0f, -120f);
            return terrainGo;
        }

        private static Texture2D CreateNoiseTexture(string name, Color a, Color b)
        {
            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float n = Mathf.PerlinNoise(x * 0.14f, y * 0.14f);
                    tex.SetPixel(x, y, Color.Lerp(a, b, n));
                }
            }
            tex.Apply();
            string path = $"{MatDir}/{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void BuildRoadNetwork(Material asphalt, Material curb, Material yellowLine, Material whiteLine)
        {
            var roadRoot = new GameObject("RoadNetwork");

            // Main East-West Street in front of the construction site (Z = -6.5)
            CreateRoadBlock("MainRoad_EW", roadRoot.transform, new Vector3(0f, 0.02f, -6.5f), new Vector3(160f, 0.04f, 10f), asphalt);
            CreateRoadBlock("Sidewalk_North", roadRoot.transform, new Vector3(0f, 0.06f, -0.5f), new Vector3(160f, 0.12f, 2.2f), curb);
            CreateRoadBlock("Sidewalk_South", roadRoot.transform, new Vector3(0f, 0.06f, -12.5f), new Vector3(160f, 0.12f, 2.2f), curb);
            CreateRoadBlock("CenterLine_EW", roadRoot.transform, new Vector3(0f, 0.045f, -6.5f), new Vector3(155f, 0.01f, 0.24f), yellowLine);

            // Side Road East (X = 34)
            CreateRoadBlock("SideRoad_NS", roadRoot.transform, new Vector3(34f, 0.018f, 24f), new Vector3(9f, 0.04f, 95f), asphalt);
            CreateRoadBlock("CenterLine_NS", roadRoot.transform, new Vector3(34f, 0.042f, 24f), new Vector3(0.22f, 0.01f, 90f), yellowLine);

            // Crosswalk stripes near entrance
            for (int i = -3; i <= 3; i++)
            {
                CreateRoadBlock($"Crosswalk_{i}", roadRoot.transform, new Vector3(i * 1.2f, 0.046f, -3.5f), new Vector3(0.55f, 0.01f, 2.2f), whiteLine);
            }
        }

        private static void BuildBoundaryPerimeter(GameObject wallPrefab, GameObject conePrefab)
        {
            var root = new GameObject("ConstructionBoundary");
            // North back wall (Z = 42, X from -21 to +21)
            for (float x = -21f; x <= 21f; x += 6f)
            {
                var w = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, root.transform);
                w.transform.SetPositionAndRotation(new Vector3(x, 0f, 42f), Quaternion.identity);
            }
            // West & East side walls (X = -24, X = +24, Z from 6 to 39)
            for (float z = 6f; z <= 36f; z += 6f)
            {
                var wl = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, root.transform);
                wl.transform.SetPositionAndRotation(new Vector3(-24f, 0f, z), Quaternion.Euler(0f, 90f, 0f));
                var wr = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, root.transform);
                wr.transform.SetPositionAndRotation(new Vector3(24f, 0f, z), Quaternion.Euler(0f, 90f, 0f));
            }
            // Front wall leaving 10m central gate opening (-5 to +5)
            foreach (float x in new[] { -21f, -15f, -9f, 9f, 15f, 21f })
            {
                var wf = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, root.transform);
                wf.transform.SetPositionAndRotation(new Vector3(x, 0f, 3f), Quaternion.identity);
            }

            // Cones flanking gate entrance & plot driveway
            foreach (Vector3 cp in new[]
            {
                new Vector3(-4.5f, 0.02f, 2.5f),
                new Vector3(4.5f, 0.02f, 2.5f),
                new Vector3(-4.5f, 0.02f, 6.5f),
                new Vector3(4.5f, 0.02f, 6.5f)
            })
            {
                var c = (GameObject)PrefabUtility.InstantiatePrefab(conePrefab, root.transform);
                c.transform.position = cp;
            }
        }

        private static void PlaceTrees(GameObject broadleaf, GameObject pine)
        {
            var root = new GameObject("EnvironmentTrees");
            Vector3[] broadPositions =
            {
                new(-14f, 0f, -14.5f),
                new(-32f, 0f, -14.5f),
                new(16f, 0f, -14.5f),
                new(-28f, 0f, 4f),
                new(-30f, 0f, 36f),
                new(28f, 0f, 38f)
            };
            for (int i = 0; i < broadPositions.Length; i++)
            {
                var t = (GameObject)PrefabUtility.InstantiatePrefab(broadleaf, root.transform);
                t.transform.SetPositionAndRotation(broadPositions[i], Quaternion.Euler(0f, i * 47f, 0f));
            }

            Vector3[] pinePositions =
            {
                new(-42f, 0f, 48f),
                new(-18f, 0f, 52f),
                new(14f, 0f, 50f),
                new(44f, 0f, 46f),
                new(46f, 0f, 10f),
                new(-45f, 0f, -26f)
            };
            for (int i = 0; i < pinePositions.Length; i++)
            {
                var t = (GameObject)PrefabUtility.InstantiatePrefab(pine, root.transform);
                t.transform.SetPositionAndRotation(pinePositions[i], Quaternion.Euler(0f, i * 63f, 0f));
            }
        }

        private static void ConfigureSkyAndLighting()
        {
            var sunGo = new GameObject("Sun Light", typeof(Light));
            var sun = sunGo.GetComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.35f;
            sun.color = new Color(1.0f, 0.95f, 0.87f);
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.78f;
            sunGo.transform.rotation = Quaternion.Euler(46f, -38f, 0f);
            RenderSettings.sun = sun;

            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                var skyMat = new Material(skyShader);
                skyMat.SetFloat("_SunSize", 0.04f);
                skyMat.SetFloat("_AtmosphereThickness", 0.95f);
                skyMat.SetColor("_SkyTint", new Color(0.38f, 0.58f, 0.86f));
                skyMat.SetColor("_GroundColor", new Color(0.34f, 0.36f, 0.32f));
                skyMat.SetFloat("_Exposure", 1.15f);
                AssetDatabase.CreateAsset(skyMat, $"{MatDir}/Phase1_ProceduralSky.mat");
                RenderSettings.skybox = skyMat;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.70f, 0.88f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.65f, 0.68f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.28f, 0.24f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0028f;
            RenderSettings.fogColor = new Color(0.72f, 0.82f, 0.92f);

            var volProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/DefaultVolumeProfile.asset");
            if (volProfile != null)
            {
                var volGo = new GameObject("Global Volume", typeof(Volume));
                var vol = volGo.GetComponent<Volume>();
                vol.isGlobal = true;
                vol.sharedProfile = volProfile;
            }
        }

        private static Material CreateUrpMaterial(string matName, Color color, float metallic, float smoothness)
        {
            string path = $"{MatDir}/{matName}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void CreateRoadBlock(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.isStatic = true;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static Bounds CalculateBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        private static void EnsureDir(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }
    }
}
