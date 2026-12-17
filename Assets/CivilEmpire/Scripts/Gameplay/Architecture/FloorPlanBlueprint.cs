using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    public enum BlueprintCellType
    {
        Empty = 0,
        RoomFloor = 1,
        Wall = 2,
        Door = 3,
        Window = 4,
        Column = 5,
        Stairwell = 6
    }

    [Serializable]
    public sealed class FloorPlanBlueprint
    {
        public string blueprintId;
        public string projectName;
        public ZoneType targetZone;
        public int gridWidth = 8;
        public int gridDepth = 8;
        public float cellSizeMeters = 2.0f;
        public int floors = 1;
        public float floorHeightMeters = 3.2f;
        public BlueprintCellType[] cells;

        public FloorPlanBlueprint()
        {
            blueprintId = $"BP-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            projectName = "Modern Civic Villa";
            targetZone = ZoneType.Residential;
            cells = new BlueprintCellType[gridWidth * gridDepth];
            GenerateStarterLayout(ZoneType.Residential, 2);
        }

        public BlueprintCellType GetCell(int x, int z)
        {
            if (x < 0 || z < 0 || x >= gridWidth || z >= gridDepth) return BlueprintCellType.Empty;
            return cells[z * gridWidth + x];
        }

        public void SetCell(int x, int z, BlueprintCellType type)
        {
            if (x < 0 || z < 0 || x >= gridWidth || z >= gridDepth) return;
            cells[z * gridWidth + x] = type;
        }

        public void CycleCell(int x, int z)
        {
            int next = ((int)GetCell(x, z) + 1) % Enum.GetValues(typeof(BlueprintCellType)).Length;
            SetCell(x, z, (BlueprintCellType)next);
        }

        public void GenerateStarterLayout(ZoneType zone, int storyCount)
        {
            targetZone = zone;
            floors = Mathf.Max(1, storyCount);
            if (cells == null || cells.Length != gridWidth * gridDepth)
            {
                cells = new BlueprintCellType[gridWidth * gridDepth];
            }

            for (int z = 0; z < gridDepth; z++)
            {
                for (int x = 0; x < gridWidth; x++)
                {
                    bool outer = x == 1 || x == gridWidth - 2 || z == 1 || z == gridDepth - 2;
                    bool inside = x > 1 && x < gridWidth - 2 && z > 1 && z < gridDepth - 2;

                    if (outer)
                    {
                        bool isCorner = (x == 1 || x == gridWidth - 2) && (z == 1 || z == gridDepth - 2);
                        if (isCorner) SetCell(x, z, BlueprintCellType.Column);
                        else if (z == 1 && (x == gridWidth / 2)) SetCell(x, z, BlueprintCellType.Door);
                        else if (x == 3 || x == gridWidth - 3 || z == 3 || z == gridDepth - 3) SetCell(x, z, BlueprintCellType.Window);
                        else SetCell(x, z, BlueprintCellType.Wall);
                    }
                    else if (inside)
                    {
                        if (x == gridWidth / 2 && z == gridDepth / 2) SetCell(x, z, BlueprintCellType.Column);
                        else if (x == 2 && z == gridDepth - 3 && floors > 1) SetCell(x, z, BlueprintCellType.Stairwell);
                        else SetCell(x, z, BlueprintCellType.RoomFloor);
                    }
                    else
                    {
                        SetCell(x, z, BlueprintCellType.Empty);
                    }
                }
            }
        }

        public bool Validate(int maxAllowedFloors, out string reason)
        {
            if (floors < 1 || floors > maxAllowedFloors)
            {
                reason = $"Floors ({floors}) exceed zoning max ({maxAllowedFloors}).";
                return false;
            }

            int roomCells = 0;
            int wallOrCol = 0;
            int doors = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                switch (cells[i])
                {
                    case BlueprintCellType.RoomFloor:
                    case BlueprintCellType.Stairwell:
                        roomCells++;
                        break;
                    case BlueprintCellType.Wall:
                    case BlueprintCellType.Column:
                        wallOrCol++;
                        break;
                    case BlueprintCellType.Door:
                        doors++;
                        break;
                }
            }

            if (roomCells < 4)
            {
                reason = "Floor plan must contain at least 4 interior room cells.";
                return false;
            }
            if (wallOrCol < 6)
            {
                reason = "Insufficient structural walls/columns (minimum 6).";
                return false;
            }
            if (doors < 1)
            {
                reason = "Building requires at least 1 entrance door.";
                return false;
            }

            reason = "Blueprint structurally valid.";
            return true;
        }

        public int CountFootprintCells()
        {
            int count = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != BlueprintCellType.Empty) count++;
            }
            return Math.Max(12, count);
        }

        public Dictionary<MaterialType, int> GetStageMaterialRequirements(ConstructionStageType stage)
        {
            float scale = Mathf.Max(1f, (CountFootprintCells() / 24f) * (1f + (floors - 1) * 0.65f));
            var req = new Dictionary<MaterialType, int>();

            switch (stage)
            {
                case ConstructionStageType.Excavation:
                    // Labor & machinery stage; minimal marker wood stakes
                    req[MaterialType.Wood] = Mathf.CeilToInt(2 * scale);
                    break;
                case ConstructionStageType.Foundation:
                    req[MaterialType.Cement] = Mathf.CeilToInt(8 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Aggregate] = Mathf.CeilToInt(8 * scale);
                    break;
                case ConstructionStageType.SteelReinforcement:
                    req[MaterialType.Steel] = Mathf.CeilToInt(6 * scale);
                    break;
                case ConstructionStageType.Columns:
                    req[MaterialType.Cement] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Aggregate] = Mathf.CeilToInt(5 * scale);
                    req[MaterialType.Steel] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionStageType.Beams:
                    req[MaterialType.Cement] = Mathf.CeilToInt(5 * scale);
                    req[MaterialType.Steel] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Wood] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionStageType.Brickwork:
                    req[MaterialType.Bricks] = Mathf.CeilToInt(10 * scale);
                    req[MaterialType.Cement] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionStageType.Slabs:
                    req[MaterialType.Cement] = Mathf.CeilToInt(7 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(5 * scale);
                    req[MaterialType.Aggregate] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Steel] = Mathf.CeilToInt(5 * scale);
                    break;
                case ConstructionStageType.Plumbing:
                    req[MaterialType.Pipes] = Mathf.CeilToInt(6 * scale);
                    break;
                case ConstructionStageType.ElectricalWork:
                    req[MaterialType.Wires] = Mathf.CeilToInt(6 * scale);
                    break;
                case ConstructionStageType.Finishing:
                    req[MaterialType.Paint] = Mathf.CeilToInt(5 * scale);
                    req[MaterialType.Glass] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Tiles] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Wood] = Mathf.CeilToInt(3 * scale);
                    break;
            }
            return req;
        }
    }
}
