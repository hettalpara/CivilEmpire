using System;
using System.Collections.Generic;
using CivilEmpire.Land;
using CivilEmpire.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
    
namespace CivilEmpire.Architecture
{
    /// <summary>
    /// Interactive metric 2D Floor Plan CAD viewport supporting touch pan/pinch-zoom,
    /// mouse scroll/drag, snap-to-grid wall drawing, room placement, component selection,
    /// wall length readouts, room areas, and setback/boundary visualization.
    /// </summary>
    public sealed class ArchFloorPlanCanvas : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IScrollHandler
    {
        private RectTransform _viewportRt;
        private RectTransform _worldRt;
        private ArchCadSession _session;
        private LandPlot _plot;
        private Action _onChanged;
        private Action<string> _onHint;

        private float _pixelsPerMeter = 22f;
        private Vector2 _panOffsetPx = Vector2.zero;
        private bool _panMode;
        private bool _isDraggingCanvas;
        private Vector2 _lastPointerPos;

        private bool _hasWallStart;
        private Vector2 _pendingWallStart;
        private float _lastPinchDist;

        public void Initialize(RectTransform viewport, ArchCadSession session, LandPlot plot, Action onChanged, Action<string> onHint)
        {
            _viewportRt = viewport;
            _session = session;
            _plot = plot;
            _onChanged = onChanged;
            _onHint = onHint;

            var worldGo = new GameObject("CadWorldLayer", typeof(RectTransform));
            _worldRt = worldGo.GetComponent<RectTransform>();
            _worldRt.SetParent(_viewportRt, false);
            _worldRt.anchorMin = new Vector2(0.5f, 0.5f);
            _worldRt.anchorMax = new Vector2(0.5f, 0.5f);
            _worldRt.pivot = new Vector2(0.5f, 0.5f);
            _worldRt.sizeDelta = new Vector2(1200f, 1200f);

            FitView();
            Redraw();
        }

        public void BindSession(ArchCadSession session, LandPlot plot)
        {
            _session = session;
            _plot = plot;
            _hasWallStart = false;
            Redraw();
        }

        public void SetPanMode(bool panEnabled)
        {
            _panMode = panEnabled;
        }

        public void AdjustZoom(float factor)
        {
            _pixelsPerMeter = Mathf.Clamp(_pixelsPerMeter * factor, 8f, 64f);
            Redraw();
        }

        public void FitView()
        {
            _panOffsetPx = Vector2.zero;
            float plotW = _session?.Document != null ? _session.Document.plotWidthMeters : 22f;
            float viewW = _viewportRt != null ? Mathf.Max(320f, _viewportRt.rect.width) : 640f;
            float viewH = _viewportRt != null ? Mathf.Max(260f, _viewportRt.rect.height) : 480f;
            float minDim = Mathf.Min(viewW, viewH) * 0.84f;
            _pixelsPerMeter = Mathf.Clamp(minDim / Mathf.Max(12f, plotW), 10f, 48f);
            Redraw();
        }

        private void Update()
        {
            // Android / Touch 2-finger pinch zoom
            if (Touchscreen.current != null && Touchscreen.current.touches.Count >= 2 && gameObject.activeInHierarchy)
            {
                var t0 = Touchscreen.current.touches[0];
                var t1 = Touchscreen.current.touches[1];
                if (t0.press.isPressed && t1.press.isPressed)
                {
                    float dist = Vector2.Distance(t0.position.ReadValue(), t1.position.ReadValue());
                    if (_lastPinchDist > 1f && Mathf.Abs(dist - _lastPinchDist) > 1f)
                    {
                        float ratio = dist / _lastPinchDist;
                        AdjustZoom(ratio);
                    }
                    _lastPinchDist = dist;
                    return;
                }
            }
            _lastPinchDist = 0f;
        }

        public void OnScroll(PointerEventData eventData)
        {
            float factor = eventData.scrollDelta.y > 0f ? 1.12f : 0.89f;
            AdjustZoom(factor);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _lastPointerPos = eventData.position;
            if (_panMode || eventData.button == PointerEventData.InputButton.Middle || eventData.button == PointerEventData.InputButton.Right)
            {
                _isDraggingCanvas = true;
                return;
            }
            _isDraggingCanvas = false;

            if (!ScreenToWorldMeters(eventData.position, eventData.pressEventCamera, out Vector2 worldPt)) return;
            HandleCanvasTap(worldPt);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_isDraggingCanvas || _panMode)
            {
                Vector2 delta = eventData.position - _lastPointerPos;
                _panOffsetPx += delta;
                _lastPointerPos = eventData.position;
                Redraw();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _isDraggingCanvas = false;
        }

