using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Land;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    [Serializable]
    public sealed class ArchZoningRegulations
    {
        public float setbackMeters = 1.5f;
        public float maxHeightMeters = 14.0f;
        public float maxFloorAreaRatio = 2.2f;
        public bool requireEntranceDoor = true;
        public bool requireConnectedWalls = true;
        public bool enforceMultiFloorFootprintAlignment = true;

        public static ArchZoningRegulations ForZone(ZoneType zone, int plotMaxFloors)
        {
            return zone switch
            {
                ZoneType.Residential => new ArchZoningRegulations
                {
                    setbackMeters = 1.5f,
                    maxHeightMeters = Mathf.Max(8f, plotMaxFloors * 3.6f + 2f),
                    maxFloorAreaRatio = 2.2f
                },
                ZoneType.Commercial => new ArchZoningRegulations
                {
                    setbackMeters = 1.0f,
                    maxHeightMeters = Mathf.Max(12f, plotMaxFloors * 3.8f + 2.5f),
                    maxFloorAreaRatio = 4.5f
                },
                ZoneType.Industrial => new ArchZoningRegulations
                {
                    setbackMeters = 2.0f,
                    maxHeightMeters = Mathf.Max(10f, plotMaxFloors * 4.2f + 2f),
                    maxFloorAreaRatio = 2.0f
                },
                ZoneType.Agricultural => new ArchZoningRegulations
                {
                    setbackMeters = 2.5f,
                    maxHeightMeters = Mathf.Max(7f, plotMaxFloors * 3.5f + 1.5f),
                    maxFloorAreaRatio = 0.85f
                },
                ZoneType.MixedUse => new ArchZoningRegulations
                {
                    setbackMeters = 1.0f,
                    maxHeightMeters = Mathf.Max(12f, plotMaxFloors * 3.6f + 2f),
                    maxFloorAreaRatio = 3.5f
                },
                _ => new ArchZoningRegulations()
            };
        }
    }

    public sealed class ArchValidationReport
    {
        public bool IsValid => Errors.Count == 0;
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();
        public float ComputedFar;
        public float AllowedFar;

        public string BuildSummaryText()
        {
            if (IsValid && Warnings.Count == 0)
            {
                return $"VALID (Fictional Game Code Passed) • FAR {ComputedFar:F2} / {AllowedFar:F2}";
            }
            string errs = Errors.Count > 0 ? "Errors: " + string.Join(" | ", Errors) : string.Empty;
            string warns = Warnings.Count > 0 ? " Warnings: " + string.Join(" | ", Warnings) : string.Empty;
            return (errs + warns).Trim();
        }
    }

    /// <summary>
    /// Validates architectural CAD designs against plot boundaries, setbacks, height, FAR/FSI,
    /// room overlaps, wall connectivity, and zoning rules.
    /// Uses configurable fictional game-world regulations only.
    /// </summary>
    public static class ArchitecturalValidationService
    {
        public const string FictionalRegulationsNotice =
            "Fictional in-game zoning regulations only — does not certify compliance with real-world building codes.";

        public static float ForSetbackFallback(ArchitecturalDesignDocument doc, LandPlot plot)
        {
            if (plot != null) return ArchZoningRegulations.ForZone(plot.Zone, plot.MaxAllowedFloors).setbackMeters;
            return doc != null ? ArchZoningRegulations.ForZone(doc.buildingType, 3).setbackMeters : 1.5f;
        }

        public static ArchValidationReport Validate(
            ArchitecturalDesignDocument doc,
            LandPlot plot,
            string localPlayerId = "local-player",
            ArchZoningRegulations overrideRegs = null)
        {
            var report = new ArchValidationReport();
            if (doc == null)
            {
                report.Errors.Add("No architectural design document loaded.");
                return report;
            }
            if (plot == null)
            {
                report.Errors.Add("No target land plot assigned.");
                return report;
            }

            if (!plot.IsOwnedBy(localPlayerId))
            {
                report.Errors.Add($"Ownership required: {plot.PlotId} is not owned by the active player.");
            }

            var regs = overrideRegs ?? ArchZoningRegulations.ForZone(plot.Zone, plot.MaxAllowedFloors);
            report.AllowedFar = regs.maxFloorAreaRatio;

            if (doc.floors.Count == 0)
            {
                report.Errors.Add("Design must contain at least Ground Floor.");
                return report;
            }

            // 1. Permitted building use check (fictional game rules)
            if (!IsBuildingUsePermitted(plot.Zone, doc.buildingType))
            {
                report.Errors.Add($"Building use '{doc.buildingType}' is not permitted on {plot.Zone} plot {plot.PlotId}.");
            }

            // 2. Floor count & Height check
            if (doc.FloorCount > plot.MaxAllowedFloors)
            {
                report.Errors.Add($"Floors ({doc.FloorCount}) exceed plot max allowed ({plot.MaxAllowedFloors}).");
            }
            if (doc.TotalHeightMeters > regs.maxHeightMeters)
            {
                report.Errors.Add($"Height ({doc.TotalHeightMeters:F1}m) exceeds max zoning height ({regs.maxHeightMeters:F1}m).");
            }

            // 3. FAR / FSI check
            double plotArea = Math.Max(1.0, plot.AreaSqm);
            report.ComputedFar = (float)(doc.TotalBuiltUpAreaSqm / plotArea);
            if (report.ComputedFar > regs.maxFloorAreaRatio + 0.01f)
            {
                report.Errors.Add($"FAR ({report.ComputedFar:F2}) exceeds zoning limit ({regs.maxFloorAreaRatio:F2}).");
            }

            // 4. Plot boundary + Setback bounds
            float halfW = plot.LengthMeters * 0.5f - regs.setbackMeters;
            float halfL = plot.WidthMeters * 0.5f - regs.setbackMeters;

            bool hasEntrance = false;
            int totalRooms = 0;

            doc.floors[0].ComputeBounds(out Vector2 groundMin, out Vector2 groundMax);

            for (int f = 0; f < doc.floors.Count; f++)
            {
                var fl = doc.floors[f];
                totalRooms += fl.rooms.Count;

                // Boundary & setback check on walls
                for (int w = 0; w < fl.walls.Count; w++)
                {
                    var wall = fl.walls[w];
                    if (wall.LengthMeters < 0.4f)
                    {
                        report.Errors.Add($"Floor {f}: Wall segment {wall.id} is shorter than 0.4m.");
                    }
                    if (!IsPointWithinBounds(wall.start, halfW, halfL) || !IsPointWithinBounds(wall.end, halfW, halfL))
                    {
                        report.Errors.Add($"Floor {f}: Wall crosses plot boundary/setback ({regs.setbackMeters:F1}m margin).");
                        break;
                    }
                }

                // Boundary & overlap check on rooms
                for (int r = 0; r < fl.rooms.Count; r++)
                {
                    var rm = fl.rooms[r];
                    if (!IsPointWithinBounds(rm.origin, halfW, halfL) || !IsPointWithinBounds(rm.origin + rm.size, halfW, halfL))
                    {
                        report.Errors.Add($"Floor {f}: Room '{rm.roomName}' violates {regs.setbackMeters:F1}m setback or boundary.");
                    }
                    for (int r2 = r + 1; r2 < fl.rooms.Count; r2++)
                    {
                        if (rm.OverlapsInterior(fl.rooms[r2]))
                        {
                            report.Errors.Add($"Floor {f}: Rooms '{rm.roomName}' and '{fl.rooms[r2].roomName}' overlap.");
                        }
                    }
                }

                // Component bounds & entrance check
                bool hasStair = false;
                for (int k = 0; k < fl.fixtures.Count; k++)
                {
                    var fx = fl.fixtures[k];
                    if (fx.kind == ArchComponentKind.MainEntrance || fx.kind == ArchComponentKind.Door)
                    {
                        if (f == 0) hasEntrance = true;
                    }
                    if (fx.kind == ArchComponentKind.Staircase) hasStair = true;

                    float maxFxX = Mathf.Abs(fx.position.x) + fx.widthMeters * 0.5f;
                    float maxFxZ = Mathf.Abs(fx.position.y) + fx.depthMeters * 0.5f;
                    float allowX = plot.LengthMeters * 0.5f - (fx.kind == ArchComponentKind.Balcony ? 0.25f : regs.setbackMeters);
                    float allowZ = plot.WidthMeters * 0.5f - (fx.kind == ArchComponentKind.Balcony ? 0.25f : regs.setbackMeters);
                    if (maxFxX > allowX + 0.05f || maxFxZ > allowZ + 0.05f)
                    {
                        report.Errors.Add($"Floor {f}: {fx.kind} extends beyond allowed plot boundary.");
                    }
                }

                // Multi-floor staircase requirement
                if (doc.FloorCount > 1 && f < doc.FloorCount - 1 && !hasStair)
                {
                    report.Errors.Add($"Floor {f} requires a Staircase connecting to upper floor.");
                }

                // Disconnected wall segments check (BFS/Union-Find within 0.45m snap radius)
                if (regs.requireConnectedWalls && fl.walls.Count > 1 && HasDisconnectedWalls(fl.walls))
                {
                    report.Errors.Add($"Floor {f} contains disconnected wall segments.");
                }

                // Multi-floor footprint alignment check
                if (f > 0 && regs.enforceMultiFloorFootprintAlignment && fl.walls.Count > 0 && doc.floors[0].walls.Count > 0)
                {
                    fl.ComputeBounds(out Vector2 uMin, out Vector2 uMax);
                    if (uMin.x < groundMin.x - 1.5f || uMax.x > groundMax.x + 1.5f ||
                        uMin.y < groundMin.y - 1.5f || uMax.y > groundMax.y + 1.5f)
                    {
                        report.Errors.Add($"Floor {f} overhangs Ground Floor structural footprint beyond 1.5m limit.");
                    }
                }
            }

            if (totalRooms < 1) report.Errors.Add("Design requires at least 1 room.");
            if (regs.requireEntranceDoor && !hasEntrance) report.Errors.Add("Ground floor requires an entrance door.");

            doc.validationNotes = report.BuildSummaryText();
            if (doc.status != ArchDesignStatus.Approved && doc.status != ArchDesignStatus.Submitted)
            {
                doc.status = report.IsValid ? ArchDesignStatus.ReadyForSubmission : ArchDesignStatus.ValidationFailed;
            }
            return report;
        }

        private static bool IsBuildingUsePermitted(ZoneType plotZone, ZoneType buildingUse)
        {
            if (plotZone == buildingUse) return true;
            if (plotZone == ZoneType.MixedUse)
                return buildingUse == ZoneType.Residential || buildingUse == ZoneType.Commercial || buildingUse == ZoneType.MixedUse;
            if (plotZone == ZoneType.Commercial && buildingUse == ZoneType.MixedUse) return true;
            return false;
        }

        private static bool IsPointWithinBounds(Vector2 p, float halfW, float halfL)
        {
            return Mathf.Abs(p.x) <= halfW + 0.05f && Mathf.Abs(p.y) <= halfL + 0.05f;
        }

        public static bool HasDisconnectedWalls(IReadOnlyList<ArchWallSegment> walls)
        {
            if (walls == null || walls.Count <= 1) return false;
            var visited = new bool[walls.Count];
            var queue = new Queue<int>();
            visited[0] = true;
            queue.Enqueue(0);
            int count = 0;

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                count++;
                var a = walls[cur];
                for (int i = 0; i < walls.Count; i++)
                {
                    if (visited[i]) continue;
                    if (WallsTouchOrIntersect(a, walls[i], 0.45f))
                    {
                        visited[i] = true;
                        queue.Enqueue(i);
                    }
                }
            }

            return count < walls.Count;
        }

        private static bool WallsTouchOrIntersect(ArchWallSegment a, ArchWallSegment b, float tol)
        {
            if (PointToSegmentDist(a.start, b.start, b.end) <= tol) return true;
            if (PointToSegmentDist(a.end, b.start, b.end) <= tol) return true;
            if (PointToSegmentDist(b.start, a.start, a.end) <= tol) return true;
            if (PointToSegmentDist(b.end, a.start, a.end) <= tol) return true;
            return SegmentsIntersect(a.start, a.end, b.start, b.end);
        }

        private static float PointToSegmentDist(Vector2 p, Vector2 v, Vector2 w)
        {
            float l2 = (w - v).sqrMagnitude;
            if (l2 < 1e-6f) return Vector2.Distance(p, v);
            float t = Mathf.Clamp01(Vector2.Dot(p - v, w - v) / l2);
            Vector2 proj = v + t * (w - v);
            return Vector2.Distance(p, proj);
        }

        private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = Cross(d - c, a - c);
            float d2 = Cross(d - c, b - c);
            float d3 = Cross(b - a, c - a);
            float d4 = Cross(b - a, d - a);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) &&
                   ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
