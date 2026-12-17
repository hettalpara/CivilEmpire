using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    public sealed class ArchPrefabSet
    {
        public GameObject MainEntrancePrefab;
        public GameObject InteriorDoorPrefab;
        public GameObject WindowUnitPrefab;
        public GameObject StaircasePrefab;
        public GameObject GableRoofPrefab;
        public GameObject BalconyPrefab;

        public static ArchPrefabSet LoadFromResourcesOrNull()
        {
            return new ArchPrefabSet
            {
                MainEntrancePrefab = Resources.Load<GameObject>("Architecture/PFB_ArchMainEntrance"),
                InteriorDoorPrefab = Resources.Load<GameObject>("Architecture/PFB_ArchInteriorDoor"),
                WindowUnitPrefab = Resources.Load<GameObject>("Architecture/PFB_ArchWindowUnit"),
                StaircasePrefab = Resources.Load<GameObject>("Architecture/PFB_ArchStaircaseFlight"),
                GableRoofPrefab = Resources.Load<GameObject>("Architecture/PFB_ArchGableRoof"),
                BalconyPrefab = Resources.Load<GameObject>("Architecture/PFB_ArchBalconyRailing")
            };
        }
    }

    /// <summary>
    /// Converts any multi-floor ArchitecturalDesignDocument into a full 3D building mesh hierarchy
    /// with wall thickness, door/window cutouts, slabs, columns, beams, Blender prefabs, PBR materials, and colliders.
    /// </summary>
    public static class ProceduralBuildingBuilder
    {
        private struct WallSpanOpening
        {
            public float TStart;
            public float TEnd;
            public float BottomY;
            public float TopY;
        }

        public static GameObject Build3DBuilding(
            ArchitecturalDesignDocument doc,
            Transform parent,
            bool addColliders = true,
            ArchPrefabSet prefabs = null,
            int targetLayer = 0)
        {
            if (doc == null || parent == null) return null;
            prefabs ??= ArchPrefabSet.LoadFromResourcesOrNull();

            var root = new GameObject($"Building3D_{doc.buildingId}");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = Vector3.zero;
            root.layer = targetLayer;

            Color tint = doc.materials.GetTintColor();
            Material wallMat = CreateArchMaterial(doc.materials.wallMaterial, tint);
            Material floorMat = CreateArchMaterial(doc.materials.floorMaterial, Color.white);
            Material roofMat = CreateArchMaterial(doc.materials.roofMaterial, Color.white);
            Material doorMat = CreateArchMaterial(doc.materials.doorMaterial, Color.white);
            Material winMat = CreateArchMaterial(doc.materials.windowMaterial, Color.white);
            Material frameMat = CreateArchMaterial(ArchMaterialPreset.Metal, new Color(0.28f, 0.31f, 0.36f));

            float curY = 0f;
            for (int f = 0; f < doc.floors.Count; f++)
            {
                var fl = doc.floors[f];
                var floorGo = new GameObject($"Floor_{f}_{fl.label}");
                floorGo.transform.SetParent(root.transform, false);
                floorGo.transform.localPosition = new Vector3(0f, curY, 0f);
                floorGo.layer = targetLayer;

                float fh = Mathf.Max(2.4f, fl.floorHeightMeters);

                // 1. Floor Slabs (from room footprints, or bounding box)
                BuildFloorSlabs(fl, floorGo.transform, floorMat, addColliders, targetLayer);

                // 2. Walls with realistic thickness and cutouts around Doors / Windows / Entrances
                for (int w = 0; w < fl.walls.Count; w++)
                {
                    BuildWallWithOpenings(fl, fl.walls[w], floorGo.transform, wallMat, fh, addColliders, targetLayer);
                }

                // 3. Ceiling Slab / Top Ring Beams
                if (fl.includeCeiling)
                {
                    fl.ComputeBounds(out Vector2 bMin, out Vector2 bMax);
                    if (bMax.x - bMin.x > 0.5f && bMax.y - bMin.y > 0.5f)
                    {
                        Vector3 center = new((bMin.x + bMax.x) * 0.5f, fh - 0.08f, (bMin.y + bMax.y) * 0.5f);
                        Vector3 size = new(bMax.x - bMin.x + 0.25f, 0.16f, bMax.y - bMin.y + 0.25f);
                        CreateBoxPart("CeilingSlab", floorGo.transform, center, Quaternion.identity, size, wallMat, addColliders, targetLayer);
                    }
                }

                // 4. Modular Components (Doors, MainEntrance, Windows, Stairs, Columns, Beams, Balconies)
                for (int k = 0; k < fl.fixtures.Count; k++)
                {
                    BuildFixture(fl.fixtures[k], floorGo.transform, fh, prefabs, doorMat, winMat, frameMat, floorMat, addColliders, targetLayer);
                }

                // 5. Roof on top floor (either custom roof fixtures or auto pitched gable over top bounds)
                bool hasExplicitRoof = fl.fixtures.Exists(x => x.kind == ArchComponentKind.Roof);
                if (fl.includePitchedRoof && !hasExplicitRoof)
                {
                    BuildAutoRoofOverBounds(fl, floorGo.transform, fh, prefabs, roofMat, addColliders, targetLayer);
                }

                curY += fh;
            }

            return root;
        }

        private static void BuildFloorSlabs(ArchFloorPlan fl, Transform parent, Material floorMat, bool addColliders, int layer)
        {
            if (fl.rooms.Count > 0)
            {
                for (int i = 0; i < fl.rooms.Count; i++)
                {
                    var rm = fl.rooms[i];
                    Vector3 center = new(rm.origin.x + rm.size.x * 0.5f, 0.09f, rm.origin.y + rm.size.y * 0.5f);
                    Vector3 size = new(rm.size.x, 0.18f, rm.size.y);
                    CreateBoxPart($"Slab_{rm.roomName}", parent, center, Quaternion.identity, size, floorMat, addColliders, layer);
                }
            }
            else if (fl.walls.Count >= 3)
            {
                fl.ComputeBounds(out Vector2 min, out Vector2 max);
                Vector3 center = new((min.x + max.x) * 0.5f, 0.09f, (min.y + max.y) * 0.5f);
                Vector3 size = new(Mathf.Max(2f, max.x - min.x), 0.18f, Mathf.Max(2f, max.y - min.y));
                CreateBoxPart("BaseSlab", parent, center, Quaternion.identity, size, floorMat, addColliders, layer);
            }
        }

        private static void BuildWallWithOpenings(
            ArchFloorPlan fl,
            ArchWallSegment wall,
            Transform parent,
            Material wallMat,
            float floorHeight,
            bool addColliders,
            int layer)
        {
            float len = wall.LengthMeters;
            if (len < 0.25f) return;

            Vector2 dir = (wall.end - wall.start) / len;
            Quaternion rot = Quaternion.Euler(0f, -wall.AngleDeg, 0f);
            float thick = Mathf.Clamp(wall.thicknessMeters, 0.10f, 0.45f);
            float h = Mathf.Max(2.2f, wall.heightMeters > 0.1f ? wall.heightMeters : floorHeight);

            var openings = new List<WallSpanOpening>();
            for (int i = 0; i < fl.fixtures.Count; i++)
            {
                var fx = fl.fixtures[i];
                if (fx.kind != ArchComponentKind.Door &&
                    fx.kind != ArchComponentKind.MainEntrance &&
                    fx.kind != ArchComponentKind.Window)
                {
                    continue;
                }

                Vector2 rel = fx.position - wall.start;
                float along = Vector2.Dot(rel, dir);
                if (along < -0.2f || along > len + 0.2f) continue;

                Vector2 closest = wall.start + dir * Mathf.Clamp(along, 0f, len);
                if (Vector2.Distance(fx.position, closest) > 0.55f) continue;

                float halfSpan = Mathf.Clamp(fx.widthMeters * 0.5f, 0.35f, len * 0.45f);
                float t0 = Mathf.Clamp(along - halfSpan, 0.05f, len - 0.1f);
                float t1 = Mathf.Clamp(along + halfSpan, t0 + 0.1f, len - 0.05f);
                float botY = fx.kind == ArchComponentKind.Window ? 0.90f : 0f;
                float topY = Mathf.Clamp(fx.kind == ArchComponentKind.Window ? 2.20f : fx.heightMeters, botY + 0.4f, h - 0.15f);

                openings.Add(new WallSpanOpening { TStart = t0, TEnd = t1, BottomY = botY, TopY = topY });
            }

            openings.Sort((a, b) => a.TStart.CompareTo(b.TStart));

            float cursor = 0f;
            for (int i = 0; i < openings.Count; i++)
            {
                var op = openings[i];
                if (op.TStart > cursor + 0.08f)
                {
                    SpawnWallBlock($"WallSeg_{wall.id}_{i}", cursor, op.TStart, 0f, h, wall.start, dir, rot, thick, parent, wallMat, addColliders, layer);
                }

                if (op.BottomY > 0.08f)
                {
                    SpawnWallBlock($"Sill_{wall.id}_{i}", op.TStart, op.TEnd, 0f, op.BottomY, wall.start, dir, rot, thick, parent, wallMat, addColliders, layer);
                }
                if (op.TopY < h - 0.08f)
                {
                    SpawnWallBlock($"Lintel_{wall.id}_{i}", op.TStart, op.TEnd, op.TopY, h, wall.start, dir, rot, thick, parent, wallMat, addColliders, layer);
                }

                cursor = Mathf.Max(cursor, op.TEnd);
            }

            if (len - cursor > 0.08f)
            {
                SpawnWallBlock($"WallTail_{wall.id}", cursor, len, 0f, h, wall.start, dir, rot, thick, parent, wallMat, addColliders, layer);
            }
        }

        private static void SpawnWallBlock(
            string name,
            float t0,
            float t1,
            float y0,
            float y1,
            Vector2 wallStart,
            Vector2 dir,
            Quaternion rot,
            float thick,
            Transform parent,
            Material mat,
            bool addColliders,
            int layer)
        {
            float span = t1 - t0;
            float height = y1 - y0;
            if (span < 0.04f || height < 0.04f) return;

            Vector2 mid2 = wallStart + dir * ((t0 + t1) * 0.5f);
            Vector3 pos = new(mid2.x, (y0 + y1) * 0.5f, mid2.y);
            Vector3 size = new(span, height, thick);
            CreateBoxPart(name, parent, pos, rot, size, mat, addColliders, layer);
        }

        private static void BuildFixture(
            ArchFixtureSpec fx,
            Transform parent,
            float floorH,
            ArchPrefabSet prefabs,
            Material doorMat,
            Material winMat,
            Material frameMat,
            Material slabMat,
            bool addColliders,
            int layer)
        {
            Quaternion rot = Quaternion.Euler(0f, -fx.rotationDeg, 0f);
            Vector3 pos = new(fx.position.x, 0f, fx.position.y);

            switch (fx.kind)
            {
                case ArchComponentKind.MainEntrance:
                    if (!TryInstantiateArchPrefab(prefabs?.MainEntrancePrefab, $"MainEntrance_{fx.id}", parent, pos, rot,
                        new Vector3(fx.widthMeters / 1.8f, fx.heightMeters / 2.4f, 1f), doorMat, layer))
                    {
                        CreateBoxPart($"DoorPanel_{fx.id}", parent, pos + Vector3.up * (fx.heightMeters * 0.5f), rot,
                            new Vector3(fx.widthMeters, fx.heightMeters, 0.14f), doorMat, addColliders, layer);
                    }
                    break;

                case ArchComponentKind.Door:
                    if (!TryInstantiateArchPrefab(prefabs?.InteriorDoorPrefab, $"Door_{fx.id}", parent, pos, rot,
                        new Vector3(fx.widthMeters, fx.heightMeters / 2.15f, 1f), doorMat, layer))
                    {
                        CreateBoxPart($"DoorLeaf_{fx.id}", parent, pos + Vector3.up * (fx.heightMeters * 0.5f), rot,
                            new Vector3(fx.widthMeters, fx.heightMeters, 0.10f), doorMat, addColliders, layer);
                    }
                    break;

                case ArchComponentKind.Window:
                    if (!TryInstantiateArchPrefab(prefabs?.WindowUnitPrefab, $"Window_{fx.id}", parent, pos + Vector3.up * 0.90f, rot,
                        new Vector3(fx.widthMeters / 1.6f, fx.heightMeters / 1.3f, 1f), winMat, layer))
                    {
                        CreateBoxPart($"WindowGlass_{fx.id}", parent, pos + Vector3.up * 1.55f, rot,
                            new Vector3(fx.widthMeters, fx.heightMeters, 0.08f), winMat, addColliders, layer);
                    }
                    break;

                case ArchComponentKind.Staircase:
                    if (!TryInstantiateArchPrefab(prefabs?.StaircasePrefab, $"Staircase_{fx.id}", parent, pos, rot,
                        new Vector3(fx.widthMeters / 1.4f, floorH / 3.2f, fx.depthMeters / 3.2f), slabMat, layer))
                    {
                        for (int s = 0; s < 10; s++)
                        {
                            float sy = (s + 0.5f) * (floorH / 10f);
                            float sz = -fx.depthMeters * 0.5f + (s + 0.5f) * (fx.depthMeters / 10f);
                            Vector3 stepPos = pos + rot * new Vector3(0f, sy * 0.5f, sz);
                            CreateBoxPart($"Step_{fx.id}_{s}", parent, stepPos, rot,
                                new Vector3(fx.widthMeters, sy, fx.depthMeters / 10f), slabMat, addColliders, layer);
                        }
                    }
                    break;

                case ArchComponentKind.Column:
                    CreateBoxPart($"Column_{fx.id}", parent, pos + Vector3.up * (floorH * 0.5f), rot,
                        new Vector3(fx.widthMeters, floorH, fx.depthMeters), frameMat, addColliders, layer);
                    break;

                case ArchComponentKind.Beam:
                    CreateBoxPart($"Beam_{fx.id}", parent, pos + Vector3.up * (floorH - 0.18f), rot,
                        new Vector3(fx.widthMeters, 0.32f, fx.depthMeters), frameMat, addColliders, layer);
                    break;

                case ArchComponentKind.Balcony:
                    if (!TryInstantiateArchPrefab(prefabs?.BalconyPrefab, $"Balcony_{fx.id}", parent, pos, rot,
                        new Vector3(fx.widthMeters / 4.0f, 1f, fx.depthMeters / 1.4f), slabMat, layer))
                    {
                        CreateBoxPart($"BalconyDeck_{fx.id}", parent, pos + Vector3.up * 0.09f, rot,
                            new Vector3(fx.widthMeters, 0.18f, fx.depthMeters), slabMat, addColliders, layer);
                        CreateBoxPart($"BalconyGlass_{fx.id}", parent, pos + rot * new Vector3(0f, 0.65f, -fx.depthMeters * 0.45f), rot,
                            new Vector3(fx.widthMeters, 0.9f, 0.06f), winMat, addColliders, layer);
                    }
                    break;

                case ArchComponentKind.Roof:
                    if (!TryInstantiateArchPrefab(prefabs?.GableRoofPrefab, $"RoofBay_{fx.id}", parent, pos + Vector3.up * floorH, rot,
                        new Vector3(fx.widthMeters / 4.0f, fx.heightMeters / 1.3f, fx.depthMeters / 4.0f), frameMat, layer))
                    {
                        CreateBoxPart($"RoofCap_{fx.id}", parent, pos + Vector3.up * (floorH + 0.25f), rot,
                            new Vector3(fx.widthMeters, 0.35f, fx.depthMeters), frameMat, addColliders, layer);
                    }
                    break;
            }
        }

        private static void BuildAutoRoofOverBounds(
            ArchFloorPlan fl,
            Transform parent,
            float floorH,
            ArchPrefabSet prefabs,
            Material roofMat,
            bool addColliders,
            int layer)
        {
            fl.ComputeBounds(out Vector2 min, out Vector2 max);
            float w = Mathf.Max(2f, max.x - min.x + 0.6f);
            float l = Mathf.Max(2f, max.y - min.y + 0.6f);
            Vector3 center = new((min.x + max.x) * 0.5f, floorH, (min.y + max.y) * 0.5f);

            if (!TryInstantiateArchPrefab(prefabs?.GableRoofPrefab, "AutoGableRoof", parent, center, Quaternion.identity,
                new Vector3(w / 4.0f, 1.0f, l / 4.0f), roofMat, layer))
            {
                // Procedural pitched gable planes
                float pitch = 24f;
                float halfW = w * 0.5f;
                float slopeW = halfW / Mathf.Cos(pitch * Mathf.Deg2Rad) + 0.25f;
                float dropY = Mathf.Tan(pitch * Mathf.Deg2Rad) * halfW * 0.5f;

                CreateBoxPart("RoofSlopeL", parent, center + new Vector3(-halfW * 0.5f, dropY, 0f),
                    Quaternion.Euler(0f, 0f, pitch), new Vector3(slopeW, 0.14f, l), roofMat, addColliders, layer);
                CreateBoxPart("RoofSlopeR", parent, center + new Vector3(halfW * 0.5f, dropY, 0f),
                    Quaternion.Euler(0f, 0f, -pitch), new Vector3(slopeW, 0.14f, l), roofMat, addColliders, layer);
                CreateBoxPart("RoofRidge", parent, center + new Vector3(0f, dropY * 2f, 0f),
                    Quaternion.identity, new Vector3(0.32f, 0.16f, l + 0.1f), roofMat, addColliders, layer);
            }
        }

        private static bool TryInstantiateArchPrefab(GameObject prefab, string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Material overrideMat, int layer)
        {
            if (prefab == null) return false;
            var inst = UnityEngine.Object.Instantiate(prefab, parent);
            inst.name = name;
            inst.transform.SetLocalPositionAndRotation(pos, rot);
            inst.transform.localScale = scale;
            SetLayerRecursive(inst, layer);
            if (overrideMat != null)
            {
                var r = inst.GetComponentInChildren<Renderer>();
                if (r != null) r.sharedMaterial = overrideMat;
            }
            return true;
        }

        private static void CreateBoxPart(string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Material mat, bool addCollider, int layer)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.layer = layer;
            if (!addCollider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null) UnityEngine.Object.DestroyImmediate(c);
            }
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        public static Material CreateArchMaterial(ArchMaterialPreset preset, Color tintMultiplier)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(sh);

            Color baseCol;
            float metallic = 0.0f;
            float smoothness = 0.25f;

            switch (preset)
            {
                case ArchMaterialPreset.Brick:
                    baseCol = new Color(0.68f, 0.34f, 0.24f);
                    smoothness = 0.22f;
                    break;
                case ArchMaterialPreset.Concrete:
                    baseCol = new Color(0.66f, 0.67f, 0.68f);
                    smoothness = 0.18f;
                    break;
                case ArchMaterialPreset.Plaster:
                    baseCol = new Color(0.92f, 0.89f, 0.83f);
                    smoothness = 0.30f;
                    break;
                case ArchMaterialPreset.Wood:
                    baseCol = new Color(0.54f, 0.33f, 0.17f);
                    smoothness = 0.42f;
                    break;
                case ArchMaterialPreset.Glass:
                    baseCol = new Color(0.28f, 0.62f, 0.80f, 0.46f);
                    metallic = 0.20f;
                    smoothness = 0.92f;
                    mat.SetFloat("_Surface", 1f);
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.renderQueue = 3000;
                    break;
                case ArchMaterialPreset.Tiles:
                    baseCol = new Color(0.58f, 0.24f, 0.18f);
                    smoothness = 0.55f;
                    break;
                case ArchMaterialPreset.Stone:
                    baseCol = new Color(0.48f, 0.46f, 0.43f);
                    smoothness = 0.24f;
                    break;
                case ArchMaterialPreset.Metal:
                    baseCol = new Color(0.50f, 0.55f, 0.60f);
                    metallic = 0.82f;
                    smoothness = 0.68f;
                    break;
                default:
                    baseCol = Color.white;
                    break;
            }

            Color finalCol = preset == ArchMaterialPreset.Glass ? baseCol : baseCol * Color.Lerp(Color.white, tintMultiplier, 0.65f);
            mat.color = finalCol;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", finalCol);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }
    }
}
