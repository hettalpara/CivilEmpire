using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Construction
{
    public sealed class ConstructionPropSet
    {
        public GameObject Wheelbarrow;
        public GameObject CementBags;
        public GameObject SandAggregatePile;
        public GameObject RebarCage;
        public GameObject ConcreteFormwork;
        public GameObject SafetyGearRack;
        public GameObject Scaffolding;

        public static ConstructionPropSet LoadFromResources()
        {
            return new ConstructionPropSet
            {
                Wheelbarrow = Resources.Load<GameObject>("Construction/PFB_Wheelbarrow"),
                CementBags = Resources.Load<GameObject>("Construction/PFB_CementBagStack"),
                SandAggregatePile = Resources.Load<GameObject>("Construction/PFB_SandAggregatePile"),
                RebarCage = Resources.Load<GameObject>("Construction/PFB_RebarCage"),
                ConcreteFormwork = Resources.Load<GameObject>("Construction/PFB_ConcreteFormwork"),
                SafetyGearRack = Resources.Load<GameObject>("Construction/PFB_SafetyGearRack"),
                Scaffolding = Resources.Load<GameObject>("Construction/PFB_ScaffoldingTower")
            };
        }
    }

    /// <summary>
    /// Renders real-time, stage-by-stage progressive 3D building geometry on the plot directly
    /// from the approved ArchitecturalDesignDocument (or fallback FloorPlanBlueprint).
    /// </summary>
    public static class ProgressiveConstructionVisualizer
    {
        private static readonly Dictionary<string, Material> MatCache = new();

        public static ArchitecturalDesignDocument ResolveDesign(ArchitecturalDesignDocument doc, FloorPlanBlueprint bp, string plotId)
        {
            if (doc != null && doc.floors != null && doc.floors.Count > 0) return doc;
            var fallback = new ArchitecturalDesignDocument
            {
                buildingName = bp != null ? bp.projectName : "Construction Project"
            };
            ZoneType z = bp != null ? bp.targetZone : ZoneType.Residential;
            int floors = bp != null ? Mathf.Max(1, bp.floors) : 2;
            fallback.GenerateTemplate(plotId, z, 22f, 22f, floors);
            return fallback;
        }

        public static void RebuildProgress(
            Transform structureRoot,
            ArchitecturalDesignDocument doc,
            ConstructionLifecycleStage activeStage,
            float activeProgress01,
            bool[] completedStages,
            bool isComplete,
            ConstructionPropSet props = null,
            ArchPrefabSet archPrefabs = null)
        {
            if (structureRoot == null || doc == null || doc.floors.Count == 0) return;
            props ??= ConstructionPropSet.LoadFromResources();
            archPrefabs ??= ArchPrefabSet.LoadFromResourcesOrNull();

            for (int i = structureRoot.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(structureRoot.GetChild(i).gameObject);
            }

            float stagePct(ConstructionLifecycleStage s)
            {
                if (isComplete) return 1f;
                int idx = (int)s;
                if (completedStages != null && idx < completedStages.Length && completedStages[idx]) return 1f;
                if (activeStage == s) return Mathf.Clamp01(activeProgress01);
                return (int)activeStage > idx ? 1f : 0f;
            }

            doc.GetBuildingDimensions(out float bw, out float bl);
            bw = Mathf.Max(6f, bw);
            bl = Mathf.Max(6f, bl);
            doc.floors[0].ComputeBounds(out Vector2 bMin, out Vector2 bMax);
            Vector3 bCenter = new((bMin.x + bMax.x) * 0.5f, 0f, (bMin.y + bMax.y) * 0.5f);

            float prepP = stagePct(ConstructionLifecycleStage.SitePreparation);
            float excP = stagePct(ConstructionLifecycleStage.Excavation);
            float fndP = stagePct(ConstructionLifecycleStage.Foundation);
            float strP = stagePct(ConstructionLifecycleStage.StructuralFramework);
            float brkP = stagePct(ConstructionLifecycleStage.Brickwork);
            float roofP = stagePct(ConstructionLifecycleStage.Roofing);
            float mepP = stagePct(ConstructionLifecycleStage.ElectricalAndPlumbing);
            float plsP = stagePct(ConstructionLifecycleStage.Plastering);
            float finP = stagePct(ConstructionLifecycleStage.Finishing);

            // Stage 0: Site Preparation (temporary props hidden once completed to leave clean property)
            if (!isComplete && (activeStage == ConstructionLifecycleStage.SitePreparation || prepP > 0.01f))
            {
                SpawnPropOrBox(props.SafetyGearRack, "SiteSafetyPPE", structureRoot, new Vector3(-bw * 0.5f - 1.8f, 0.06f, -bl * 0.5f - 1.2f), Quaternion.identity, Vector3.one, new Color(0.9f, 0.45f, 0.1f));
                if (prepP > 0.35f)
                {
                    SpawnPropOrBox(props.Wheelbarrow, "SiteWheelbarrow", structureRoot, new Vector3(bw * 0.5f + 1.5f, 0.06f, -bl * 0.4f), Quaternion.Euler(0, 35f, 0), Vector3.one, new Color(0.92f, 0.42f, 0.10f));
                    SpawnPropOrBox(props.CementBags, "CementStock", structureRoot, new Vector3(-bw * 0.5f - 1.6f, 0.06f, 0f), Quaternion.identity, Vector3.one, new Color(0.76f, 0.74f, 0.70f));
                    SpawnPropOrBox(props.SandAggregatePile, "AggregateStock", structureRoot, new Vector3(-bw * 0.5f - 2.0f, 0.06f, 3.2f), Quaternion.identity, Vector3.one, new Color(0.78f, 0.68f, 0.44f));
                }
            }

            // Stage 1: Excavation (pit depth increases visually with progress)
            if (excP > 0.01f)
            {
                float excDepth = Mathf.Lerp(0.08f, 0.38f, excP);
                SpawnBlock("ExcavationEarthBed", structureRoot, bCenter + new Vector3(0f, 0.04f, 0f), Quaternion.identity,
                    new Vector3(bw + 1.4f, excDepth * 0.35f, bl + 1.4f), new Color(0.34f, 0.23f, 0.14f), false);

                if (excP > 0.25f)
                {
                    var groundWalls = doc.floors[0].walls;
                    for (int i = 0; i < groundWalls.Count; i++)
                    {
                        var w = groundWalls[i];
                        Vector2 mid = w.Midpoint;
                        SpawnBlock($"Trench_{i}", structureRoot, new Vector3(mid.x, 0.06f, mid.y),
                            Quaternion.Euler(0, -w.AngleDeg, 0), new Vector3(w.LengthMeters, 0.10f, 0.65f * excP), new Color(0.24f, 0.17f, 0.10f), false);
                    }
                }
            }

            // Stage 2: Foundation (Soil Bed + PCC -> Reinforcement Steel -> Formwork -> Poured Concrete)
            if (fndP > 0.01f)
            {
                // 2a. PCC Blinding Concrete Bed
                SpawnBlock("Foundation_PCC", structureRoot, bCenter + new Vector3(0f, 0.10f, 0f), Quaternion.identity,
                    new Vector3(bw + 0.8f, 0.12f, bl + 0.8f), new Color(0.56f, 0.56f, 0.54f), true);

                // 2b. Foundation Reinforcement Steel Grid (appears BEFORE concrete pour)
                if (fndP >= 0.25f)
                {
                    var groundWalls = doc.floors[0].walls;
                    for (int i = 0; i < groundWalls.Count; i++)
                    {
                        var w = groundWalls[i];
                        Vector2 mid = w.Midpoint;
                        SpawnBlock($"FndRebar_{i}", structureRoot, new Vector3(mid.x, 0.20f, mid.y),
                            Quaternion.Euler(0, -w.AngleDeg, 0), new Vector3(w.LengthMeters, 0.08f, 0.34f), new Color(0.46f, 0.24f, 0.16f), false);
                    }
                }

                // 2c. Temporary Shuttering Formwork (visible during pour, cleared on Inspection/Completion)
                if (fndP >= 0.50f && !isComplete)
                {
                    SpawnPropOrBox(props.ConcreteFormwork, "FndFormwork_S", structureRoot, bCenter + new Vector3(0f, 0.08f, -bl * 0.5f - 0.35f), Quaternion.identity, new Vector3(bw / 2.4f, 0.45f, 1f), new Color(0.64f, 0.44f, 0.22f));
                    SpawnPropOrBox(props.ConcreteFormwork, "FndFormwork_N", structureRoot, bCenter + new Vector3(0f, 0.08f, bl * 0.5f + 0.35f), Quaternion.Euler(0, 180f, 0), new Vector3(bw / 2.4f, 0.45f, 1f), new Color(0.64f, 0.44f, 0.22f));
                }

                // 2d. Poured & Cured RC Foundation Plinth
                if (fndP >= 0.68f)
                {
                    float pourFrac = Mathf.InverseLerp(0.68f, 1.0f, fndP);
                    Color concreteCol = Color.Lerp(new Color(0.45f, 0.47f, 0.46f), new Color(0.66f, 0.67f, 0.66f), pourFrac);
                    SpawnBlock("Foundation_RCSlab", structureRoot, bCenter + new Vector3(0f, 0.18f * pourFrac + 0.08f, 0f), Quaternion.identity,
                        new Vector3(bw + 0.4f, Mathf.Max(0.06f, 0.28f * pourFrac), bl + 0.4f), concreteCol, true);
                }
            }

            // Build Floor-by-Floor Structural, Brickwork, MEP, Plaster & Finishing Geometry
            float curY = 0.26f;
            for (int f = 0; f < doc.floors.Count; f++)
            {
                var fl = doc.floors[f];
                float fh = Mathf.Max(2.4f, fl.floorHeightMeters);

                // Stage 3: Structural Framework (Rebar Cages -> Columns -> Beams -> RC Floor Slabs)
                if (strP > 0.01f)
                {
                    for (int k = 0; k < fl.fixtures.Count; k++)
                    {
                        var fx = fl.fixtures[k];
                        if (fx.kind != ArchComponentKind.Column) continue;

                        if (strP >= 0.05f && strP < 0.55f)
                        {
                            SpawnPropOrBox(props.RebarCage, $"ColRebar_{f}_{k}", structureRoot,
                                new Vector3(fx.position.x, curY, fx.position.y), Quaternion.identity, new Vector3(1f, fh / 3.2f, 1f), new Color(0.44f, 0.24f, 0.16f));
                        }
                        if (strP >= 0.28f)
                        {
                            float colGrow = Mathf.InverseLerp(0.28f, 0.65f, strP);
                            float colH = fh * colGrow;
                            SpawnBlock($"RC_Column_{f}_{k}", structureRoot,
                                new Vector3(fx.position.x, curY + colH * 0.5f, fx.position.y),
                                Quaternion.Euler(0, -fx.rotationDeg, 0),
                                new Vector3(fx.widthMeters, colH, fx.depthMeters), new Color(0.66f, 0.67f, 0.68f), true);
                        }
                    }

                    // Structural Beams (above floor)
                    if (strP >= 0.60f)
                    {
                        float beamGrow = Mathf.InverseLerp(0.60f, 0.85f, strP);
                        for (int w = 0; w < fl.walls.Count; w++)
                        {
                            if (!fl.walls[w].isExternal) continue;
                            var wall = fl.walls[w];
                            Vector2 mid = wall.Midpoint;
                            SpawnBlock($"RC_Beam_{f}_{w}", structureRoot,
                                new Vector3(mid.x, curY + fh - 0.16f, mid.y),
                                Quaternion.Euler(0, -wall.AngleDeg, 0),
                                new Vector3(wall.LengthMeters * beamGrow, 0.30f, 0.28f), new Color(0.62f, 0.63f, 0.64f), true);
                        }
                    }

                    // Reinforced Concrete Slab at floor top
                    if (strP >= 0.80f)
                    {
                        float slabGrow = Mathf.InverseLerp(0.80f, 1.0f, strP);
                        Color slabColor = finP >= 0.3f
                            ? ProceduralBuildingBuilder.CreateArchMaterial(doc.materials.floorMaterial, Color.white).color
                            : new Color(0.64f, 0.65f, 0.66f);

                        SpawnBlock($"RC_FloorSlab_{f}", structureRoot,
                            new Vector3(bCenter.x, curY + fh - 0.06f, bCenter.z),
                            Quaternion.identity, new Vector3(bw * slabGrow + 0.2f, 0.18f, bl * slabGrow + 0.2f), slabColor, true);
                    }
                }

                // Stage 4: Brickwork + Stage 7 Plastering + Stage 8 Painted Facade (Walls grow course-by-course!)
                if (brkP > 0.01f)
                {
                    if (!isComplete && brkP > 0.2f && f == 0)
                    {
                        SpawnPropOrBox(props.Scaffolding, "SiteScaffolding_L", structureRoot, bCenter + new Vector3(-bw * 0.5f - 1.2f, 0.08f, 0f), Quaternion.Euler(0, 90f, 0), Vector3.one, new Color(0.65f, 0.55f, 0.35f));
                    }

                    float wallH = (fh - 0.16f) * brkP;
                    Color wallColor = finP >= 0.45f
                        ? ProceduralBuildingBuilder.CreateArchMaterial(doc.materials.wallMaterial, doc.materials.GetTintColor()).color
                        : (plsP >= 0.35f
                            ? Color.Lerp(new Color(0.72f, 0.33f, 0.23f), new Color(0.90f, 0.88f, 0.82f), plsP)
                            : new Color(0.72f, 0.33f, 0.23f));

                    for (int w = 0; w < fl.walls.Count; w++)
                    {
                        var wall = fl.walls[w];
                        float len = wall.LengthMeters;
                        if (len < 0.3f) continue;

                        Vector2 dir = (wall.end - wall.start) / len;
                        Quaternion rot = Quaternion.Euler(0, -wall.AngleDeg, 0);

                        // Check doors/windows along this wall segment so openings remain open!
                        bool hasOpening = false;
                        for (int fxIdx = 0; fxIdx < fl.fixtures.Count; fxIdx++)
                        {
                            var fx = fl.fixtures[fxIdx];
                            if (fx.kind != ArchComponentKind.Door && fx.kind != ArchComponentKind.MainEntrance && fx.kind != ArchComponentKind.Window)
                                continue;
                            float along = Vector2.Dot(fx.position - wall.start, dir);
                            if (along >= 0f && along <= len && Vector2.Distance(fx.position, wall.start + dir * along) < 0.55f)
                            {
                                hasOpening = true;
                                float t0 = Mathf.Clamp(along - fx.widthMeters * 0.5f, 0.1f, len - 0.2f);
                                float t1 = Mathf.Clamp(along + fx.widthMeters * 0.5f, t0 + 0.2f, len - 0.1f);
                                if (t0 > 0.1f)
                                    SpawnWallSlice($"WallA_{f}_{w}_{fxIdx}", wall.start, dir, 0f, t0, curY, wallH, rot, wall.thicknessMeters, structureRoot, wallColor);
                                if (len - t1 > 0.1f)
                                    SpawnWallSlice($"WallB_{f}_{w}_{fxIdx}", wall.start, dir, t1, len, curY, wallH, rot, wall.thicknessMeters, structureRoot, wallColor);
                                if (fx.kind == ArchComponentKind.Window)
                                    SpawnWallSlice($"WinSill_{f}_{w}_{fxIdx}", wall.start, dir, t0, t1, curY, Mathf.Min(0.90f, wallH), rot, wall.thicknessMeters, structureRoot, wallColor);
                                if (wallH > 2.25f)
                                    SpawnWallSlice($"Lintel_{f}_{w}_{fxIdx}", wall.start, dir, t0, t1, curY + 2.20f, wallH - 2.20f, rot, wall.thicknessMeters, structureRoot, wallColor);
                                break;
                            }
                        }

                        if (!hasOpening)
                        {
                            Vector2 mid = wall.Midpoint;
                            SpawnBlock($"Wall_{f}_{w}", structureRoot, new Vector3(mid.x, curY + wallH * 0.5f, mid.y),
                                rot, new Vector3(len, wallH, wall.thicknessMeters), wallColor, true);
                        }
                    }
                }

                // Stage 6: Electrical & Plumbing Conduits (visible inside structure from Stage 6 until finishing encloses)
                if (mepP > 0.01f)
                {
                    SpawnBlock($"PlumbingRiser_{f}", structureRoot, bCenter + new Vector3(-bw * 0.35f, curY + fh * 0.5f * mepP, -bl * 0.2f),
                        Quaternion.identity, new Vector3(0.18f, fh * mepP, 0.18f), new Color(0.16f, 0.58f, 0.88f), false);
                    SpawnBlock($"ElecConduit_{f}", structureRoot, bCenter + new Vector3(bw * 0.35f, curY + fh * 0.5f * mepP, bl * 0.2f),
                        Quaternion.identity, new Vector3(0.20f, fh * mepP, 0.20f), new Color(0.94f, 0.76f, 0.12f), false);
                }

                // Stage 8: Finishing (Doors, Main Entrance, Windows, Stairs, Balcony Glass Railings)
                if (finP > 0.01f)
                {
                    for (int k = 0; k < fl.fixtures.Count; k++)
                    {
                        var fx = fl.fixtures[k];
                        Vector3 fPos = new(fx.position.x, curY, fx.position.y);
                        Quaternion fRot = Quaternion.Euler(0, -fx.rotationDeg, 0);
                        switch (fx.kind)
                        {
                            case ArchComponentKind.MainEntrance:
                                SpawnPropOrBox(archPrefabs.MainEntrancePrefab, $"FinEntrance_{f}_{k}", structureRoot, fPos, fRot,
                                    new Vector3(fx.widthMeters / 1.8f, fx.heightMeters / 2.4f, 1f), new Color(0.50f, 0.30f, 0.15f));
                                break;
                            case ArchComponentKind.Door:
                                SpawnPropOrBox(archPrefabs.InteriorDoorPrefab, $"FinDoor_{f}_{k}", structureRoot, fPos, fRot,
                                    new Vector3(fx.widthMeters, fx.heightMeters / 2.15f, 1f), new Color(0.86f, 0.84f, 0.80f));
                                break;
                            case ArchComponentKind.Window:
                                SpawnPropOrBox(archPrefabs.WindowUnitPrefab, $"FinWindow_{f}_{k}", structureRoot, fPos + Vector3.up * 0.90f, fRot,
                                    new Vector3(fx.widthMeters / 1.6f, fx.heightMeters / 1.3f, 1f), new Color(0.25f, 0.62f, 0.82f));
                                break;
                            case ArchComponentKind.Staircase:
                                SpawnPropOrBox(archPrefabs.StaircasePrefab, $"FinStair_{f}_{k}", structureRoot, fPos, fRot,
                                    new Vector3(fx.widthMeters / 1.4f, fh / 3.2f, fx.depthMeters / 3.2f), new Color(0.68f, 0.54f, 0.36f));
                                break;
                            case ArchComponentKind.Balcony:
                                SpawnPropOrBox(archPrefabs.BalconyPrefab, $"FinBalcony_{f}_{k}", structureRoot, fPos, fRot,
                                    new Vector3(fx.widthMeters / 4.0f, 1f, fx.depthMeters / 1.4f), new Color(0.26f, 0.62f, 0.80f));
                                break;
                        }
                    }
                }

                curY += fh;
            }

            // Stage 5: Roofing (Gable roof structure & waterproofing membrane over top floor)
            if (roofP > 0.01f)
            {
                Vector3 roofPos = new(bCenter.x, curY, bCenter.z);
                if (roofP < 0.45f)
                {
                    // Roof trusses / beam framing
                    SpawnBlock("RoofTrussFrame", structureRoot, roofPos + new Vector3(0, 0.25f, 0), Quaternion.identity,
                        new Vector3(bw + 0.5f, 0.22f, bl + 0.5f), new Color(0.55f, 0.36f, 0.18f), true);
                }
                else
                {
                    SpawnPropOrBox(archPrefabs.GableRoofPrefab, "CompletedGableRoof", structureRoot, roofPos, Quaternion.identity,
                        new Vector3((bw + 0.6f) / 4.0f, 1.0f, (bl + 0.6f) / 4.0f),
                        ProceduralBuildingBuilder.CreateArchMaterial(doc.materials.roofMaterial, Color.white).color);
                }
            }
        }

        private static void SpawnWallSlice(string name, Vector2 origin, Vector2 dir, float t0, float t1, float baseY, float height, Quaternion rot, float thick, Transform parent, Color col)
        {
            float span = t1 - t0;
            if (span < 0.05f || height < 0.05f) return;
            Vector2 mid = origin + dir * ((t0 + t1) * 0.5f);
            SpawnBlock(name, parent, new Vector3(mid.x, baseY + height * 0.5f, mid.y), rot, new Vector3(span, height, thick), col, true);
        }

        private static void SpawnPropOrBox(GameObject prefab, string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Color fallbackColor)
        {
            if (prefab != null)
            {
                var go = Object.Instantiate(prefab, parent);
                go.name = name;
                go.transform.SetLocalPositionAndRotation(pos, rot);
                go.transform.localScale = scale;
                return;
            }
            SpawnBlock(name, parent, pos + Vector3.up * (scale.y * 0.5f), rot, scale, fallbackColor, true);
        }

        private static void SpawnBlock(string name, Transform parent, Vector3 localPos, Quaternion rot, Vector3 scale, Color color, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(localPos, rot);
            go.transform.localScale = scale;
            if (!keepCollider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null) Object.DestroyImmediate(c);
            }

            string key = ColorUtility.ToHtmlStringRGBA(color);
            if (!MatCache.TryGetValue(key, out var mat) || mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader) { color = color };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                MatCache[key] = mat;
            }
            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }
    }
}