        private void HandleCanvasTap(Vector2 worldPt)
        {
            if (_session == null) return;
            Vector2 snapped = _session.Snap(worldPt);

            switch (_session.ActiveTool)
            {
                case ArchToolType.Select:
                    PickNearestItem(worldPt);
                    break;

                case ArchToolType.DrawWall:
                    bool isExternal = _session.PlacementKind == ArchComponentKind.ExternalWall;
                    if (!_hasWallStart)
                    {
                        _hasWallStart = true;
                        _pendingWallStart = snapped;
                        _onHint?.Invoke($"Wall start ({snapped.x:F1}, {snapped.y:F1})m — tap end point");
                    }
                    else
                    {
                        var added = _session.AddWall(_pendingWallStart, snapped, isExternal);
                        _hasWallStart = false;
                        _onHint?.Invoke(added != null
                            ? $"Added {(isExternal ? "External" : "Partition")} Wall ({added.LengthMeters:F1}m)"
                            : "Wall too short (min 0.4m).");
                    }
                    break;

                case ArchToolType.AddRoom:
                    var room = _session.AddRoom(_session.PlacementRoomType, snapped - new Vector2(2f, 2f), new Vector2(4f, 4f), false);
                    _onHint?.Invoke(room != null
                        ? $"Added {room.roomName} ({room.size.x:F1}x{room.size.y:F1}m = {room.AreaSqm:F1}m²)"
                        : "Room overlaps another room on this floor.");
                    break;

                case ArchToolType.PlaceComponent:
                    var fx = _session.PlaceComponent(_session.PlacementKind, snapped, 0f);
                    _onHint?.Invoke(fx != null ? $"Placed {fx.kind} at ({fx.position.x:F1}, {fx.position.y:F1})m" : "Cannot place component.");
                    break;
            }

            Redraw();
            _onChanged?.Invoke();
        }

        private void PickNearestItem(Vector2 worldPt)
        {
            var fl = _session.CurrentFloor;
            if (fl == null) return;

            string bestId = string.Empty;
            float bestDist = 1.6f;

            for (int i = 0; i < fl.fixtures.Count; i++)
            {
                float d = Vector2.Distance(worldPt, fl.fixtures[i].position);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestId = fl.fixtures[i].id;
                }
            }

            if (string.IsNullOrEmpty(bestId))
            {
                bestDist = 1.1f;
                for (int i = 0; i < fl.walls.Count; i++)
                {
                    float d = DistToSegment(worldPt, fl.walls[i].start, fl.walls[i].end);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestId = fl.walls[i].id;
                    }
                }
            }

            if (string.IsNullOrEmpty(bestId))
            {
                for (int i = fl.rooms.Count - 1; i >= 0; i--)
                {
                    if (fl.rooms[i].ToRect().Contains(worldPt))
                    {
                        bestId = fl.rooms[i].id;
                        break;
                    }
                }
            }

