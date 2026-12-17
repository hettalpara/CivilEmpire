using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Land;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    public sealed class ArchCadSession
    {
        private const int MaxHistory = 40;

        private readonly Stack<string> _undoStack = new();
        private readonly Stack<string> _redoStack = new();

        public ArchitecturalDesignDocument Document { get; private set; }
        public int ActiveFloorIndex { get; private set; }
        public ArchEditorMode ActiveMode { get; set; } = ArchEditorMode.Design2D;
        public ArchToolType ActiveTool { get; set; } = ArchToolType.Select;
        public ArchComponentKind PlacementKind { get; set; } = ArchComponentKind.ExternalWall;
        public ArchRoomType PlacementRoomType { get; set; } = ArchRoomType.LivingRoom;
        public string SelectedItemId { get; set; } = string.Empty;

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public ArchFloorPlan CurrentFloor
        {
            get
            {
                if (Document == null || Document.floors.Count == 0) return null;
                ActiveFloorIndex = Mathf.Clamp(ActiveFloorIndex, 0, Document.floors.Count - 1);
                return Document.floors[ActiveFloorIndex];
            }
        }

        public ArchCadSession(ArchitecturalDesignDocument doc = null)
        {
            LoadDocument(doc ?? CreateStarterForPlot(null));
        }

        public static ArchitecturalDesignDocument CreateStarterForPlot(LandPlot plot)
        {
            var doc = new ArchitecturalDesignDocument();
            if (plot != null)
            {
                doc.buildingName = $"{plot.DisplayName} Design";
                doc.GenerateTemplate(plot.PlotId, plot.Zone, plot.LengthMeters, plot.WidthMeters, Mathf.Min(2, plot.MaxAllowedFloors));
            }
            else
            {
                doc.GenerateTemplate("PLOT-RES-01", ZoneType.Residential, 22f, 22f, 2);
            }
            return doc;
        }

        public void LoadDocument(ArchitecturalDesignDocument doc)
        {
            Document = doc ?? new ArchitecturalDesignDocument();
            if (Document.floors.Count == 0)
            {
                Document.GenerateTemplate(Document.ownedPlotId, Document.buildingType, Document.plotWidthMeters, Document.plotLengthMeters, 1);
            }
            ActiveFloorIndex = 0;
            SelectedItemId = string.Empty;
            _undoStack.Clear();
            _redoStack.Clear();
        }

        public void SwitchFloor(int floorIndex)
        {
            if (Document == null || Document.floors.Count == 0) return;
            ActiveFloorIndex = Mathf.Clamp(floorIndex, 0, Document.floors.Count - 1);
            SelectedItemId = string.Empty;
        }

        public Vector2 Snap(Vector2 pt)
        {
            if (Document == null || !Document.snapToGrid) return pt;
            float g = Mathf.Max(0.25f, Document.gridSizeMeters);
            return new Vector2(Mathf.Round(pt.x / g) * g, Mathf.Round(pt.y / g) * g);
        }

        public void SetGridSettings(float gridSizeMeters, bool snap)
        {
            if (Document == null) return;
            RecordSnapshot();
            Document.gridSizeMeters = Mathf.Clamp(gridSizeMeters, 0.25f, 4.0f);
            Document.snapToGrid = snap;
        }

        public bool Undo()
        {
            if (_undoStack.Count == 0 || Document == null) return false;
            _redoStack.Push(JsonUtility.ToJson(Document));
            Document = JsonUtility.FromJson<ArchitecturalDesignDocument>(_undoStack.Pop());
            ActiveFloorIndex = Mathf.Clamp(ActiveFloorIndex, 0, Mathf.Max(0, Document.floors.Count - 1));
            SelectedItemId = string.Empty;
            return true;
        }

        public bool Redo()
        {
            if (_redoStack.Count == 0 || Document == null) return false;
            _undoStack.Push(JsonUtility.ToJson(Document));
            Document = JsonUtility.FromJson<ArchitecturalDesignDocument>(_redoStack.Pop());
            ActiveFloorIndex = Mathf.Clamp(ActiveFloorIndex, 0, Mathf.Max(0, Document.floors.Count - 1));
            SelectedItemId = string.Empty;
            return true;
        }

        public ArchWallSegment AddWall(Vector2 start, Vector2 end, bool external)
        {
            var fl = CurrentFloor;
            if (fl == null) return null;
            Vector2 s = Snap(start);
            Vector2 e = Snap(end);
            if (Vector2.Distance(s, e) < 0.4f) return null;

            RecordSnapshot();
            var wall = new ArchWallSegment
            {
                id = ArchitecturalDesignDocument.NextId("W"),
                start = s,
                end = e,
                isExternal = external,
                thicknessMeters = external ? 0.24f : 0.14f,
                heightMeters = fl.floorHeightMeters
            };
            fl.walls.Add(wall);
            SelectedItemId = wall.id;
            MarkEdited();
            return wall;
        }

        public bool MoveWall(string wallId, Vector2 delta)
        {
            var wall = FindWall(wallId);
            if (wall == null) return false;
            RecordSnapshot();
            Vector2 d = Snap(delta);
            if (d.sqrMagnitude < 0.01f) d = delta;
            wall.start = Snap(wall.start + d);
            wall.end = Snap(wall.end + d);
            MarkEdited();
            return true;
        }

        public ArchRoomSpec AddRoom(ArchRoomType type, Vector2 origin, Vector2 size, bool createPerimeterWalls = false)
        {
            var fl = CurrentFloor;
            if (fl == null) return null;
            Vector2 o = Snap(origin);
            Vector2 s = new(Mathf.Max(1.5f, Snap(size).x), Mathf.Max(1.5f, Snap(size).y));

            var candidate = new ArchRoomSpec
            {
                id = ArchitecturalDesignDocument.NextId("R"),
                roomName = FormatRoomTitle(type, fl.rooms.Count + 1),
                roomType = type,
                origin = o,
                size = s
            };

            // Prevent overlapping same-floor rooms when placing via tool
            for (int i = 0; i < fl.rooms.Count; i++)
            {
                if (candidate.OverlapsInterior(fl.rooms[i]))
                {
                    return null;
                }
            }

            RecordSnapshot();
            fl.rooms.Add(candidate);

            if (createPerimeterWalls)
            {
                Vector2 p0 = o;
                Vector2 p1 = new(o.x + s.x, o.y);
                Vector2 p2 = o + s;
                Vector2 p3 = new(o.x, o.y + s.y);
                fl.walls.Add(new ArchWallSegment { id = ArchitecturalDesignDocument.NextId("W"), start = p0, end = p1, isExternal = true, thicknessMeters = 0.24f, heightMeters = fl.floorHeightMeters });
                fl.walls.Add(new ArchWallSegment { id = ArchitecturalDesignDocument.NextId("W"), start = p1, end = p2, isExternal = true, thicknessMeters = 0.24f, heightMeters = fl.floorHeightMeters });
                fl.walls.Add(new ArchWallSegment { id = ArchitecturalDesignDocument.NextId("W"), start = p2, end = p3, isExternal = true, thicknessMeters = 0.24f, heightMeters = fl.floorHeightMeters });
                fl.walls.Add(new ArchWallSegment { id = ArchitecturalDesignDocument.NextId("W"), start = p3, end = p0, isExternal = true, thicknessMeters = 0.24f, heightMeters = fl.floorHeightMeters });
            }

            SelectedItemId = candidate.id;
            MarkEdited();
            return candidate;
        }

        public bool ResizeRoom(string roomId, Vector2 newSize)
        {
            var rm = FindRoom(roomId);
            if (rm == null) return false;
            RecordSnapshot();
            rm.size = new Vector2(Mathf.Max(1.5f, Snap(newSize).x), Mathf.Max(1.5f, Snap(newSize).y));
            MarkEdited();
            return true;
        }

        public bool MoveRoom(string roomId, Vector2 delta)
        {
            var rm = FindRoom(roomId);
            if (rm == null) return false;
            RecordSnapshot();
            rm.origin = Snap(rm.origin + delta);
            MarkEdited();
            return true;
        }

        public ArchFixtureSpec PlaceComponent(ArchComponentKind kind, Vector2 pos, float rotDeg = 0f)
        {
            var fl = CurrentFloor;
            if (fl == null) return null;

            Vector2 snapped = Snap(pos);
            float resolvedRot = rotDeg;

            // Align doors/windows cleanly to nearest wall angle if close
            if (kind == ArchComponentKind.Door || kind == ArchComponentKind.Window || kind == ArchComponentKind.MainEntrance)
            {
                if (TrySnapToNearestWall(snapped, out Vector2 wallPt, out float wallAng))
                {
                    snapped = wallPt;
                    resolvedRot = wallAng;
                }
            }

            RecordSnapshot();
            DefaultDims(kind, out float w, out float d, out float h, fl.floorHeightMeters);
            var fx = new ArchFixtureSpec
            {
                id = ArchitecturalDesignDocument.NextId("F"),
                kind = kind,
                position = snapped,
                rotationDeg = resolvedRot,
                widthMeters = w,
                depthMeters = d,
                heightMeters = h
            };
            fl.fixtures.Add(fx);
            SelectedItemId = fx.id;
            MarkEdited();
            return fx;
        }

        public bool MoveSelected(Vector2 delta)
        {
            if (string.IsNullOrEmpty(SelectedItemId)) return false;
            var w = FindWall(SelectedItemId);
            if (w != null) return MoveWall(w.id, delta);
            var r = FindRoom(SelectedItemId);
            if (r != null) return MoveRoom(r.id, delta);
            var f = FindFixture(SelectedItemId);
            if (f != null)
            {
                RecordSnapshot();
                f.position = Snap(f.position + delta);
                MarkEdited();
                return true;
            }
            return false;
        }

        public bool RotateSelected(float deltaDeg)
        {
            var f = FindFixture(SelectedItemId);
            if (f == null) return false;
            RecordSnapshot();
            f.rotationDeg = Mathf.Repeat(f.rotationDeg + deltaDeg, 360f);
            MarkEdited();
            return true;
        }

        public bool ResizeSelected(float deltaW, float deltaD)
        {
            var r = FindRoom(SelectedItemId);
            if (r != null) return ResizeRoom(r.id, new Vector2(r.size.x + deltaW, r.size.y + deltaD));

            var f = FindFixture(SelectedItemId);
            if (f != null)
            {
                RecordSnapshot();
                f.widthMeters = Mathf.Clamp(f.widthMeters + deltaW, 0.3f, 10f);
                f.depthMeters = Mathf.Clamp(f.depthMeters + deltaD, 0.15f, 8f);
                MarkEdited();
                return true;
            }
            return false;
        }

        public bool DeleteSelected()
        {
            var fl = CurrentFloor;
            if (fl == null || string.IsNullOrEmpty(SelectedItemId)) return false;

            RecordSnapshot();
            int removed = fl.walls.RemoveAll(x => x.id == SelectedItemId) +
                          fl.rooms.RemoveAll(x => x.id == SelectedItemId) +
                          fl.fixtures.RemoveAll(x => x.id == SelectedItemId);
            if (removed == 0)
            {
                _undoStack.Pop();
                return false;
            }
            SelectedItemId = string.Empty;
            MarkEdited();
            return true;
        }

        public bool AddUpperFloor(int plotMaxFloors, out string message)
        {
            message = string.Empty;
            if (Document == null) return false;
            if (Document.FloorCount >= plotMaxFloors)
            {
                message = $"Cannot exceed plot maximum of {plotMaxFloors} floors.";
                return false;
            }

            RecordSnapshot();
            int nextIdx = Document.floors.Count;
            var baseFloor = Document.floors.Count > 0 ? Document.floors[nextIdx - 1] : null;
            if (baseFloor != null) baseFloor.includePitchedRoof = false;

            var upper = new ArchFloorPlan
            {
                floorIndex = nextIdx,
                label = $"Floor {nextIdx}",
                floorHeightMeters = 3.2f,
                includeCeiling = true,
                includePitchedRoof = true
            };

            // Keep building footprint & external walls aligned with previous floor
            if (baseFloor != null)
            {
                for (int i = 0; i < baseFloor.walls.Count; i++)
                {
                    if (!baseFloor.walls[i].isExternal) continue;
                    var src = baseFloor.walls[i];
                    upper.walls.Add(new ArchWallSegment
                    {
                        id = ArchitecturalDesignDocument.NextId("W"),
                        start = src.start,
                        end = src.end,
                        isExternal = true,
                        thicknessMeters = src.thicknessMeters,
                        heightMeters = 3.2f
                    });
                }
                // Copy footprint rooms lightly renamed + stairwell opening
                for (int r = 0; r < baseFloor.rooms.Count; r++)
                {
                    var rm = baseFloor.rooms[r];
                    upper.rooms.Add(new ArchRoomSpec
                    {
                        id = ArchitecturalDesignDocument.NextId("R"),
                        roomName = $"Upper Room {r + 1}",
                        roomType = r == 0 ? ArchRoomType.Bedroom : ArchRoomType.Office,
                        origin = rm.origin,
                        size = rm.size
                    });
                }
                // Ensure staircase exists on floor below to connect up cleanly
                bool hasStair = false;
                for (int k = 0; k < baseFloor.fixtures.Count; k++)
                {
                    if (baseFloor.fixtures[k].kind == ArchComponentKind.Staircase) hasStair = true;
                }
                if (!hasStair && baseFloor.walls.Count > 0)
                {
                    baseFloor.ComputeBounds(out Vector2 bMin, out Vector2 bMax);
                    baseFloor.fixtures.Add(new ArchFixtureSpec
                    {
                        id = ArchitecturalDesignDocument.NextId("F"),
                        kind = ArchComponentKind.Staircase,
                        position = bMin + new Vector2(1.5f, Mathf.Max(2f, (bMax.y - bMin.y) - 2f)),
                        widthMeters = 1.4f,
                        depthMeters = 3.2f,
                        heightMeters = 3.2f
                    });
                }
            }

            Document.floors.Add(upper);
            ActiveFloorIndex = nextIdx;
            MarkEdited();
            message = $"Added {upper.label}.";
            return true;
        }

        public bool RemoveTopFloor(out string message)
        {
            message = string.Empty;
            if (Document == null || Document.floors.Count <= 1)
            {
                message = "Ground Floor cannot be removed.";
                return false;
            }
            RecordSnapshot();
            Document.floors.RemoveAt(Document.floors.Count - 1);
            Document.floors[^1].includePitchedRoof = true;
            ActiveFloorIndex = Mathf.Clamp(ActiveFloorIndex, 0, Document.floors.Count - 1);
            MarkEdited();
            message = "Removed top floor.";
            return true;
        }

        public void SetMaterials(ArchMaterialPreset wall, ArchMaterialPreset floor, ArchMaterialPreset roof,
            ArchMaterialPreset door, ArchMaterialPreset window, string accentHex = null)
        {
            if (Document == null) return;
            RecordSnapshot();
            Document.materials.wallMaterial = wall;
            Document.materials.floorMaterial = floor;
            Document.materials.roofMaterial = roof;
            Document.materials.doorMaterial = door;
            Document.materials.windowMaterial = window;
            if (!string.IsNullOrEmpty(accentHex)) Document.materials.accentColorHex = accentHex;
            Document.lastModifiedUtc = DateTime.UtcNow.ToString("O");
        }

        public ArchValidationReport ValidateDesign(LandPlot plot, string localPlayerId = "local-player")
        {
            return ArchitecturalValidationService.Validate(Document, plot, localPlayerId);
        }

        public bool TrySubmitForApproval(LandPlot plot, string localPlayerId, out ArchValidationReport report, out string message)
        {
            report = ValidateDesign(plot, localPlayerId);
            if (!report.IsValid)
            {
                Document.status = ArchDesignStatus.ValidationFailed;
                message = $"Submission rejected by pre-check: {report.BuildSummaryText()}";
                return false;
            }

            Document.status = ArchDesignStatus.Submitted;
            Document.submittedUtc = DateTime.UtcNow.ToString("O");

            // Fictional automated zoning board clearance after validation succeeds
            Document.status = ArchDesignStatus.Approved;
            Document.validationNotes = $"APPROVED ({DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC) — {report.BuildSummaryText()}";
            message = $"Design '{Document.buildingName}' APPROVED for Construction Phase on {plot.PlotId}!";
            return true;
        }

        public ArchWallSegment FindWall(string id) => CurrentFloor?.walls.Find(w => w.id == id);
        public ArchRoomSpec FindRoom(string id) => CurrentFloor?.rooms.Find(r => r.id == id);
        public ArchFixtureSpec FindFixture(string id) => CurrentFloor?.fixtures.Find(f => f.id == id);

        private void RecordSnapshot()
        {
            if (Document == null) return;
            _undoStack.Push(JsonUtility.ToJson(Document));
            if (_undoStack.Count > MaxHistory)
            {
                // Trim oldest while keeping stack behavior
                var arr = _undoStack.ToArray();
                _undoStack.Clear();
                for (int i = MaxHistory - 1; i >= 0; i--) _undoStack.Push(arr[i]);
            }
            _redoStack.Clear();
        }

        private void MarkEdited()
        {
            if (Document == null) return;
            Document.status = ArchDesignStatus.Draft;
            Document.lastModifiedUtc = DateTime.UtcNow.ToString("O");
        }

        private bool TrySnapToNearestWall(Vector2 pos, out Vector2 snappedPoint, out float wallAngleDeg)
        {
            snappedPoint = pos;
            wallAngleDeg = 0f;
            var fl = CurrentFloor;
            if (fl == null || fl.walls.Count == 0) return false;

            float best = 1.6f;
            bool found = false;
            for (int i = 0; i < fl.walls.Count; i++)
            {
                var w = fl.walls[i];
                Vector2 ab = w.end - w.start;
                float l2 = ab.sqrMagnitude;
                if (l2 < 1e-4f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(pos - w.start, ab) / l2);
                Vector2 proj = w.start + t * ab;
                float d = Vector2.Distance(pos, proj);
                if (d < best)
                {
                    best = d;
                    snappedPoint = proj;
                    wallAngleDeg = w.AngleDeg;
                    found = true;
                }
            }
            return found;
        }

        private static string FormatRoomTitle(ArchRoomType t, int idx) => t switch
        {
            ArchRoomType.LivingRoom => $"Living Room {idx}",
            ArchRoomType.Bedroom => $"Bedroom {idx}",
            ArchRoomType.Kitchen => $"Kitchen {idx}",
            ArchRoomType.Bathroom => $"Bathroom {idx}",
            ArchRoomType.DiningRoom => $"Dining {idx}",
            ArchRoomType.Balcony => $"Balcony {idx}",
            ArchRoomType.Garage => $"Garage {idx}",
            ArchRoomType.Office => $"Office {idx}",
            ArchRoomType.StoreRoom => $"Store {idx}",
            _ => $"Room {idx}"
        };

        private static void DefaultDims(ArchComponentKind k, out float w, out float d, out float h, float floorH)
        {
            switch (k)
            {
                case ArchComponentKind.MainEntrance: w = 1.8f; d = 0.35f; h = 2.4f; break;
                case ArchComponentKind.Door: w = 1.0f; d = 0.25f; h = 2.15f; break;
                case ArchComponentKind.Window: w = 1.6f; d = 0.30f; h = 1.30f; break;
                case ArchComponentKind.Staircase: w = 1.4f; d = 3.20f; h = floorH; break;
                case ArchComponentKind.Column: w = 0.42f; d = 0.42f; h = floorH; break;
                case ArchComponentKind.Beam: w = 4.0f; d = 0.32f; h = 0.36f; break;
                case ArchComponentKind.Balcony: w = 4.0f; d = 1.40f; h = 1.15f; break;
                case ArchComponentKind.Roof: w = 4.0f; d = 4.00f; h = 1.30f; break;
                default: w = 2.0f; d = 2.0f; h = 0.20f; break;
            }
        }
    }
}
