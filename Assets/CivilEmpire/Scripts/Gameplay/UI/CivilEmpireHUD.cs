using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Ads;
using CivilEmpire.Architecture;
using CivilEmpire.Banking;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Modes;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Player;
using CivilEmpire.Property;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using CivilEmpire.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Full runtime Mobile HUD + interactive management console covering every Civil Empire gameplay system:
    /// Land, 6 Banks, 11-Material Market, Workers + Ad Slots, 2D/3D Architecture Editor,
    /// 10-Stage Construction + Permits/Inspections, Vehicles, Properties, Multiplayer Contracts, and Settings.
    /// </summary>
    public sealed class CivilEmpireHUD : MonoBehaviour
    {
        public enum ConsoleTab
        {
            LandMarket,
            OwnedLand,
            LandBuild,
            Architect2D,
            Bank,
            Government,
            Market,
            Workers,
            Property,
            Multiplayer,
            Settings
        }

        private PlayerEconomyManager _economy;
        private LandManager _land;
        private BankingManager _banking;
        private MaterialsMarketManager _market;
        private WorkerManager _workers;
        private PermitInspectionManager _permits;
        private ConstructionProjectManager _projectMgr;
        private PropertyPortfolioManager _properties;
        private VehicleFleetManager _vehicles;
        private MultiplayerManager _multiplayer;
        private OnlineJobsMarketplaceService _onlineJobs;
        private CoopConstructionManager _coopConstruction;
        private PlayerTradingService _playerTrading;
        private SocialAndCompanyService _socialService;
        private RewardedAdsService _ads;
        private GraphicsQualityService _quality;
        private GameSessionCoordinator _session;
        private BackendApiClient _api;
        private OnlineAuthService _auth;
        private CityWorldManager _world;
        private PlayerController _player;
        private CameraRigController _cameraRig;

        private Text _topStatsText;
        private Text _statusBannerText;
        private Text _interactBtnLabel;
        private Text _workBtnLabel;
        private Button _interactBtn;
        private RectTransform _drawerPanel;
        private RectTransform _drawerContentRoot;
        private Text _drawerHeaderText;
        private GameObject _plotExploreCard;
        private Image _plotExploreStatusBar;
        private Text _plotExploreText;
        private Button _plotExploreActionBtn;
        private Text _plotExploreActionText;
        private LandPlot _exploredPlot;
        private LandSystemModals _landModals;
        private LandMarketplacePanel _marketplacePanel;
        private ArchitectureEditorStudio _archStudio;
        private ConstructionDashboardPanel _constructionDashboard;
        private WorkerMarketplaceDashboard _workerDashboard;
        private MarketMarketplacePanel _marketDashboard;
        private FinancialBankingPanel _financialPanel;
        private GovernmentServicesPanel _governmentPanel;
        private MultiplayerSessionPanel _multiplayerPanel;

        public MultiplayerSessionPanel MultiplayerDashboard => _multiplayerPanel;
        public WorkerMarketplaceDashboard WorkerDashboard => _workerDashboard;

        private ConsoleTab _activeTab = ConsoleTab.LandMarket;
        private FloorPlanBlueprint _editorBlueprint = new();
        private float _lastConstructionRebuildTime = -10f;
        private ArchitecturalDesignDocument _approvedDesign;
        private bool _drawerOpen;

        private void Awake()
        {
            ResolveDependencies();
            BuildHudHierarchy();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<EconomyChangedEvent>(OnEconomyChanged);
            EventBus.Subscribe<RoleChangedEvent>(OnRoleChanged);
            EventBus.Subscribe<PlayerProfileChangedEvent>(OnProfileChanged);
            EventBus.Subscribe<CameraModeChangedEvent>(OnCameraModeChanged);
            EventBus.Subscribe<WeatherChangedEvent>(OnWeatherChanged);
            EventBus.Subscribe<BackendConnectionChangedEvent>(OnBackendChanged);
            EventBus.Subscribe<OnlineAuthChangedEvent>(OnOnlineAuthOrSessionChanged);
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnMultiplayerChanged);
            EventBus.Subscribe<MultiplayerPresenceUpdatedEvent>(OnPresenceChanged);
            EventBus.Subscribe<InteractableFocusedEvent>(OnInteractableFocused);
            EventBus.Subscribe<FocusedPlotChangedEvent>(OnFocusedPlotChanged);
            EventBus.Subscribe<LandRegistryUpdatedEvent>(OnLandRegistryUpdated);
            EventBus.Subscribe<PlotPurchasedEvent>(OnPlotPurchased);
            EventBus.Subscribe<PlotSelectedEvent>(OnPlotSelectedOpenMarket);
            EventBus.Subscribe<ConstructionStageUpdatedEvent>(OnConstructionStageUpdated);
            EventBus.Subscribe<WorkersUpdatedEvent>(OnWorkersUpdated);
            EventBus.Subscribe<OnlineHiringUpdatedEvent>(OnOnlineHiringUpdated);
            EventBus.Subscribe<OnlineHiringNotificationEvent>(OnOnlineHiringNotification);
            EventBus.Subscribe<CoopProjectUpdatedEvent>(OnCoopProjectUpdated);
            EventBus.Subscribe<CoopProjectActivityEvent>(OnCoopProjectActivity);
            EventBus.Subscribe<PlayerTradingUpdatedEvent>(OnPlayerTradingUpdated);
            EventBus.Subscribe<PlayerTradingNotificationEvent>(OnPlayerTradingNotification);
            EventBus.Subscribe<SocialDataUpdatedEvent>(OnSocialOrCompanyUpdated);
            EventBus.Subscribe<CompanyDataUpdatedEvent>(OnCompanyOrChatUpdated);
            EventBus.Subscribe<ChatMessageUpdatedEvent>(OnChatUpdated);
            EventBus.Subscribe<NotificationsUpdatedEvent>(OnNotificationsUpdated);
            EventBus.Subscribe<LoansUpdatedEvent>(OnLoansUpdated);
            EventBus.Subscribe<InventoryUpdatedEvent>(OnInventoryUpdated);
            EventBus.Subscribe<OrdersUpdatedEvent>(OnOrdersOrDeliveriesUpdated);
            EventBus.Subscribe<DeliveriesUpdatedEvent>(OnOrdersOrDeliveriesUpdated);
            EventBus.Subscribe<ContractsUpdatedEvent>(OnContractsUpdated);
            EventBus.Subscribe<PropertiesUpdatedEvent>(OnPropertiesUpdated);
            EventBus.Subscribe<PermitOrInspectionChangedEvent>(OnPermitOrInspectionUpdated);
            EventBus.Subscribe<RewardedAdResultEvent>(OnRewardedAdResult);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<EconomyChangedEvent>(OnEconomyChanged);
            EventBus.Unsubscribe<RoleChangedEvent>(OnRoleChanged);
            EventBus.Unsubscribe<PlayerProfileChangedEvent>(OnProfileChanged);
            EventBus.Unsubscribe<CameraModeChangedEvent>(OnCameraModeChanged);
            EventBus.Unsubscribe<WeatherChangedEvent>(OnWeatherChanged);
            EventBus.Unsubscribe<BackendConnectionChangedEvent>(OnBackendChanged);
            EventBus.Unsubscribe<OnlineAuthChangedEvent>(OnOnlineAuthOrSessionChanged);
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnMultiplayerChanged);
            EventBus.Unsubscribe<MultiplayerPresenceUpdatedEvent>(OnPresenceChanged);
            EventBus.Unsubscribe<InteractableFocusedEvent>(OnInteractableFocused);
            EventBus.Unsubscribe<FocusedPlotChangedEvent>(OnFocusedPlotChanged);
            EventBus.Unsubscribe<LandRegistryUpdatedEvent>(OnLandRegistryUpdated);
            EventBus.Unsubscribe<PlotPurchasedEvent>(OnPlotPurchased);
            EventBus.Unsubscribe<PlotSelectedEvent>(OnPlotSelectedOpenMarket);
            EventBus.Unsubscribe<ConstructionStageUpdatedEvent>(OnConstructionStageUpdated);
            EventBus.Unsubscribe<WorkersUpdatedEvent>(OnWorkersUpdated);
            EventBus.Unsubscribe<OnlineHiringUpdatedEvent>(OnOnlineHiringUpdated);
            EventBus.Unsubscribe<OnlineHiringNotificationEvent>(OnOnlineHiringNotification);
            EventBus.Unsubscribe<CoopProjectUpdatedEvent>(OnCoopProjectUpdated);
            EventBus.Unsubscribe<CoopProjectActivityEvent>(OnCoopProjectActivity);
            EventBus.Unsubscribe<PlayerTradingUpdatedEvent>(OnPlayerTradingUpdated);
            EventBus.Unsubscribe<PlayerTradingNotificationEvent>(OnPlayerTradingNotification);
            EventBus.Unsubscribe<SocialDataUpdatedEvent>(OnSocialOrCompanyUpdated);
            EventBus.Unsubscribe<CompanyDataUpdatedEvent>(OnCompanyOrChatUpdated);
            EventBus.Unsubscribe<ChatMessageUpdatedEvent>(OnChatUpdated);
            EventBus.Unsubscribe<NotificationsUpdatedEvent>(OnNotificationsUpdated);
            EventBus.Unsubscribe<LoansUpdatedEvent>(OnLoansUpdated);
            EventBus.Unsubscribe<InventoryUpdatedEvent>(OnInventoryUpdated);
            EventBus.Unsubscribe<OrdersUpdatedEvent>(OnOrdersOrDeliveriesUpdated);
            EventBus.Unsubscribe<DeliveriesUpdatedEvent>(OnOrdersOrDeliveriesUpdated);
            EventBus.Unsubscribe<ContractsUpdatedEvent>(OnContractsUpdated);
            EventBus.Unsubscribe<PropertiesUpdatedEvent>(OnPropertiesUpdated);
            EventBus.Unsubscribe<PermitOrInspectionChangedEvent>(OnPermitOrInspectionUpdated);
            EventBus.Unsubscribe<RewardedAdResultEvent>(OnRewardedAdResult);
        }

        private void OnDestroy()
        {
            _workerDashboard?.Cleanup();
            _marketDashboard?.Cleanup();
        }

        private void OnEconomyChanged(EconomyChangedEvent _) => RefreshTopBar();
        private void OnRoleChanged(RoleChangedEvent _) => RefreshTopBar();
        private void OnProfileChanged(PlayerProfileChangedEvent _) => RefreshTopBar();
        private void OnCameraModeChanged(CameraModeChangedEvent _) => RefreshTopBar();
        private void OnWeatherChanged(WeatherChangedEvent _) => RefreshTopBar();
        private void OnBackendChanged(BackendConnectionChangedEvent _) => RefreshTopBar();
        private void OnOnlineAuthOrSessionChanged(OnlineAuthChangedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnMultiplayerChanged(MultiplayerSessionChangedEvent _) { if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnPresenceChanged(MultiplayerPresenceUpdatedEvent _) { if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnFocusedPlotChanged(FocusedPlotChangedEvent evt) => RefreshPlotExploreCard(evt.Plot);
        private void OnLandRegistryUpdated(LandRegistryUpdatedEvent _) { RefreshTopBar(); RefreshPlotExploreCard(_exploredPlot); if (_drawerOpen) RebuildActiveTab(); }
        private void OnPlotPurchased(PlotPurchasedEvent _) { RefreshTopBar(); RefreshPlotExploreCard(_exploredPlot); if (_drawerOpen) RebuildActiveTab(); }
        private void OnConstructionStageUpdated(ConstructionStageUpdatedEvent evt)
        {
            RefreshTopBar();
            if (_drawerOpen && (evt.IsCompleted || Time.time - _lastConstructionRebuildTime >= 0.35f))
            {
                _lastConstructionRebuildTime = Time.time;
                RebuildActiveTab();
            }
        }
        private void OnWorkersUpdated(WorkersUpdatedEvent _) { if (_drawerOpen) RebuildActiveTab(); }
        private void OnOnlineHiringUpdated(OnlineHiringUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Workers) RebuildActiveTab(); }
        private void OnOnlineHiringNotification(OnlineHiringNotificationEvent e) { SetStatusBanner(e.Message); if (_drawerOpen && _activeTab == ConsoleTab.Workers) RebuildActiveTab(); }
        private void OnCoopProjectUpdated(CoopProjectUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnCoopProjectActivity(CoopProjectActivityEvent e) { SetStatusBanner(e.Message); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnPlayerTradingUpdated(PlayerTradingUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnPlayerTradingNotification(PlayerTradingNotificationEvent e) { SetStatusBanner(e.Message); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnSocialOrCompanyUpdated(SocialDataUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnCompanyOrChatUpdated(CompanyDataUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnChatUpdated(ChatMessageUpdatedEvent _) { RefreshTopBar(); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnNotificationsUpdated(NotificationsUpdatedEvent e) { if (!string.IsNullOrEmpty(e.LatestTitle)) SetStatusBanner($"Notification ({e.UnreadCount} unread): {e.LatestTitle}"); if (_drawerOpen && _activeTab == ConsoleTab.Multiplayer) RebuildActiveTab(); }
        private void OnLoansUpdated(LoansUpdatedEvent _) { if (_drawerOpen) RebuildActiveTab(); }
        private void OnPermitOrInspectionUpdated(PermitOrInspectionChangedEvent _) { RefreshTopBar(); if (_drawerOpen) RebuildActiveTab(); }
        private void OnInventoryUpdated(InventoryUpdatedEvent _) { if (_drawerOpen) RebuildActiveTab(); }
        private void OnOrdersOrDeliveriesUpdated(OrdersUpdatedEvent _) { if (_drawerOpen && _activeTab == ConsoleTab.Market) RebuildActiveTab(); }
        private void OnOrdersOrDeliveriesUpdated(DeliveriesUpdatedEvent _) { if (_drawerOpen && _activeTab == ConsoleTab.Market) RebuildActiveTab(); }
        private void OnContractsUpdated(ContractsUpdatedEvent _) { if (_drawerOpen) RebuildActiveTab(); }
        private void OnPropertiesUpdated(PropertiesUpdatedEvent _) { if (_drawerOpen) RebuildActiveTab(); }
        private void OnRewardedAdResult(RewardedAdResultEvent e) => SetStatusBanner(e.Message);

        private void Start()
        {
            RefreshTopBar();
            SetStatusBanner("Welcome to Civil Empire! Walk to a plot or open Manage to buy land & build.");
        }

        private void ResolveDependencies()
        {
            _economy = FindAnyObjectByType<PlayerEconomyManager>();
            _land = FindAnyObjectByType<LandManager>();
            _banking = FindAnyObjectByType<BankingManager>();
            _market = FindAnyObjectByType<MaterialsMarketManager>();
            _workers = FindAnyObjectByType<WorkerManager>();
            _permits = FindAnyObjectByType<PermitInspectionManager>();
            _projectMgr = FindAnyObjectByType<ConstructionProjectManager>();
            _properties = FindAnyObjectByType<PropertyPortfolioManager>();
            _vehicles = FindAnyObjectByType<VehicleFleetManager>();
            _multiplayer = FindAnyObjectByType<MultiplayerManager>();
            _onlineJobs = FindAnyObjectByType<OnlineJobsMarketplaceService>();
            _coopConstruction = FindAnyObjectByType<CoopConstructionManager>();
            _playerTrading = FindAnyObjectByType<PlayerTradingService>();
            _socialService = FindAnyObjectByType<SocialAndCompanyService>();
            _ads = FindAnyObjectByType<RewardedAdsService>();
            _quality = FindAnyObjectByType<GraphicsQualityService>();
            _session = FindAnyObjectByType<GameSessionCoordinator>();
            _api = FindAnyObjectByType<BackendApiClient>();
            _auth = FindAnyObjectByType<OnlineAuthService>();
            _world = FindAnyObjectByType<CityWorldManager>();
            _player = FindAnyObjectByType<PlayerController>();
            _cameraRig = FindAnyObjectByType<CameraRigController>();
        }

        private void BuildHudHierarchy()
        {
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform.parent, false);
            }

            var canvasGo = new GameObject("CivilEmpireCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            // 1. Right-side touch camera drag surface (behind controls)
            var lookPadGo = UIBuilderHelper.CreatePanel("TouchLookPad", canvas.transform, new Color(0, 0, 0, 0),
                new Vector2(0.35f, 0f), new Vector2(1f, 0.9f), Vector2.zero, Vector2.zero);
            var lookPad = lookPadGo.gameObject.AddComponent<TouchLookPad>();
            lookPad.Bind(_cameraRig);

            // 2. Top HUD bar
            var topBar = UIBuilderHelper.CreatePanel("TopHudBar", canvas.transform, new Color(0.08f, 0.11f, 0.16f, 0.88f),
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12, -84), new Vector2(-12, -10));
            _topStatsText = UIBuilderHelper.CreateText("TopStats", topBar, "Loading Civil Empire...", 19, Color.white);
            var statsRt = _topStatsText.GetComponent<RectTransform>();
            statsRt.anchorMax = new Vector2(0.50f, 1f);

            // Quick Top Action Buttons
            CreateAnchoredButton(topBar, "MarketQuickBtn", "LAND MARKET", new Vector2(0.51f, 0.12f), new Vector2(0.63f, 0.88f),
                new Color(0.14f, 0.50f, 0.72f), () => OpenDrawerTab(ConsoleTab.LandMarket), 15);
            CreateAnchoredButton(topBar, "OwnedQuickBtn", "MY LAND", new Vector2(0.635f, 0.12f), new Vector2(0.73f, 0.88f),
                new Color(0.16f, 0.54f, 0.34f), () => OpenDrawerTab(ConsoleTab.OwnedLand), 15);
            CreateAnchoredButton(topBar, "CamBtn", "Cam", new Vector2(0.735f, 0.12f), new Vector2(0.81f, 0.88f),
                new Color(0.20f, 0.36f, 0.52f), () => { if (_cameraRig != null) _cameraRig.CycleMode(); }, 15);
            CreateAnchoredButton(topBar, "RoleBtn", "Role", new Vector2(0.815f, 0.12f), new Vector2(0.89f, 0.88f),
                new Color(0.42f, 0.32f, 0.16f), () => { if (_player != null) _player.ToggleRole(); }, 15);
            CreateAnchoredButton(topBar, "ManageBtn", "MANAGE", new Vector2(0.895f, 0.12f), new Vector2(0.99f, 0.88f),
                new Color(0.18f, 0.44f, 0.28f), ToggleDrawer, 15);

            // 3. Status toast bar + Land Exploration Card (Top-Left/Bottom-Left above joystick)
            var toastBar = UIBuilderHelper.CreatePanel("StatusBanner", canvas.transform, new Color(0.05f, 0.08f, 0.12f, 0.78f),
                new Vector2(0.20f, 1f), new Vector2(0.80f, 1f), new Vector2(0, -126), new Vector2(0, -90));
            _statusBannerText = UIBuilderHelper.CreateText("ToastText", toastBar, "", 17, new Color(0.88f, 0.95f, 1f), TextAnchor.MiddleCenter);

            var exploreRt = UIBuilderHelper.CreatePanel("PlotExplorationCard", canvas.transform, new Color(0.06f, 0.10f, 0.15f, 0.92f),
                new Vector2(0.24f, 0f), new Vector2(0.68f, 0f), new Vector2(0, 46), new Vector2(0, 178));
            _plotExploreCard = exploreRt.gameObject;
            _plotExploreStatusBar = UIBuilderHelper.CreatePanel("StatusStripe", exploreRt, Color.green,
                new Vector2(0f, 0.86f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero).GetComponent<Image>();
            var expTxtRt = UIBuilderHelper.CreatePanel("ExploreBody", exploreRt, new Color(0, 0, 0, 0),
                new Vector2(0.02f, 0.06f), new Vector2(0.66f, 0.84f), Vector2.zero, Vector2.zero);
            _plotExploreText = UIBuilderHelper.CreateText("Text", expTxtRt, "", 15, Color.white, TextAnchor.UpperLeft);

            CreateAnchoredButton(exploreRt, "ExploreInspectBtn", "INSPECT", new Vector2(0.68f, 0.48f), new Vector2(0.98f, 0.82f),
                new Color(0.18f, 0.44f, 0.68f), () =>
                {
                    if (_exploredPlot != null) _land?.SelectPlot(_exploredPlot);
                    OpenDrawerTab(ConsoleTab.LandMarket);
                }, 15);
            _plotExploreActionBtn = CreateAnchoredButton(exploreRt, "ExploreActionBtn", "BUY PLOT", new Vector2(0.68f, 0.08f), new Vector2(0.98f, 0.42f),
                new Color(0.14f, 0.56f, 0.30f), OnExploreQuickActionClicked, 15);
            _plotExploreActionText = _plotExploreActionBtn.GetComponentInChildren<Text>();
            _plotExploreCard.SetActive(false);

            // 4. Mobile Virtual Joystick (Bottom-Left)
            var joyBg = UIBuilderHelper.CreatePanel("MobileJoystickBg", canvas.transform, new Color(1f, 1f, 1f, 0.16f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(46, 46), new Vector2(236, 236));
            var joyKnob = UIBuilderHelper.CreatePanel("MobileJoystickKnob", joyBg, new Color(0.95f, 0.74f, 0.18f, 0.85f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-38, -38), new Vector2(38, 38));
            var joystick = joyBg.gameObject.AddComponent<MobileJoystick>();
            joystick.Bind(joyBg, joyKnob, _player);

            // 5. Action Buttons (Bottom-Right)
            _interactBtn = CreateAnchoredButton(canvas.transform, "InteractBtn", "INTERACT",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Color(0.16f, 0.54f, 0.78f),
                () => { if (_player != null) _player.TriggerInteract(); }, 20);
            var intRt = _interactBtn.GetComponent<RectTransform>();
            intRt.offsetMin = new Vector2(-235, 165);
            intRt.offsetMax = new Vector2(-35, 235);
            _interactBtnLabel = _interactBtn.GetComponentInChildren<Text>();

            var workBtn = CreateAnchoredButton(canvas.transform, "WorkBtn", "BUILD / WORK",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Color(0.86f, 0.45f, 0.10f),
                OnWorkActionClicked, 20);
            var workRt = workBtn.GetComponent<RectTransform>();
            workRt.offsetMin = new Vector2(-235, 78);
            workRt.offsetMax = new Vector2(-35, 150);
            _workBtnLabel = workBtn.GetComponentInChildren<Text>();

            var jumpBtn = CreateAnchoredButton(canvas.transform, "JumpBtn", "JUMP",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Color(0.28f, 0.34f, 0.42f),
                () => { if (_player != null) _player.RequestJump(); }, 18);
            var jmpRt = jumpBtn.GetComponent<RectTransform>();
            jmpRt.offsetMin = new Vector2(-365, 78);
            jmpRt.offsetMax = new Vector2(-250, 150);

            var runBtn = CreateAnchoredButton(canvas.transform, "SprintBtn", "RUN",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Color(0.32f, 0.38f, 0.46f),
                () =>
                {
                    if (_player != null)
                    {
                        _player.ToggleSprint();
                        SetStatusBanner(_player.IsSprintToggled ? "Sprint Mode: ON" : "Sprint Mode: OFF");
                    }
                }, 18);
            var sprRt = runBtn.GetComponent<RectTransform>();
            sprRt.offsetMin = new Vector2(-365, 165);
            sprRt.offsetMax = new Vector2(-250, 235);

            // 6. Tabbed Management Console Drawer (Center overlay, toggled)
            _drawerPanel = UIBuilderHelper.CreatePanel("ManagementConsole", canvas.transform, new Color(0.07f, 0.09f, 0.13f, 0.96f),
                new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.89f), Vector2.zero, Vector2.zero);

            _drawerHeaderText = UIBuilderHelper.CreateText("Header", _drawerPanel, "CIVIL EMPIRE MANAGEMENT", 22, new Color(0.98f, 0.82f, 0.25f));
            var hdrRt = _drawerHeaderText.GetComponent<RectTransform>();
            hdrRt.anchorMin = new Vector2(0.02f, 0.91f);
            hdrRt.anchorMax = new Vector2(0.86f, 0.99f);
            hdrRt.offsetMin = Vector2.zero;
            hdrRt.offsetMax = Vector2.zero;

            CreateAnchoredButton(_drawerPanel, "CloseDrawerBtn", "X CLOSE", new Vector2(0.88f, 0.915f), new Vector2(0.985f, 0.985f),
                new Color(0.70f, 0.18f, 0.18f), ToggleDrawer, 17);

            // Tab Strip
            var tabStrip = UIBuilderHelper.CreatePanel("TabStrip", _drawerPanel, new Color(0.11f, 0.14f, 0.20f, 1f),
                new Vector2(0.015f, 0.82f), new Vector2(0.985f, 0.905f), Vector2.zero, Vector2.zero);
            var hlg = tabStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6;
            hlg.padding = new RectOffset(6, 6, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddTabButton(tabStrip, "Land Market", ConsoleTab.LandMarket);
            AddTabButton(tabStrip, "My Land", ConsoleTab.OwnedLand);
            AddTabButton(tabStrip, "Build", ConsoleTab.LandBuild);
            AddTabButton(tabStrip, "Architect", ConsoleTab.Architect2D);
            AddTabButton(tabStrip, "Banks", ConsoleTab.Bank);
            AddTabButton(tabStrip, "Govt", ConsoleTab.Government);
            AddTabButton(tabStrip, "Market", ConsoleTab.Market);
            AddTabButton(tabStrip, "Workers", ConsoleTab.Workers);
            AddTabButton(tabStrip, "Property", ConsoleTab.Property);
            AddTabButton(tabStrip, "Multi", ConsoleTab.Multiplayer);
            AddTabButton(tabStrip, "Settings", ConsoleTab.Settings);

            _drawerContentRoot = UIBuilderHelper.CreatePanel("ContentRoot", _drawerPanel, new Color(0.09f, 0.12f, 0.17f, 0.95f),
                new Vector2(0.015f, 0.02f), new Vector2(0.985f, 0.805f), Vector2.zero, Vector2.zero);

            _drawerPanel.gameObject.SetActive(false);

            _landModals = canvasGo.AddComponent<LandSystemModals>();
            _landModals.Initialize(
                canvas.transform,
                _land,
                _economy,
                SetStatusBanner,
                _ => { RefreshTopBar(); RefreshPlotExploreCard(_exploredPlot); if (_drawerOpen) RebuildActiveTab(); },
                () => OpenDrawerTab(ConsoleTab.OwnedLand));

            _archStudio = canvasGo.AddComponent<ArchitectureEditorStudio>();
            _archStudio.Initialize(
                canvas.transform,
                _land,
                _permits,
                SetStatusBanner,
                approvedDoc =>
                {
                    if (approvedDoc != null)
                    {
                        _approvedDesign = approvedDoc;
                        _editorBlueprint = approvedDoc.ToFloorPlanBlueprint();
                    }
                    RefreshTopBar();
                    if (_drawerOpen) RebuildActiveTab();
                });

            _constructionDashboard = new ConstructionDashboardPanel(
                _land,
                _economy,
                _market,
                _workers,
                _permits,
                _vehicles,
                _projectMgr,
                _archStudio,
                () => _editorBlueprint,
                () => _approvedDesign,
                SetStatusBanner,
                RebuildActiveTab);

            _workerDashboard = new WorkerMarketplaceDashboard(
                _workers,
                _land,
                _economy,
                _ads,
                SetStatusBanner,
                RebuildActiveTab,
                _onlineJobs);

            _marketDashboard = new MarketMarketplacePanel(
                _market,
                _vehicles,
                _land,
                _economy,
                SetStatusBanner,
                RebuildActiveTab);

            _financialPanel = new FinancialBankingPanel(
                _banking,
                _economy,
                _properties,
                _land,
                SetStatusBanner,
                RebuildActiveTab);

            _governmentPanel = new GovernmentServicesPanel(
                _permits,
                _land,
                _economy,
                () => _approvedDesign,
                SetStatusBanner,
                RebuildActiveTab);

            _multiplayerPanel = new MultiplayerSessionPanel(
                _multiplayer,
                _auth,
                _api,
                _economy,
                _land,
                SetStatusBanner,
                RebuildActiveTab,
                _coopConstruction,
                _playerTrading,
                _socialService);

            _marketplacePanel = new LandMarketplacePanel(
                _land,
                _economy,
                _permits,
                _player,
                _landModals,
                SetStatusBanner,
                () => { _drawerOpen = false; _drawerPanel.gameObject.SetActive(false); },
                EnterConstructionModeForPlot,
                RebuildActiveTab,
                plot => _archStudio?.TryOpenForPlot(plot, out _));
        }

        private void AddTabButton(Transform parent, string label, ConsoleTab tab)
        {
            UIBuilderHelper.CreateButton($"Tab_{tab}", parent, label, new Color(0.18f, 0.26f, 0.36f), () =>
            {
                _activeTab = tab;
                RebuildActiveTab();
            }, 16);
        }

        private static Button CreateAnchoredButton(Transform parent, string name, string label, Vector2 aMin, Vector2 aMax, Color color, UnityEngine.Events.UnityAction onClick, int fontSize = 17)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, color, onClick, fontSize);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return btn;
        }

        public void OpenDrawerTab(ConsoleTab tab)
        {
            if (this == null || _drawerPanel == null) return;
            _activeTab = tab;
            _drawerOpen = true;
            _drawerPanel.gameObject.SetActive(true);
            RebuildActiveTab();
        }

        private void OnPlotSelectedOpenMarket(PlotSelectedEvent evt)
        {
            if (this == null || _drawerPanel == null) return;
            RefreshTopBar();
            RefreshPlotExploreCard(evt.Plot);
            if (_drawerOpen)
            {
                RebuildActiveTab();
            }
            else if (evt.Plot != null)
            {
                OpenDrawerTab(ConsoleTab.LandMarket);
            }
        }

        private void RefreshPlotExploreCard(LandPlot plot)
        {
            _exploredPlot = plot;
            if (_plotExploreCard == null) return;
            if (plot == null)
            {
                _plotExploreCard.SetActive(false);
                return;
            }

            _plotExploreStatusBar.color = plot.GetStatusColor();
            string statusTxt = plot.OwnershipStatus.ToString().ToUpperInvariant();
            _plotExploreText.text =
                $"<b>{plot.PlotId}</b> • {plot.DisplayName}  [{statusTxt}]\n" +
                $"District: {plot.DistrictName}  |  Zone: {plot.Zone}\n" +
                $"Area: {plot.AreaSqm:N0} m² ({plot.LengthMeters:F0}x{plot.WidthMeters:F0}m)  |  Price: <color=#FFD166>${plot.MarketPrice:N0}</color>";

            string localId = _land != null ? _land.LocalPlayerId : "local-player";
            bool available = plot.OwnershipStatus == PlotOwnershipStatus.Available && string.IsNullOrEmpty(plot.OwnerId);
            bool mine = plot.IsOwnedBy(localId);

            if (available)
            {
                _plotExploreActionBtn.interactable = true;
                _plotExploreActionBtn.GetComponent<Image>().color = new Color(0.14f, 0.56f, 0.30f);
                _plotExploreActionText.text = $"BUY (${plot.MarketPrice:N0})";
            }
            else if (mine)
            {
                _plotExploreActionBtn.interactable = true;
                _plotExploreActionBtn.GetComponent<Image>().color = new Color(0.76f, 0.44f, 0.10f);
                _plotExploreActionText.text = "BUILD / CERT";
            }
            else
            {
                _plotExploreActionBtn.interactable = true;
                _plotExploreActionBtn.GetComponent<Image>().color = new Color(0.36f, 0.38f, 0.42f);
                _plotExploreActionText.text = statusTxt;
            }

            _plotExploreCard.SetActive(true);
        }

        private void OnExploreQuickActionClicked()
        {
            if (_exploredPlot == null || _land == null) return;
            _land.SelectPlot(_exploredPlot);
            string localId = _land.LocalPlayerId;
            string localName = _player != null ? _player.PlayerName : "Alex Mercer";

            if (_exploredPlot.OwnershipStatus == PlotOwnershipStatus.Available && string.IsNullOrEmpty(_exploredPlot.OwnerId))
            {
                _landModals?.OpenPurchaseConfirm(_exploredPlot, localId, localName);
            }
            else if (_exploredPlot.IsOwnedBy(localId))
            {
                EnterConstructionModeForPlot(_exploredPlot);
            }
            else
            {
                SetStatusBanner($"{_exploredPlot.PlotId} is {_exploredPlot.OwnershipStatus} and cannot be purchased.");
                OpenDrawerTab(ConsoleTab.LandMarket);
            }
        }

        private void EnterConstructionModeForPlot(LandPlot plot)
        {
            if (plot == null || _land == null) return;
            if (!_land.CanPlayerBuildOnPlot(plot))
            {
                SetStatusBanner($"Construction blocked: you do not own {plot.PlotId}.");
                return;
            }
            _land.SelectPlot(plot);
            OpenDrawerTab(ConsoleTab.LandBuild);
            SetStatusBanner($"Entered Construction Mode for {plot.DisplayName} ({plot.PlotId}).");
        }

        private void ToggleDrawer()
        {
            _drawerOpen = !_drawerOpen;
            _drawerPanel.gameObject.SetActive(_drawerOpen);
            if (_drawerOpen) RebuildActiveTab();
        }

        private void SetStatusBanner(string msg)
        {
            if (_statusBannerText != null) _statusBannerText.text = msg;
        }

        private void OnInteractableFocused(InteractableFocusedEvent evt)
        {
            if (_interactBtnLabel != null)
            {
                _interactBtnLabel.text = evt.HasTarget ? "INTERACT" : "SCAN";
            }
            if (evt.HasTarget) SetStatusBanner(evt.Prompt);
        }

        private void OnWorkActionClicked()
        {
            if (_land == null || _land.SelectedPlot == null)
            {
                SetStatusBanner("Select a land plot first.");
                return;
            }
            var site = _land.SelectedPlot.GetComponent<ConstructionSite>();
            if (site == null) return;
            if (!site.HasStarted)
            {
                SetStatusBanner("Open Manage -> Land & Build to start construction on this plot.");
                return;
            }
            site.PerformManualWork(0.25f, out string msg);
            SetStatusBanner(msg);
            RefreshTopBar();
        }

        private void RefreshTopBar()
        {
            if (_topStatsText == null) return;
            string pname = _player != null ? _player.PlayerName : "Alex Mercer";
            int totalXp = _player != null ? _player.PlayerXp : 0;
            PlayerProfileSaveService.GetLevelProgress(totalXp, out int lvl, out int xpCur, out int xpNext, out _);
            string loc = _player != null ? _player.CurrentLocationName : "Central Civic Avenue";
            string cash = _economy != null ? $"${_economy.CashBalance:N0}" : "$150,000";
            string role = _player != null ? (_player.CurrentRole == PlayerRole.OwnerEngineer ? "Engineer" : "Worker") : "Engineer";
            string cam = _cameraRig != null ? _cameraRig.Mode.ToString() : "TPS";
            string weather = _world != null ? _world.CurrentWeather.ToString() : "Clear";

            string modeTag = (_multiplayer != null && !_multiplayer.IsSimulatedSession && _api != null && _api.HasAuthToken && _api.IsOnline)
                ? "<color=#6CE59A>[LIVE BACKEND]</color>"
                : (_multiplayer != null && _multiplayer.IsSimulatedSession
                    ? "<color=#F5C451>[SIMULATED]</color>"
                    : "<color=#B8C4D4>[OFFLINE]</color>");

            _topStatsText.text = $"{modeTag} <b>{pname}</b> (LVL {lvl} | {xpCur}/{xpNext} XP) | Cash: {cash} | {loc} | {role} | {cam} | {weather}";
            if (_workBtnLabel != null && _land != null && _land.SelectedPlot != null)
            {
                var site = _land.SelectedPlot.GetComponent<ConstructionSite>();
                _workBtnLabel.text = site != null && site.HasStarted ? $"WORK ({site.CurrentStage})" : "BUILD / WORK";
            }
        }

        private void ClearContentRoot()
        {
            for (int i = _drawerContentRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_drawerContentRoot.GetChild(i).gameObject);
            }
        }

        private void RebuildActiveTab()
        {
            if (_drawerContentRoot == null) return;
            ClearContentRoot();
            switch (_activeTab)
            {
                case ConsoleTab.LandMarket: _marketplacePanel?.BuildMarketplaceTab(_drawerContentRoot, _drawerHeaderText); break;
                case ConsoleTab.OwnedLand: _marketplacePanel?.BuildOwnedLandDashboardTab(_drawerContentRoot, _drawerHeaderText); break;
                case ConsoleTab.LandBuild:
                    if (_constructionDashboard != null)
                        _constructionDashboard.BuildDashboard(_drawerContentRoot, _drawerHeaderText);
                    else
                        BuildLandAndConstructionTab();
                    break;
                case ConsoleTab.Architect2D: BuildArchitecture2DTab(); break;
                case ConsoleTab.Bank: BuildBankTab(); break;
                case ConsoleTab.Government: BuildGovernmentTab(); break;
                case ConsoleTab.Market: BuildMarketTab(); break;
                case ConsoleTab.Workers: BuildWorkersTab(); break;
                case ConsoleTab.Property: BuildPropertyTab(); break;
                case ConsoleTab.Multiplayer: BuildMultiplayerTab(); break;
                case ConsoleTab.Settings: BuildSettingsTab(); break;
            }
        }

        private void BuildLandAndConstructionTab()
        {
            _drawerHeaderText.text = "LAND PLOTS, PERMITS & 10-STAGE CONSTRUCTION";
            var left = CreateColumn("PlotList", 0.01f, 0.45f);
            var right = CreateColumn("PlotActions", 0.47f, 0.99f);

            if (_land != null)
            {
                foreach (var p in _land.Plots)
                {
                    string status = p.IsOwned ? "OWNED" : $"${p.LandPrice:N0}";
                    Color col = _land.SelectedPlot == p ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.18f, 0.22f, 0.28f);
                    UIBuilderHelper.CreateButton($"Plot_{p.PlotId}", left, $"{p.DisplayName} [{p.Zone}] - {status}", col, () =>
                    {
                        _land.SelectPlot(p);
                        RebuildActiveTab();
                    }, 15);
                }
            }

            var sel = _land != null ? _land.SelectedPlot : null;
            if (sel == null)
            {
                UIBuilderHelper.CreateText("None", right, "No plots found.", 18, Color.white);
                return;
            }

            var site = sel.GetComponent<ConstructionSite>();
            var rec = _permits != null ? _permits.GetRecord(sel.PlotId) : null;
            var sb = new StringBuilder();
            sb.AppendLine($"Plot: {sel.DisplayName} ({sel.PlotId})");
            sb.AppendLine($"Zone: {sel.Zone} | Max Floors: {sel.MaxAllowedFloors} | Price: ${sel.LandPrice:N0}");
            sb.AppendLine(sel.IsOwned ? $"Deed: {sel.Certificate?.deedId}" : "Status: Available for Purchase");
            if (rec != null) sb.AppendLine($"Permit: {rec.permitStatus} | Inspection: {rec.inspectionStatus}");
            if (site != null && site.HasStarted)
                sb.AppendLine($"Stage: {site.CurrentStage} ({site.StageProgress01 * 100f:F0}%) | Machinery Boost: x{site.MachineryMultiplier:F2}");

            UIBuilderHelper.CreateText("Summary", right, sb.ToString(), 16, new Color(0.9f, 0.95f, 1f));

            UIBuilderHelper.CreateButton("GoToPlot", right, $"Navigate to {sel.DisplayName}", new Color(0.18f, 0.42f, 0.68f), () =>
            {
                if (_player != null)
                {
                    var cc = _player.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;
                    _player.transform.position = sel.transform.position + new Vector3(0f, 0.25f, -12.5f);
                    _player.transform.rotation = Quaternion.identity;
                    if (cc != null) cc.enabled = true;
                    SetStatusBanner($"Arrived at {sel.DisplayName} ({sel.PlotId}) — Zone: {sel.Zone}");
                    ToggleDrawer();
                }
            }, 16);

            if (!sel.IsOwned)
            {
                UIBuilderHelper.CreateButton("BuyPlot", right, $"Buy Land (${sel.LandPrice:N0})", new Color(0.15f, 0.56f, 0.28f), () =>
                {
                    if (_landModals != null)
                    {
                        _landModals.OpenPurchaseConfirm(sel, _land.LocalPlayerId, _player != null ? _player.PlayerName : "Alex Mercer");
                    }
                    else
                    {
                        var res = _land.TryPurchasePlot(sel, _land.LocalPlayerId, _player != null ? _player.PlayerName : "Alex Mercer", string.Empty);
                        SetStatusBanner(res.Message);
                        RebuildActiveTab();
                    }
                }, 17);
            }

            UIBuilderHelper.CreateButton("OpenArchBtn", right, "Open 2D/3D Architecture Studio", new Color(0.18f, 0.48f, 0.68f), () =>
            {
                _archStudio?.TryOpenForPlot(sel, out _);
            }, 17);

            UIBuilderHelper.CreateButton("ApplyPermit", right, "Apply Government Building Permit", new Color(0.24f, 0.42f, 0.65f), () =>
            {
                if (_permits != null)
                {
                    _permits.TryApprovePermit(sel, _editorBlueprint, out string msg);
                    SetStatusBanner(msg);
                    RebuildActiveTab();
                }
            }, 17);

            UIBuilderHelper.CreateButton("Preview3D", right, "Toggle 3D Hologram Preview on Plot", new Color(0.16f, 0.52f, 0.62f), () =>
            {
                var prev = sel.GetComponent<Blueprint3DPreviewer>() ?? sel.gameObject.AddComponent<Blueprint3DPreviewer>();
                prev.ShowPreview(sel.transform, _editorBlueprint);
                SetStatusBanner("3D Architectural Blueprint preview projected onto plot.");
            }, 17);

            UIBuilderHelper.CreateButton("StartBuild", right, "Start 10-Stage Construction", new Color(0.76f, 0.42f, 0.10f), () =>
            {
                if (site != null)
                {
                    site.TryStartProject(_editorBlueprint, out string msg);
                    SetStatusBanner(msg);
                    RebuildActiveTab();
                }
            }, 17);

            UIBuilderHelper.CreateButton("AdvanceStage", right, "Perform Construction Work (+35%)", new Color(0.84f, 0.50f, 0.12f), () =>
            {
                if (site != null)
                {
                    site.PerformManualWork(0.35f, out string msg);
                    SetStatusBanner(msg);
                    RebuildActiveTab();
                }
            }, 17);

            UIBuilderHelper.CreateButton("StructInspect", right, "Request Structural Inspection (After Slabs)", new Color(0.38f, 0.36f, 0.64f), () =>
            {
                if (_permits != null && _permits.TryPassStructuralInspection(sel, out string notes))
                {
                    SetStatusBanner(notes);
                    RebuildActiveTab();
                }
            }, 16);

            UIBuilderHelper.CreateButton("FinalInspect", right, "Request Final Occupancy Inspection", new Color(0.24f, 0.55f, 0.44f), () =>
            {
                if (_permits != null && _permits.TryPassFinalOccupancyInspection(sel, out string notes))
                {
                    SetStatusBanner(notes);
                    RebuildActiveTab();
                }
            }, 16);
        }

        private void BuildArchitecture2DTab()
        {
            _drawerHeaderText.text = "2D FLOOR PLAN ARCHITECTURE EDITOR + 3D PREVIEW";
            var gridHolder = UIBuilderHelper.CreatePanel("Grid2D", _drawerContentRoot, new Color(0.06f, 0.08f, 0.11f),
                new Vector2(0.02f, 0.04f), new Vector2(0.56f, 0.96f), Vector2.zero, Vector2.zero);
            var glg = gridHolder.gameObject.AddComponent<GridLayoutGroup>();
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = _editorBlueprint.gridWidth;
            glg.cellSize = new Vector2(54, 48);
            glg.spacing = new Vector2(4, 4);
            glg.padding = new RectOffset(14, 14, 14, 14);

            for (int z = _editorBlueprint.gridDepth - 1; z >= 0; z--)
            {
                for (int x = 0; x < _editorBlueprint.gridWidth; x++)
                {
                    int cx = x;
                    int cz = z;
                    var cell = _editorBlueprint.GetCell(cx, cz);
                    Color c = cell switch
                    {
                        BlueprintCellType.RoomFloor => new Color(0.22f, 0.42f, 0.34f),
                        BlueprintCellType.Wall => new Color(0.75f, 0.35f, 0.24f),
                        BlueprintCellType.Door => new Color(0.56f, 0.34f, 0.14f),
                        BlueprintCellType.Window => new Color(0.24f, 0.62f, 0.85f),
                        BlueprintCellType.Column => new Color(0.75f, 0.75f, 0.78f),
                        BlueprintCellType.Stairwell => new Color(0.68f, 0.56f, 0.18f),
                        _ => new Color(0.14f, 0.16f, 0.20f)
                    };
                    string shortLbl = cell == BlueprintCellType.Empty ? "." : cell.ToString()[..2].ToUpperInvariant();
                    UIBuilderHelper.CreateButton($"Cell_{cx}_{cz}", gridHolder, shortLbl, c, () =>
                    {
                        _editorBlueprint.CycleCell(cx, cz);
                        RebuildActiveTab();
                    }, 15);
                }
            }

            var side = CreateColumn("ArchControls", 0.58f, 0.98f);
            bool valid = _editorBlueprint.Validate(_land?.SelectedPlot?.MaxAllowedFloors ?? 6, out string valMsg);
            UIBuilderHelper.CreateText("BlueprintInfo", side,
                $"Blueprint: {_editorBlueprint.blueprintId}\nZone: {_editorBlueprint.targetZone} | Stories: {_editorBlueprint.floors}\nValidation: {valMsg}\nTap grid tiles to cycle: Empty -> Floor -> Wall -> Door -> Window -> Column -> Stair",
                16, valid ? new Color(0.65f, 0.95f, 0.72f) : new Color(1f, 0.58f, 0.52f));

            UIBuilderHelper.CreateButton("OpenArchStudio", side, "Open Full 2D/3D Architecture Studio (Owned Plot)", new Color(0.16f, 0.56f, 0.36f), () =>
            {
                _archStudio?.TryOpenForPlot(_land != null ? _land.SelectedPlot : null, out _);
            });
            UIBuilderHelper.CreateButton("AddFloor", side, "Increase Floors (+1)", new Color(0.24f, 0.42f, 0.60f), () =>
            {
                _editorBlueprint.floors = Mathf.Min(10, _editorBlueprint.floors + 1);
                RebuildActiveTab();
            });
            UIBuilderHelper.CreateButton("SubFloor", side, "Decrease Floors (-1)", new Color(0.24f, 0.42f, 0.60f), () =>
            {
                _editorBlueprint.floors = Mathf.Max(1, _editorBlueprint.floors - 1);
                RebuildActiveTab();
            });
            UIBuilderHelper.CreateButton("PresetRes", side, "Preset: Residential Villa (2F)", new Color(0.20f, 0.48f, 0.34f), () =>
            {
                _editorBlueprint.GenerateStarterLayout(ZoneType.Residential, 2);
                RebuildActiveTab();
            });
            UIBuilderHelper.CreateButton("PresetCom", side, "Preset: Commercial Tower (5F)", new Color(0.20f, 0.38f, 0.58f), () =>
            {
                _editorBlueprint.GenerateStarterLayout(ZoneType.Commercial, 5);
                RebuildActiveTab();
            });
            UIBuilderHelper.CreateButton("Project3D", side, "Project 3D Preview on Selected Plot", new Color(0.15f, 0.60f, 0.72f), () =>
            {
                if (_land != null && _land.SelectedPlot != null)
                {
                    var prev = _land.SelectedPlot.GetComponent<Blueprint3DPreviewer>() ?? _land.SelectedPlot.gameObject.AddComponent<Blueprint3DPreviewer>();
                    prev.ShowPreview(_land.SelectedPlot.transform, _editorBlueprint);
                    SetStatusBanner("3D Blueprint updated on plot!");
                }
            });
        }

        public GovernmentServicesPanel GovernmentDashboard => _governmentPanel;

        public void OpenGovernmentNpcDialogue(CivilEmpire.Construction.GovernmentOfficerNpc npc)
        {
            if (npc == null) return;
            OpenDrawerTab(ConsoleTab.Government);
            _governmentPanel?.OpenForOfficerNpc(npc);
        }

        private void BuildGovernmentTab()
        {
            if (_governmentPanel != null)
            {
                _governmentPanel.BuildDashboard(_drawerContentRoot, _drawerHeaderText);
                return;
            }
            _drawerHeaderText.text = "CITY GOVERNMENT — ZONING, PERMITS & INSPECTIONS";
        }

        public FinancialBankingPanel FinancialDashboard => _financialPanel;

        public void OpenBankNpcDialogue(CivilEmpire.Banking.BankStaffNpc npc)
        {
            if (npc == null) return;
            OpenDrawerTab(ConsoleTab.Bank);
            _financialPanel?.OpenForBankNpc(npc);
        }

        private void BuildBankTab()
        {
            if (_financialPanel != null)
            {
                _financialPanel.BuildDashboard(_drawerContentRoot, _drawerHeaderText);
                return;
            }
            _drawerHeaderText.text = "FICTIONAL BANKING & FINANCIAL MANAGEMENT";
        }

        public MarketMarketplacePanel MarketDashboard => _marketDashboard;

        private void BuildMarketTab()
        {
            if (_marketDashboard != null)
            {
                _marketDashboard.BuildDashboard(_drawerContentRoot, _drawerHeaderText);
                return;
            }
            _drawerHeaderText.text = "SUPPLIERS, MATERIALS, DELIVERIES, WAREHOUSE & EQUIPMENT MARKETPLACE";
        }

        private void BuildWorkersTab()
        {
            if (_workerDashboard != null)
            {
                _workerDashboard.BuildDashboard(_drawerContentRoot, _drawerHeaderText);
                return;
            }
            _drawerHeaderText.text = "LABOUR MARKETPLACE & WORKER MANAGEMENT DASHBOARD";
        }

        private void BuildPropertyTab()
        {
            _drawerHeaderText.text = "PROPERTY PORTFOLIO, SALES, RENTALS & VEHICLES";
            var left = CreateColumn("Props", 0.01f, 0.49f);
            var right = CreateColumn("Fleet", 0.51f, 0.99f);

            var sel = _land?.SelectedPlot;
            var site = sel != null ? sel.GetComponent<ConstructionSite>() : null;
            if (site != null)
            {
                UIBuilderHelper.CreateButton("SellProp", left, $"Sell Completed Property ({sel.DisplayName})", new Color(0.18f, 0.56f, 0.30f), () =>
                {
                    if (_properties != null)
                    {
                        _properties.TrySellProperty(site, out _, out string msg);
                        SetStatusBanner(msg);
                        RebuildActiveTab();
                    }
                });
                UIBuilderHelper.CreateButton("RentProp", left, $"Lease Property for Rental Income ({sel.DisplayName})", new Color(0.16f, 0.48f, 0.66f), () =>
                {
                    if (_properties != null)
                    {
                        _properties.TryLeaseProperty(site, out _, out string msg);
                        SetStatusBanner(msg);
                        RebuildActiveTab();
                    }
                });
            }

            if (_properties != null)
            {
                foreach (var kv in _properties.Portfolio)
                {
                    var item = kv.Value;
                    string st = item.isSold ? "SOLD" : (item.isRented ? $"RENTED (${item.monthlyRent:N0}/cycle)" : "OWNED");
                    UIBuilderHelper.CreateText($"P_{item.plotId}", left, $"{item.buildingName}: ${item.marketValue:N0} [{st}]", 15, Color.white);
                }
            }

            if (_vehicles != null)
            {
                UIBuilderHelper.CreateText("VehHdr", right, "Construction Machinery & Vehicles", 17, new Color(0.95f, 0.84f, 0.35f));
                foreach (var v in _vehicles.Fleet)
                {
                    string lbl = v.IsOwned ? $"{v.DisplayName} (Owned — Walk up & Interact to Drive)" : $"Buy {v.DisplayName} (${v.PurchasePrice:N0})";
                    UIBuilderHelper.CreateButton($"Veh_{v.DisplayName}", right, lbl,
                        v.IsOwned ? new Color(0.22f, 0.42f, 0.30f) : new Color(0.58f, 0.38f, 0.14f), () =>
                        {
                            if (!v.IsOwned) _vehicles.TryPurchaseVehicle(v);
                            RebuildActiveTab();
                        }, 14);
                }
            }
        }

        private void BuildMultiplayerTab()
        {
            if (_multiplayerPanel != null)
            {
                _multiplayerPanel.BuildUI(_drawerContentRoot, _drawerHeaderText);
                return;
            }
            _drawerHeaderText.text = "MULTIPLAYER FOUNDATION (PHASE 11A)";
        }

        private void BuildSettingsTab()
        {
            _drawerHeaderText.text = "GRAPHICS QUALITY (URP), GAME MODES & WEATHER";
            var left = CreateColumn("Gfx", 0.01f, 0.48f);
            var right = CreateColumn("Modes", 0.50f, 0.99f);

            UIBuilderHelper.CreateText("GfxHdr", left, $"Graphics Preset: {_quality?.CurrentTier}", 17, Color.white);
            foreach (GraphicsTier tier in Enum.GetValues(typeof(GraphicsTier)))
            {
                UIBuilderHelper.CreateButton($"Q_{tier}", left, $"Quality: {tier}",
                    _quality != null && _quality.CurrentTier == tier ? new Color(0.18f, 0.58f, 0.35f) : new Color(0.22f, 0.28f, 0.36f), () =>
                    {
                        _quality?.ApplyTier(tier);
                        RebuildActiveTab();
                    });
            }

            UIBuilderHelper.CreateText("ModeHdr", right, $"Game Mode: {_economy?.ActiveMode}", 17, Color.white);
            foreach (GameModeType mode in Enum.GetValues(typeof(GameModeType)))
            {
                UIBuilderHelper.CreateButton($"M_{mode}", right, $"Switch to {mode} Mode",
                    _economy != null && _economy.ActiveMode == mode ? new Color(0.18f, 0.58f, 0.35f) : new Color(0.22f, 0.28f, 0.36f), () =>
                    {
                        _session?.SwitchMode(mode);
                        RebuildActiveTab();
                    });
            }

            UIBuilderHelper.CreateButton("CycleWeather", right, "Cycle City Weather (Clear / Overcast / Rain / Fog)", new Color(0.24f, 0.44f, 0.60f), () =>
            {
                if (_world != null)
                {
                    int next = ((int)_world.CurrentWeather + 1) % 4;
                    _world.SetWeather((WeatherType)next);
                    RebuildActiveTab();
                }
            });

            UIBuilderHelper.CreateButton("VisitPhase1Site", right, "Travel to Construction Site (Phase 1)", new Color(0.16f, 0.52f, 0.36f), () =>
            {
                CitySceneLoader.LoadPhase1Site();
            });
        }

        private Transform CreateColumn(string name, float xMin, float xMax)
        {
            var panel = UIBuilderHelper.CreatePanel(name, _drawerContentRoot, new Color(0.11f, 0.14f, 0.19f, 0.7f),
                new Vector2(xMin, 0.02f), new Vector2(xMax, 0.98f), Vector2.zero, Vector2.zero);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 8;
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            return panel;
        }
    }
}