            _session.SelectedItemId = bestId;
            _onHint?.Invoke(string.IsNullOrEmpty(bestId) ? "No item selected." : $"Selected {bestId}");
        }

        public void Redraw()
        {
            if (_worldRt == null || _session?.Document == null) return;
            for (int i = _worldRt.childCount - 1; i >= 0; i--)
            {
                Destroy(_worldRt.GetChild(i).gameObject);
            }

            _worldRt.anchoredPosition = _panOffsetPx;
            var doc = _session.Document;
            float plotW = Mathf.Max(10f, _plot != null ? _plot.LengthMeters : doc.plotWidthMeters);
            float plotL = Mathf.Max(10f, _plot != null ? _plot.WidthMeters : doc.plotLengthMeters);
            float setback = ArchitecturalValidationService.ForSetbackFallback(doc, _plot);

            // 1. Metric Grid Lines
            float grid = Mathf.Clamp(doc.gridSizeMeters, 0.5f, 4f);
            int halfGridX = Mathf.CeilToInt(plotW * 0.5f / grid) + 1;
            int halfGridZ = Mathf.CeilToInt(plotL * 0.5f / grid) + 1;
            for (int gx = -halfGridX; gx <= halfGridX; gx++)
            {
                float xm = gx * grid;
                DrawLinePx(new Vector2(xm, -plotL * 0.6f), new Vector2(xm, plotL * 0.6f), 1.2f, new Color(1f, 1f, 1f, gx == 0 ? 0.18f : 0.07f));
            }
            for (int gz = -halfGridZ; gz <= halfGridZ; gz++)
            {
                float zm = gz * grid;
                DrawLinePx(new Vector2(-plotW * 0.6f, zm), new Vector2(plotW * 0.6f, zm), 1.2f, new Color(1f, 1f, 1f, gz == 0 ? 0.18f : 0.07f));
            }

            // 2. Plot Boundary (Green) & Setback Envelope (Amber)
            DrawRectOutline(Vector2.zero, new Vector2(plotW, plotL), 3f, new Color(0.20f, 0.85f, 0.40f, 0.85f));
            DrawRectOutline(Vector2.zero, new Vector2(Mathf.Max(2f, plotW - setback * 2f), Mathf.Max(2f, plotL - setback * 2f)),
                2f, new Color(0.95f, 0.72f, 0.15f, 0.65f));

            var fl = _session.CurrentFloor;
            if (fl == null) return;

            // 3. Rooms (color tinted + label with dimensions & area)
            for (int i = 0; i < fl.rooms.Count; i++)
            {
                var rm = fl.rooms[i];
                bool sel = rm.id == _session.SelectedItemId;
                Color fill = RoomColor(rm.roomType, sel);
                DrawFilledRect(rm.origin + rm.size * 0.5f, rm.size, fill);
                if (sel) DrawRectOutline(rm.origin + rm.size * 0.5f, rm.size, 3f, Color.yellow);
                DrawLabel(rm.origin + rm.size * 0.5f,
                    $"<b>{rm.roomName}</b>\n{rm.size.x:F1}x{rm.size.y:F1}m ({rm.AreaSqm:F0}m²)",
                    12, Color.white);
            }

            // 4. Walls + Metre Length Readouts
            for (int i = 0; i < fl.walls.Count; i++)
            {
                var w = fl.walls[i];
                bool sel = w.id == _session.SelectedItemId;
                float pxThick = Mathf.Max(4f, w.thicknessMeters * _pixelsPerMeter);
                Color col = sel ? Color.yellow : (w.isExternal ? new Color(0.92f, 0.44f, 0.28f) : new Color(0.75f, 0.78f, 0.82f));
                DrawLinePx(w.start, w.end, pxThick, col);
                DrawLabel(w.Midpoint + new Vector2(0f, 0.35f), $"{w.LengthMeters:F1}m", 11, new Color(0.95f, 0.90f, 0.55f));
            }

            // 5. Pending wall start marker
            if (_hasWallStart)
            {
                DrawFilledRect(_pendingWallStart, new Vector2(0.45f, 0.45f), Color.cyan);
            }

            // 6. Components (Doors, Windows, Entrance, Stairs, Columns, Beams, Balconies, Roofs)
            for (int i = 0; i < fl.fixtures.Count; i++)
            {
                var fx = fl.fixtures[i];
                bool sel = fx.id == _session.SelectedItemId;
                Color col = sel ? Color.yellow : ComponentColor(fx.kind);
                DrawRotatedRect(fx.position, new Vector2(Mathf.Max(0.45f, fx.widthMeters), Mathf.Max(0.30f, fx.depthMeters)), fx.rotationDeg, col);
                DrawLabel(fx.position, ComponentShortTag(fx.kind), 10, Color.white);
            }
        }

        private bool ScreenToWorldMeters(Vector2 screenPos, Camera cam, out Vector2 worldPt)
        {
            worldPt = Vector2.zero;
            if (_worldRt == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_worldRt, screenPos, cam, out Vector2 localPx))
                return false;
            worldPt = localPx / Mathf.Max(1f, _pixelsPerMeter);
            return true;
        }

        private void DrawLinePx(Vector2 aMeters, Vector2 bMeters, float thicknessPx, Color color)
        {
            Vector2 a = aMeters * _pixelsPerMeter;
            Vector2 b = bMeters * _pixelsPerMeter;
            Vector2 diff = b - a;
            float len = diff.magnitude;
            if (len < 0.5f) return;

            var go = new GameObject("Line", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(_worldRt, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = (a + b) * 0.5f;
            rt.sizeDelta = new Vector2(len, thicknessPx);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private void DrawFilledRect(Vector2 centerMeters, Vector2 sizeMeters, Color color)
        {
            DrawRotatedRect(centerMeters, sizeMeters, 0f, color);
        }

        private void DrawRotatedRect(Vector2 centerMeters, Vector2 sizeMeters, float angleDeg, Color color)
        {
            var go = new GameObject("Box", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(_worldRt, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = centerMeters * _pixelsPerMeter;
            rt.sizeDelta = sizeMeters * _pixelsPerMeter;
            rt.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private void DrawRectOutline(Vector2 centerMeters, Vector2 sizeMeters, float thicknessPx, Color color)
        {
            Vector2 h = sizeMeters * 0.5f;
            Vector2 p0 = centerMeters + new Vector2(-h.x, -h.y);
            Vector2 p1 = centerMeters + new Vector2(h.x, -h.y);
            Vector2 p2 = centerMeters + new Vector2(h.x, h.y);
            Vector2 p3 = centerMeters + new Vector2(-h.x, h.y);
            DrawLinePx(p0, p1, thicknessPx, color);
            DrawLinePx(p1, p2, thicknessPx, color);
            DrawLinePx(p2, p3, thicknessPx, color);
            DrawLinePx(p3, p0, thicknessPx, color);
        }

        private void DrawLabel(Vector2 centerMeters, string text, int size, Color color)
        {
            var go = new GameObject("Lbl", typeof(RectTransform), typeof(Text));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(_worldRt, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = centerMeters * _pixelsPerMeter;
            rt.sizeDelta = new Vector2(140f, 44f);
            var t = go.GetComponent<Text>();
            t.font = UIBuilderHelper.DefaultFont;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.supportRichText = true;
            t.raycastTarget = false;
        }

        private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            float l2 = (b - a).sqrMagnitude;
            if (l2 < 1e-5f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / l2);
            return Vector2.Distance(p, a + t * (b - a));
        }

        private static Color RoomColor(ArchRoomType t, bool selected)
        {
            Color c = t switch
            {
                ArchRoomType.LivingRoom => new Color(0.20f, 0.45f, 0.36f, 0.42f),
                ArchRoomType.Bedroom => new Color(0.28f, 0.36f, 0.56f, 0.42f),
                ArchRoomType.Kitchen => new Color(0.58f, 0.38f, 0.18f, 0.42f),
                ArchRoomType.Bathroom => new Color(0.18f, 0.50f, 0.58f, 0.42f),
                ArchRoomType.DiningRoom => new Color(0.48f, 0.44f, 0.22f, 0.42f),
                ArchRoomType.Garage => new Color(0.36f, 0.38f, 0.42f, 0.45f),
                ArchRoomType.Office => new Color(0.38f, 0.28f, 0.52f, 0.42f),
                _ => new Color(0.28f, 0.42f, 0.30f, 0.42f)
            };
            return selected ? new Color(c.r, c.g, c.b, 0.72f) : c;
        }

        private static Color ComponentColor(ArchComponentKind k) => k switch
        {
            ArchComponentKind.MainEntrance => new Color(0.90f, 0.56f, 0.14f, 0.95f),
            ArchComponentKind.Door => new Color(0.68f, 0.40f, 0.18f, 0.95f),
            ArchComponentKind.Window => new Color(0.24f, 0.72f, 0.96f, 0.95f),
            ArchComponentKind.Staircase => new Color(0.86f, 0.74f, 0.22f, 0.92f),
            ArchComponentKind.Column => new Color(0.84f, 0.86f, 0.90f, 0.95f),
            ArchComponentKind.Beam => new Color(0.58f, 0.62f, 0.68f, 0.88f),
            ArchComponentKind.Balcony => new Color(0.24f, 0.64f, 0.56f, 0.75f),
            ArchComponentKind.Roof => new Color(0.68f, 0.28f, 0.22f, 0.65f),
            _ => Color.white
        };

        private static string ComponentShortTag(ArchComponentKind k) => k switch
        {
            ArchComponentKind.MainEntrance => "ENT",
            ArchComponentKind.Door => "DR",
            ArchComponentKind.Window => "WIN",
            ArchComponentKind.Staircase => "STR",
            ArchComponentKind.Column => "COL",
            ArchComponentKind.Beam => "BM",
            ArchComponentKind.Balcony => "BAL",
            ArchComponentKind.Roof => "RF",
            _ => "FX"
        };
    }

    public static class ArchitecturalValidationHelperExtensions { }
}
