using System;
using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Phase 1 mobile HUD: Joystick, Run/Jump/Camera-Switch/Interact buttons, camera rotation pad,
    /// proximity prompt, object inspection card, and live Player Information Panel.
    /// </summary>
    public sealed class Phase1HUD : MonoBehaviour
    {
        private Phase1PlayerController _player;
        private Phase1CameraRig _cameraRig;
        private GraphicsQualityService _quality;

        private Text _playerInfoText;
        private Text _qualityLabel;
        private Text _cameraBtnText;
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
            EventBus.Subscribe<Phase1CameraChangedEvent>(_ => RefreshCameraLabel());
            EventBus.Subscribe<Phase1FocusChangedEvent>(OnFocusChanged);
            EventBus.Subscribe<Phase1ObjectInteractedEvent>(OnObjectInteracted);
            EventBus.Subscribe<GraphicsTierChangedEvent>(_ => RefreshQualityLabel());
        }

        private void Start()
        {
            RefreshPlayerInfo();
            RefreshCameraLabel();
            RefreshRunButton();
            RefreshQualityLabel();
            SetProximityText(null);
        }

        private void Update()
        {
            if (_player != null) RefreshPlayerInfo();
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

            // Safe area container
            var safeGo = new GameObject("SafeAreaRoot", typeof(RectTransform), typeof(SafeAreaFitter));
            var safeRt = safeGo.GetComponent<RectTransform>();
            safeRt.SetParent(canvas.transform, false);
            safeRt.anchorMin = Vector2.zero;
            safeRt.anchorMax = Vector2.one;
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;

            // 1. Full-screen right/center touch look pad (underneath interactive buttons)
            var lookPadRt = CreatePanel("CameraLookPad", safeRt, new Color(0, 0, 0, 0),
                new Vector2(0.28f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            lookPadRt.gameObject.AddComponent<Phase1LookPad>().Bind(_cameraRig);

            // 2. Basic Player Information Panel (Top-Left)
            var infoCard = CreatePanel("PlayerInfoPanel", safeRt, new Color(0.06f, 0.09f, 0.14f, 0.86f),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20, -132), new Vector2(540, -18));
            _playerInfoText = CreateText("PlayerInfoText", infoCard, "Player Info", 19, Color.white, TextAnchor.UpperLeft);

            // 3. Top-Right Camera Switch, Graphics Quality & CivilCity Travel Controls
            var camBtn = CreateButton("CameraSwitchBtn", safeRt, "CAM: 3RD PERSON", new Color(0.16f, 0.42f, 0.66f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-285, -88), new Vector2(-20, -18),
                () => _cameraRig?.ToggleFirstThirdPerson(), 19);
            _cameraBtnText = camBtn.GetComponentInChildren<Text>();

            var gfxBtn = CreateButton("QualityBtn", safeRt, "GFX: High", new Color(0.22f, 0.28f, 0.36f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-470, -88), new Vector2(-298, -18),
                CycleGraphicsTier, 18);
            _qualityLabel = gfxBtn.GetComponentInChildren<Text>();

            CreateButton("CityWorldBtn", safeRt, "CIVIL CITY", new Color(0.15f, 0.54f, 0.34f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-650, -88), new Vector2(-482, -18),
                () => CitySceneLoader.LoadCivilCity(), 18);

            // 4. Proximity Object Prompt Banner (Top-Center)
            var promptPanel = CreatePanel("ProximityBanner", safeRt, new Color(0.07f, 0.10f, 0.16f, 0.82f),
                new Vector2(0.32f, 1f), new Vector2(0.68f, 1f), new Vector2(0, -145), new Vector2(0, -96));
            _proximityBannerText = CreateText("PromptText", promptPanel, "", 19, new Color(0.95f, 0.86f, 0.35f), TextAnchor.MiddleCenter);

            // 5. On-Screen Virtual Joystick (Bottom-Left)
            var joyBg = CreatePanel("JoystickBg", safeRt, new Color(1f, 1f, 1f, 0.18f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(44, 44), new Vector2(264, 264));
            var joyKnob = CreatePanel("JoystickKnob", joyBg, new Color(0.96f, 0.68f, 0.12f, 0.90f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-46, -46), new Vector2(46, 46));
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
                () => _player?.TriggerInteract(), 21);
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
            _cameraBtnText.text = _cameraRig.Mode == CameraViewMode.FirstPerson ? "CAM: 1ST PERSON" : "CAM: 3RD PERSON";
        }

        private void RefreshRunButton()
        {
            if (_player == null || _runBtnText == null || _runBtnImage == null) return;
            _runBtnText.text = _player.IsRunToggled ? "RUN: ON" : "RUN: OFF";
            _runBtnImage.color = _player.IsRunToggled ? new Color(0.86f, 0.45f, 0.08f) : new Color(0.26f, 0.32f, 0.40f);
        }

        private void RefreshPlayerInfo()
        {
            if (_playerInfoText == null || _player == null) return;
            Vector3 p = _player.transform.position;
            string cam = _cameraRig != null ? _cameraRig.Mode.ToString() : "ThirdPerson";
            string plotNav = _player.GetNearestPlotNavigationSummary();
            _playerInfoText.text =
                $"<b>{_player.PlayerName}</b> — {_player.PlayerTitle}\n" +
                $"State: {_player.MotionState} ({_player.CurrentHorizontalSpeed:F1} m/s) | Cam: {cam}\n" +
                $"Plot Nav: {plotNav} | Inspected: {_player.InspectedObjectsCount}\n" +
                $"Drag right screen to look | Approach objects to Interact";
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
            if (_proximityBannerText != null)
                _proximityBannerText.text = hasTarget ? $"Nearby: {target.ObjectName} ({target.Category})" : "Explore the construction site & your empty land plot";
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
            rt.offsetMin = new Vector2(14, 8);
            rt.offsetMax = new Vector2(-14, -8);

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
