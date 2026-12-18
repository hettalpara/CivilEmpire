using CivilEmpire.Ads;
using CivilEmpire.Architecture;
using CivilEmpire.Banking;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Modes;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Player;
using CivilEmpire.Property;
using CivilEmpire.UI;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.World
{
    /// <summary>
    /// Ensures CivilCity has all required managers, 3-zone city geometry, 9 interactive land plots,
    /// vehicles, player avatar, and HUD whether launched directly from Boot or CivilCity scene.
    /// </summary>
    public sealed class CityWorldBootstrap : MonoBehaviour
    {
        [Header("Optional Blender FBX Prefabs")]
        [SerializeField] private GameObject workerAvatarPrefab;
        [SerializeField] private GameObject excavatorPrefab;
        [SerializeField] private GameObject concreteMixerPrefab;
        [SerializeField] private GameObject dumpTruckPrefab;
        [SerializeField] private GameObject towerCranePrefab;
        [SerializeField] private GameObject cityHallPrefab;
        [SerializeField] private GameObject bankBuildingPrefab;
        [SerializeField] private GameObject supplyDepotPrefab;
        [SerializeField] private GameObject streetLampPrefab;

        private void Awake()
        {
            EnsureManagers();
            EnsureCityEnvironment();
        }

        public void EnsureManagers()
        {
            EnsureSingleton<GraphicsQualityService>("GameSystems");
            EnsureSingleton<PlayerEconomyManager>("GameSystems");
            EnsureSingleton<CityWorldManager>("GameSystems");
            EnsureSingleton<LandManager>("GameSystems");
            EnsureSingleton<BankingManager>("GameSystems");
            EnsureSingleton<MaterialsMarketManager>("GameSystems");
            EnsureSingleton<DeliveryLogisticsController>("GameSystems");
            EnsureSingleton<WorkerManager>("GameSystems");
            EnsureSingleton<PermitInspectionManager>("GameSystems");
            EnsureSingleton<ConstructionProjectManager>("GameSystems");
            EnsureSingleton<CoopConstructionManager>("GameSystems");
            EnsureSingleton<PropertyPortfolioManager>("GameSystems");
            EnsureSingleton<VehicleFleetManager>("GameSystems");
            EnsureSingleton<BackendApiClient>("GameSystems");
            EnsureSingleton<OnlineAuthService>("GameSystems");
            EnsureSingleton<MultiplayerManager>("GameSystems");
            EnsureSingleton<NetworkPlayerSyncController>("GameSystems");
            EnsureSingleton<OnlineJobsMarketplaceService>("GameSystems");
            EnsureSingleton<PlayerTradingService>("GameSystems");
            EnsureSingleton<SocialAndCompanyService>("GameSystems");
            EnsureSingleton<RewardedAdsService>("GameSystems");
            EnsureSingleton<GameSessionCoordinator>("GameSystems");
            EnsureSingleton<CivilEmpireHUD>("GameUI");
        }

        public void EnsureCityEnvironment()
        {
            if (GameObject.Find("CityTerrainRoot") == null)
            {
                BuildRoadsAndGround();
                BuildDistrictPlots();
                BuildLandmarks();
                BuildVehicles();
            }

            if (GameObject.Find("BankBranchLobby") == null)
            {
                var lm = GameObject.Find("CityLandmarks") ?? new GameObject("CityLandmarks");
                BuildBankBranchLobby(lm.transform);
            }
            if (GameObject.Find("MunicipalGovernmentOffice") == null)
            {
                var lm = GameObject.Find("CityLandmarks") ?? new GameObject("CityLandmarks");
                BuildMunicipalGovernmentOffice(lm.transform);
            }

            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player == null)
            {
                player = SpawnPlayer();
            }

            CameraRigController rig = FindAnyObjectByType<CameraRigController>();
            if (rig == null)
            {
                var cam = Camera.main;
                if (cam == null)
                {
                    var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                    camGo.tag = "MainCamera";
                    cam = camGo.GetComponent<Camera>();
                }
                var rigGo = new GameObject("CameraRig");
                rig = rigGo.AddComponent<CameraRigController>();
                rig.BindTarget(player.transform, cam);
            }
            else
            {
                rig.BindTarget(player.transform, Camera.main);
            }

            var landMgr = FindAnyObjectByType<LandManager>();
            if (landMgr != null) landMgr.RefreshScenePlots();
            var fleetMgr = FindAnyObjectByType<VehicleFleetManager>();
            if (fleetMgr != null) fleetMgr.RefreshSceneFleet();
        }

        private void BuildRoadsAndGround()
        {
            var root = new GameObject("CityTerrainRoot");

            // Main city base
            CreateBox("CityGround", root.transform, new Vector3(0, -0.25f, 0), new Vector3(260, 0.5f, 260), new Color(0.24f, 0.34f, 0.22f));
            // Paved avenue crossroad
            CreateBox("MainAvenueNS", root.transform, new Vector3(0, 0.01f, 0), new Vector3(14, 0.04f, 240), new Color(0.16f, 0.17f, 0.19f));
            CreateBox("MainAvenueEW", root.transform, new Vector3(0, 0.012f, 0), new Vector3(240, 0.04f, 14), new Color(0.16f, 0.17f, 0.19f));
            // Center dashed stripe
            CreateBox("LaneStripeEW", root.transform, new Vector3(0, 0.035f, 0), new Vector3(230, 0.01f, 0.35f), new Color(0.92f, 0.78f, 0.18f));
            CreateBox("LaneStripeNS", root.transform, new Vector3(0, 0.035f, 0), new Vector3(0.35f, 0.01f, 230), new Color(0.92f, 0.78f, 0.18f));

            // Street lamps along main boulevard
            for (int i = -80; i <= 80; i += 40)
            {
                if (Mathf.Abs(i) < 15) continue;
                SpawnVisualOrBox(streetLampPrefab, "StreetLamp", root.transform, new Vector3(i, 0, 8.5f), Vector3.zero, new Vector3(0.25f, 5f, 0.25f), Color.gray);
                SpawnVisualOrBox(streetLampPrefab, "StreetLamp", root.transform, new Vector3(-8.5f, 0, i), new Vector3(0, 90, 0), new Vector3(0.25f, 5f, 0.25f), Color.gray);
            }
        }

        private void BuildDistrictPlots()
        {
            var plotsRoot = new GameObject("CityPlotsRoot");
            // 3 Residential Plots (West-North)
            CreatePlot(plotsRoot.transform, "PLOT-RES-01", "Oakwood Lot 01", "Oakwood Residential District", ZoneType.Residential, new Vector3(-24, 0, 22), new Vector2(22, 22), 3, 42000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-RES-02", "Oakwood Lot 02", "Oakwood Residential District", ZoneType.Residential, new Vector3(-48, 0, 22), new Vector2(24, 22), 4, 48000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-RES-03", "Oakwood Villa Lot", "Oakwood Residential District", ZoneType.Residential, new Vector3(-24, 0, 46), new Vector2(26, 24), 4, 54000, PlotOwnershipStatus.Available);

            // 3 Commercial Plots (East-North)
            CreatePlot(plotsRoot.transform, "PLOT-COM-01", "Metro Plaza 01", "Metro Commercial Plaza", ZoneType.Commercial, new Vector3(24, 0, 22), new Vector2(22, 22), 8, 86000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-COM-02", "Metro Tower Site", "Metro Commercial Plaza", ZoneType.Commercial, new Vector3(48, 0, 22), new Vector2(28, 24), 10, 115000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-COM-03", "Harbor Retail Lot", "Metro Commercial Plaza", ZoneType.Commercial, new Vector3(24, 0, 46), new Vector2(22, 22), 6, 78000, PlotOwnershipStatus.Available);

            // 3 Industrial Plots (South)
            CreatePlot(plotsRoot.transform, "PLOT-IND-01", "Ironworks Yard 01", "Ironworks Industrial Park", ZoneType.Industrial, new Vector3(-36, 0, -38), new Vector2(24, 22), 3, 62000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-IND-02", "Logistics Hub 02", "Ironworks Industrial Park", ZoneType.Industrial, new Vector3(24, 0, -38), new Vector2(26, 22), 3, 68000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-IND-03", "Foundry Depot 03", "Ironworks Industrial Park", ZoneType.Industrial, new Vector3(48, 0, -38), new Vector2(24, 24), 3, 74000, PlotOwnershipStatus.Reserved, "city-tender", "Municipal Tender");

            // 2 Agricultural Plots
            CreatePlot(plotsRoot.transform, "PLOT-AGR-01", "Greenbelt Farm Lot 01", "Greenbelt Agricultural Belt", ZoneType.Agricultural, new Vector3(-88, 0, -24), new Vector2(26, 24), 2, 32000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-AGR-02", "Riverbend Orchard 02", "Greenbelt Agricultural Belt", ZoneType.Agricultural, new Vector3(-88, 0, -50), new Vector2(24, 24), 2, 36000, PlotOwnershipStatus.Owned, "rival-corp-01", "Apex Rival Holdings");

            // 2 Mixed-Use Plots
            CreatePlot(plotsRoot.transform, "PLOT-MIX-01", "Crosstown Commons 01", "Crosstown Mixed-Use Corridor", ZoneType.MixedUse, new Vector3(88, 0, -24), new Vector2(24, 22), 6, 69000, PlotOwnershipStatus.Available);
            CreatePlot(plotsRoot.transform, "PLOT-MIX-02", "Civic Transit Reserve", "Crosstown Mixed-Use Corridor", ZoneType.MixedUse, new Vector3(88, 0, -50), new Vector2(22, 22), 6, 82000, PlotOwnershipStatus.Unavailable);
        }

        private void CreatePlot(Transform parent, string id, string title, string district, ZoneType zone, Vector3 pos,
            Vector2 dims, int maxFloors, double price, PlotOwnershipStatus status, string ownerId = "", string ownerName = "")
        {
            var go = new GameObject(id);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "PlotPad";
            pad.transform.SetParent(go.transform, false);
            pad.transform.localPosition = new Vector3(0, 0.04f, 0);
            pad.transform.localScale = new Vector3(dims.x, 0.08f, dims.y);

            var trigger = go.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0, 1.5f, 0);
            trigger.size = new Vector3(dims.x, 3f, dims.y);

            var plot = go.AddComponent<LandPlot>();
            plot.ConfigureDetailed(id, title, district, zone, dims, maxFloors, price, price, status, ownerId, ownerName,
                "Paved City Boulevard Frontage", $"Max {maxFloors} floors • {zone} code", pad.GetComponent<Renderer>());
            go.AddComponent<ConstructionSite>();
            go.AddComponent<SiteWorkerCrewController>();
            go.AddComponent<Blueprint3DPreviewer>();
        }

        private void BuildLandmarks()
        {
            var root = new GameObject("CityLandmarks");
            SpawnVisualOrBox(cityHallPrefab, "CityHall_Permits", root.transform, new Vector3(0, 0, 88), new Vector3(0, 180, 0), new Vector3(16, 10, 12), new Color(0.84f, 0.83f, 0.80f));
            SpawnVisualOrBox(bankBuildingPrefab, "ApexBank_HQ", root.transform, new Vector3(20, 0, -16), Vector3.zero, new Vector3(14, 12, 10), new Color(0.25f, 0.42f, 0.58f));
            SpawnVisualOrBox(supplyDepotPrefab, "MaterialsSupplyDepot", root.transform, new Vector3(-20, 0, -16), Vector3.zero, new Vector3(16, 6, 12), new Color(0.75f, 0.42f, 0.16f));
            BuildBankBranchLobby(root.transform);
            BuildMunicipalGovernmentOffice(root.transform);
        }

        private static void BuildMunicipalGovernmentOffice(Transform landmarksRoot)
        {
            var office = new GameObject("MunicipalGovernmentOffice");
            office.transform.SetParent(landmarksRoot, false);
            office.transform.position = new Vector3(0f, 0.02f, 75.5f);

            // Municipal limestone courtyard pavilion & awning trim in front of CityHall_Permits
            CreateBox("MunicipalFloor", office.transform, new Vector3(0, 0.04f, 0), new Vector3(16.5f, 0.08f, 8.0f), new Color(0.84f, 0.82f, 0.78f));
            CreateBox("MunicipalCanopy", office.transform, new Vector3(0, 3.35f, -3.4f), new Vector3(15.6f, 0.48f, 0.55f), new Color(0.12f, 0.22f, 0.38f));

            SpawnResourcePropOrBox("Government/PFB_GovtDocumentCounter", "DocumentCounter", office.transform, new Vector3(-4.5f, 0.08f, 1.4f), new Vector3(3.6f, 1.1f, 1.0f), new Color(0.44f, 0.25f, 0.12f));
            SpawnResourcePropOrBox("Government/PFB_GovtWorkstationDesk", "PlanningWorkstation", office.transform, new Vector3(0.4f, 0.08f, 1.4f), new Vector3(2.2f, 0.8f, 1.0f), new Color(0.44f, 0.25f, 0.12f));
            SpawnResourcePropOrBox("Government/PFB_GovtWaitingBenchKiosk", "WaitingAreaAndKiosk", office.transform, new Vector3(4.8f, 0.08f, -1.2f), new Vector3(2.8f, 1.1f, 0.9f), new Color(0.15f, 0.24f, 0.36f));
            SpawnResourcePropOrBox("Government/PFB_GovtSignagePylon", "GovernmentSignagePylon", office.transform, new Vector3(-6.8f, 0.08f, -2.8f), new Vector3(1.4f, 2.8f, 0.4f), new Color(0.14f, 0.22f, 0.36f));

            SpawnGovtNpc("Government/PFB_GovtNPC_CityPlanner", GovernmentOfficerRole.CityPlanningOfficer, "Arthur Pendelton", "dept_urban_planning",
                "Welcome to Urban Planning! Submit blueprints for zoning and building permit approval.", office.transform, new Vector3(-1.4f, 0.08f, 2.2f));
            SpawnGovtNpc("Government/PFB_GovtNPC_BuildingInspector", GovernmentOfficerRole.BuildingInspector, "Marcus Sterling", "dept_building_permission",
                "Building Inspector Desk: schedule foundation, rebar, structural, and completion inspections.", office.transform, new Vector3(0.4f, 0.08f, 2.2f));
            SpawnGovtNpc("Government/PFB_GovtNPC_ZoningOfficer", GovernmentOfficerRole.ZoningOfficer, "Devon Brooks", "dept_land_zoning",
                "Zoning Desk: check setbacks, FAR/FSI, height limits, and plot road coverage.", office.transform, new Vector3(-4.5f, 0.08f, 2.3f));
            SpawnGovtNpc("Government/PFB_GovtNPC_FireInspector", GovernmentOfficerRole.FireSafetyInspector, "Chief Lucas Hale", "dept_fire_safety",
                "Fire Safety Inspection: ensuring proper egress, stairways, and fire tender clearance.", office.transform, new Vector3(2.8f, 0.08f, 1.9f));
            SpawnGovtNpc("Government/PFB_GovtNPC_EnvironmentalOfficer", GovernmentOfficerRole.EnvironmentalOfficer, "Dr. Aria Lin", "dept_environmental",
                "Environmental Dept: reviewing permeable yard cover, stormwater & industrial buffers.", office.transform, new Vector3(5.0f, 0.08f, 1.7f));
            SpawnGovtNpc("Government/PFB_GovtNPC_MunicipalOfficer", GovernmentOfficerRole.MunicipalOfficer, "Nora Alvarez", "dept_municipal_inspection",
                "Municipal Counter: resolve violations, pay fines & receive your Occupancy Certificate.", office.transform, new Vector3(-5.8f, 0.08f, 0.2f));
        }

        private static void SpawnGovtNpc(string resPath, GovernmentOfficerRole role, string officerName, string deptId, string greeting, Transform parent, Vector3 localPos)
        {
            var prefab = Resources.Load<GameObject>(resPath);
            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, parent);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.SetParent(parent, false);
                go.transform.localScale = new Vector3(0.55f, 0.9f, 0.55f);
            }
            go.name = $"GovtOfficer_{role}";
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            var npc = go.GetComponent<GovernmentOfficerNpc>() ?? go.AddComponent<GovernmentOfficerNpc>();
            npc.Configure(role, officerName, deptId, greeting);
        }

        private static void BuildBankBranchLobby(Transform landmarksRoot)
        {
            var lobby = new GameObject("BankBranchLobby");
            lobby.transform.SetParent(landmarksRoot, false);
            lobby.transform.position = new Vector3(20f, 0.02f, -4.5f);

            // Polished marble banking pavilion floor & glass awning posts
            CreateBox("LobbyFloor", lobby.transform, new Vector3(0, 0.04f, 0), new Vector3(12f, 0.08f, 6.5f), new Color(0.86f, 0.85f, 0.82f));
            CreateBox("LobbyHeader", lobby.transform, new Vector3(0, 3.2f, -2.8f), new Vector3(11.6f, 0.45f, 0.5f), new Color(0.14f, 0.24f, 0.42f));

            SpawnResourcePropOrBox("Banking/PFB_BankLobbyBooth", "ReceptionBooth", lobby.transform, new Vector3(-3.6f, 0.08f, 0.8f), new Vector3(2.2f, 1.1f, 0.9f), new Color(0.88f, 0.86f, 0.82f));
            SpawnResourcePropOrBox("Banking/PFB_BankLoanDesk", "LoanOfficerDesk", lobby.transform, new Vector3(0f, 0.08f, 1.1f), new Vector3(2.0f, 0.8f, 1.0f), new Color(0.36f, 0.18f, 0.10f));
            SpawnResourcePropOrBox("Banking/PFB_BankTellerCounter", "TellerCounter", lobby.transform, new Vector3(3.8f, 0.08f, 1.0f), new Vector3(3.2f, 1.1f, 0.9f), new Color(0.36f, 0.18f, 0.10f));

            SpawnBankNpc("Banking/PFB_BankNPC_Receptionist", BankNpcRole.Receptionist, "Sophia Lane", "Welcome to Apex Civic Bank! Let me help you navigate loans, statements & expansion.", lobby.transform, new Vector3(-3.6f, 0.08f, 1.7f));
            SpawnBankNpc("Banking/PFB_BankNPC_LoanOfficer", BankNpcRole.LoanOfficer, "Evelyn Brooks", "Hello! Submit a Land, Construction, or Equipment loan application with me anytime.", lobby.transform, new Vector3(0f, 0.08f, 2.0f));
            SpawnBankNpc("Banking/PFB_BankNPC_Manager", BankNpcRole.BankManager, "Victor Sterling", "Good day. Speak with me regarding rejected applications or Prime credit upgrades.", lobby.transform, new Vector3(1.6f, 0.08f, -0.4f));
            SpawnBankNpc("Banking/PFB_BankNPC_Cashier", BankNpcRole.Cashier, "Daniel Choi", "Cashier desk ready for EMI repayments, partial prepayments, and early loan closure.", lobby.transform, new Vector3(3.8f, 0.08f, 1.9f));
        }

        private static void SpawnResourcePropOrBox(string resPath, string goName, Transform parent, Vector3 localPos, Vector3 boxSize, Color col)
        {
            var prefab = Resources.Load<GameObject>(resPath);
            if (prefab != null)
            {
                var inst = Instantiate(prefab, parent);
                inst.name = goName;
                inst.transform.localPosition = localPos;
                inst.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            }
            else
            {
                CreateBox(goName, parent, localPos + Vector3.up * (boxSize.y * 0.5f), boxSize, col);
            }
        }

        private static void SpawnBankNpc(string resPath, BankNpcRole role, string npcName, string greeting, Transform parent, Vector3 localPos)
        {
            var prefab = Resources.Load<GameObject>(resPath);
            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, parent);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.SetParent(parent, false);
                go.transform.localScale = new Vector3(0.55f, 0.9f, 0.55f);
            }
            go.name = $"BankStaff_{role}";
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            var npc = go.GetComponent<BankStaffNpc>() ?? go.AddComponent<BankStaffNpc>();
            npc.Configure(role, npcName, "apex_civic", greeting);
        }

        private void BuildVehicles()
        {
            var root = new GameObject("VehiclesRoot");
            SpawnVehicle(excavatorPrefab, VehicleType.Excavator, "CAT-320 Excavator", 38000, true, root.transform, new Vector3(-14, 0, 12), new Color(0.92f, 0.68f, 0.05f));
            SpawnVehicle(concreteMixerPrefab, VehicleType.ConcreteMixer, "Titan 6x4 Concrete Mixer", 44000, false, root.transform, new Vector3(14, 0, 12), new Color(0.90f, 0.36f, 0.06f));
            SpawnVehicle(dumpTruckPrefab, VehicleType.DumpTruck, "HaulMaster Dump Truck", 34000, false, root.transform, new Vector3(-14, 0, -10), new Color(0.86f, 0.62f, 0.08f));
            SpawnVehicle(towerCranePrefab, VehicleType.TowerCrane, "Liebherr SkyCrane 180", 82000, false, root.transform, new Vector3(52, 0, 12), new Color(0.94f, 0.72f, 0.06f));
        }

        private void SpawnVehicle(GameObject prefab, VehicleType type, string title, double price, bool owned, Transform parent, Vector3 pos, Color fallbackColor)
        {
            GameObject go;
            if (prefab != null)
            {
                go = new GameObject(title);
                go.transform.SetParent(parent, false);
                go.transform.position = pos;
                var model = Instantiate(prefab, go.transform);
                model.name = "Model";
            }
            else
            {
                go = CreateBox(title, parent, pos + Vector3.up * 1.1f, new Vector3(2.4f, 2.2f, 4.8f), fallbackColor);
            }

            go.name = title;
            if (go.GetComponentInChildren<Collider>() == null)
            {
                var box = go.AddComponent<BoxCollider>();
                box.center = new Vector3(0, 1.2f, 0);
                box.size = new Vector3(2.6f, 2.4f, 5.2f);
            }
            var veh = go.AddComponent<ConstructionVehicle>();
            veh.Configure(type, title, price, owned);
        }

        private PlayerController SpawnPlayer()
        {
            var go = new GameObject("PlayerAvatar");
            go.transform.position = new Vector3(0, 0.1f, 8f);
            var cc = go.AddComponent<CharacterController>();
            cc.center = new Vector3(0, 0.95f, 0);
            cc.height = 1.85f;
            cc.radius = 0.36f;

            if (workerAvatarPrefab != null)
            {
                var visual = Instantiate(workerAvatarPrefab, go.transform);
                visual.name = "Visual";
            }
            else
            {
                var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                cap.name = "Visual";
                Destroy(cap.GetComponent<Collider>());
                cap.transform.SetParent(go.transform, false);
                cap.transform.localPosition = new Vector3(0, 0.95f, 0);
            }

            go.AddComponent<PlayerAnimatorBridge>();
            return go.AddComponent<PlayerController>();
        }

        private static GameObject SpawnVisualOrBox(GameObject prefab, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 fallbackScale, Color fallbackColor)
        {
            if (prefab != null)
            {
                var holder = new GameObject(name);
                holder.transform.SetParent(parent, false);
                holder.transform.SetPositionAndRotation(pos, Quaternion.Euler(euler));
                var inst = Instantiate(prefab, holder.transform);
                inst.name = "Model";
                return holder;
            }
            return CreateBox(name, parent, pos + Vector3.up * (fallbackScale.y * 0.5f), fallbackScale, fallbackColor);
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 pos, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                r.sharedMaterial = new Material(sh) { color = color };
            }
            return go;
        }

        private static T EnsureSingleton<T>(string hostName) where T : Component
        {
            T existing = FindAnyObjectByType<T>();
            if (existing != null) return existing;
            GameObject host = GameObject.Find(hostName) ?? new GameObject(hostName);
            return host.AddComponent<T>();
        }
    }
}
