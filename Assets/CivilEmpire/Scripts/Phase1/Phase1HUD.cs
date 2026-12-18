using System;
using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Modern AAA Construction Simulator Mobile HUD:
    /// Player Name, Level, XP progress bar, Money, Location, Role/Character switch,
    /// Joystick, Camera Look Pad, Jump/Run/Interact/Camera-Switch buttons, and Inspection Modal.
    /// </summary>
    public sealed class Phase1HUD : MonoBehaviour
    {
        private Phase1PlayerController _player;
        private Phase1CameraRig _cameraRig;
        private GraphicsQualityService _quality;

        private Text _playerNameRoleText;
        private Text _playerLevelText;
        private RectTransform _xpFillRt;
        private Text _xpDetailText;
        private Text _moneyLocationText;

        private Text _qualityLabel;
        private Text _cameraBtnText;
        private Text _roleBtnText;
        private Text _runBtnText;
        private Image _runBtnImage;
        private Button _interactButton;
        private Image _interactBtnImage;
        private Text _interactBtnText;
        private Text _proximityBannerText;

        private GameObject _inspectModal;
        private Text _inspectTitle;
        private Text _inspectCategory;
        private Text _inspectBody;
        private Text _inspectSpecs;
        private Button _travelSceneBtn;
        private Text _travelSceneBtnText;
        private string _pendingTargetScene;

        private float _toastTimer;
        private string _customToast;
        private float _playerRefreshTimer;

        private static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        private void Awake()
        {
            _player = FindAnyObjectByType<Phase1PlayerController>();
            _cameraRig = FindAnyObjectByType<Phase1CameraRig>();
            _quality = FindAnyObjectByType<GraphicsQualityService>();
            BuildHud();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<Phase1PlayerStatsChangedEvent>(_ => RefreshPlayerInfo());
            EventBus.Subscribe<PlayerProfileChangedEvent>(_ => RefreshPlayerInfo());
            EventBus.Subscribe<Phase1CameraChangedEvent>(_ => RefreshCameraLabel());
            EventBus.Subscribe<Phase1FocusChangedEvent>(OnFocusChanged);
            EventBus.Subscribe<Phase1ObjectInteractedEvent>(OnObjectInteracted);
            EventBus.Subscribe<GraphicsTierChangedEvent>(_ => RefreshQualityLabel());
        }

        private void Start()
        {
            RefreshPlayerInfo();
            RefreshCameraLabel();
            RefreshRoleLabel();
            RefreshRunButton();
            RefreshQualityLabel();
            SetProximityText(null);
        }

        private void Update()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.deltaTime;
                if (_toastTimer <= 0f)
                {
                    _customToast = null;
                    SetProximityText(_player != null ? _player.FocusedTarget : null);
                }
            }
            if (_player != null)
            {
                _playerRefreshTimer += Time.deltaTime;
                if (_playerRefreshTimer >= 0.25f)
                {
                    _playerRefreshTimer = 0f;
                    RefreshPlayerInfo();
                }
            }
        }

        private void BuildHud()
        {
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            }

            var canvasGo = new GameObject("Phase1MobileCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            var safeGo = new GameObject("SafeAreaRoot", typeof(RectTransform), typeof(SafeAreaFitter));
            var safeRt = safeGo.GetComponent<RectTransform>();
            safeRt.SetParent(canvas.transform, false);
            safeRt.anchorMin = Vector2.zero;
            safeRt.anchorMax = Vector2.one;
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;

            // 1. Right-side touch camera look pad (behind action buttons so buttons take priority)
            var lookPadRt = CreatePanel("CameraLookPad", safeRt, new Color(0, 0, 0, 0),
                new Vector2(0.28f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            lookPadRt.gameObject.AddComponent<Phase1LookPad>().Bind(_cameraRig);

            // 2. AAA Player Info HUD Card (Top-Left)
            var infoCard = CreatePanel("PlayerInfoPanel", safeRt, new Color(0.06f, 0.09f, 0.14f, 0.90f),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20, -162), new Vector2(590, -16));
            var accentStrip = CreatePanel("AccentStrip", infoCard, new Color(0.96f, 0.64f, 0.10f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(6, 0));
            accentStrip.GetComponent<Image>().raycastTarget = false;

            var nameRow = CreatePanel("NameRow", infoCard, new Color(0, 0, 0, 0),
                new Vector2(0f, 0.62f), new Vector2(0.76f, 0.98f), new Vector2(12, 0), Vector2.zero);
            _playerNameRoleText = CreateText("PlayerNameRole", nameRow, "Alex Mercer — Site Owner", 20, Color.white, TextAnchor.MiddleLeft);

            var lvlBadge = CreatePanel("LevelBadge", infoCard, new Color(0.92f, 0.56f, 0.08f, 1f),
                new Vector2(0.78f, 0.64f), new Vector2(0.98f, 0.94f), Vector2.zero, Vector2.zero);
            _playerLevelText = CreateText("LevelText", lvlBadge, "LVL 1", 18, new Color(0.08f, 0.09f, 0.12f), TextAnchor.MiddleCenter);

            // XP Progress Bar
            var xpBg = CreatePanel("XpBarBg", infoCard, new Color(0.14f, 0.18f, 0.26f, 1f),
                new Vector2(0.03f, 0.42f), new Vector2(0.97f, 0.59f), Vector2.zero, Vector2.zero);
            var xpFill = CreatePanel("XpBarFill", xpBg, new Color(0.20f, 0.74f, 0.44f, 1f),
                new Vector2(0f, 0f), new Vector2(0.01f, 1f), Vector2.zero, Vector2.zero);
            _xpFillRt = xpFill;
            _xpDetailText = CreateText("XpDetailText", xpBg, "XP: 0 / 100", 14, Color.white, TextAnchor.MiddleCenter);

            // Money & Location Row
            var locRow = CreatePanel("MoneyLocRow", infoCard, new Color(0, 0, 0, 0),
                new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.40f), new Vector2(8, 0), Vector2.zero);
            _moneyLocationText = CreateText("MoneyLocText", locRow, "$150,000 | Oakwood Construction Site", 17, new Color(0.84f, 0.94f, 0.99f), TextAnchor.MiddleLeft);

            // 3. Top-Right Utility & Mode Buttons
            var camBtn = CreateButton("CameraSwitchBtn", safeRt, "CAM: 3RD", new Color(0.16f, 0.42f, 0.66f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-215, -86), new Vector2(-18, -16),
                () => _cameraRig?.ToggleFirstThirdPerson(), 18);
            _cameraBtnText = camBtn.GetComponentInChildren<Text>();

            var roleBtn = CreateButton("RoleCharBtn", safeRt, "ROLE: ENG", new Color(0.56f, 0.36f, 0.14f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-395, -86), new Vector2(-225, -16),
                () => { _player?.ToggleCharacterRole(); RefreshRoleLabel(); }, 17);
            _roleBtnText = roleBtn.GetComponentInChildren<Text>();

            var gfxBtn = CreateButton("QualityBtn", safeRt, "GFX: High", new Color(0.22f, 0.28f, 0.36f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-565, -86), new Vector2(-405, -16),
                CycleGraphicsTier, 17);
            _qualityLabel = gfxBtn.GetComponentInChildren<Text>();

            CreateButton("SaveBtn", safeRt, "SAVE", new Color(0.20f, 0.44f, 0.52f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-695, -86), new Vector2(-575, -16),
                OnQuickSaveClicked, 17);

            CreateButton("CityWorldBtn", safeRt, "CIVIL CITY", new Color(0.15f, 0.54f, 0.34f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-875, -86), new Vector2(-705, -16),
                () =>
                {
                    _player?.SavePlayerProfile();
                    CitySceneLoader.LoadCivilCity();
                }, 17);

            // 4. Proximity Interaction Prompt Banner (Top-Center)
            var promptPanel = CreatePanel("ProximityBanner", safeRt, new Color(0.06f, 0.10f, 0.16f, 0.86f),
                new Vector2(0.32f, 1f), new Vector2(0.68f, 1f), new Vector2(0, -158), new Vector2(0, -104));
            _proximityBannerText = CreateText("PromptText", promptPanel, "", 18, new Color(0.98f, 0.86f, 0.36f), TextAnchor.MiddleCenter);

            // 5. On-Screen Virtual Joystick (Bottom-Left)
            var joyBg = CreatePanel("JoystickBg", safeRt, new Color(1f, 1f, 1f, 0.18f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(44, 44), new Vector2(264, 264));
            var joyInner = CreatePanel("JoystickRing", joyBg, new Color(0.08f, 0.11f, 0.16f, 0.35f),
                new Vector2(0.14f, 0.14f), new Vector2(0.86f, 0.86f), Vector2.zero, Vector2.zero);
            joyInner.GetComponent<Image>().raycastTarget = false;
            var joyKnob = CreatePanel("JoystickKnob", joyBg, new Color(0.96f, 0.68f, 0.12f, 0.92f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-44, -44), new Vector2(44, 44));
            joyKnob.GetComponent<Image>().raycastTarget = false;
            joyBg.gameObject.AddComponent<Phase1Joystick>().Bind(joyBg, joyKnob, _player);

            // 6. Action Buttons (Bottom-Right): Jump, Run, Interact
            var runBtn = CreateButton("RunBtn", safeRt, "RUN: OFF", new Color(0.26f, 0.32f, 0.40f),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-370, 44), new Vector2(-210, 144),
                () => { _player?.ToggleRun(); RefreshRunButton(); }, 20);
            _runBtnImage = runBtn.GetComponent<Image>();
            _runBtnText = runBtn.GetComponentInChildren<Text>();

            CreateButton("JumpBtn", safeRt, "JUMP", new Color(0.18f, 0.48f, 0.36f),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-194, 44), new Vector2(-34, 144),
                () => _player?.RequestJump(), 21);

            _interactButton = CreateButton("InteractBtn", safeRt, "INTERACT", new Color(0.22f, 0.36f, 0.48f),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-370, 162), new Vector2(-34, 250),
                () => _player?.TriggerInteract(), 20);
            _interactBtnImage = _interactButton.GetComponent<Image>();
            _interactBtnText = _interactButton.GetComponentInChildren<Text>();
            _interactButton.interactable = false;

            // 7. Object Inspection Modal (Center)
            var modalRt = CreatePanel("InspectionModal", safeRt, new Color(0.06f, 0.09f, 0.14f, 0.96f),
                new Vector2(0.22f, 0.22f), new Vector2(0.78f, 0.78f), Vector2.zero, Vector2.zero);
            _inspectModal = modalRt.gameObject;

            var titleRt = CreatePanel("TitleBg", modalRt, new Color(0.12f, 0.22f, 0.34f, 1f),
                new Vector2(0f, 0.80f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _inspectTitle = CreateText("Title", titleRt, "Object Name", 28, new Color(0.98f, 0.80f, 0.24f), TextAnchor.MiddleLeft);

            var catRt = CreatePanel("CatBg", modalRt, new Color(0, 0, 0, 0),
                new Vector2(0.03f, 0.66f), new Vector2(0.97f, 0.78f), Vector2.zero, Vector2.zero);
            _inspectCategory = CreateText("Category", catRt, "Category", 20, new Color(0.58f, 0.84f, 0.98f), TextAnchor.MiddleLeft);

            var bodyRt = CreatePanel("BodyBg", modalRt, new Color(0, 0, 0, 0),
                new Vector2(0.03f, 0.34f), new Vector2(0.97f, 0.65f), Vector2.zero, Vector2.zero);
            _inspectBody = CreateText("Body", bodyRt, "Description", 21, Color.white, TextAnchor.UpperLeft);

            var specsRt = CreatePanel("SpecsBg", modalRt, new Color(0.10f, 0.14f, 0.20f, 0.9f),
                new Vector2(0.03f, 0.18f), new Vector2(0.97f, 0.33f), Vector2.zero, Vector2.zero);
            _inspectSpecs = CreateText("Specs", specsRt, "Specs", 18, new Color(0.76f, 0.96f, 0.80f), TextAnchor.MiddleLeft);

            _travelSceneBtn = CreateButton("TravelSceneBtn", modalRt, "TRAVEL TO DISTRICT", new Color(0.16f, 0.56f, 0.36f),
                new Vector2(0.06f, 0.03f), new Vector2(0.48f, 0.15f), Vector2.zero, Vector2.zero,
                () =>
                {
                    if (!string.IsNullOrEmpty(_pendingTargetScene))
                    {
                        _player?.SavePlayerProfile();
                        CitySceneLoader.LoadScene(_pendingTargetScene);
                    }
                }, 20);
            _travelSceneBtnText = _travelSceneBtn.GetComponentInChildren<Text>();
            _travelSceneBtn.gameObject.SetActive(false);

            CreateButton("CloseModalBtn", modalRt, "CLOSE", new Color(0.72f, 0.22f, 0.22f),
                new Vector2(0.52f, 0.03f), new Vector2(0.94f, 0.15f), Vector2.zero, Vector2.zero,
                () => _inspectModal.SetActive(false), 22);

            _inspectModal.SetActive(false);
        }

        private void OnQuickSaveClicked()
        {
            if (_player == null) return;
            bool ok = _player.SavePlayerProfile();
            _customToast = ok ? "Player profile & position saved." : "Save failed.";
            _toastTimer = 2.5f;
            if (_proximityBannerText != null) _proximityBannerText.text = _customToast;
        }

        private void CycleGraphicsTier()
        {
            if (_quality == null) return;
            int next = ((int)_quality.CurrentTier + 1) % Enum.GetValues(typeof(GraphicsTier)).Length;
            _quality.ApplyTier((GraphicsTier)next);
        }

        private void RefreshQualityLabel()
        {
            if (_qualityLabel != null && _quality != null)
            {
                _qualityLabel.text = $"GFX: {_quality.CurrentTier}";
            }
        }

        private void RefreshCameraLabel()
        {
            if (_cameraBtnText == null || _cameraRig == null) return;
            _cameraBtnText.text = _cameraRig.Mode == CameraViewMode.FirstPerson ? "CAM: 1ST" : "CAM: 3RD";
        }

        private void RefreshRoleLabel()
        {
            if (_roleBtnText == null || _player == null) return;
            _roleBtnText.text = _player.CurrentRole == PlayerRole.OwnerEngineer ? "CHAR: ENG" : "CHAR: WRK";
        }

        private void RefreshRunButton()
        {
            if (_player == null || _runBtnText == null || _runBtnImage == null) return;
            _runBtnText.text = _player.IsRunToggled ? "RUN: ON" : "RUN: OFF";
            _runBtnImage.color = _player.IsRunToggled ? new Color(0.86f, 0.45f, 0.08f) : new Color(0.26f, 0.32f, 0.40f);
        }

        private void RefreshPlayerInfo()
        {
            if (_player == null) return;

            PlayerProfileSaveService.GetLevelProgress(_player.PlayerXp, out int lvl, out int xpCur, out int xpNext, out float prog01);

            if (_playerNameRoleText != null)
            {
                _playerNameRoleText.text = $"<b>{_player.PlayerName}</b>  •  {_player.PlayerTitle}";
            }
            if (_playerLevelText != null)
            {
                _playerLevelText.text = $"LVL {lvl}";
            }
            if (_xpFillRt != null)
            {
                _xpFillRt.anchorMax = new Vector2(Mathf.Max(0.02f, prog01), 1f);
            }
            if (_xpDetailText != null)
            {
                _xpDetailText.text = $"XP {xpCur} / {xpNext}  ({ _player.MotionState } {_player.CurrentHorizontalSpeed:F1} m/s)";
            }
            if (_moneyLocationText != null)
            {
                string plotNav = _player.GetNearestPlotNavigationSummary();
                _moneyLocationText.text = $"<color=#F5C451>[OFFLINE / PHASE 1]</color>  |  {_player.CurrentLocationName}  •  {plotNav}";
            }
        }

        private void OnFocusChanged(Phase1FocusChangedEvent evt)
        {
            SetProximityText(evt.Target);
        }

        private void SetProximityText(InteractableObject target)
        {
            bool hasTarget = target != null;
            if (_interactButton != null) _interactButton.interactable = hasTarget;
            if (_interactBtnImage != null)
                _interactBtnImage.color = hasTarget ? new Color(0.14f, 0.58f, 0.84f) : new Color(0.20f, 0.25f, 0.32f);
            if (_interactBtnText != null)
                _interactBtnText.text = hasTarget ? $"INTERACT: {target.ObjectName}" : "APPROACH OBJECT TO INTERACT";
            if (_proximityBannerText != null && string.IsNullOrEmpty(_customToast))
                _proximityBannerText.text = hasTarget ? $"[{target.Category}] {target.ObjectName} — Tap INTERACT (F)" : "Explore the construction site & your surveyed land plot";
        }

        private void OnObjectInteracted(Phase1ObjectInteractedEvent evt)
        {
            if (evt.Target == null || _inspectModal == null) return;
            string plotTag = evt.Target.IsLandPlot && !string.IsNullOrEmpty(evt.Target.PlotCode)
                ? $"  |  Plot ID: {evt.Target.PlotCode}"
                : string.Empty;
            _inspectTitle.text = evt.Target.ObjectName;
            _inspectCategory.text = $"Category: {evt.Target.Category}{plotTag}  |  Inspections: {evt.Target.TimesInspected}";
            _inspectBody.text = evt.Target.Description;
            _inspectSpecs.text = evt.Target.TechnicalSpecs;

            _pendingTargetScene = evt.Target.TargetSceneName;
            if (_travelSceneBtn != null)
            {
                bool hasPortal = !string.IsNullOrEmpty(_pendingTargetScene);
                _travelSceneBtn.gameObject.SetActive(hasPortal);
                if (hasPortal && _travelSceneBtnText != null)
                {
                    _travelSceneBtnText.text = $"ENTER {_pendingTargetScene.ToUpperInvariant()}";
                }
            }

            _inspectModal.SetActive(true);
            RefreshPlayerInfo();
        }

        private static RectTransform CreatePanel(string name, Transform parent, Color color, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
            go.GetComponent<Image>().color = color;
            return rt;
        }

        private static Text CreateText(string name, Transform parent, string content, int size, Color color, TextAnchor align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(12, 4);
            rt.offsetMax = new Vector2(-12, -4);

            var t = go.GetComponent<Text>();
            t.font = UiFont;
            t.text = content;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private static Button CreateButton(string name, Transform parent, string label, Color color,
            Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, UnityEngine.Events.UnityAction onClick, int fontSize)
        {
            var rt = CreatePanel(name, parent, color, aMin, aMax, oMin, oMax);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = rt.GetComponent<Image>();
            btn.onClick.AddListener(onClick);
            var txt = CreateText("Label", rt, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            txt.raycastTarget = false;
            return btn;
        }
    }
}
