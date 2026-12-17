using System.Collections.Generic;
using System.IO;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.Phase1;
using CivilEmpire.Player;
using CivilEmpire.Vehicles;
using CivilEmpire.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CivilEmpire.Editor
{
    /// <summary>
    /// Builds PBR URP materials & procedural textures, creates collider-equipped reusable City/Construction
    /// prefabs from Blender FBX models, and generates both playable Civil Empire scenes:
    /// Phase1_ConstructionSite.unity and CivilCity.unity.
    /// </summary>
    public static class CivilEmpireCityBuilder
    {
        private const string CityMatDir = "Assets/CivilEmpire/Materials/City";
        private const string CityTexDir = "Assets/CivilEmpire/Materials/City/Textures";
        private const string CityPrefabDir = "Assets/CivilEmpire/Prefabs/City";
        private const string LandPrefabDir = "Assets/CivilEmpire/Prefabs/Land";
        private const string ArchPrefabDir = "Assets/CivilEmpire/Prefabs/Architecture";
        private const string ArchResPrefabDir = "Assets/CivilEmpire/Resources/Architecture";
        private const string ConstrResPrefabDir = "Assets/CivilEmpire/Resources/Construction";
        private const string Phase1PrefabDir = "Assets/CivilEmpire/Prefabs/Phase1";
        private const string Phase1MatDir = "Assets/CivilEmpire/Materials/Phase1";

        private const string Phase1ScenePath = "Assets/CivilEmpire/Scenes/Phase1_ConstructionSite.unity";
        private const string CivilCityScenePath = "Assets/CivilEmpire/Scenes/CivilCity.unity";
        private const string Phase1TerrainPath = "Assets/CivilEmpire/Scenes/Phase1_TerrainData.asset";
        private const string CivilCityTerrainPath = "Assets/CivilEmpire/Scenes/CivilCity_TerrainData.asset";

        [MenuItem("CivilEmpire/City Pipeline/1. Build All PBR Materials & Prefabs")]
        public static void BuildMaterialsAndPrefabs()
        {
            EnsureDir(CityMatDir);
            EnsureDir(CityTexDir);
            EnsureDir(CityPrefabDir);
            EnsureDir(LandPrefabDir);
            EnsureDir(ArchPrefabDir);
            EnsureDir(ArchResPrefabDir);
            EnsureDir(ConstrResPrefabDir);
            EnsureDir(Phase1PrefabDir);
            EnsureDir(Phase1MatDir);

            // Generate subtle tileable PBR detail textures
            var texAsphalt = CreateTileTexture("TEX_Asphalt", new Color(0.15f, 0.16f, 0.18f), new Color(0.11f, 0.12f, 0.13f), 0.35f, false);
            var texConcrete = CreateTileTexture("TEX_Concrete", new Color(0.66f, 0.65f, 0.62f), new Color(0.58f, 0.57f, 0.54f), 0.18f, false);
            var texBrick = CreateBrickTexture("TEX_Brick", new Color(0.64f, 0.35f, 0.25f), new Color(0.50f, 0.27f, 0.20f), new Color(0.76f, 0.73f, 0.68f));
            var texStucco = CreateTileTexture("TEX_Stucco", new Color(0.88f, 0.84f, 0.76f), new Color(0.80f, 0.76f, 0.68f), 0.25f, false);
            var texMetal = CreateCorrugatedTexture("TEX_CorrugatedMetal", new Color(0.42f, 0.48f, 0.54f), new Color(0.32f, 0.38f, 0.44f));
            var texGravel = CreateTileTexture("TEX_Gravel", new Color(0.48f, 0.41f, 0.32f), new Color(0.36f, 0.30f, 0.23f), 0.40f, false);
            var texRoof = CreateTileTexture("TEX_RoofSlate", new Color(0.22f, 0.24f, 0.28f), new Color(0.17f, 0.19f, 0.22f), 0.28f, false);
            var texWood = CreateWoodTexture("TEX_Wood", new Color(0.56f, 0.38f, 0.22f), new Color(0.44f, 0.28f, 0.15f));

            // Create/Update shared URP Lit PBR Materials
            var pbrMap = new Dictionary<string, Material>
            {
                ["MAT_RoadAsphalt"] = CreatePbrMaterial("MAT_City_Asphalt", Color.white, texAsphalt, 0.0f, 0.18f),
                ["MAT_SidewalkConc"] = CreatePbrMaterial("MAT_City_Sidewalk", Color.white, texConcrete, 0.0f, 0.24f),
                ["MAT_CurbStone"] = CreatePbrMaterial("MAT_City_Curb", new Color(0.84f, 0.84f, 0.82f), texConcrete, 0.0f, 0.22f),
                ["MAT_HouseConcrete"] = CreatePbrMaterial("MAT_City_Concrete", new Color(0.86f, 0.86f, 0.84f), texConcrete, 0.0f, 0.20f),
                ["MAT_AptConcrete"] = CreatePbrMaterial("MAT_City_AptConcrete", new Color(0.92f, 0.92f, 0.90f), texConcrete, 0.0f, 0.22f),
                ["MAT_IndConcrete"] = CreatePbrMaterial("MAT_City_IndConcrete", new Color(0.84f, 0.84f, 0.82f), texConcrete, 0.0f, 0.18f),
                ["MAT_ComStone"] = CreatePbrMaterial("MAT_City_ComStone", new Color(0.96f, 0.94f, 0.90f), texConcrete, 0.0f, 0.28f),
                ["MAT_HouseBrick"] = CreatePbrMaterial("MAT_City_HouseBrick", Color.white, texBrick, 0.0f, 0.22f),
                ["MAT_AptBrick"] = CreatePbrMaterial("MAT_City_AptBrick", new Color(0.92f, 0.90f, 0.88f), texBrick, 0.0f, 0.24f),
                ["MAT_HouseStucco"] = CreatePbrMaterial("MAT_City_Stucco", Color.white, texStucco, 0.0f, 0.22f),
                ["MAT_HouseRoofSlate"] = CreatePbrMaterial("MAT_City_RoofSlate", Color.white, texRoof, 0.05f, 0.32f),
                ["MAT_IndSiding"] = CreatePbrMaterial("MAT_City_IndSiding", Color.white, texMetal, 0.50f, 0.48f),
                ["MAT_PlotGravel"] = CreatePbrMaterial("MAT_City_PlotGravel", Color.white, texGravel, 0.0f, 0.12f),
                ["MAT_WoodDoor"] = CreatePbrMaterial("MAT_City_WoodDoor", new Color(0.75f, 0.55f, 0.42f), texWood, 0.0f, 0.42f),
                ["MAT_ScafWood"] = CreatePbrMaterial("MAT_City_ScafWood", new Color(0.98f, 0.88f, 0.72f), texWood, 0.0f, 0.22f),
                ["MAT_PalletWood"] = CreatePbrMaterial("MAT_City_PalletWood", new Color(0.92f, 0.82f, 0.68f), texWood, 0.0f, 0.22f),
                ["MAT_ArchGlass"] = CreatePbrMaterial("MAT_City_Glass", new Color(0.16f, 0.36f, 0.48f), null, 0.25f, 0.90f),
                ["MAT_AptGlass"] = CreatePbrMaterial("MAT_City_AptGlass", new Color(0.18f, 0.38f, 0.50f), null, 0.25f, 0.90f),
                ["MAT_ComGlass"] = CreatePbrMaterial("MAT_City_ComGlass", new Color(0.14f, 0.38f, 0.54f), null, 0.30f, 0.92f),
                ["MAT_LampLED"] = CreateEmissiveMaterial("MAT_City_LampLED", new Color(1.0f, 0.96f, 0.84f), new Color(1.0f, 0.92f, 0.72f) * 2.2f),
                ["MAT_GateBeacon"] = CreateEmissiveMaterial("MAT_City_GateBeacon", new Color(1.0f, 0.65f, 0.08f), new Color(1.0f, 0.55f, 0.05f) * 2.0f),
                ["MAT_ComSign"] = CreateEmissiveMaterial("MAT_City_ComSign", new Color(0.98f, 0.80f, 0.22f), new Color(0.95f, 0.75f, 0.20f) * 1.4f),
                // Phase 4 Land Asset PBR Materials
                ["MAT_Concrete"] = CreatePbrMaterial("MAT_Land_Concrete", new Color(0.68f, 0.69f, 0.70f), texConcrete, 0.0f, 0.22f),
                ["MAT_DarkSteel"] = CreatePbrMaterial("MAT_Land_DarkSteel", new Color(0.22f, 0.25f, 0.30f), null, 0.80f, 0.55f),
                ["MAT_GalvanizedSteel"] = CreatePbrMaterial("MAT_Land_GalvSteel", new Color(0.62f, 0.66f, 0.70f), null, 0.78f, 0.62f),
                ["MAT_SafetyYellow"] = CreatePbrMaterial("MAT_Land_SafetyYellow", new Color(0.95f, 0.74f, 0.10f), null, 0.12f, 0.55f),
                ["MAT_PlotStatusAccent"] = CreateEmissiveMaterial("MAT_Land_StatusAccent", new Color(0.16f, 0.80f, 0.36f), new Color(0.08f, 0.36f, 0.14f)),
                ["MAT_SignPanelWhite"] = CreatePbrMaterial("MAT_Land_SignWhite", new Color(0.94f, 0.95f, 0.96f), null, 0.0f, 0.45f),
                ["MAT_AsphaltApron"] = CreatePbrMaterial("MAT_Land_AsphaltApron", Color.white, texAsphalt, 0.0f, 0.20f),
                ["MAT_FenceMesh"] = CreatePbrMaterial("MAT_Land_FenceMesh", new Color(0.42f, 0.46f, 0.50f), texMetal, 0.55f, 0.48f),
                // Phase 5 Architecture Asset PBR Materials
                ["MAT_ArchWood"] = CreatePbrMaterial("MAT_Arch_Wood", new Color(0.68f, 0.44f, 0.24f), texWood, 0.0f, 0.36f),
                ["MAT_ArchFrame"] = CreatePbrMaterial("MAT_Arch_Frame", new Color(0.20f, 0.23f, 0.28f), null, 0.72f, 0.52f),
                ["MAT_ArchHardware"] = CreatePbrMaterial("MAT_Arch_Hardware", new Color(0.88f, 0.72f, 0.26f), null, 0.90f, 0.75f),
                ["MAT_ArchConcrete"] = CreatePbrMaterial("MAT_Arch_Concrete", new Color(0.72f, 0.72f, 0.70f), texConcrete, 0.0f, 0.22f),
                ["MAT_ArchRoofTile"] = CreatePbrMaterial("MAT_Arch_RoofTile", new Color(0.56f, 0.22f, 0.16f), texBrick, 0.05f, 0.38f),
                ["MAT_ArchTrim"] = CreatePbrMaterial("MAT_Arch_Trim", new Color(0.90f, 0.91f, 0.92f), null, 0.10f, 0.45f),
                // Phase 6 Construction Assets PBR Materials
                ["MAT_CatYellow"] = CreatePbrMaterial("MAT_Constr_CatYellow", new Color(0.94f, 0.68f, 0.08f), null, 0.25f, 0.62f),
                ["MAT_CabGlass"] = CreatePbrMaterial("MAT_Constr_CabGlass", new Color(0.20f, 0.46f, 0.60f), null, 0.20f, 0.88f),
                ["MAT_FormWood"] = CreatePbrMaterial("MAT_Constr_FormWood", new Color(0.68f, 0.48f, 0.25f), texWood, 0.0f, 0.25f),
                ["MAT_RebarRust"] = CreatePbrMaterial("MAT_Constr_Rebar", new Color(0.45f, 0.24f, 0.16f), null, 0.72f, 0.45f),
                ["MAT_CementBag"] = CreatePbrMaterial("MAT_Constr_CementBag", new Color(0.80f, 0.78f, 0.74f), null, 0.0f, 0.15f),
                ["MAT_RiverSand"] = CreatePbrMaterial("MAT_Constr_RiverSand", new Color(0.84f, 0.72f, 0.48f), texGravel, 0.0f, 0.12f),
                ["MAT_Aggregate"] = CreatePbrMaterial("MAT_Constr_Aggregate", new Color(0.50f, 0.52f, 0.54f), texGravel, 0.0f, 0.15f),
                ["MAT_SafetyOrange"] = CreatePbrMaterial("MAT_Constr_SafetyOrange", new Color(0.95f, 0.42f, 0.06f), null, 0.08f, 0.55f),
                ["MAT_SafetyBlue"] = CreatePbrMaterial("MAT_Constr_SafetyBlue", new Color(0.16f, 0.48f, 0.80f), null, 0.08f, 0.55f),
            };

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Build City Prefabs
            BuildBuildingPrefab("PFB_ResidentialHouse", "Assets/CivilEmpire/Models/City/ResidentialHouse.fbx", pbrMap,
                "Oakwood Residence", "Residential Building", "Two-story family home with pitched roof, front porch, and attached garage.", "Type: Residential | Stories: 2 | Area: 165 m2",
                new[] { new BoxSpec(new Vector3(-1.8f, 3.6f, 0f), new Vector3(8.5f, 7.2f, 8.6f)), new BoxSpec(new Vector3(4.55f, 2.0f, 0f), new Vector3(4.7f, 4.0f, 7.6f)) });

            BuildBuildingPrefab("PFB_ApartmentBuilding", "Assets/CivilEmpire/Models/City/ApartmentBuilding.fbx", pbrMap,
                "Oakwood Terrace Apartments", "Residential Tower", "Four-story multi-family apartment block with recessed balconies and rooftop utilities.", "Type: Multi-Family | Stories: 4 | Units: 12",
                new[] { new BoxSpec(new Vector3(0f, 7.2f, 0f), new Vector3(18.0f, 14.4f, 12.0f)) });

            BuildBuildingPrefab("PFB_CommercialBuilding", "Assets/CivilEmpire/Models/City/CommercialBuilding.fbx", pbrMap,
                "Metro Retail & Office Plaza", "Commercial Building", "Three-story commercial building featuring ground retail storefront and upper office suites.", "Type: Commercial | Stories: 3 | Curtain Wall",
                new[] { new BoxSpec(new Vector3(0f, 6.6f, 0.1f), new Vector3(16.2f, 13.2f, 12.0f)) });

            BuildBuildingPrefab("PFB_IndustrialWarehouse", "Assets/CivilEmpire/Models/City/IndustrialWarehouse.fbx", pbrMap,
                "Ironworks Logistics Warehouse", "Industrial Facility", "Steel-frame warehouse with twin truck loading bays, dock aprons, and exterior storage silo.", "Type: Industrial | Bays: 2 | Clear Span: 20m",
                new[] { new BoxSpec(new Vector3(0f, 4.4f, 0f), new Vector3(20.6f, 8.8f, 14.0f)), new BoxSpec(new Vector3(12.2f, 3.6f, -2.5f), new Vector3(3.2f, 7.2f, 3.2f)) });

            BuildBuildingPrefab("PFB_CityHall", "Assets/CivilEmpire/Models/City/CityHall.fbx", pbrMap,
                "Civil Empire City Hall", "Civic & Permits", "Municipal permit office and structural inspection headquarters.", "Services: Building Permits & Inspections",
                new[] { new BoxSpec(new Vector3(0f, 5.2f, 0f), new Vector3(16.5f, 10.4f, 12.5f)) });

            BuildBuildingPrefab("PFB_BankBuilding", "Assets/CivilEmpire/Models/City/BankBuilding.fbx", pbrMap,
                "Apex Civic Bank HQ", "Banking & Finance", "Headquarters for construction loans, mortgages, and EMI financing.", "6 Partner Banks | APR from 5.4%",
                new[] { new BoxSpec(new Vector3(0f, 6.2f, 0f), new Vector3(15.5f, 12.4f, 11.5f)) });

            BuildBuildingPrefab("PFB_SupplyDepot", "Assets/CivilEmpire/Models/City/SupplyDepot.fbx", pbrMap,
                "Civic Materials Supply Depot", "Materials Market", "Wholesale yard supplying cement, steel, bricks, timber, glass, and MEP goods.", "11 Construction Materials in Stock",
                new[] { new BoxSpec(new Vector3(0f, 3.4f, 0f), new Vector3(17.5f, 6.8f, 13.5f)) });

            // Modular Road & Sidewalk Prefabs
            BuildRoadPrefab("PFB_RoadStraight", "Assets/CivilEmpire/Models/City/RoadStraight.fbx", pbrMap, RoadShape.Straight);
            BuildRoadPrefab("PFB_RoadCrosswalk", "Assets/CivilEmpire/Models/City/RoadCrosswalk.fbx", pbrMap, RoadShape.Straight);
            BuildRoadPrefab("PFB_RoadIntersection4Way", "Assets/CivilEmpire/Models/City/RoadIntersection4Way.fbx", pbrMap, RoadShape.Intersection4Way);
            BuildRoadPrefab("PFB_RoadTJunction", "Assets/CivilEmpire/Models/City/RoadTJunction.fbx", pbrMap, RoadShape.TJunction);
            BuildRoadPrefab("PFB_RoadTurn90", "Assets/CivilEmpire/Models/City/RoadTurn90.fbx", pbrMap, RoadShape.Turn90);

            // Environment, Boundary & Construction Props
            BuildSimpleCityPrefab("PFB_StreetLamp", "Assets/CivilEmpire/Models/City/StreetLamp.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 3.1f, 0f), new Vector3(0.45f, 6.2f, 0.45f)),
                "Municipal Streetlight", "Street Furniture", "LED roadway luminaire illuminating sidewalks and construction approaches.", "Height: 6.2m | LED 4000K");

            BuildSimpleCityPrefab("PFB_BroadleafTree", "Assets/CivilEmpire/Models/City/BroadleafTree.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.8f, 0f), new Vector3(0.65f, 3.6f, 0.65f)),
                "Oak Tree", "Environment", "Mature broadleaf tree bordering the residential district.", "Height: ~6.8m | Canopy: Broadleaf");

            BuildSimpleCityPrefab("PFB_PineTree", "Assets/CivilEmpire/Models/City/PineTree.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 2.2f, 0f), new Vector3(0.60f, 4.4f, 0.60f)),
                "Pine Tree", "Environment", "Evergreen conifer along the outer city hills and parks.", "Height: ~7.4m | Conifer");

            BuildSimpleCityPrefab("PFB_BoundaryWall", "Assets/CivilEmpire/Models/City/BoundaryWall.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.25f, 0f), new Vector3(6.0f, 2.5f, 0.48f)),
                "Site Perimeter Barrier", "Safety & Boundary", "Precast concrete plinth with ribbed steel hoarding and safety warning stripe.", "Span: 6.0m | Height: 2.5m");

            BuildSimpleCityPrefab("PFB_BoundaryGatePillar", "Assets/CivilEmpire/Models/City/BoundaryGatePillar.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.7f, 0f), new Vector3(0.85f, 3.4f, 0.85f)),
                "Site Gate Pillar", "Safety & Boundary", "Concrete entrance gate pillar topped with an amber safety beacon.", "Height: 3.45m | Hazard Beacon");

            BuildSimpleCityPrefab("PFB_SiteOfficeContainer", "Assets/CivilEmpire/Models/Construction/SiteOfficeContainer.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.4f, 0f), new Vector3(6.2f, 2.8f, 2.5f)),
                "Site Engineer Cabin", "Site Facility", "Portable steel site office for blueprints, permits, and project supervision.", "6.2m x 2.5m | Air-Conditioned");

            BuildSimpleCityPrefab("PFB_ScaffoldingTower", "Assets/CivilEmpire/Models/Construction/ScaffoldingTower.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 2.7f, 0f), new Vector3(4.5f, 5.4f, 1.5f)),
                "Steel Scaffolding Tower", "Construction Gear", "3-tier tubular steel scaffolding with timber deck planks, guardrails, and access ladder.", "Height: 5.4m | 2 Bays");

            BuildSimpleCityPrefab("PFB_RebarBundle", "Assets/CivilEmpire/Models/Construction/RebarBundle.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 0.25f, 0f), new Vector3(4.6f, 0.5f, 1.1f)),
                "Deformed Steel Rebar Stack", "Construction Materials", "High-tensile TMT reinforcement bars staged on timber sleepers for column & slab cages.", "Length: 4.6m | Grade: Fe-500D");

            BuildSimpleCityPrefab("PFB_ConcretePipeStack", "Assets/CivilEmpire/Models/Construction/ConcretePipeStack.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 0.95f, 0f), new Vector3(2.4f, 1.9f, 2.8f)),
                "Precast Drainage Pipes", "Construction Materials", "Reinforced concrete storm-drainage pipes stacked on timber chocks.", "Diameter: 900mm | Class NP3");

            BuildSimpleCityPrefab("PFB_MaterialPallet", "Assets/CivilEmpire/Models/Construction/MaterialPallet.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 0.45f, 0f), new Vector3(1.3f, 0.9f, 1.3f)),
                "Cement & Brick Pallet", "Construction Materials", "Palletized 50kg OPC cement bags and red clay masonry bricks.", "Stock: 6 Bags + Brick Pack");

            BuildSimpleCityPrefab("PFB_InfoSignboard", "Assets/CivilEmpire/Models/Phase1/InfoSignboard.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.2f, 0f), new Vector3(2.1f, 2.4f, 0.4f)),
                "Site Notice Board", "Site Info", "Displays active plot ownership, zoning rules, and district navigation.", "Steel frame | Weatherproof panel");

            BuildSimpleCityPrefab("PFB_TrafficCone", "Assets/CivilEmpire/Models/Phase1/TrafficCone.fbx", pbrMap, false,
                new BoxSpec(new Vector3(0f, 0.4f, 0f), new Vector3(0.46f, 0.8f, 0.46f)),
                "Safety Cone", "Site Safety", "High-visibility construction zone delineation cone.", "Height: 0.75m");

            // Construction Equipment Prefabs
            BuildSimpleCityPrefab("PFB_Excavator", "Assets/CivilEmpire/Models/Vehicles/Excavator.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.4f, 0.8f), new Vector3(2.8f, 2.8f, 5.6f)),
                "CAT-320 Hydraulic Excavator", "Heavy Machinery", "Tracked excavator with hydraulic boom, stick, and toothed digging bucket.", "Engine: 162 HP | Bucket: 1.2 m3");

            BuildSimpleCityPrefab("PFB_TowerCrane", "Assets/CivilEmpire/Models/Vehicles/TowerCrane.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 9.5f, 0f), new Vector3(4.6f, 19.0f, 4.6f)),
                "Liebherr SkyCrane 180", "Heavy Machinery", "High-reach lattice tower crane for multi-story structural steel and concrete lifts.", "Mast: 19m | Jib: 16.5m");

            BuildSimpleCityPrefab("PFB_ConcreteMixer", "Assets/CivilEmpire/Models/Vehicles/ConcreteMixer.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.5f, 0f), new Vector3(2.4f, 3.0f, 6.8f)),
                "Titan 6x4 Concrete Mixer", "Heavy Machinery", "Ready-mix concrete transit truck with rotating spiral drum and discharge chute.", "Drum Capacity: 8.0 m3");

            BuildSimpleCityPrefab("PFB_DumpTruck", "Assets/CivilEmpire/Models/Vehicles/DumpTruck.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.5f, 0f), new Vector3(2.5f, 3.0f, 6.6f)),
                "HaulMaster Dump Truck", "Heavy Machinery", "Heavy-duty earthwork and aggregate hauler with ribbed steel tipper bed.", "Payload: 18 Metric Tons");

            BuildSimpleCityPrefab("PFB_Bulldozer", "Assets/CivilEmpire/Models/Vehicles/Bulldozer.fbx", pbrMap, true,
                new BoxSpec(new Vector3(0f, 1.35f, 0.4f), new Vector3(3.1f, 2.7f, 4.6f)),
                "CAT D6 Site Bulldozer", "Heavy Machinery", "Heavy crawler tractor fitted with hydraulic front dozer blade for clearing and grading.", "Blade: 3.1m | Site Prep +70%");

            // Phase 6 Construction Props (City Prefabs + Resources/Construction for runtime stage spawning)
            BuildConstrPropPair("PFB_Wheelbarrow", "Assets/CivilEmpire/Models/Construction/Wheelbarrow.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.35f, 0f), new Vector3(0.75f, 0.70f, 1.4f)));
            BuildConstrPropPair("PFB_CementBagStack", "Assets/CivilEmpire/Models/Construction/CementBagStack.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.35f, 0f), new Vector3(1.3f, 0.7f, 1.15f)));
            BuildConstrPropPair("PFB_SandAggregatePile", "Assets/CivilEmpire/Models/Construction/SandAggregatePile.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.45f, 0f), new Vector3(3.4f, 0.9f, 2.3f)));
            BuildConstrPropPair("PFB_RebarCage", "Assets/CivilEmpire/Models/Construction/RebarCage.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.6f, 0f), new Vector3(0.4f, 3.2f, 0.4f)));
            BuildConstrPropPair("PFB_ConcreteFormwork", "Assets/CivilEmpire/Models/Construction/ConcreteFormwork.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.7f, 0f), new Vector3(2.4f, 1.4f, 0.3f)));
            BuildConstrPropPair("PFB_SafetyGearRack", "Assets/CivilEmpire/Models/Construction/SafetyGearRack.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.9f, 0f), new Vector3(1.8f, 1.8f, 0.8f)));
            if (AssetDatabase.LoadAssetAtPath<GameObject>($"{CityPrefabDir}/PFB_ScaffoldingTower.prefab") != null)
            {
                string scDst = $"{ConstrResPrefabDir}/PFB_ScaffoldingTower.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(scDst) != null) AssetDatabase.DeleteAsset(scDst);
                AssetDatabase.CopyAsset($"{CityPrefabDir}/PFB_ScaffoldingTower.prefab", scDst);
            }

            BuildPhase8MarketPrefabs();

            // Phase 4 Blender Land Plot Assets & Prefabs
            BuildLandPropPrefab("PFB_LandSaleBoard", "Assets/CivilEmpire/Models/Land/LandSaleBoard.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.35f, 0f), new Vector3(2.1f, 2.7f, 0.4f)));
            BuildLandPropPrefab("PFB_PlotBoundaryMarker", "Assets/CivilEmpire/Models/Land/PlotBoundaryMarker.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.55f, 0f), new Vector3(0.55f, 1.1f, 0.55f)));
            BuildLandPropPrefab("PFB_PlotEntranceApron", "Assets/CivilEmpire/Models/Land/PlotEntranceApron.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.045f, 0f), new Vector3(5.6f, 0.09f, 3.2f)));
            BuildLandPropPrefab("PFB_ConstructionBoundaryFence", "Assets/CivilEmpire/Models/Land/ConstructionBoundaryFence.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.0f, 0f), new Vector3(4.0f, 2.0f, 0.30f)));

            // Phase 5 Reusable Blender Architectural Prefabs (saved in both Prefabs/Architecture and Resources/Architecture)
            BuildArchPrefabPair("PFB_ArchMainEntrance", "Assets/CivilEmpire/Models/Architecture/ArchMainEntrance.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.2f, 0f), new Vector3(1.8f, 2.4f, 0.35f)));
            BuildArchPrefabPair("PFB_ArchInteriorDoor", "Assets/CivilEmpire/Models/Architecture/ArchInteriorDoor.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.08f, 0f), new Vector3(1.0f, 2.16f, 0.24f)));
            BuildArchPrefabPair("PFB_ArchWindowUnit", "Assets/CivilEmpire/Models/Architecture/ArchWindowUnit.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.65f, 0f), new Vector3(1.6f, 1.3f, 0.28f)));
            BuildArchPrefabPair("PFB_ArchStaircaseFlight", "Assets/CivilEmpire/Models/Architecture/ArchStaircaseFlight.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 1.6f, 0f), new Vector3(1.4f, 3.2f, 3.2f)));
            BuildArchPrefabPair("PFB_ArchGableRoof", "Assets/CivilEmpire/Models/Architecture/ArchGableRoof.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.65f, 0f), new Vector3(4.0f, 1.3f, 4.0f)));
            BuildArchPrefabPair("PFB_ArchBalconyRailing", "Assets/CivilEmpire/Models/Architecture/ArchBalconyRailing.fbx", pbrMap,
                new BoxSpec(new Vector3(0f, 0.55f, 0f), new Vector3(4.0f, 1.15f, 1.4f)));

            // Construction Plot Base Prefab (22m x 22m Blender mesh + Markers, Fence, Entrance, Sale Board)
            BuildConstructionPlotBasePrefab(pbrMap);

            // Also keep Phase1 Prefabs folder up-to-date so legacy references get upgraded models & materials!
            SyncPhase1Prefabs(pbrMap);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CivilEmpireCityBuilder] Built all PBR materials & City prefabs.");
        }

        [MenuItem("CivilEmpire/City Pipeline/2. Build Both Playable City Scenes")]
        public static void BuildBothScenes()
        {
            CharacterPipelineBuilder.BuildAllCharacterAssets();
            BuildMaterialsAndPrefabs();
            BuildPhase1ConstructionSiteScene();
            BuildCivilCityScene();

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(Phase1ScenePath, true),
                new EditorBuildSettingsScene(CivilCityScenePath, true)
            };

            // Re-open Phase1_ConstructionSite as the active scene
            EditorSceneManager.OpenScene(Phase1ScenePath, OpenSceneMode.Single);
            AssetDatabase.SaveAssets();
            Debug.Log("[CivilEmpireCityBuilder] Successfully built Phase1_ConstructionSite.unity & CivilCity.unity and registered both in Build Settings.");
        }

        // =====================================================================
        // SCENE 1: Phase1_ConstructionSite.unity (Upgraded City & Site)
        // =====================================================================
        private static void BuildPhase1ConstructionSiteScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ConfigureSkyAndLighting(false);

            GameObject terrainGo = CreateCityTerrain("CityTerrain", Phase1TerrainPath, 260f, 18f, 54f, -26f, 26f, 2f, 46f);
            terrainGo.isStatic = true;

            // 1. Connected Modular Road & Sidewalk Loop around the Construction District
            var roadRoot = new GameObject("RoadNetwork");
            // Main East-West Avenue at Z = -8 (14m wide: asphalt Z -13..-3, north sidewalk Z -3..-1, south sidewalk Z -15..-13)
            PlacePrefab("PFB_RoadCrosswalk", roadRoot.transform, new Vector3(0f, 0f, -8f), 90f, true);
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(-16f, 0f, -8f), 90f, true);
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(-32f, 0f, -8f), 90f, true);
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(16f, 0f, -8f), 90f, true);
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(32f, 0f, -8f), 90f, true);

            // West & East 4-Way Intersections at X = +-49, Z = -8
            PlacePrefab("PFB_RoadIntersection4Way", roadRoot.transform, new Vector3(-49f, 0f, -8f), 0f, true);
            PlacePrefab("PFB_RoadIntersection4Way", roadRoot.transform, new Vector3(49f, 0f, -8f), 0f, true);

            // North-South Side Streets at X = -49 and X = +49 (Z = 9, 25, 41)
            foreach (float sx in new[] { -49f, 49f })
            {
                PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(sx, 0f, 9f), 0f, true);
                PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(sx, 0f, 25f), 0f, true);
                PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(sx, 0f, 41f), 0f, true);
                PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(sx, 0f, -25f), 0f, true);
            }
            // Outer EW Extensions beyond intersections
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(-66f, 0f, -8f), 90f, true);
            PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(66f, 0f, -8f), 90f, true);

            // Back East-West Street at Z = 58 connecting X = -49 to X = +49
            PlacePrefab("PFB_RoadTJunction", roadRoot.transform, new Vector3(-49f, 0f, 58f), 180f, true);
            PlacePrefab("PFB_RoadTJunction", roadRoot.transform, new Vector3(49f, 0f, 58f), 180f, true);
            foreach (float rx in new[] { -32f, -16f, 0f, 16f, 32f })
            {
                PlacePrefab("PFB_RoadStraight", roadRoot.transform, new Vector3(rx, 0f, 58f), 90f, true);
            }

            // 2. Streetlights lining Main Avenue & Back Street
            var lampRoot = new GameObject("StreetLights");
            foreach (float lx in new[] { -36f, -20f, -8f, 8f, 20f, 36f })
            {
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(lx, 0.14f, -1.5f), 180f, true);
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(lx, 0.14f, -14.5f), 0f, true);
            }
            foreach (float lz in new[] { 8f, 25f, 42f })
            {
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(42.5f, 0.14f, lz), -90f, true);
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(-42.5f, 0.14f, lz), 90f, true);
            }

            // 3. Construction Site Perimeter Boundary Walls & Gate Pillars
            var boundRoot = new GameObject("ConstructionBoundary");
            // North back wall (Z = 45, X: -24..+24)
            for (float x = -24f; x <= 24f; x += 6f)
            {
                PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(x, 0f, 45f), 0f, true);
            }
            // West & East walls (X = -27, +27, Z: 6..42)
            for (float z = 6f; z <= 42f; z += 6f)
            {
                PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(-27f, 0f, z), 90f, true);
                PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(27f, 0f, z), 90f, true);
            }
            // Front wall along Z = 3 leaving 10m central gate opening (-5.2 to +5.2)
            foreach (float x in new[] { -24f, -18f, -12f, 12f, 18f, 24f })
            {
                PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(x, 0f, 3f), 0f, true);
            }
            var gateWallL = PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(-7.2f, 0f, 3f), 0f, true);
            gateWallL.transform.localScale = new Vector3(0.6f, 1f, 1f);
            var gateWallR = PlacePrefab("PFB_BoundaryWall", boundRoot.transform, new Vector3(7.2f, 0f, 3f), 0f, true);
            gateWallR.transform.localScale = new Vector3(0.6f, 1f, 1f);
            PlacePrefab("PFB_BoundaryGatePillar", boundRoot.transform, new Vector3(-5.2f, 0f, 3f), 0f, true);
            PlacePrefab("PFB_BoundaryGatePillar", boundRoot.transform, new Vector3(5.2f, 0f, 3f), 0f, true);

            foreach (Vector3 cp in new[]
            {
                new Vector3(-4.2f, 0.02f, 1.5f), new Vector3(4.2f, 0.02f, 1.5f),
                new Vector3(-4.2f, 0.02f, 6.0f), new Vector3(4.2f, 0.02f, 6.0f)
            })
            {
                PlacePrefab("PFB_TrafficCone", boundRoot.transform, cp, 0f, false);
            }

            // 4. Interactive Land Plots inside Construction Zone
            var plot1 = PlacePrefab("PFB_ConstructionPlotBase", null, new Vector3(0f, 0.01f, 19f), 0f, false);
            plot1.name = "PlayerEmptyLandPlot";
            var inter1 = plot1.GetComponent<InteractableObject>();
            inter1.ConfigurePlot(
                "PLOT-01",
                "Player Plot #01 — Oakwood Lot",
                "Owned Construction Plot",
                "Your cleared and surveyed construction plot with poured starter footings and rebar dowels. Ready for Phase 2 architecture & 10-stage construction.",
                "Dimensions: 22m x 22m (484 m2) | Zone: Residential | Status: Ready",
                12.5f);

            // 5. Construction Site Staging: Office Cabin, Scaffolding, Materials & Heavy Equipment
            var siteRoot = new GameObject("ConstructionSiteProps");
            PlacePrefab("PFB_SiteOfficeContainer", siteRoot.transform, new Vector3(-19.5f, 0f, 10.5f), 25f, false);
            PlacePrefab("PFB_ScaffoldingTower", siteRoot.transform, new Vector3(18.5f, 0f, 22f), -90f, false);
            PlacePrefab("PFB_TowerCrane", siteRoot.transform, new Vector3(19f, 0f, 35.5f), -135f, false);
            PlacePrefab("PFB_Excavator", siteRoot.transform, new Vector3(-17.5f, 0f, 27.5f), 125f, false);
            PlacePrefab("PFB_ConcreteMixer", siteRoot.transform, new Vector3(17.5f, 0f, 11.5f), -150f, false);
            PlacePrefab("PFB_DumpTruck", siteRoot.transform, new Vector3(-18.5f, 0f, 38.5f), 75f, false);

            PlacePrefab("PFB_RebarBundle", siteRoot.transform, new Vector3(13.5f, 0f, 31f), 90f, false);
            PlacePrefab("PFB_ConcretePipeStack", siteRoot.transform, new Vector3(-12f, 0f, 39.5f), 0f, false);
            PlacePrefab("PFB_MaterialPallet", siteRoot.transform, new Vector3(14f, 0f, 15.5f), 15f, false);
            PlacePrefab("PFB_MaterialPallet", siteRoot.transform, new Vector3(16.2f, 0f, 16.0f), -12f, false);

            // Second rigged character (Construction Worker) on site near cabin
            var siteWorker = AssetDatabase.LoadAssetAtPath<GameObject>($"{CharacterPipelineBuilder.CharPrefabDir}/PFB_ConstructionWorker.prefab");
            if (siteWorker != null)
            {
                var swGo = (GameObject)PrefabUtility.InstantiatePrefab(siteWorker, siteRoot.transform);
                swGo.name = "SiteWorker_Marcus";
                swGo.transform.SetPositionAndRotation(new Vector3(-14.5f, 0f, 12.2f), Quaternion.Euler(0f, 155f, 0f));
                var swCol = swGo.AddComponent<CapsuleCollider>();
                swCol.center = new Vector3(0f, 0.92f, 0f);
                swCol.radius = 0.36f;
                swCol.height = 1.84f;
                swGo.AddComponent<InteractableObject>().Configure(
                    "Marcus Vance — Lead Foreman",
                    "Site Crew",
                    "Experienced site supervisor overseeing foundation excavation, rebar staging, and concrete pours.",
                    "Role: Worker / Foreman | Crew Slot #1",
                    4.0f);
            }

            // Site Entrance Notice & CivilCity Travel Gate Signboard
            var gateSign = PlacePrefab("PFB_InfoSignboard", siteRoot.transform, new Vector3(-6.8f, 0.14f, -1.6f), 180f, false);
            gateSign.name = "SiteEntranceSignboard";
            gateSign.GetComponent<InteractableObject>().Configure(
                "Civil Empire Construction Gate",
                "Site Notice",
                "Welcome to Oakwood Construction Zone! Walk through the gate to inspect your surveyed land plot, site office, scaffolding, and heavy machinery.",
                "Zone: Residential | PPE Required: Hard Hat & Vest",
                4.5f);

            var travelSign = PlacePrefab("PFB_InfoSignboard", siteRoot.transform, new Vector3(7.2f, 0.14f, -1.6f), 180f, false);
            travelSign.name = "CivilCityTravelSignboard";
            travelSign.GetComponent<InteractableObject>().ConfigureScenePortal(
                CitySceneLoader.CivilCitySceneName,
                "CivilCity District Transit Gate",
                "District Navigation",
                "Enter the full open-world CivilCity sandbox with 3 zoned districts (Residential, Commercial, Industrial), 9 buildable plots, 6 banks, and 10-stage construction.",
                "Target Scene: CivilCity | 9 Plots | 4 Drivable Vehicles",
                4.5f);

            // 6. Surrounding Neighborhood Buildings (Facing Roads!)
            var cityRoot = new GameObject("NeighborhoodBuildings");
            // South side of Main Avenue (Z = -26, facing +Z towards road at Z=-8)
            PlacePrefab("PFB_ResidentialHouse", cityRoot.transform, new Vector3(-26f, 0f, -26f), 0f, true);
            PlacePrefab("PFB_ResidentialHouse", cityRoot.transform, new Vector3(-2f, 0f, -26f), 0f, true);
            PlacePrefab("PFB_ApartmentBuilding", cityRoot.transform, new Vector3(26f, 0f, -27f), 0f, true);
            // East across Side Road (X = +68, facing -X towards road at X=49)
            PlacePrefab("PFB_CommercialBuilding", cityRoot.transform, new Vector3(68f, 0f, 14f), -90f, true);
            PlacePrefab("PFB_CommercialBuilding", cityRoot.transform, new Vector3(68f, 0f, 36f), -90f, true);
            PlacePrefab("PFB_BankBuilding", cityRoot.transform, new Vector3(68f, 0f, -28f), -90f, true);
            // West across Side Road (X = -70, facing +X towards road at X=-49)
            PlacePrefab("PFB_IndustrialWarehouse", cityRoot.transform, new Vector3(-70f, 0f, 22f), 90f, true);
            PlacePrefab("PFB_ResidentialHouse", cityRoot.transform, new Vector3(-68f, 0f, -26f), 0f, true);
            // North across Back Street (Z = +76, facing -Z towards road at Z=58)
            PlacePrefab("PFB_ApartmentBuilding", cityRoot.transform, new Vector3(-20f, 0f, 76f), 180f, true);
            PlacePrefab("PFB_CommercialBuilding", cityRoot.transform, new Vector3(18f, 0f, 76f), 180f, true);

            // 7. Trees lining avenues & hills
            var treeRoot = new GameObject("EnvironmentTrees");
            foreach (Vector3 bp in new[]
            {
                new Vector3(-14f, 0f, -17f), new Vector3(-38f, 0f, -17f), new Vector3(12f, 0f, -17f),
                new Vector3(-34f, 0f, 5f), new Vector3(34f, 0f, 5f),
                new Vector3(-34f, 0f, 46f), new Vector3(34f, 0f, 46f),
                new Vector3(-58f, 0f, 4f), new Vector3(58f, 0f, 4f)
            })
            {
                PlacePrefab("PFB_BroadleafTree", treeRoot.transform, bp, bp.x * 13f, true);
            }
            foreach (Vector3 pp in new[]
            {
                new Vector3(-60f, 0f, 58f), new Vector3(60f, 0f, 58f),
                new Vector3(-42f, 0f, 76f), new Vector3(42f, 0f, 76f),
                new Vector3(-52f, 0f, -40f), new Vector3(50f, 0f, -42f)
            })
            {
                PlacePrefab("PFB_PineTree", treeRoot.transform, pp, pp.z * 17f, true);
            }

            // 8. Player Character + Camera + Bootstrap
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Phase1PrefabDir}/EngineerPlayer.prefab");
            var playerGo = playerPrefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab)
                : new GameObject("PlayerCharacter");
            playerGo.name = "PlayerCharacter";
            playerGo.transform.SetPositionAndRotation(new Vector3(0f, 0.18f, -1.8f), Quaternion.identity);

            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0f, 3.4f, -10.8f);
            camGo.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            camGo.GetComponent<Camera>().farClipPlane = 500f;

            var rigGo = new GameObject("Phase1CameraRig");
            var rig = rigGo.AddComponent<Phase1CameraRig>();
            rig.BindTarget(playerGo.transform, camGo.GetComponent<Camera>());

            var bootGo = new GameObject("Phase1Bootstrap");
            var boot = bootGo.AddComponent<Phase1WorldBootstrap>();
            var soBoot = new SerializedObject(boot);
            soBoot.FindProperty("player").objectReferenceValue = playerGo.GetComponent<Phase1PlayerController>();
            soBoot.FindProperty("cameraRig").objectReferenceValue = rig;
            soBoot.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, Phase1ScenePath);
            Debug.Log($"[CivilEmpireCityBuilder] Built & saved {Phase1ScenePath}");
        }

        // =====================================================================
        // SCENE 2: CivilCity.unity (Full 3-District Open-World City)
        // =====================================================================
        private static void BuildCivilCityScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ConfigureSkyAndLighting(true);

            // CityTerrainRoot prevents CityWorldBootstrap from generating fallback cubes!
            var terrainRoot = new GameObject("CityTerrainRoot");

            GameObject terrainGo = CreateCityTerrain("CityTerrain", CivilCityTerrainPath, 300f, 20f, 115f, -115f, 115f, -115f, 115f);
            terrainGo.transform.SetParent(terrainRoot.transform, true);
            terrainGo.isStatic = true;

            // Connected Modular City Road Grid (Center X=0 & Z=0 Crossroad + District Loop at X=+-51, Z=+-51? Let's match 17m multiples!)
            // Center 4-way at (0,0,0): X=-9..+9, Z=-9..+9.
            // 3 Straight segments = 3*16 = 48m -> outer intersection at +-58 (9 + 48 + 9? Wait: 9 + 16*3 + 9 = 66!)
            // Let's check: center 4-way at 0 spans -9..+9.
            // Straight at +-17 (-25..-9 and +9..+25), +-33 (-41..-25 and +25..+41), +-49 (-57..-41 and +41..+57) -> outer 4-way at +-66 (-75..-57 and +57..+75)!
            // That's 100% flush with zero gaps!
            var roadRoot = new GameObject("CityRoadGrid");
            roadRoot.transform.SetParent(terrainRoot.transform, false);

            // Central Avenue Crossroad (0,0,0) and outer ring intersections (+-66, 0, +-66) and T/4-way mid junctions (0,0,+-66) & (+-66,0,0)
            foreach (float x in new[] { -66f, 0f, 66f })
            {
                foreach (float z in new[] { -66f, 0f, 66f })
                {
                    PlacePrefab("PFB_RoadIntersection4Way", roadRoot.transform, new Vector3(x, 0f, z), 0f, true);
                }
            }
            // NS Road Segments along X = -66, 0, +66
            foreach (float x in new[] { -66f, 0f, 66f })
            {
                foreach (float z in new[] { -49f, -33f, -17f, 17f, 33f, 49f })
                {
                    string pfb = Mathf.Abs(z) == 17f && x == 0f ? "PFB_RoadCrosswalk" : "PFB_RoadStraight";
                    PlacePrefab(pfb, roadRoot.transform, new Vector3(x, 0f, z), 0f, true);
                }
            }
            // EW Road Segments along Z = -66, 0, +66
            foreach (float z in new[] { -66f, 0f, 66f })
            {
                foreach (float x in new[] { -49f, -33f, -17f, 17f, 33f, 49f })
                {
                    string pfb = Mathf.Abs(x) == 17f && z == 0f ? "PFB_RoadCrosswalk" : "PFB_RoadStraight";
                    PlacePrefab(pfb, roadRoot.transform, new Vector3(x, 0f, z), 90f, true);
                }
            }

            // Streetlights along main avenues
            var lampRoot = new GameObject("CityStreetLights");
            lampRoot.transform.SetParent(terrainRoot.transform, false);
            foreach (float d in new[] { -46f, -24f, 24f, 46f })
            {
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(d, 0.14f, 6.5f), 180f, true);
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(d, 0.14f, -6.5f), 0f, true);
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(-6.5f, 0.14f, d), 90f, true);
                PlacePrefab("PFB_StreetLamp", lampRoot.transform, new Vector3(6.5f, 0.14f, d), -90f, true);
            }

            // City Landmarks & District Buildings (Inside blocks so nothing blocks roads or plots!)
            var landmarksRoot = new GameObject("CityLandmarks");
            landmarksRoot.transform.SetParent(terrainRoot.transform, false);
            // Civic Center & Commercial Plaza (East-North & North)
            PlacePrefab("PFB_CityHall", landmarksRoot.transform, new Vector3(0f, 0f, 84f), 180f, true).name = "CityHall_Permits";
            PlacePrefab("PFB_BankBuilding", landmarksRoot.transform, new Vector3(20f, 0f, -16f), 0f, true).name = "ApexBank_HQ";
            PlacePrefab("PFB_SupplyDepot", landmarksRoot.transform, new Vector3(-20f, 0f, -16f), 0f, true).name = "MaterialsSupplyDepot";

            // Residential District Showcase Buildings (West-North)
            PlacePrefab("PFB_ResidentialHouse", landmarksRoot.transform, new Vector3(-24f, 0f, 82f), 180f, true);
            PlacePrefab("PFB_ResidentialHouse", landmarksRoot.transform, new Vector3(-44f, 0f, 82f), 180f, true);
            PlacePrefab("PFB_ApartmentBuilding", landmarksRoot.transform, new Vector3(-84f, 0f, 24f), 90f, true);
            PlacePrefab("PFB_ApartmentBuilding", landmarksRoot.transform, new Vector3(-84f, 0f, 46f), 90f, true);

            // Commercial District Showcase Buildings (East-North)
            PlacePrefab("PFB_CommercialBuilding", landmarksRoot.transform, new Vector3(84f, 0f, 22f), -90f, true);
            PlacePrefab("PFB_CommercialBuilding", landmarksRoot.transform, new Vector3(84f, 0f, 44f), -90f, true);
            PlacePrefab("PFB_CommercialBuilding", landmarksRoot.transform, new Vector3(26f, 0f, 84f), 180f, true);

            // Industrial District Showcase Warehouses (South)
            PlacePrefab("PFB_IndustrialWarehouse", landmarksRoot.transform, new Vector3(-34f, 0f, -84f), 0f, true);
            PlacePrefab("PFB_IndustrialWarehouse", landmarksRoot.transform, new Vector3(34f, 0f, -84f), 0f, true);
            PlacePrefab("PFB_SiteOfficeContainer", landmarksRoot.transform, new Vector3(-16f, 0f, -44f), 0f, true);
            PlacePrefab("PFB_ScaffoldingTower", landmarksRoot.transform, new Vector3(16f, 0f, -44f), 0f, true);

            // Trees around districts & avenues
            var treeRoot = new GameObject("CityTrees");
            treeRoot.transform.SetParent(terrainRoot.transform, false);
            foreach (Vector3 tp in new[]
            {
                new Vector3(-14f, 0f, 10f), new Vector3(14f, 0f, 10f),
                new Vector3(-54f, 0f, 10f), new Vector3(54f, 0f, 10f),
                new Vector3(-54f, 0f, 54f), new Vector3(54f, 0f, 54f),
                new Vector3(-82f, 0f, -6f), new Vector3(82f, 0f, -6f),
                new Vector3(-14f, 0f, 78f), new Vector3(14f, 0f, 78f)
            })
            {
                PlacePrefab("PFB_BroadleafTree", treeRoot.transform, tp, tp.x * 11f, true);
            }
            foreach (Vector3 pp in new[]
            {
                new Vector3(-92f, 0f, 72f), new Vector3(92f, 0f, 72f),
                new Vector3(-92f, 0f, -68f), new Vector3(92f, 0f, -68f),
                new Vector3(-68f, 0f, 92f), new Vector3(68f, 0f, 92f)
            })
            {
                PlacePrefab("PFB_PineTree", treeRoot.transform, pp, pp.z * 19f, true);
            }

            // 13 Interactive Land Plots across all 5 Categories & 4 Visual States
            var plotsRoot = new GameObject("CityPlotsRoot");
            // Residential (3)
            CreateCityLandPlot(plotsRoot.transform, "PLOT-RES-01", "Oakwood Lot 01", "Oakwood Residential District", ZoneType.Residential,
                new Vector3(-24f, 0f, 22f), new Vector2(22f, 22f), 3, 42000, 42000, PlotOwnershipStatus.Available, "", "",
                "Oakwood North Ave (2-Lane)", "Max 3 floors • Single/Multi-family residential");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-RES-02", "Oakwood Lot 02", "Oakwood Residential District", ZoneType.Residential,
                new Vector3(-48f, 0f, 22f), new Vector2(24f, 22f), 4, 46000, 48000, PlotOwnershipStatus.Available, "", "",
                "Oakwood West Loop (2-Lane)", "Max 4 floors • 3m front setback");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-RES-03", "Oakwood Villa Lot", "Oakwood Residential District", ZoneType.Residential,
                new Vector3(-24f, 0f, 46f), new Vector2(26f, 24f), 4, 52000, 54000, PlotOwnershipStatus.Available, "", "",
                "Oakwood Terrace (Paved)", "Max 4 floors • Garden frontage required");

            // Commercial (3)
            CreateCityLandPlot(plotsRoot.transform, "PLOT-COM-01", "Metro Plaza 01", "Metro Commercial Plaza", ZoneType.Commercial,
                new Vector3(24f, 0f, 22f), new Vector2(22f, 22f), 8, 82000, 86000, PlotOwnershipStatus.Available, "", "",
                "Metro Boulevard East (4-Lane)", "Max 8 floors • Retail & office mixed facade");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-COM-02", "Metro Tower Site", "Metro Commercial Plaza", ZoneType.Commercial,
                new Vector3(48f, 0f, 22f), new Vector2(28f, 24f), 10, 110000, 115000, PlotOwnershipStatus.Available, "", "",
                "Metro Financial Crossing", "Max 10 floors • Structural steel core required");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-COM-03", "Harbor Retail Lot", "Metro Commercial Plaza", ZoneType.Commercial,
                new Vector3(24f, 0f, 46f), new Vector2(22f, 22f), 6, 75000, 78000, PlotOwnershipStatus.Available, "", "",
                "North Plaza Avenue", "Max 6 floors • Customer parking bay");

            // Industrial (3 - includes 1 Reserved yellow showcase)
            CreateCityLandPlot(plotsRoot.transform, "PLOT-IND-01", "Ironworks Yard 01", "Ironworks Industrial Park", ZoneType.Industrial,
                new Vector3(-36f, 0f, -38f), new Vector2(24f, 22f), 3, 60000, 62000, PlotOwnershipStatus.Available, "", "",
                "Ironworks Heavy Freight Rd", "Max 3 floors • Heavy truck bay clearance");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-IND-02", "Logistics Hub 02", "Ironworks Industrial Park", ZoneType.Industrial,
                new Vector3(24f, 0f, -38f), new Vector2(26f, 22f), 3, 65000, 68000, PlotOwnershipStatus.Available, "", "",
                "South Logistics Parkway", "Max 3 floors • Hazardous buffer 2m");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-IND-03", "Foundry Depot 03", "Ironworks Industrial Park", ZoneType.Industrial,
                new Vector3(48f, 0f, -38f), new Vector2(24f, 24f), 3, 72000, 74000, PlotOwnershipStatus.Reserved, "city-tender", "Municipal Tender",
                "South Freight Spur", "Reserved by municipal infrastructure contract");

            // Agricultural (2 - includes 1 Owned by rival red showcase)
            CreateCityLandPlot(plotsRoot.transform, "PLOT-AGR-01", "Greenbelt Farm Lot 01", "Greenbelt Agricultural Belt", ZoneType.Agricultural,
                new Vector3(-88f, 0f, -24f), new Vector2(26f, 24f), 2, 30000, 32000, PlotOwnershipStatus.Available, "", "",
                "West Greenbelt Road (Paved)", "Max 2 floors • Agro-storage & greenhouse permitted");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-AGR-02", "Riverbend Orchard 02", "Greenbelt Agricultural Belt", ZoneType.Agricultural,
                new Vector3(-88f, 0f, -50f), new Vector2(24f, 24f), 2, 35000, 36000, PlotOwnershipStatus.Owned, "rival-corp-01", "Apex Rival Holdings",
                "West Farm Access Lane", "Max 2 floors • Owned by Apex Rival Holdings");

            // Mixed-Use (2 - includes 1 Unavailable grey showcase)
            CreateCityLandPlot(plotsRoot.transform, "PLOT-MIX-01", "Crosstown Commons 01", "Crosstown Mixed-Use Corridor", ZoneType.MixedUse,
                new Vector3(88f, 0f, -24f), new Vector2(24f, 22f), 6, 66000, 69000, PlotOwnershipStatus.Available, "", "",
                "East Crosstown Boulevard", "Max 6 floors • Ground commercial + upper housing");
            CreateCityLandPlot(plotsRoot.transform, "PLOT-MIX-02", "Civic Transit Reserve", "Crosstown Mixed-Use Corridor", ZoneType.MixedUse,
                new Vector3(88f, 0f, -50f), new Vector2(22f, 22f), 6, 80000, 82000, PlotOwnershipStatus.Unavailable, "", "",
                "East Transit Corridor", "Unavailable — Reserved for municipal transit substation");

            // 5 Drivable / Interactive Construction Vehicles
            var vehRoot = new GameObject("VehiclesRoot");
            CreateCityVehicle(vehRoot.transform, "Assets/CivilEmpire/Models/Vehicles/Excavator.fbx", VehicleType.Excavator, "CAT-320 Excavator", 38000, true, new Vector3(-11f, 0f, 12f));
            CreateCityVehicle(vehRoot.transform, "Assets/CivilEmpire/Models/Vehicles/ConcreteMixer.fbx", VehicleType.ConcreteMixer, "Titan 6x4 Concrete Mixer", 44000, false, new Vector3(11f, 0f, 12f));
            CreateCityVehicle(vehRoot.transform, "Assets/CivilEmpire/Models/Vehicles/DumpTruck.fbx", VehicleType.DumpTruck, "HaulMaster Dump Truck", 34000, false, new Vector3(-11f, 0f, -11f));
            CreateCityVehicle(vehRoot.transform, "Assets/CivilEmpire/Models/Vehicles/TowerCrane.fbx", VehicleType.TowerCrane, "Liebherr SkyCrane 180", 82000, false, new Vector3(48f, 0f, 46f));
            CreateCityVehicle(vehRoot.transform, "Assets/CivilEmpire/Models/Vehicles/Bulldozer.fbx", VehicleType.Bulldozer, "CAT D6 Site Bulldozer", 42000, false, new Vector3(11f, 0f, -11f));

            // Physical Transit Signboard back to Phase 1 Construction Site
            var portalSign = PlacePrefab("PFB_InfoSignboard", landmarksRoot.transform, new Vector3(6.2f, 0.14f, 8.2f), 180f, false);
            portalSign.name = "Phase1TransitSign";
            var oldInter = portalSign.GetComponent<InteractableObject>();
            if (oldInter != null) Object.DestroyImmediate(oldInter);
            portalSign.AddComponent<ScenePortalSign>().Configure(
                CitySceneLoader.Phase1SceneName,
                "Travel to Oakwood Construction Site (Phase 1)");

            // Player Avatar + Camera + CityWorldBootstrap
            var playerGo = new GameObject("PlayerAvatar");
            playerGo.transform.position = new Vector3(0f, 0.12f, 6f);
            var cc = playerGo.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 0.94f, 0f);
            cc.height = 1.88f;
            cc.radius = 0.36f;
            cc.stepOffset = 0.35f;

            var engVisual = AssetDatabase.LoadAssetAtPath<GameObject>($"{CharacterPipelineBuilder.CharPrefabDir}/PFB_EngineerVisual.prefab");
            var wrkVisual = AssetDatabase.LoadAssetAtPath<GameObject>($"{CharacterPipelineBuilder.CharPrefabDir}/PFB_WorkerVisual.prefab");
            var charCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(CharacterPipelineBuilder.ControllerPath);
            var engFbx = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPipelineBuilder.EngineerFbxPath);

            GameObject visual = null;
            if (engVisual != null)
            {
                visual = (GameObject)PrefabUtility.InstantiatePrefab(engVisual, playerGo.transform);
                visual.name = "Visual";
            }
            else if (engFbx != null)
            {
                visual = (GameObject)PrefabUtility.InstantiatePrefab(engFbx, playerGo.transform);
                visual.name = "Visual";
            }

            var bridge = playerGo.AddComponent<PlayerAnimatorBridge>();
            var soBridge = new SerializedObject(bridge);
            if (visual != null) soBridge.FindProperty("targetAnimator").objectReferenceValue = visual.GetComponentInChildren<Animator>();
            soBridge.FindProperty("defaultController").objectReferenceValue = charCtrl;
            soBridge.ApplyModifiedPropertiesWithoutUndo();
            bridge.RefreshHeadRenderers();

            var pc = playerGo.AddComponent<PlayerController>();
            var soPc = new SerializedObject(pc);
            soPc.FindProperty("visualRoot").objectReferenceValue = visual;
            soPc.FindProperty("animatorBridge").objectReferenceValue = bridge;
            soPc.FindProperty("engineerRigPrefab").objectReferenceValue = engVisual;
            soPc.FindProperty("workerRigPrefab").objectReferenceValue = wrkVisual;
            soPc.FindProperty("characterAnimatorController").objectReferenceValue = charCtrl;
            soPc.ApplyModifiedPropertiesWithoutUndo();

            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0f, 3.2f, 0f);
            camGo.GetComponent<Camera>().farClipPlane = 550f;

            var rigGo = new GameObject("CameraRig");
            var rig = rigGo.AddComponent<CameraRigController>();
            rig.BindTarget(playerGo.transform, camGo.GetComponent<Camera>());

            var bootGo = new GameObject("CityWorldBootstrap");
            var bootstrap = bootGo.AddComponent<CityWorldBootstrap>();
            var so = new SerializedObject(bootstrap);
            AssignAsset(so, "workerAvatarPrefab", CharacterPipelineBuilder.EngineerFbxPath);
            AssignAsset(so, "excavatorPrefab", "Assets/CivilEmpire/Models/Vehicles/Excavator.fbx");
            AssignAsset(so, "concreteMixerPrefab", "Assets/CivilEmpire/Models/Vehicles/ConcreteMixer.fbx");
            AssignAsset(so, "dumpTruckPrefab", "Assets/CivilEmpire/Models/Vehicles/DumpTruck.fbx");
            AssignAsset(so, "towerCranePrefab", "Assets/CivilEmpire/Models/Vehicles/TowerCrane.fbx");
            AssignAsset(so, "cityHallPrefab", "Assets/CivilEmpire/Models/City/CityHall.fbx");
            AssignAsset(so, "bankBuildingPrefab", "Assets/CivilEmpire/Models/City/BankBuilding.fbx");
            AssignAsset(so, "supplyDepotPrefab", "Assets/CivilEmpire/Models/City/SupplyDepot.fbx");
            AssignAsset(so, "streetLampPrefab", "Assets/CivilEmpire/Models/City/StreetLamp.fbx");
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, CivilCityScenePath);
            Debug.Log($"[CivilEmpireCityBuilder] Built & saved {CivilCityScenePath}");
        }

        // =====================================================================
        // PREFAB & MATERIAL HELPERS
        // =====================================================================
        private enum RoadShape { Straight, Intersection4Way, TJunction, Turn90 }

        private struct BoxSpec
        {
            public Vector3 Center;
            public Vector3 Size;
            public BoxSpec(Vector3 c, Vector3 s) { Center = c; Size = s; }
        }

        private static GameObject BuildBuildingPrefab(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap,
            string title, string category, string desc, string specs, BoxSpec[] colliders)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }

            foreach (var c in colliders)
            {
                var col = root.AddComponent<BoxCollider>();
                col.center = c.Center;
                col.size = c.Size;
            }

            var inter = root.AddComponent<InteractableObject>();
            inter.Configure(title, category, desc, specs, 5.5f);

            string path = $"{CityPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildRoadPrefab(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap, RoadShape shape)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }

            switch (shape)
            {
                case RoadShape.Straight:
                    AddBoxCol(root, new Vector3(0f, 0.03f, 0f), new Vector3(10.0f, 0.06f, 16.0f));
                    AddBoxCol(root, new Vector3(-6.0f, 0.075f, 0f), new Vector3(2.0f, 0.15f, 16.0f));
                    AddBoxCol(root, new Vector3(6.0f, 0.075f, 0f), new Vector3(2.0f, 0.15f, 16.0f));
                    break;
                case RoadShape.Intersection4Way:
                    AddBoxCol(root, new Vector3(0f, 0.03f, 0f), new Vector3(18.0f, 0.06f, 10.0f));
                    AddBoxCol(root, new Vector3(0f, 0.03f, 0f), new Vector3(10.0f, 0.06f, 18.0f));
                    foreach (float sx in new[] { -7f, 7f })
                    {
                        foreach (float sz in new[] { -6.14f, 6.14f })
                            AddBoxCol(root, new Vector3(sx, 0.075f, sz), new Vector3(4.0f, 0.15f, 2.0f));
                    }
                    break;
                case RoadShape.TJunction:
                    AddBoxCol(root, new Vector3(0f, 0.03f, 0f), new Vector3(18.0f, 0.06f, 10.0f));
                    AddBoxCol(root, new Vector3(0f, 0.03f, 4.5f), new Vector3(10.0f, 0.06f, 9.0f));
                    AddBoxCol(root, new Vector3(0f, 0.075f, -6.0f), new Vector3(18.0f, 0.15f, 2.0f));
                    foreach (float sx in new[] { -7f, 7f })
                        AddBoxCol(root, new Vector3(sx, 0.075f, 6.0f), new Vector3(4.0f, 0.15f, 2.0f));
                    break;
                case RoadShape.Turn90:
                    AddBoxCol(root, new Vector3(0f, 0.03f, 2.0f), new Vector3(10.0f, 0.06f, 14.0f));
                    AddBoxCol(root, new Vector3(2.0f, 0.03f, 0f), new Vector3(14.0f, 0.06f, 10.0f));
                    AddBoxCol(root, new Vector3(-6.0f, 0.075f, 1.0f), new Vector3(2.0f, 0.15f, 16.0f));
                    AddBoxCol(root, new Vector3(1.0f, 0.075f, -6.0f), new Vector3(16.0f, 0.15f, 2.0f));
                    break;
            }

            string path = $"{CityPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildSimpleCityPrefab(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap,
            bool addCollider, BoxSpec colSpec, string title, string category, string desc, string specs)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }

            if (addCollider)
            {
                AddBoxCol(root, colSpec.Center, colSpec.Size);
            }

            var inter = root.AddComponent<InteractableObject>();
            inter.Configure(title, category, desc, specs, 4.5f);

            string path = $"{CityPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildLandPropPrefab(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap, BoxSpec colliderSpec)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }
            AddBoxCol(root, colliderSpec.Center, colliderSpec.Size);

            string path = $"{LandPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildArchPrefabPair(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap, BoxSpec colliderSpec)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }
            AddBoxCol(root, colliderSpec.Center, colliderSpec.Size);

            string archPath = $"{ArchPrefabDir}/{prefabName}.prefab";
            string resPath = $"{ArchResPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, archPath);
            AssetDatabase.CopyAsset(archPath, resPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        [MenuItem("CivilEmpire/Phase 8/Build Marketplace Vehicles & Material Prefabs")]
        public static void BuildPhase8MarketPrefabs()
        {
            const string vehResDir = "Assets/CivilEmpire/Resources/Vehicles";
            EnsureDir(CityPrefabDir);
            EnsureDir(ConstrResPrefabDir);
            EnsureDir(vehResDir);

            var emptyMatMap = new Dictionary<string, Material>();

            BuildConstrPropPair("PFB_GlassSheetRack", "Assets/CivilEmpire/Models/Construction/GlassSheetRack.fbx", emptyMatMap,
                new BoxSpec(new Vector3(0f, 0.8f, 0f), new Vector3(1.2f, 1.6f, 2.2f)));
            BuildConstrPropPair("PFB_TimberStack", "Assets/CivilEmpire/Models/Construction/TimberStack.fbx", emptyMatMap,
                new BoxSpec(new Vector3(0f, 0.5f, 0f), new Vector3(1.4f, 1.0f, 2.4f)));
            BuildConstrPropPair("PFB_TileBoxPallet", "Assets/CivilEmpire/Models/Construction/TileBoxPallet.fbx", emptyMatMap,
                new BoxSpec(new Vector3(0f, 0.4f, 0f), new Vector3(1.3f, 0.8f, 1.3f)));
            BuildConstrPropPair("PFB_CableReelRack", "Assets/CivilEmpire/Models/Construction/CableReelRack.fbx", emptyMatMap,
                new BoxSpec(new Vector3(0f, 0.55f, 0f), new Vector3(1.2f, 1.1f, 1.4f)));
            BuildConstrPropPair("PFB_PaintBucketPallet", "Assets/CivilEmpire/Models/Construction/PaintBucketPallet.fbx", emptyMatMap,
                new BoxSpec(new Vector3(0f, 0.48f, 0f), new Vector3(1.25f, 0.96f, 1.25f)));

            foreach (string existingProp in new[] { "PFB_RebarBundle", "PFB_MaterialPallet", "PFB_ConcretePipeStack", "PFB_ScaffoldingTower" })
            {
                string src = $"{CityPrefabDir}/{existingProp}.prefab";
                string dst = $"{ConstrResPrefabDir}/{existingProp}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(src) != null)
                {
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(dst) != null) AssetDatabase.DeleteAsset(dst);
                    AssetDatabase.CopyAsset(src, dst);
                }
            }

            var vehicles = new[]
            {
                ("PFB_PickupDeliveryTruck", "Assets/CivilEmpire/Models/Vehicles/PickupDeliveryTruck.fbx", new BoxSpec(new Vector3(0f, 0.95f, 0f), new Vector3(2.0f, 1.9f, 4.7f))),
                ("PFB_CargoBoxTruck", "Assets/CivilEmpire/Models/Vehicles/CargoBoxTruck.fbx", new BoxSpec(new Vector3(0f, 1.55f, 0f), new Vector3(2.4f, 3.1f, 6.4f))),
                ("PFB_HeavyFreightTruck", "Assets/CivilEmpire/Models/Vehicles/HeavyFreightTruck.fbx", new BoxSpec(new Vector3(0f, 1.5f, 0f), new Vector3(2.5f, 3.0f, 8.3f))),
                ("PFB_FlatbedSteelTruck", "Assets/CivilEmpire/Models/Vehicles/FlatbedSteelTruck.fbx", new BoxSpec(new Vector3(0f, 1.3f, 0f), new Vector3(2.5f, 2.6f, 8.5f))),
                ("PFB_Forklift", "Assets/CivilEmpire/Models/Vehicles/Forklift.fbx", new BoxSpec(new Vector3(0f, 1.15f, 0.2f), new Vector3(1.35f, 2.3f, 2.6f))),
                ("PFB_RoadRoller", "Assets/CivilEmpire/Models/Vehicles/RoadRoller.fbx", new BoxSpec(new Vector3(0f, 1.45f, 0f), new Vector3(2.3f, 2.9f, 4.2f))),
                ("PFB_WaterTanker", "Assets/CivilEmpire/Models/Vehicles/WaterTanker.fbx", new BoxSpec(new Vector3(0f, 1.45f, 0f), new Vector3(2.4f, 2.9f, 6.9f))),
                ("PFB_SiteGenerator", "Assets/CivilEmpire/Models/Vehicles/SiteGenerator.fbx", new BoxSpec(new Vector3(0f, 0.75f, 0f), new Vector3(1.3f, 1.5f, 2.5f)))
            };

            foreach (var (pname, fbxPath, cSpec) in vehicles)
            {
                var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (fbx == null) continue;
                var root = new GameObject(pname);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                AddBoxCol(root, cSpec.Center, cSpec.Size);

                string cityPath = $"{CityPrefabDir}/{pname}.prefab";
                string resPath = $"{vehResDir}/{pname}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, cityPath);
                if (AssetDatabase.LoadAssetAtPath<GameObject>(resPath) != null) AssetDatabase.DeleteAsset(resPath);
                AssetDatabase.CopyAsset(cityPath, resPath);
                Object.DestroyImmediate(root);
            }

            string mixerSrc = $"{CityPrefabDir}/PFB_ConcreteMixer.prefab";
            string mixerDst = $"{vehResDir}/PFB_ConcreteMixer.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(mixerSrc) != null)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(mixerDst) != null) AssetDatabase.DeleteAsset(mixerDst);
                AssetDatabase.CopyAsset(mixerSrc, mixerDst);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CivilEmpireCityBuilder] Built Phase 8 Marketplace Vehicle & Material Prefabs.");
        }

        private static GameObject BuildConstrPropPair(string prefabName, string fbxPath, Dictionary<string, Material> pbrMap, BoxSpec colliderSpec)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var root = new GameObject(prefabName);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                RemapMaterials(model, pbrMap);
            }
            AddBoxCol(root, colliderSpec.Center, colliderSpec.Size);

            string cityPath = $"{CityPrefabDir}/{prefabName}.prefab";
            string resPath = $"{ConstrResPrefabDir}/{prefabName}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, cityPath);
            if (AssetDatabase.LoadAssetAtPath<GameObject>(resPath) != null) AssetDatabase.DeleteAsset(resPath);
            AssetDatabase.CopyAsset(cityPath, resPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildConstructionPlotBasePrefab(Dictionary<string, Material> pbrMap)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CivilEmpire/Models/Construction/ConstructionPlotBase.fbx");
            var boardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{LandPrefabDir}/PFB_LandSaleBoard.prefab");
            var markerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{LandPrefabDir}/PFB_PlotBoundaryMarker.prefab");
            var apronPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{LandPrefabDir}/PFB_PlotEntranceApron.prefab");
            var fencePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{LandPrefabDir}/PFB_ConstructionBoundaryFence.prefab");

            var root = new GameObject("PFB_ConstructionPlotBase");

            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                model.name = "Model";
                model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
                RemapMaterials(model, pbrMap);
            }

            // Solid walkable gravel pad collider (non-trigger)
            AddBoxCol(root, new Vector3(0f, 0.04f, 0f), new Vector3(22f, 0.08f, 22f));

            // Interaction trigger zone covering the plot & roadside entrance
            var trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1.5f, -0.5f);
            trigger.size = new Vector3(23f, 3.0f, 24f);

            // Roadside Driveway Entrance Apron (South boundary center)
            if (apronPrefab != null)
            {
                var apron = (GameObject)PrefabUtility.InstantiatePrefab(apronPrefab, root.transform);
                apron.name = "PlotEntranceApron";
                apron.transform.localPosition = new Vector3(0f, 0f, -11.4f);
            }

            // Dedicated Land Sale & Plot Info Board near roadside entrance
            if (boardPrefab != null)
            {
                var board = (GameObject)PrefabUtility.InstantiatePrefab(boardPrefab, root.transform);
                board.name = "PlotSaleBoard";
                board.transform.localPosition = new Vector3(5.2f, 0f, -10.8f);
            }

            // 4 Corner Survey Boundary Markers with emissive status bands
            if (markerPrefab != null)
            {
                Vector3[] corners =
                {
                    new Vector3(-10.8f, 0f, -10.8f),
                    new Vector3(10.8f, 0f, -10.8f),
                    new Vector3(-10.8f, 0f, 10.8f),
                    new Vector3(10.8f, 0f, 10.8f)
                };
                for (int i = 0; i < corners.Length; i++)
                {
                    var m = (GameObject)PrefabUtility.InstantiatePrefab(markerPrefab, root.transform);
                    m.name = $"BoundaryCornerMarker_{i + 1}";
                    m.transform.localPosition = corners[i];
                }
            }

            // Modular Perimeter Boundary Fences (flanking West, East & North; leaving South driveway clear)
            if (fencePrefab != null)
            {
                var fW1 = (GameObject)PrefabUtility.InstantiatePrefab(fencePrefab, root.transform);
                fW1.transform.SetLocalPositionAndRotation(new Vector3(-11f, 0f, -4f), Quaternion.Euler(0f, 90f, 0f));
                var fW2 = (GameObject)PrefabUtility.InstantiatePrefab(fencePrefab, root.transform);
                fW2.transform.SetLocalPositionAndRotation(new Vector3(-11f, 0f, 4f), Quaternion.Euler(0f, 90f, 0f));
                var fE1 = (GameObject)PrefabUtility.InstantiatePrefab(fencePrefab, root.transform);
                fE1.transform.SetLocalPositionAndRotation(new Vector3(11f, 0f, -4f), Quaternion.Euler(0f, 90f, 0f));
                var fE2 = (GameObject)PrefabUtility.InstantiatePrefab(fencePrefab, root.transform);
                fE2.transform.SetLocalPositionAndRotation(new Vector3(11f, 0f, 4f), Quaternion.Euler(0f, 90f, 0f));
            }

            var inter = root.AddComponent<InteractableObject>();
            inter.ConfigurePlot("PLOT-01", "Player Plot #01", "Land Plot", "Surveyed construction plot.", "22m x 22m", 12.5f);

            string path = $"{CityPrefabDir}/PFB_ConstructionPlotBase.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static void SyncPhase1Prefabs(Dictionary<string, Material> pbrMap)
        {
            // Keep Phase1/EmptyLandPlot.prefab using the upgraded ConstructionPlotBase model
            var plotBase = AssetDatabase.LoadAssetAtPath<GameObject>($"{CityPrefabDir}/PFB_ConstructionPlotBase.prefab");
            if (plotBase != null)
            {
                AssetDatabase.CopyAsset($"{CityPrefabDir}/PFB_ConstructionPlotBase.prefab", $"{Phase1PrefabDir}/EmptyLandPlot.prefab");
            }
            CopyCityPrefabToPhase1("PFB_BoundaryWall", "BoundaryWall");
            CopyCityPrefabToPhase1("PFB_BroadleafTree", "BroadleafTree");
            CopyCityPrefabToPhase1("PFB_PineTree", "PineTree");
            CopyCityPrefabToPhase1("PFB_Excavator", "ExcavatorProp");
            CopyCityPrefabToPhase1("PFB_MaterialPallet", "MaterialPallet");
            CopyCityPrefabToPhase1("PFB_ResidentialHouse", "NearbyHouse");
            CopyCityPrefabToPhase1("PFB_CommercialBuilding", "NearbyOffice");
        }

        private static void CopyCityPrefabToPhase1(string cityName, string phase1Name)
        {
            string src = $"{CityPrefabDir}/{cityName}.prefab";
            string dst = $"{Phase1PrefabDir}/{phase1Name}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(src) != null)
            {
                AssetDatabase.CopyAsset(src, dst);
            }
        }

        private static void CreateCityLandPlot(
            Transform parent,
            string id,
            string title,
            string district,
            ZoneType zone,
            Vector3 pos,
            Vector2 dims,
            int maxFloors,
            double basePrice,
            double marketPrice,
            PlotOwnershipStatus status,
            string ownerId,
            string ownerName,
            string roadAccess,
            string restrictions)
        {
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{CityPrefabDir}/PFB_ConstructionPlotBase.prefab");
            GameObject go = basePrefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, parent)
                : new GameObject(id);
            go.name = id;
            go.transform.position = pos;

            // Remove Phase1 InteractableObject on City plots so IInteractable LandPlot handles interaction cleanly
            var p1Inter = go.GetComponent<InteractableObject>();
            if (p1Inter != null) Object.DestroyImmediate(p1Inter);

            Renderer padRenderer = null;
            var padTf = go.transform.Find("Model/PlotGravelPad");
            if (padTf != null) padRenderer = padTf.GetComponent<Renderer>();
            if (padRenderer == null) padRenderer = go.GetComponentInChildren<Renderer>();

            var plot = go.AddComponent<LandPlot>();
            plot.ConfigureDetailed(id, title, district, zone, dims, maxFloors, basePrice, marketPrice,
                status, ownerId, ownerName, roadAccess, restrictions, padRenderer);
            go.AddComponent<ConstructionSite>();
            go.AddComponent<SiteWorkerCrewController>();
            go.AddComponent<Blueprint3DPreviewer>();
        }

        private static void CreateCityVehicle(Transform parent, string fbxPath, VehicleType type, string title, double price, bool owned, Vector3 pos)
        {
            var go = new GameObject(title);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbx != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, go.transform);
                model.name = "Model";
            }
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.4f, 0f);
            box.size = new Vector3(2.8f, 2.8f, 5.4f);
            var veh = go.AddComponent<ConstructionVehicle>();
            veh.Configure(type, title, price, owned);
        }

        private static GameObject PlacePrefab(string prefabName, Transform parent, Vector3 pos, float yawDeg, bool isStaticObj)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{CityPrefabDir}/{prefabName}.prefab");
            GameObject go = prefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent)
                : new GameObject(prefabName);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDeg, 0f));
            if (isStaticObj) go.isStatic = true;
            return go;
        }

        private static void RemapMaterials(GameObject root, Dictionary<string, Material> pbrMap)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var mats = renderers[i].sharedMaterials;
                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    string cleanName = mats[m].name.Replace(" (Instance)", "").Trim();
                    if (pbrMap.TryGetValue(cleanName, out var replacement))
                    {
                        mats[m] = replacement;
                        changed = true;
                    }
                }
                if (changed) renderers[i].sharedMaterials = mats;
            }
        }

        private static void AddBoxCol(GameObject root, Vector3 center, Vector3 size)
        {
            var col = root.AddComponent<BoxCollider>();
            col.center = center;
            col.size = size;
        }

        private static GameObject CreateCityTerrain(string name, string assetPath, float size, float height, float flatDist,
            float yardMinX, float yardMaxX, float yardMinZ, float yardMaxZ)
        {
            var existing = AssetDatabase.LoadAssetAtPath<TerrainData>(assetPath);
            if (existing != null) AssetDatabase.DeleteAsset(assetPath);

            var td = new TerrainData
            {
                heightmapResolution = 129,
                size = new Vector3(size, height, size)
            };

            int res = td.heightmapResolution;
            float[,] heights = new float[res, res];
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    float wx = (x / (float)(res - 1) - 0.5f) * size;
                    float wz = (y / (float)(res - 1) - 0.5f) * size;
                    float dist = Mathf.Max(Mathf.Abs(wx) - flatDist, Mathf.Abs(wz) - flatDist);
                    if (dist <= 0f)
                    {
                        heights[y, x] = 0f;
                    }
                    else
                    {
                        float blend = Mathf.Clamp01(dist / 42f);
                        float hill = Mathf.PerlinNoise(wx * 0.022f + 12f, wz * 0.022f + 12f) * 0.62f;
                        heights[y, x] = blend * blend * hill;
                    }
                }
            }
            td.SetHeights(0, 0, heights);

            AssetDatabase.CreateAsset(td, assetPath);

            var grassTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Phase1MatDir}/Phase1_GrassTex.png")
                           ?? CreateTileTexture("Phase1_GrassTex", new Color(0.24f, 0.39f, 0.18f), new Color(0.18f, 0.32f, 0.13f), 0.35f, true);
            var earthTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Phase1MatDir}/Phase1_EarthTex.png")
                           ?? CreateTileTexture("Phase1_EarthTex", new Color(0.45f, 0.37f, 0.27f), new Color(0.36f, 0.29f, 0.21f), 0.35f, true);

            var grassLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>($"{Phase1MatDir}/TerrainGrassLayer.terrainlayer")
                             ?? new TerrainLayer { diffuseTexture = grassTex, tileSize = new Vector2(8f, 8f) };
            var earthLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>($"{Phase1MatDir}/TerrainEarthLayer.terrainlayer")
                             ?? new TerrainLayer { diffuseTexture = earthTex, tileSize = new Vector2(6f, 6f) };
            if (!AssetDatabase.Contains(grassLayer)) AssetDatabase.CreateAsset(grassLayer, $"{Phase1MatDir}/TerrainGrassLayer.terrainlayer");
            if (!AssetDatabase.Contains(earthLayer)) AssetDatabase.CreateAsset(earthLayer, $"{Phase1MatDir}/TerrainEarthLayer.terrainlayer");
            td.terrainLayers = new[] { grassLayer, earthLayer };

            int alphaRes = td.alphamapResolution;
            float[,,] splat = new float[alphaRes, alphaRes, 2];
            for (int y = 0; y < alphaRes; y++)
            {
                for (int x = 0; x < alphaRes; x++)
                {
                    float wx = (x / (float)(alphaRes - 1) - 0.5f) * size;
                    float wz = (y / (float)(alphaRes - 1) - 0.5f) * size;
                    bool inYard = wx >= yardMinX && wx <= yardMaxX && wz >= yardMinZ && wz <= yardMaxZ;
                    splat[y, x, 0] = inYard ? 0.15f : 0.94f;
                    splat[y, x, 1] = inYard ? 0.85f : 0.06f;
                }
            }
            td.SetAlphamaps(0, 0, splat);
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssets();

            var go = Terrain.CreateTerrainGameObject(td);
            go.name = name;
            go.transform.position = new Vector3(-size * 0.5f, 0f, -size * 0.5f);
            return go;
        }

        private static void ConfigureSkyAndLighting(bool warmMorning)
        {
            var sunGo = new GameObject("Sun Light", typeof(Light));
            var sun = sunGo.GetComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.38f;
            sun.color = warmMorning ? new Color(1.0f, 0.96f, 0.89f) : new Color(1.0f, 0.95f, 0.87f);
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.78f;
            sunGo.transform.rotation = Quaternion.Euler(46f, -38f, 0f);
            RenderSettings.sun = sun;

            var skyMat = AssetDatabase.LoadAssetAtPath<Material>($"{Phase1MatDir}/Phase1_ProceduralSky.mat");
            if (skyMat == null)
            {
                Shader skyShader = Shader.Find("Skybox/Procedural");
                if (skyShader != null)
                {
                    skyMat = new Material(skyShader);
                    skyMat.SetFloat("_SunSize", 0.04f);
                    skyMat.SetFloat("_AtmosphereThickness", 0.95f);
                    skyMat.SetColor("_SkyTint", new Color(0.38f, 0.58f, 0.86f));
                    skyMat.SetColor("_GroundColor", new Color(0.34f, 0.36f, 0.32f));
                    skyMat.SetFloat("_Exposure", 1.15f);
                    AssetDatabase.CreateAsset(skyMat, $"{Phase1MatDir}/Phase1_ProceduralSky.mat");
                }
            }
            if (skyMat != null) RenderSettings.skybox = skyMat;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.70f, 0.88f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.65f, 0.68f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.28f, 0.24f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0022f;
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

        private static Material CreatePbrMaterial(string matName, Color tint, Texture2D baseTex, float metallic, float smoothness)
        {
            string path = $"{CityMatDir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            if (baseTex != null) mat.SetTexture("_BaseMap", baseTex);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateEmissiveMaterial(string matName, Color baseCol, Color emissionCol)
        {
            string path = $"{CityMatDir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", baseCol);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Smoothness", 0.75f);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissionCol);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D CreateTileTexture(string name, Color a, Color b, float contrast, bool inPhase1Dir)
        {
            string dir = inPhase1Dir ? Phase1MatDir : CityTexDir;
            string path = $"{dir}/{name}.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float n = Mathf.PerlinNoise(x * 0.16f, y * 0.16f);
                    float fine = Mathf.PerlinNoise(x * 0.55f + 23f, y * 0.55f + 23f) * 0.35f;
                    float t = Mathf.Clamp01((n * 0.7f + fine) * contrast + (1f - contrast) * 0.5f);
                    tex.SetPixel(x, y, Color.Lerp(a, b, t));
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D CreateBrickTexture(string name, Color brickA, Color brickB, Color mortar)
        {
            string path = $"{CityTexDir}/{name}.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true);
            for (int y = 0; y < 128; y++)
            {
                int row = y / 16;
                int ry = y % 16;
                int offset = (row % 2) * 16;
                for (int x = 0; x < 128; x++)
                {
                    int rx = (x + offset) % 32;
                    bool isMortar = ry < 2 || rx < 2;
                    if (isMortar)
                    {
                        tex.SetPixel(x, y, mortar);
                    }
                    else
                    {
                        float n = Mathf.PerlinNoise((x + row * 17) * 0.08f, y * 0.12f);
                        tex.SetPixel(x, y, Color.Lerp(brickA, brickB, n));
                    }
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D CreateCorrugatedTexture(string name, Color ridge, Color valley)
        {
            string path = $"{CityTexDir}/{name}.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float wave = Mathf.Sin((x / 128f) * Mathf.PI * 16f) * 0.5f + 0.5f;
                    tex.SetPixel(x, y, Color.Lerp(valley, ridge, wave));
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D CreateWoodTexture(string name, Color a, Color b)
        {
            string path = $"{CityTexDir}/{name}.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float grain = Mathf.PerlinNoise(x * 0.04f, y * 0.35f);
                    tex.SetPixel(x, y, Color.Lerp(a, b, grain));
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void AssignAsset(SerializedObject so, string propName, string assetPath)
        {
            var prop = so.FindProperty(propName);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prop != null && asset != null) prop.objectReferenceValue = asset;
        }

        private static void EnsureDir(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }
    }
}
