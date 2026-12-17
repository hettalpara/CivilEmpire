using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    public enum ArchEditorMode
    {
        Design2D = 0,
        Preview3D = 1
    }

    public enum ArchToolType
    {
        Select = 0,
        DrawWall = 1,
        AddRoom = 2,
        PlaceComponent = 3
    }

    public enum ArchComponentKind
    {
        ExternalWall = 0,
        InternalPartitionWall = 1,
        Door = 2,
        Window = 3,
        MainEntrance = 4,
        Staircase = 5,
        Column = 6,
        Beam = 7,
        FloorSlab = 8,
        Ceiling = 9,
        Balcony = 10,
        Roof = 11
    }

    public enum ArchRoomType
    {
        LivingRoom = 0,
        Bedroom = 1,
        Kitchen = 2,
        Bathroom = 3,
        DiningRoom = 4,
        Balcony = 5,
        Garage = 6,
        Office = 7,
        StoreRoom = 8
    }

    public enum ArchMaterialPreset
    {
        Brick = 0,
        Concrete = 1,
        Plaster = 2,
        Wood = 3,
        Glass = 4,
        Tiles = 5,
        Stone = 6,
        Metal = 7
    }

    public enum ArchDesignStatus
    {
        Draft = 0,
        ValidationFailed = 1,
        ReadyForSubmission = 2,
        Submitted = 3,
        Approved = 4,
        Rejected = 5
    }

    [Serializable]
    public sealed class ArchWallSegment
    {
        public string id;
        public Vector2 start;
        public Vector2 end;
        public bool isExternal = true;
        public float thicknessMeters = 0.22f;
        public float heightMeters = 3.2f;

        public float LengthMeters => Vector2.Distance(start, end);
        public Vector2 Midpoint => (start + end) * 0.5f;
        public float AngleDeg => Mathf.Atan2(end.y - start.y, end.x - start.x) * Mathf.Rad2Deg;
    }

    [Serializable]
    public sealed class ArchRoomSpec
    {
        public string id;
        public string roomName = "Living Room";
        public ArchRoomType roomType = ArchRoomType.LivingRoom;
        public Vector2 origin; // bottom-left corner in metres (relative to plot center)
        public Vector2 size = new(5.0f, 4.0f);

        public double AreaSqm => Math.Round(Mathf.Max(0.5f, size.x) * Mathf.Max(0.5f, size.y), 2);

        public Rect ToRect() => new(origin.x, origin.y, Mathf.Max(0.5f, size.x), Mathf.Max(0.5f, size.y));

        public bool OverlapsInterior(ArchRoomSpec other, float tolerance = 0.08f)
        {
            if (other == null || other == this) return false;
            Rect a = ToRect();
            Rect b = other.ToRect();
            return a.xMin + tolerance < b.xMax &&
                   a.xMax - tolerance > b.xMin &&
                   a.yMin + tolerance < b.yMax &&
                   a.yMax - tolerance > b.yMin;
        }
    }

    [Serializable]
    public sealed class ArchFixtureSpec
    {
        public string id;
        public ArchComponentKind kind = ArchComponentKind.Door;
        public Vector2 position;
        public float rotationDeg;
        public float widthMeters = 1.2f;
        public float depthMeters = 0.3f;
        public float heightMeters = 2.2f;
    }

    [Serializable]
    public sealed class ArchMaterialConfig
    {
        public ArchMaterialPreset wallMaterial = ArchMaterialPreset.Brick;
        public ArchMaterialPreset floorMaterial = ArchMaterialPreset.Tiles;
        public ArchMaterialPreset roofMaterial = ArchMaterialPreset.Tiles;
        public ArchMaterialPreset doorMaterial = ArchMaterialPreset.Wood;
        public ArchMaterialPreset windowMaterial = ArchMaterialPreset.Glass;
        public string accentColorHex = "#E6DCCD";

        public Color GetTintColor()
        {
            return ColorUtility.TryParseHtmlString(accentColorHex, out Color c)
                ? c
                : new Color(0.90f, 0.86f, 0.80f, 1f);
        }
    }

    [Serializable]
    public sealed class ArchFloorPlan
    {
        public int floorIndex;
        public string label = "Ground Floor";
        public float floorHeightMeters = 3.2f;
        public bool includeCeiling = true;
        public bool includePitchedRoof;
        public List<ArchWallSegment> walls = new();
        public List<ArchRoomSpec> rooms = new();
        public List<ArchFixtureSpec> fixtures = new();

        public double CalculateFloorAreaSqm()
        {
            double roomSum = 0;
            for (int i = 0; i < rooms.Count; i++) roomSum += rooms[i].AreaSqm;
            if (roomSum > 0.1) return Math.Round(roomSum, 2);

            // Fallback from wall bounding box if walls drawn without explicit room blocks
            if (walls.Count >= 3)
            {
                ComputeBounds(out Vector2 min, out Vector2 max);
                return Math.Round(Mathf.Max(0f, max.x - min.x) * Mathf.Max(0f, max.y - min.y), 2);
            }
            return 0.0;
        }

        public void ComputeBounds(out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            bool any = false;

            for (int i = 0; i < walls.Count; i++)
            {
                any = true;
                min = Vector2.Min(min, Vector2.Min(walls[i].start, walls[i].end));
                max = Vector2.Max(max, Vector2.Max(walls[i].start, walls[i].end));
            }
            for (int i = 0; i < rooms.Count; i++)
            {
                any = true;
                min = Vector2.Min(min, rooms[i].origin);
                max = Vector2.Max(max, rooms[i].origin + rooms[i].size);
            }
            for (int i = 0; i < fixtures.Count; i++)
            {
                any = true;
                Vector2 half = new(fixtures[i].widthMeters * 0.5f, fixtures[i].depthMeters * 0.5f);
                min = Vector2.Min(min, fixtures[i].position - half);
                max = Vector2.Max(max, fixtures[i].position + half);
            }

            if (!any)
            {
                min = Vector2.zero;
                max = Vector2.zero;
            }
        }
    }

    [Serializable]
    public sealed class ArchitecturalDesignDocument
    {
        public const int CurrentSchemaVersion = 1;

        public int schemaVersion = CurrentSchemaVersion;
        public string buildingId;
        public string buildingName = "Skyline Villa";
        public string ownedPlotId = string.Empty;
        public ZoneType buildingType = ZoneType.Residential;
        public float plotWidthMeters = 22f;
        public float plotLengthMeters = 22f;
        public float gridSizeMeters = 1.0f;
        public bool snapToGrid = true;
        public ArchDesignStatus status = ArchDesignStatus.Draft;
        public string validationNotes = "Draft design ready to edit.";
        public string submittedUtc = string.Empty;
        public string lastModifiedUtc = string.Empty;

        public ArchMaterialConfig materials = new();
        public List<ArchFloorPlan> floors = new();

        public ArchitecturalDesignDocument()
        {
            buildingId = $"BLD-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            lastModifiedUtc = DateTime.UtcNow.ToString("O");
        }

        public int FloorCount => Mathf.Max(1, floors.Count);

        public double TotalBuiltUpAreaSqm
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < floors.Count; i++) sum += floors[i].CalculateFloorAreaSqm();
                return Math.Round(sum, 2);
            }
        }

        public double FootprintAreaSqm => floors.Count > 0 ? floors[0].CalculateFloorAreaSqm() : 0.0;

        public float TotalHeightMeters
        {
            get
            {
                float h = 0f;
                for (int i = 0; i < floors.Count; i++) h += floors[i].floorHeightMeters;
                if (floors.Count > 0 && floors[^1].includePitchedRoof) h += 1.4f;
                return Mathf.Round(h * 100f) / 100f;
            }
        }

        public void GetBuildingDimensions(out float widthMeters, out float lengthMeters)
        {
            if (floors.Count == 0)
            {
                widthMeters = 0f;
                lengthMeters = 0f;
                return;
            }
            Vector2 min = new(float.MaxValue, float.MaxValue);
            Vector2 max = new(float.MinValue, float.MinValue);
            bool any = false;
            for (int i = 0; i < floors.Count; i++)
            {
                floors[i].ComputeBounds(out Vector2 fMin, out Vector2 fMax);
                if (fMin != fMax)
                {
                    any = true;
                    min = Vector2.Min(min, fMin);
                    max = Vector2.Max(max, fMax);
                }
            }
            if (!any)
            {
                widthMeters = 0f;
                lengthMeters = 0f;
                return;
            }
            widthMeters = Mathf.Round((max.x - min.x) * 10f) / 10f;
            lengthMeters = Mathf.Round((max.y - min.y) * 10f) / 10f;
        }

        public int TotalRoomCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < floors.Count; i++) total += floors[i].rooms.Count;
                return total;
            }
        }

        public Dictionary<MaterialType, int> CalculateTotalMaterialRequirements()
        {
            double builtArea = Math.Max(20.0, TotalBuiltUpAreaSqm);
            double wallLen = 0;
            int doorWinCount = 0;
            int stairCount = 0;
            for (int f = 0; f < floors.Count; f++)
            {
                for (int w = 0; w < floors[f].walls.Count; w++) wallLen += floors[f].walls[w].LengthMeters;
                for (int k = 0; k < floors[f].fixtures.Count; k++)
                {
                    var kind = floors[f].fixtures[k].kind;
                    if (kind == ArchComponentKind.Door || kind == ArchComponentKind.MainEntrance || kind == ArchComponentKind.Window)
                        doorWinCount++;
                    if (kind == ArchComponentKind.Staircase)
                        stairCount++;
                }
            }

            float areaScale = (float)(builtArea / 12.0);
            float wallScale = (float)(wallLen / 8.0);
            return new Dictionary<MaterialType, int>
            {
                [MaterialType.Cement] = Mathf.Max(8, Mathf.CeilToInt(areaScale * 4.5f + wallScale * 1.5f)),
                [MaterialType.Sand] = Mathf.Max(6, Mathf.CeilToInt(areaScale * 3.5f + wallScale * 1.2f)),
                [MaterialType.Aggregate] = Mathf.Max(6, Mathf.CeilToInt(areaScale * 4.0f)),
                [MaterialType.Steel] = Mathf.Max(4, Mathf.CeilToInt(areaScale * 2.5f + stairCount * 4)),
                [MaterialType.Bricks] = Mathf.Max(10, Mathf.CeilToInt(wallScale * 5.0f)),
                [MaterialType.Wood] = Mathf.Max(3, Mathf.CeilToInt(doorWinCount * 2 + areaScale * 0.8f)),
                [MaterialType.Glass] = Mathf.Max(2, Mathf.CeilToInt(doorWinCount * 2)),
                [MaterialType.Tiles] = Mathf.Max(6, Mathf.CeilToInt(areaScale * 3.0f)),
                [MaterialType.Pipes] = Mathf.Max(4, Mathf.CeilToInt(TotalRoomCount * 2)),
                [MaterialType.Wires] = Mathf.Max(4, Mathf.CeilToInt(TotalRoomCount * 2.5f)),
                [MaterialType.Paint] = Mathf.Max(4, Mathf.CeilToInt(wallScale * 2.0f))
            };
        }

        public double EstimateConstructionCost()
        {
            double areaCost = TotalBuiltUpAreaSqm * 420.0;
            double storyMultiplier = 1.0 + Math.Max(0, FloorCount - 1) * 0.14;
            double matFactor = materials.wallMaterial switch
            {
                ArchMaterialPreset.Glass => 1.18,
                ArchMaterialPreset.Stone => 1.15,
                ArchMaterialPreset.Metal => 1.12,
                ArchMaterialPreset.Brick => 1.04,
                _ => 1.0
            };
            return Math.Round(Math.Max(6500.0, areaCost * storyMultiplier * matFactor), 2);
        }

        public void GenerateTemplate(string plotId, ZoneType zone, float plotW, float plotL, int numFloors)
        {
            ownedPlotId = plotId ?? string.Empty;
            buildingType = zone;
            plotWidthMeters = Mathf.Max(10f, plotW);
            plotLengthMeters = Mathf.Max(10f, plotL);
            floors.Clear();

            float bw = Mathf.Clamp(plotWidthMeters - 6f, 8f, 14f);
            float bl = Mathf.Clamp(plotLengthMeters - 6f, 8f, 12f);
            float hx = Mathf.Round((bw * 0.5f));
            float hz = Mathf.Round((bl * 0.5f));

            int count = Mathf.Clamp(numFloors, 1, 6);
            for (int f = 0; f < count; f++)
            {
                var fp = new ArchFloorPlan
                {
                    floorIndex = f,
                    label = f == 0 ? "Ground Floor" : $"Floor {f}",
                    floorHeightMeters = 3.2f,
                    includeCeiling = true,
                    includePitchedRoof = (f == count - 1)
                };

                // Connected perimeter walls
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(-hx, -hz), end = new(hx, -hz), isExternal = true, thicknessMeters = 0.24f });
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(hx, -hz), end = new(hx, hz), isExternal = true, thicknessMeters = 0.24f });
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(hx, hz), end = new(-hx, hz), isExternal = true, thicknessMeters = 0.24f });
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(-hx, hz), end = new(-hx, -hz), isExternal = true, thicknessMeters = 0.24f });

                // Interior partition dividing West & East halves + North/South
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(0f, -hz), end = new(0f, hz), isExternal = false, thicknessMeters = 0.14f });
                fp.walls.Add(new ArchWallSegment { id = NextId("W"), start = new(0f, 0f), end = new(hx, 0f), isExternal = false, thicknessMeters = 0.14f });

                if (f == 0)
                {
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = "Living Room", roomType = ArchRoomType.LivingRoom, origin = new(-hx, -hz), size = new(hx, bl) });
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = "Kitchen", roomType = ArchRoomType.Kitchen, origin = new(0f, -hz), size = new(hx, hz) });
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = "Dining Room", roomType = ArchRoomType.DiningRoom, origin = new(0f, 0f), size = new(hx, hz) });
                    fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.MainEntrance, position = new(-hx * 0.5f, -hz), rotationDeg = 0f, widthMeters = 1.8f, depthMeters = 0.35f, heightMeters = 2.4f });
                }
                else
                {
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = $"Master Bedroom {f}", roomType = ArchRoomType.Bedroom, origin = new(-hx, -hz), size = new(hx, bl) });
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = $"Bathroom {f}", roomType = ArchRoomType.Bathroom, origin = new(0f, -hz), size = new(hx, hz) });
                    fp.rooms.Add(new ArchRoomSpec { id = NextId("R"), roomName = $"Office {f}", roomType = ArchRoomType.Office, origin = new(0f, 0f), size = new(hx, hz) });
                    fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Balcony, position = new(0f, -hz - 0.8f), rotationDeg = 0f, widthMeters = 4.0f, depthMeters = 1.4f, heightMeters = 1.15f });
                }

                // Interior doors & windows
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Door, position = new(0f, -hz * 0.5f), rotationDeg = 90f, widthMeters = 1.0f, depthMeters = 0.22f, heightMeters = 2.15f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Window, position = new(-hx, 0f), rotationDeg = 90f, widthMeters = 1.6f, depthMeters = 0.3f, heightMeters = 1.3f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Window, position = new(hx, -hz * 0.5f), rotationDeg = 90f, widthMeters = 1.6f, depthMeters = 0.3f, heightMeters = 1.3f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Window, position = new(-hx * 0.5f, hz), rotationDeg = 0f, widthMeters = 1.6f, depthMeters = 0.3f, heightMeters = 1.3f });

                // Structural corner columns & beams
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Column, position = new(-hx, -hz), widthMeters = 0.4f, depthMeters = 0.4f, heightMeters = 3.2f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Column, position = new(hx, -hz), widthMeters = 0.4f, depthMeters = 0.4f, heightMeters = 3.2f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Column, position = new(hx, hz), widthMeters = 0.4f, depthMeters = 0.4f, heightMeters = 3.2f });
                fp.fixtures.Add(new ArchFixtureSpec { id = NextId("F"), kind = ArchComponentKind.Column, position = new(-hx, hz), widthMeters = 0.4f, depthMeters = 0.4f, heightMeters = 3.2f });

                if (count > 1 && f < count - 1)
                {
                    fp.fixtures.Add(new ArchFixtureSpec
                    {
                        id = NextId("F"),
                        kind = ArchComponentKind.Staircase,
                        position = new(-hx + 1.5f, hz - 2.0f),
                        rotationDeg = 0f,
                        widthMeters = 1.4f,
                        depthMeters = 3.2f,
                        heightMeters = 3.2f
                    });
                }

                floors.Add(fp);
            }
            status = ArchDesignStatus.Draft;
        }

        public FloorPlanBlueprint ToFloorPlanBlueprint()
        {
            var bp = new FloorPlanBlueprint
            {
                blueprintId = buildingId,
                projectName = buildingName,
                targetZone = buildingType,
                floors = FloorCount,
                floorHeightMeters = floors.Count > 0 ? floors[0].floorHeightMeters : 3.2f
            };
            bp.GenerateStarterLayout(buildingType, FloorCount);
            return bp;
        }

        public ArchitecturalDesignDocument DeepClone()
        {
            return JsonUtility.FromJson<ArchitecturalDesignDocument>(JsonUtility.ToJson(this));
        }

        public static string NextId(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }
}
