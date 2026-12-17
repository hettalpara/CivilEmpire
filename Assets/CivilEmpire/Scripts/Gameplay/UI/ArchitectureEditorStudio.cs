using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Land;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    public sealed class Arch3DOrbitPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IScrollHandler
    {
        private ArchitectureEditorStudio _studio;
        private Vector2 _lastPos;

        public void Bind(ArchitectureEditorStudio studio) => _studio = studio;

        public void OnPointerDown(PointerEventData eventData) => _lastPos = eventData.position;

        public void OnDrag(PointerEventData eventData)
        {
            Vector2 delta = eventData.position - _lastPos;
            _lastPos = eventData.position;
            _studio?.OrbitPreviewCamera(delta.x * 0.45f, -delta.y * 0.30f);
        }

        public void OnScroll(PointerEventData eventData)
        {
            _studio?.ZoomPreviewCamera(-eventData.scrollDelta.y * 1.4f);
        }
    }

    /// <summary>
    /// Full responsive Phase 5 Architecture & 2D/3D Building Design Editor.
    /// Enforces plot ownership gate, supports 2D metric floor plan & 3D procedural preview,
    /// material/color customization, multi-floor design, zoning validation, design save/load/rename/duplicate/delete,
    /// and fictional government approval submission for Construction Phase handoff.
    /// </summary>
    public sealed class ArchitectureEditorStudio : MonoBehaviour
    {
        private LandManager _land;
        private PermitInspectionManager _permits;
        private ArchDesignSaveService _saveService;
        private Action<string> _onStatusBanner;
        private Action<ArchitecturalDesignDocument> _onDesignApprovedForPlot;

        private GameObject _studioRoot;
        private Text _modeToggleText;
        private Text _floorSummaryText;
        private Text _gridSnapText;
        private Text _bottomInfoText;
        private Text _rightPropsText;
        private Text _validationText;

        private GameObject _canvas2DRoot;
        private ArchFloorPlanCanvas _cadCanvas;
        private GameObject _preview3DRoot;
        private RawImage _preview3DImage;
        private RenderTexture _previewRt;
        private GameObject _stageRoot;
        private Camera _stageCam;
        private GameObject _stageBuilding;
        private float _orbitYaw = 35f;
        private float _orbitPitch = 28f;
        private float _orbitDist = 20f;

        // Saved Designs sub-drawer & Delete confirmation
        private GameObject _designsDrawerRoot;
        private Transform _designsListContent;
        private InputField _designNameInput;
        private GameObject _deleteConfirmRoot;
        private Text _deleteConfirmText;
        private string _pendingDeleteId;

        private LandPlot _activePlot;
        private ArchCadSession _session;
        private string _customSaveSlot = ArchDesignSaveService.DefaultSlotName;

        public bool IsOpen => _studioRoot != null && _studioRoot.activeSelf;
        public bool LastOpenBlockedByOwnership { get; private set; }
        public ArchCadSession Session => _session;
        public LandPlot ActivePlot => _activePlot;

        public void Initialize(
            Transform canvasTransform,
            LandManager land,
            PermitInspectionManager permits,
            Action<string> onStatusBanner,
            Action<ArchitecturalDesignDocument> onDesignApprovedForPlot = null)
        {
            _land = land;
            _permits = permits;
            _onStatusBanner = onStatusBanner;
            _onDesignApprovedForPlot = onDesignApprovedForPlot;
            _saveService = new ArchDesignSaveService();
            _session = new ArchCadSession();

            BuildStudioHierarchy(canvasTransform);
            Build3DStage();
            _studioRoot.SetActive(false);
        }

        public void ConfigureSaveSlotForTests(string slotName)
        {
            _saveService ??= new ArchDesignSaveService();
            if (!string.IsNullOrWhiteSpace(slotName)) _customSaveSlot = slotName;
        }

        public bool TryOpenForPlot(LandPlot plot, out string message)
        {
            LastOpenBlockedByOwnership = false;
            if (plot == null)
            {
                message = "Select a land plot first.";
                _onStatusBanner?.Invoke(message);
                return false;
            }

            if (_land != null && !_land.CanPlayerBuildOnPlot(plot))
            {
                LastOpenBlockedByOwnership = true;
                message = $"Architecture Editor locked: you must own {plot.PlotId} ({plot.DisplayName}) to design a building here.";
                _onStatusBanner?.Invoke(message);
                return false;
            }

            _activePlot = plot;
            var existingDesigns = _saveService.GetDesignsForPlot(plot.PlotId, _customSaveSlot);
            ArchitecturalDesignDocument doc = existingDesigns.Count > 0
                ? existingDesigns[^1].DeepClone()
                : ArchCadSession.CreateStarterForPlot(plot);

            _session.LoadDocument(doc);
            _cadCanvas.BindSession(_session, _activePlot);
            _studioRoot.SetActive(true);
            _studioRoot.transform.SetAsLastSibling();
            SwitchMode(ArchEditorMode.Design2D);
            RefreshAllUI();

            message = $"Opened Architecture Studio for {plot.DisplayName} ({plot.PlotId}).";
            _onStatusBanner?.Invoke(message);
            return true;
        }

        public void Close()
        {
            if (_studioRoot != null) _studioRoot.SetActive(false);
            if (_designsDrawerRoot != null) _designsDrawerRoot.SetActive(false);
            if (_deleteConfirmRoot != null) _deleteConfirmRoot.SetActive(false);
        }

        public void SwitchMode(ArchEditorMode mode)
        {
            _session.ActiveMode = mode;
            bool is2D = mode == ArchEditorMode.Design2D;
            _canvas2DRoot.SetActive(is2D);
            _preview3DRoot.SetActive(!is2D);
            if (_modeToggleText != null) _modeToggleText.text = is2D ? "MODE: 2D -> 3D" : "MODE: 3D -> 2D";

            if (is2D)
            {
                _cadCanvas.BindSession(_session, _activePlot);
                _cadCanvas.FitView();
            }
            else
            {
                Rebuild3DPreview();
            }
            RefreshAllUI();
        }

        public void Rebuild3DPreview()
        {
            if (_stageRoot == null || _session?.Document == null) return;
            if (_stageBuilding != null) Destroy(_stageBuilding);
            _stageBuilding = ProceduralBuildingBuilder.Build3DBuilding(_session.Document, _stageRoot.transform, false);
            UpdateStageCameraTransform();
            if (_stageCam != null && _stageCam.enabled) _stageCam.Render();
        }

        public void ProjectCurrentDesignOntoPlot()
        {
            if (_activePlot == null || _session?.Document == null) return;
            var prev = _activePlot.GetComponent<Blueprint3DPreviewer>() ?? _activePlot.gameObject.AddComponent<Blueprint3DPreviewer>();
            prev.ShowDesign(_activePlot.transform, _session.Document, true);
            _onStatusBanner?.Invoke($"3D building '{_session.Document.buildingName}' projected onto {_activePlot.PlotId}.");
        }

        public void OrbitPreviewCamera(float deltaYaw, float deltaPitch)
        {
            _orbitYaw = Mathf.Repeat(_orbitYaw + deltaYaw, 360f);
            _orbitPitch = Mathf.Clamp(_orbitPitch + deltaPitch, 8f, 80f);
            UpdateStageCameraTransform();
        }

        public void ZoomPreviewCamera(float deltaDist)
        {
            _orbitDist = Mathf.Clamp(_orbitDist + deltaDist, 8f, 45f);
            UpdateStageCameraTransform();
        }

        private void UpdateStageCameraTransform()
        {
            if (_stageCam == null || _stageRoot == null) return;
            float targetY = (_session?.Document?.TotalHeightMeters ?? 3.2f) * 0.45f;
            Vector3 pivot = _stageRoot.transform.position + new Vector3(0f, targetY, 0f);
            Quaternion rot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0f);
            _stageCam.transform.position = pivot + rot * new Vector3(0f, 0f, -_orbitDist);
            _stageCam.transform.LookAt(pivot);
        }

        private void BuildStudioHierarchy(Transform canvas)
        {
            var root = UIBuilderHelper.CreatePanel("ArchitectureEditorStudio", canvas, new Color(0.05f, 0.07f, 0.11f, 0.99f),
                new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), Vector2.zero, Vector2.zero);
            _studioRoot = root.gameObject;

            // 1. TOP TOOLBAR (Save, Undo, Redo, Floors, Mode, Grid, Validate, Submit, Close)
            var topBar = UIBuilderHelper.CreatePanel("TopToolbar", root, new Color(0.09f, 0.13f, 0.19f, 1f),
                new Vector2(0f, 0.91f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            var h = topBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 5;
            h.padding = new RectOffset(6, 6, 6, 6);
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            var modeBtn = UIBuilderHelper.CreateButton("ModeBtn", topBar, "MODE: 2D -> 3D", new Color(0.16f, 0.48f, 0.72f),
                () => SwitchMode(_session.ActiveMode == ArchEditorMode.Design2D ? ArchEditorMode.Preview3D : ArchEditorMode.Design2D), 14);
            _modeToggleText = modeBtn.GetComponentInChildren<Text>();

            UIBuilderHelper.CreateButton("SaveQuickBtn", topBar, "SAVE", new Color(0.16f, 0.52f, 0.32f), () =>
            {
                _saveService.SaveDesign(_session.Document, _customSaveSlot);
                _onStatusBanner?.Invoke($"Saved design '{_session.Document.buildingName}'.");
                RefreshAllUI();
            }, 14);

            UIBuilderHelper.CreateButton("DesignsBtn", topBar, "DESIGNS", new Color(0.22f, 0.38f, 0.54f), OpenDesignsDrawer, 14);

            UIBuilderHelper.CreateButton("UndoBtn", topBar, "UNDO", new Color(0.28f, 0.34f, 0.44f), () =>
            {
                if (_session.Undo()) RefreshAllUI();
            }, 14);

            UIBuilderHelper.CreateButton("RedoBtn", topBar, "REDO", new Color(0.28f, 0.34f, 0.44f), () =>
            {
                if (_session.Redo()) RefreshAllUI();
            }, 14);

            UIBuilderHelper.CreateButton("FloorDownBtn", topBar, "FLR -", new Color(0.24f, 0.30f, 0.38f), () =>
            {
                _session.SwitchFloor(_session.ActiveFloorIndex - 1);
                RefreshAllUI();
            }, 13);

            var flrLblPanel = UIBuilderHelper.CreatePanel("FloorLblBg", topBar, new Color(0.14f, 0.18f, 0.25f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _floorSummaryText = UIBuilderHelper.CreateText("FloorLbl", flrLblPanel, "GF (1/2)", 13, Color.white, TextAnchor.MiddleCenter);

            UIBuilderHelper.CreateButton("FloorUpBtn", topBar, "FLR +", new Color(0.24f, 0.30f, 0.38f), () =>
            {
                _session.SwitchFloor(_session.ActiveFloorIndex + 1);
                RefreshAllUI();
            }, 13);

            UIBuilderHelper.CreateButton("AddFloorBtn", topBar, "+FLOOR", new Color(0.32f, 0.44f, 0.24f), () =>
            {
                int maxF = _activePlot != null ? _activePlot.MaxAllowedFloors : 4;
                _session.AddUpperFloor(maxF, out string msg);
                _onStatusBanner?.Invoke(msg);
                RefreshAllUI();
            }, 13);

            var gridBtn = UIBuilderHelper.CreateButton("GridBtn", topBar, "GRID 1m", new Color(0.26f, 0.32f, 0.40f), CycleGridSetting, 13);
            _gridSnapText = gridBtn.GetComponentInChildren<Text>();

            UIBuilderHelper.CreateButton("ValidateBtn", topBar, "VALIDATE", new Color(0.72f, 0.48f, 0.12f), () =>
            {
                var rep = _session.ValidateDesign(_activePlot, _land != null ? _land.LocalPlayerId : "local-player");
                _onStatusBanner?.Invoke(rep.BuildSummaryText());
                RefreshAllUI();
            }, 14);

            UIBuilderHelper.CreateButton("SubmitBtn", topBar, "SUBMIT", new Color(0.14f, 0.58f, 0.34f), OnSubmitApprovalClicked, 14);
            UIBuilderHelper.CreateButton("CloseStudioBtn", topBar, "X", new Color(0.68f, 0.18f, 0.18f), Close, 15);

            // 2. LEFT PANEL: BUILDING COMPONENTS & ROOMS
            var leftCol = UIBuilderHelper.CreateScrollColumn("LeftComponentsPanel", root,
                new Vector2(0f, 0.11f), new Vector2(0.185f, 0.905f), 5);
            BuildLeftPalette(leftCol);

            // 3. CENTER VIEWPORT: 2D CAD OR 3D BUILDING PREVIEW
            var centerBg = UIBuilderHelper.CreatePanel("CenterViewport", root, new Color(0.06f, 0.08f, 0.12f, 1f),
                new Vector2(0.19f, 0.11f), new Vector2(0.72f, 0.905f), Vector2.zero, Vector2.zero);

            // 3A. 2D CAD Layer
            var cadPanel = UIBuilderHelper.CreatePanel("Canvas2DViewport", centerBg, new Color(0.05f, 0.08f, 0.11f, 1f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            cadPanel.gameObject.AddComponent<RectMask2D>();
            _canvas2DRoot = cadPanel.gameObject;
            _cadCanvas = cadPanel.gameObject.AddComponent<ArchFloorPlanCanvas>();
            _cadCanvas.Initialize(cadPanel, _session, _activePlot, RefreshAllUI, msg => _onStatusBanner?.Invoke(msg));

            var cadControls = UIBuilderHelper.CreatePanel("CadZoomControls", cadPanel, new Color(0.08f, 0.12f, 0.18f, 0.88f),
                new Vector2(0.02f, 0.91f), new Vector2(0.48f, 0.985f), Vector2.zero, Vector2.zero);
            var ch = cadControls.gameObject.AddComponent<HorizontalLayoutGroup>();
            ch.spacing = 4;
            ch.padding = new RectOffset(4, 4, 3, 3);
            ch.childForceExpandWidth = true;
            ch.childForceExpandHeight = true;
            UIBuilderHelper.CreateButton("ZoomIn", cadControls, "ZOOM +", new Color(0.20f, 0.36f, 0.52f), () => _cadCanvas.AdjustZoom(1.2f), 12);
            UIBuilderHelper.CreateButton("ZoomOut", cadControls, "ZOOM -", new Color(0.20f, 0.36f, 0.52f), () => _cadCanvas.AdjustZoom(0.84f), 12);
            UIBuilderHelper.CreateButton("FitCad", cadControls, "FIT", new Color(0.24f, 0.34f, 0.44f), () => _cadCanvas.FitView(), 12);
            UIBuilderHelper.CreateButton("PanToggle", cadControls, "PAN / TAP", new Color(0.32f, 0.36f, 0.44f), () =>
            {
                _session.ActiveTool = ArchToolType.Select;
                _cadCanvas.SetPanMode(true);
                _onStatusBanner?.Invoke("Pan enabled — drag viewport, then select a component tool to draw.");
            }, 12);

            // 3B. 3D Building Preview Layer
            var p3dPanel = UIBuilderHelper.CreatePanel("Preview3DViewport", centerBg, new Color(0.07f, 0.10f, 0.14f, 1f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _preview3DRoot = p3dPanel.gameObject;
            var rawGo = new GameObject("Render3DRawImage", typeof(RectTransform), typeof(RawImage));
            var rawRt = rawGo.GetComponent<RectTransform>();
            rawRt.SetParent(p3dPanel, false);
            rawRt.anchorMin = Vector2.zero;
            rawRt.anchorMax = Vector2.one;
            rawRt.offsetMin = Vector2.zero;
            rawRt.offsetMax = Vector2.zero;
            _preview3DImage = rawGo.GetComponent<RawImage>();
            var orbitPad = rawGo.AddComponent<Arch3DOrbitPad>();
            orbitPad.Bind(this);

            var p3dControls = UIBuilderHelper.CreatePanel("Preview3DBar", p3dPanel, new Color(0.08f, 0.12f, 0.18f, 0.88f),
                new Vector2(0.02f, 0.90f), new Vector2(0.86f, 0.985f), Vector2.zero, Vector2.zero);
            var ph = p3dControls.gameObject.AddComponent<HorizontalLayoutGroup>();
            ph.spacing = 6;
            ph.padding = new RectOffset(4, 4, 3, 3);
            ph.childForceExpandWidth = true;
            ph.childForceExpandHeight = true;
            UIBuilderHelper.CreateButton("OrbitL", p3dControls, "ROTATE <", new Color(0.20f, 0.36f, 0.52f), () => OrbitPreviewCamera(-25f, 0f), 12);
            UIBuilderHelper.CreateButton("OrbitR", p3dControls, "ROTATE >", new Color(0.20f, 0.36f, 0.52f), () => OrbitPreviewCamera(25f, 0f), 12);
            UIBuilderHelper.CreateButton("Zoom3DIn", p3dControls, "3D ZOOM +", new Color(0.22f, 0.40f, 0.50f), () => ZoomPreviewCamera(-2.5f), 12);
            UIBuilderHelper.CreateButton("Zoom3DOut", p3dControls, "3D ZOOM -", new Color(0.22f, 0.40f, 0.50f), () => ZoomPreviewCamera(2.5f), 12);
            UIBuilderHelper.CreateButton("Rebuild3DBtn", p3dControls, "REGENERATE 3D", new Color(0.18f, 0.50f, 0.34f), Rebuild3DPreview, 12);
            UIBuilderHelper.CreateButton("ProjectPlotBtn", p3dControls, "PROJECT ON PLOT", new Color(0.76f, 0.44f, 0.12f), ProjectCurrentDesignOntoPlot, 12);

            _preview3DRoot.SetActive(false);

            // 4. RIGHT PANEL: SELECTED PROPERTIES, MATERIALS, COLOR & ZONING VALIDATION
            var rightCol = UIBuilderHelper.CreateScrollColumn("RightInspectorPanel", root,
                new Vector2(0.725f, 0.11f), new Vector2(1f, 0.905f), 6);
            BuildRightInspector(rightCol);

            // 5. BOTTOM PANEL: BUILDING INFORMATION, DIMENSIONS, AREA & ESTIMATED COST
            var bottomBar = UIBuilderHelper.CreatePanel("BottomBuildingInfoBar", root, new Color(0.09f, 0.13f, 0.19f, 1f),
                new Vector2(0f, 0f), new Vector2(1f, 0.105f), Vector2.zero, Vector2.zero);
            _bottomInfoText = UIBuilderHelper.CreateText("BottomInfo", bottomBar, "Loading...", 14, Color.white, TextAnchor.MiddleLeft);

            // 6. SAVED DESIGNS MANAGER OVERLAY & DELETE CONFIRMATION
            BuildDesignsDrawer(root);
        }

        private void BuildLeftPalette(Transform col)
        {
            AddSectionHdr(col, "TOOLS");
            AddToolBtn(col, "Select / Edit", ArchToolType.Select, ArchComponentKind.ExternalWall, new Color(0.20f, 0.44f, 0.66f));
            AddToolBtn(col, "Draw External Wall", ArchToolType.DrawWall, ArchComponentKind.ExternalWall, new Color(0.68f, 0.32f, 0.22f));
            AddToolBtn(col, "Draw Partition Wall", ArchToolType.DrawWall, ArchComponentKind.InternalPartitionWall, new Color(0.46f, 0.42f, 0.38f));

            AddSectionHdr(col, "COMPONENTS");
            foreach (var pair in new (string lbl, ArchComponentKind kind)[]
            {
                ("Main Entrance", ArchComponentKind.MainEntrance),
                ("Door", ArchComponentKind.Door),
                ("Window", ArchComponentKind.Window),
                ("Staircase", ArchComponentKind.Staircase),
                ("Column", ArchComponentKind.Column),
                ("Beam", ArchComponentKind.Beam),
                ("Balcony", ArchComponentKind.Balcony),
                ("Roof Bay", ArchComponentKind.Roof)
            })
            {
                var k = pair.kind;
                AddPaletteBtn(col, $"Comp_{k}", pair.lbl, new Color(0.20f, 0.30f, 0.42f), () =>
                {
                    _cadCanvas.SetPanMode(false);
                    _session.ActiveTool = ArchToolType.PlaceComponent;
                    _session.PlacementKind = k;
                    _onStatusBanner?.Invoke($"Tap 2D grid to place {pair.lbl}.");
                });
            }

            AddSectionHdr(col, "ROOMS (AUTO-SIZE)");
            foreach (ArchRoomType rt in Enum.GetValues(typeof(ArchRoomType)))
            {
                var roomType = rt;
                AddPaletteBtn(col, $"Room_{roomType}", $"+ {roomType}", new Color(0.18f, 0.40f, 0.30f), () =>
                {
                    _cadCanvas.SetPanMode(false);
                    _session.ActiveTool = ArchToolType.AddRoom;
                    _session.PlacementRoomType = roomType;
                    _onStatusBanner?.Invoke($"Tap 2D grid to place {roomType} (4x4m).");
                });
            }
        }

        private void BuildRightInspector(Transform col)
        {
            AddSectionHdr(col, "SELECTED OBJECT");
            var propsPanel = UIBuilderHelper.CreatePanel("SelPropsBg", col, new Color(0.14f, 0.18f, 0.25f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            propsPanel.gameObject.AddComponent<LayoutElement>().minHeight = 68f;
            _rightPropsText = UIBuilderHelper.CreateText("SelProps", propsPanel, "Tap a room, wall, or fixture in 2D to inspect & edit.", 13, Color.white);

            // Transform controls: Move / Rotate / Resize / Delete
            var rowMove = CreateBtnRow(col, "RowMove", 34);
            UIBuilderHelper.CreateButton("MvW", rowMove, "W", new Color(0.22f, 0.32f, 0.44f), () => { _session.MoveSelected(new(-0.5f, 0f)); RefreshAllUI(); }, 13);
            UIBuilderHelper.CreateButton("MvS", rowMove, "S", new Color(0.22f, 0.32f, 0.44f), () => { _session.MoveSelected(new(0f, -0.5f)); RefreshAllUI(); }, 13);
            UIBuilderHelper.CreateButton("MvN", rowMove, "N", new Color(0.22f, 0.32f, 0.44f), () => { _session.MoveSelected(new(0f, 0.5f)); RefreshAllUI(); }, 13);
            UIBuilderHelper.CreateButton("MvE", rowMove, "E", new Color(0.22f, 0.32f, 0.44f), () => { _session.MoveSelected(new(0.5f, 0f)); RefreshAllUI(); }, 13);

            var rowEdit = CreateBtnRow(col, "RowEdit", 34);
            UIBuilderHelper.CreateButton("RotBtn", rowEdit, "ROT 90°", new Color(0.26f, 0.40f, 0.54f), () => { _session.RotateSelected(90f); RefreshAllUI(); }, 12);
            UIBuilderHelper.CreateButton("SzUpBtn", rowEdit, "SIZE +", new Color(0.20f, 0.46f, 0.34f), () => { _session.ResizeSelected(0.5f, 0.5f); RefreshAllUI(); }, 12);
            UIBuilderHelper.CreateButton("SzDnBtn", rowEdit, "SIZE -", new Color(0.36f, 0.36f, 0.42f), () => { _session.ResizeSelected(-0.5f, -0.5f); RefreshAllUI(); }, 12);
            UIBuilderHelper.CreateButton("DelSelBtn", rowEdit, "DEL", new Color(0.64f, 0.20f, 0.20f), () => { _session.DeleteSelected(); RefreshAllUI(); }, 12);

            AddSectionHdr(col, "MATERIALS & COLOR");
            AddMaterialCycleBtn(col, "Wall", () => _session.Document.materials.wallMaterial, m => _session.Document.materials.wallMaterial = m);
            AddMaterialCycleBtn(col, "Floor", () => _session.Document.materials.floorMaterial, m => _session.Document.materials.floorMaterial = m);
            AddMaterialCycleBtn(col, "Roof", () => _session.Document.materials.roofMaterial, m => _session.Document.materials.roofMaterial = m);
            AddMaterialCycleBtn(col, "Door", () => _session.Document.materials.doorMaterial, m => _session.Document.materials.doorMaterial = m);
            AddMaterialCycleBtn(col, "Window", () => _session.Document.materials.windowMaterial, m => _session.Document.materials.windowMaterial = m);

            var swatchRow = CreateBtnRow(col, "ColorSwatches", 32);
            foreach (var pair in new (string lbl, string hex, Color c)[]
            {
                ("Sand", "#E6DCCD", new Color(0.90f, 0.86f, 0.80f)),
                ("Clay", "#D47255", new Color(0.83f, 0.45f, 0.33f)),
                ("Slate", "#8A99AD", new Color(0.54f, 0.60f, 0.68f)),
                ("Sage", "#7AA88A", new Color(0.48f, 0.66f, 0.54f)),
                ("White", "#F4F6F9", new Color(0.96f, 0.96f, 0.98f))
            })
            {
                string hx = pair.hex;
                UIBuilderHelper.CreateButton($"Clr_{pair.lbl}", swatchRow, pair.lbl, pair.c * 0.72f, () =>
                {
                    _session.Document.materials.accentColorHex = hx;
                    RefreshAllUI();
                }, 11);
            }

            AddSectionHdr(col, "ZONING & VALIDATION");
            var valPanel = UIBuilderHelper.CreatePanel("ValidationBg", col, new Color(0.12f, 0.15f, 0.21f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            valPanel.gameObject.AddComponent<LayoutElement>().minHeight = 148f;
            _validationText = UIBuilderHelper.CreateText("ValidationTxt", valPanel, "", 12, Color.white, TextAnchor.UpperLeft);

            AddPaletteBtn(col, "RemoveFloorBtn", "Remove Top Floor", new Color(0.48f, 0.24f, 0.24f), () =>
            {
                _session.RemoveTopFloor(out string msg);
                _onStatusBanner?.Invoke(msg);
                RefreshAllUI();
            });
        }

        private void BuildDesignsDrawer(Transform root)
        {
            var backdrop = UIBuilderHelper.CreatePanel("SavedDesignsDrawer", root, new Color(0.02f, 0.04f, 0.07f, 0.82f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _designsDrawerRoot = backdrop.gameObject;

            var card = UIBuilderHelper.CreatePanel("Card", backdrop, new Color(0.08f, 0.12f, 0.18f, 0.99f),
                new Vector2(0.16f, 0.12f), new Vector2(0.84f, 0.88f), Vector2.zero, Vector2.zero);

            var hdr = UIBuilderHelper.CreatePanel("Hdr", card, new Color(0.12f, 0.24f, 0.36f),
                new Vector2(0f, 0.86f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            UIBuilderHelper.CreateText("Title", hdr, "SAVED ARCHITECTURAL DESIGNS (SAVE / LOAD / RENAME / DUPLICATE / DELETE)",
                17, new Color(0.98f, 0.84f, 0.32f), TextAnchor.MiddleLeft);

            var topActions = UIBuilderHelper.CreatePanel("TopActions", card, new Color(0.11f, 0.15f, 0.22f),
                new Vector2(0.02f, 0.75f), new Vector2(0.98f, 0.84f), Vector2.zero, Vector2.zero);
            var h = topActions.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6;
            h.padding = new RectOffset(6, 6, 4, 4);
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            _designNameInput = UIBuilderHelper.CreateInputField("DesignNameInput", topActions, "Building Name...", "Skyline Villa", 15);
            UIBuilderHelper.CreateButton("ApplyRenameBtn", topActions, "SAVE / RENAME", new Color(0.16f, 0.52f, 0.32f), () =>
            {
                if (!string.IsNullOrWhiteSpace(_designNameInput.text))
                    _session.Document.buildingName = _designNameInput.text.Trim();
                _saveService.SaveDesign(_session.Document, _customSaveSlot);
                RefreshDesignsDrawerList();
                RefreshAllUI();
            }, 14);
            UIBuilderHelper.CreateButton("NewTemplateBtn", topActions, "NEW DESIGN", new Color(0.20f, 0.42f, 0.64f), () =>
            {
                _session.LoadDocument(ArchCadSession.CreateStarterForPlot(_activePlot));
                _cadCanvas.BindSession(_session, _activePlot);
                RefreshDesignsDrawerList();
                RefreshAllUI();
            }, 14);
            UIBuilderHelper.CreateButton("CloseDesignsBtn", topActions, "CLOSE", new Color(0.58f, 0.20f, 0.20f),
                () => _designsDrawerRoot.SetActive(false), 14);

            _designsListContent = UIBuilderHelper.CreateScrollColumn("DesignsList", card,
                new Vector2(0.02f, 0.03f), new Vector2(0.98f, 0.73f), 8);

            // Delete Confirmation Prompt
            var delBackdrop = UIBuilderHelper.CreatePanel("DeleteConfirmModal", backdrop, new Color(0, 0, 0, 0.7f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _deleteConfirmRoot = delBackdrop.gameObject;
            var delCard = UIBuilderHelper.CreatePanel("ConfirmCard", delBackdrop, new Color(0.12f, 0.14f, 0.20f),
                new Vector2(0.28f, 0.36f), new Vector2(0.72f, 0.64f), Vector2.zero, Vector2.zero);
            _deleteConfirmText = UIBuilderHelper.CreateText("Txt", delCard, "Delete this saved design?", 17, Color.white, TextAnchor.UpperCenter);
            var dtRt = _deleteConfirmText.GetComponent<RectTransform>();
            dtRt.anchorMin = new Vector2(0.05f, 0.42f);
            dtRt.anchorMax = new Vector2(0.95f, 0.90f);

            var noBtn = UIBuilderHelper.CreateButton("CancelDelBtn", delCard, "CANCEL", new Color(0.28f, 0.34f, 0.42f),
                () => _deleteConfirmRoot.SetActive(false), 15);
            var noRt = noBtn.GetComponent<RectTransform>();
            noRt.anchorMin = new Vector2(0.06f, 0.08f);
            noRt.anchorMax = new Vector2(0.46f, 0.34f);

            var yesBtn = UIBuilderHelper.CreateButton("ConfirmDelBtn", delCard, "CONFIRM DELETE", new Color(0.72f, 0.18f, 0.18f), () =>
            {
                if (!string.IsNullOrEmpty(_pendingDeleteId))
                {
                    _saveService.DeleteDesign(_pendingDeleteId, _customSaveSlot);
                    _pendingDeleteId = string.Empty;
                }
                _deleteConfirmRoot.SetActive(false);
                RefreshDesignsDrawerList();
            }, 15);
            var yesRt = yesBtn.GetComponent<RectTransform>();
            yesRt.anchorMin = new Vector2(0.54f, 0.08f);
            yesRt.anchorMax = new Vector2(0.94f, 0.34f);

            _deleteConfirmRoot.SetActive(false);
            _designsDrawerRoot.SetActive(false);
        }

        private void OpenDesignsDrawer()
        {
            if (_designsDrawerRoot == null) return;
            _designNameInput.text = _session.Document.buildingName;
            RefreshDesignsDrawerList();
            _designsDrawerRoot.SetActive(true);
            _designsDrawerRoot.transform.SetAsLastSibling();
        }

        private void RefreshDesignsDrawerList()
        {
            for (int i = _designsListContent.childCount - 1; i >= 0; i--)
                Destroy(_designsListContent.GetChild(i).gameObject);

            var cat = _saveService.LoadCatalog(_customSaveSlot);
            if (cat.designs.Count == 0)
            {
                UIBuilderHelper.CreateText("None", _designsListContent, "No saved designs yet. Tap SAVE / RENAME above.", 15, Color.gray);
                return;
            }

            for (int i = 0; i < cat.designs.Count; i++)
            {
                var d = cat.designs[i];
                var row = UIBuilderHelper.CreatePanel($"Des_{d.buildingId}", _designsListContent, new Color(0.14f, 0.18f, 0.25f),
                    Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                row.gameObject.AddComponent<LayoutElement>().minHeight = 64f;

                var lbl = UIBuilderHelper.CreateText("Info", row,
                    $"<b>{d.buildingName}</b> [{d.status}]  •  Plot: {d.ownedPlotId}\n" +
                    $"Floors: {d.FloorCount} | Area: {d.TotalBuiltUpAreaSqm:N0} m² | Est: ${d.EstimateConstructionCost():N0}",
                    13, Color.white, TextAnchor.MiddleLeft);
                var lrt = lbl.GetComponent<RectTransform>();
                lrt.anchorMax = new Vector2(0.56f, 1f);

                var act = UIBuilderHelper.CreatePanel("Btns", row, new Color(0, 0, 0, 0),
                    new Vector2(0.57f, 0.12f), new Vector2(0.99f, 0.88f), Vector2.zero, Vector2.zero);
                var bh = act.gameObject.AddComponent<HorizontalLayoutGroup>();
                bh.spacing = 4;
                bh.childForceExpandWidth = true;
                bh.childForceExpandHeight = true;

                string id = d.buildingId;
                string nm = d.buildingName;
                UIBuilderHelper.CreateButton("LoadBtn", act, "LOAD", new Color(0.16f, 0.46f, 0.68f), () =>
                {
                    if (_saveService.TryLoadDesign(id, out var loaded, _customSaveSlot))
                    {
                        _session.LoadDocument(loaded);
                        _cadCanvas.BindSession(_session, _activePlot);
                        _designsDrawerRoot.SetActive(false);
                        RefreshAllUI();
                    }
                }, 12);

                UIBuilderHelper.CreateButton("DupBtn", act, "DUPLICATE", new Color(0.32f, 0.40f, 0.50f), () =>
                {
                    _saveService.DuplicateDesign(id, _customSaveSlot);
                    RefreshDesignsDrawerList();
                }, 12);

                UIBuilderHelper.CreateButton("DelBtn", act, "DELETE", new Color(0.62f, 0.20f, 0.20f), () =>
                {
                    _pendingDeleteId = id;
                    _deleteConfirmText.text = $"Delete '{nm}' permanently?\nThis cannot be undone.";
                    _deleteConfirmRoot.SetActive(true);
                }, 12);
            }
        }

        private void Build3DStage()
        {
            _previewRt = new RenderTexture(960, 640, 24);
            _stageRoot = new GameObject("ArchPreview3DStage");
            _stageRoot.transform.position = new Vector3(0f, -250f, 0f);

            var basePad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            basePad.name = "StagePlotPad";
            basePad.transform.SetParent(_stageRoot.transform, false);
            basePad.transform.localPosition = new Vector3(0f, -0.06f, 0f);
            basePad.transform.localScale = new Vector3(24f, 0.12f, 24f);
            Destroy(basePad.GetComponent<Collider>());
            var r = basePad.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = ProceduralBuildingBuilder.CreateArchMaterial(ArchMaterialPreset.Stone, new Color(0.45f, 0.55f, 0.45f));

            var camGo = new GameObject("ArchStageCamera", typeof(Camera));
            camGo.transform.SetParent(_stageRoot.transform, false);
            _stageCam = camGo.GetComponent<Camera>();
            _stageCam.targetTexture = _previewRt;
            _stageCam.clearFlags = CameraClearFlags.SolidColor;
            _stageCam.backgroundColor = new Color(0.11f, 0.16f, 0.23f, 1f);
            _stageCam.nearClipPlane = 0.2f;
            _stageCam.farClipPlane = 200f;
            _stageCam.depth = -10f;

            _preview3DImage.texture = _previewRt;
        }

        private void CycleGridSetting()
        {
            float g = _session.Document.gridSizeMeters;
            float next = g < 0.8f ? 1.0f : (g < 1.5f ? 2.0f : 0.5f);
            _session.SetGridSettings(next, true);
            RefreshAllUI();
        }

        private void OnSubmitApprovalClicked()
        {
            string pid = _land != null ? _land.LocalPlayerId : "local-player";
            bool ok = _session.TrySubmitForApproval(_activePlot, pid, out _, out string msg);
            _saveService.SaveDesign(_session.Document, _customSaveSlot);
            _onStatusBanner?.Invoke(msg);
            if (ok)
            {
                _permits?.TryApproveApprovedDesign(_activePlot, _session.Document, out _);
                _onDesignApprovedForPlot?.Invoke(_session.Document);
                ProjectCurrentDesignOntoPlot();
            }
            RefreshAllUI();
        }

        private void RefreshAllUI()
        {
            if (_session?.Document == null) return;
            var doc = _session.Document;

            if (_floorSummaryText != null)
            {
                string flName = _session.CurrentFloor != null ? _session.CurrentFloor.label : "GF";
                _floorSummaryText.text = $"{flName} ({_session.ActiveFloorIndex + 1}/{doc.FloorCount})";
            }
            if (_gridSnapText != null)
            {
                _gridSnapText.text = $"GRID {doc.gridSizeMeters:0.#}m";
            }

            if (_session.ActiveMode == ArchEditorMode.Design2D) _cadCanvas?.Redraw();
            else Rebuild3DPreview();

            // Selected Object text
            if (_rightPropsText != null)
            {
                var wall = _session.FindWall(_session.SelectedItemId);
                var rm = _session.FindRoom(_session.SelectedItemId);
                var fx = _session.FindFixture(_session.SelectedItemId);
                if (wall != null)
                    _rightPropsText.text = $"<b>{(wall.isExternal ? "External Wall" : "Partition Wall")}</b>\nLen: {wall.LengthMeters:F1}m | Thick: {wall.thicknessMeters:F2}m";
                else if (rm != null)
                    _rightPropsText.text = $"<b>{rm.roomName}</b> ({rm.roomType})\n{rm.size.x:F1}m x {rm.size.y:F1}m = <b>{rm.AreaSqm:F1} m²</b>";
                else if (fx != null)
                    _rightPropsText.text = $"<b>{fx.kind}</b>\nSize: {fx.widthMeters:F1}x{fx.depthMeters:F1}m | Rot: {fx.rotationDeg:F0}°";
                else
                    _rightPropsText.text = "Tap any room, wall, door, window, or stair on the 2D plan to move, rotate, resize, or delete.";
            }

            // Validation Summary
            if (_validationText != null)
            {
                string pid = _land != null ? _land.LocalPlayerId : "local-player";
                var rep = ArchitecturalValidationService.Validate(doc, _activePlot, pid);
                string colHex = rep.IsValid ? "#6CE59A" : "#FF7B7B";
                _validationText.text =
                    $"<b>Status:</b> <color={colHex}>{doc.status}</color>\n" +
                    $"FAR: {rep.ComputedFar:F2} / {rep.AllowedFar:F2} | Height: {doc.TotalHeightMeters:F1}m\n" +
                    $"{rep.BuildSummaryText()}\n" +
                    $"<color=#B8C6DB><size=11>{ArchitecturalValidationService.FictionalRegulationsNotice}</size></color>";
            }

            // Bottom Information Bar (Actual floor plan dimensions, rooms, materials & cost)
            if (_bottomInfoText != null)
            {
                doc.GetBuildingDimensions(out float bw, out float bl);
                var mats = doc.CalculateTotalMaterialRequirements();
                _bottomInfoText.text =
                    $"<b>{doc.buildingName}</b> [{doc.buildingType}]  |  Floors: <b>{doc.FloorCount}</b>  |  Dimensions: <b>{bw:F1}m x {bl:F1}m</b>  |  " +
                    $"Built-Up Area: <b>{doc.TotalBuiltUpAreaSqm:N0} m²</b>  |  Rooms: <b>{doc.TotalRoomCount}</b>  |  " +
                    $"Est. Cost: <color=#FFD166><b>${doc.EstimateConstructionCost():N0}</b></color>\n" +
                    $"Materials: Cement {mats[MaterialType.Cement]}, Bricks {mats[MaterialType.Bricks]}, Steel {mats[MaterialType.Steel]}, " +
                    $"Wood {mats[MaterialType.Wood]}, Glass {mats[MaterialType.Glass]}, Tiles {mats[MaterialType.Tiles]}  |  Status: <b>{doc.status}</b>";
            }
        }

        private void AddToolBtn(Transform parent, string label, ArchToolType tool, ArchComponentKind kind, Color color)
        {
            AddPaletteBtn(parent, $"Tool_{tool}_{kind}", label, color, () =>
            {
                _cadCanvas.SetPanMode(false);
                _session.ActiveTool = tool;
                _session.PlacementKind = kind;
                _onStatusBanner?.Invoke($"Active tool: {label}");
            });
        }

        private void AddMaterialCycleBtn(Transform parent, string slotName, Func<ArchMaterialPreset> getter, Action<ArchMaterialPreset> setter)
        {
            var btn = UIBuilderHelper.CreateButton($"Mat_{slotName}", parent, $"{slotName}: {getter()}", new Color(0.20f, 0.28f, 0.38f), null, 12);
            btn.gameObject.AddComponent<LayoutElement>().minHeight = 30f;
            var txt = btn.GetComponentInChildren<Text>();
            btn.onClick.AddListener(() =>
            {
                int next = ((int)getter() + 1) % Enum.GetValues(typeof(ArchMaterialPreset)).Length;
                setter((ArchMaterialPreset)next);
                txt.text = $"{slotName}: {(ArchMaterialPreset)next}";
                RefreshAllUI();
            });
        }

        private static void AddSectionHdr(Transform parent, string title)
        {
            var t = UIBuilderHelper.CreateText($"Hdr_{title}", parent, $"<b>{title}</b>", 12, new Color(0.98f, 0.84f, 0.34f));
            t.gameObject.AddComponent<LayoutElement>().minHeight = 22f;
        }

        private static void AddPaletteBtn(Transform parent, string name, string label, Color col, UnityEngine.Events.UnityAction onClick)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, 12);
            btn.gameObject.AddComponent<LayoutElement>().minHeight = 32f;
        }

        private static Transform CreateBtnRow(Transform parent, string name, float height)
        {
            var panel = UIBuilderHelper.CreatePanel(name, parent, new Color(0, 0, 0, 0), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            panel.gameObject.AddComponent<LayoutElement>().minHeight = height;
            var h = panel.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 4;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            return panel;
        }

        private void OnDestroy()
        {
            if (_stageRoot != null) Destroy(_stageRoot);
            if (_previewRt != null)
            {
                _previewRt.Release();
                Destroy(_previewRt);
            }
        }
    }
}
