using System;
using System.Collections.Generic;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    public readonly struct ContractsUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class MultiplayerContract
    {
        public string contractId;
        public string issuerName;
        public string plotId;
        public string title;
        public ZoneType zone;
        public double rewardBudget;
        public int requiredFloors;
        public string winningBidderId;
        public string winningBidderName;
        public double winningBidAmount;
        public bool isCooperative;
        public bool isCompleted;
    }

    [Serializable]
    public sealed class ContractListWrapper
    {
        public MultiplayerContract[] items;
    }

    /// <summary>
    /// Phase 11A Multiplayer Service Layer managing pluggable networking providers (NestJS REST/WS,
    /// Local Simulation sandbox, Photon Fusion adapter), authentication state, room browser,
    /// presence, disconnect/reconnect recovery, and backwards-compatible co-op contracts.
    /// </summary>
    public sealed class MultiplayerManager : MonoBehaviour
    {
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private OnlineAuthService authService;
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private WorkerManager workers;
        [SerializeField] private LandManager landManager;
        [SerializeField] private MultiplayerProviderKind defaultProvider = MultiplayerProviderKind.NestBackendRestWs;

        private readonly List<MultiplayerContract> _contracts = new();
        private readonly Dictionary<MultiplayerProviderKind, IMultiplayerProvider> _providers = new();
        private IMultiplayerProvider _activeProvider;
        private float _syncTimer;
        private float _reconnectBackoffTimer;
        private float _currentBackoffSeconds = 3f;
        private long _stateTick;

        public IMultiplayerProvider ActiveProvider
        {
            get
            {
                EnsureProvidersInitialized();
                return _activeProvider;
            }
        }

        public OnlineAuthService AuthService => authService;
        public BackendApiClient ApiClient => apiClient;
        public MultiplayerProviderKind ActiveProviderKind => ActiveProvider.ProviderKind;
        public NetworkConnectionPhase ConnectionPhase => ActiveProvider.ConnectionPhase;
        public bool IsSimulatedSession => !ActiveProvider.IsLiveNetworkProvider;
        public bool IsRealTimeSocketActive => ActiveProvider.IsRealTimeSocketActive;
        public bool IsInMultiplayerSession { get; private set; }
        public string ActiveRoomName { get; private set; } = "CivilCity-Global-01";
        public string LastStatusMessage { get; private set; } = "Offline (Single-Player Active)";
        public bool AutoReconnectEnabled { get; set; } = true;
        public float HeartbeatIntervalSeconds { get; set; } = 6f;

        public MultiplayerSessionRoom ActiveRoom => ActiveProvider.ActiveRoom;
        public IReadOnlyList<RoomMemberPresence> RoomMembers => ActiveProvider.RoomPresence;
        public IReadOnlyList<MultiplayerSessionRoom> BrowserRooms => ActiveProvider.DiscoveredRooms;
        public MultiplayerBandwidthTelemetry Telemetry => ActiveProvider.Telemetry;
        public IReadOnlyList<MultiplayerContract> Contracts => _contracts;

        private void Awake()
        {
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (workers == null) workers = FindAnyObjectByType<WorkerManager>();
            if (landManager == null) landManager = FindAnyObjectByType<LandManager>();
            EnsureProvidersInitialized();
            SeedLocalContracts();
        }

        public void EnsureProvidersInitialized()
        {
            if (_providers.Count > 0 && _activeProvider != null) return;
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();

            _providers[MultiplayerProviderKind.NestBackendRestWs] = new NestBackendMultiplayerProvider(apiClient);
            _providers[MultiplayerProviderKind.LocalSimulation] = new LocalSimulationMultiplayerProvider();
            _providers[MultiplayerProviderKind.PhotonFusion] = new PhotonFusionMultiplayerProvider();

            if (authService != null && Enum.TryParse(authService.SaveConfig.preferredProvider, out MultiplayerProviderKind savedKind))
                defaultProvider = savedKind;

            _activeProvider = _providers[defaultProvider];
        }

        public bool SelectProvider(MultiplayerProviderKind kind, out string statusMessage)
        {
            EnsureProvidersInitialized();
            if (IsInMultiplayerSession && _activeProvider != null && _activeProvider.ProviderKind != kind)
            {
                _activeProvider.Disconnect("Switching networking provider");
                IsInMultiplayerSession = false;
            }

            _activeProvider = _providers[kind];
            defaultProvider = kind;
            if (authService != null)
            {
                authService.SaveConfig.preferredProvider = kind.ToString();
                authService.SaveAuthPreferences();
            }

            statusMessage = _activeProvider.RequiresConfiguration
                ? $"{_activeProvider.ProviderDisplayName}: {_activeProvider.ConfigurationStatusMessage}"
                : $"Selected {_activeProvider.ProviderDisplayName}";
            LastStatusMessage = statusMessage;
            ResetOnlineFeatureCaches(kind);
            EventBus.Publish(new MultiplayerSessionChangedEvent(_activeProvider.ConnectionPhase, ActiveRoom?.roomId ?? string.Empty, statusMessage));
            var syncCtrl = FindAnyObjectByType<NetworkPlayerSyncController>();
            syncCtrl?.BindProviderEvents();
            return !_activeProvider.RequiresConfiguration;
        }

        private void ResetOnlineFeatureCaches(MultiplayerProviderKind kind)
        {
            _contracts.Clear();
            if (kind == MultiplayerProviderKind.LocalSimulation)
            {
                SeedLocalContracts();
            }
            FindAnyObjectByType<CoopConstructionManager>()?.ResetModeScopedState();
            FindAnyObjectByType<PlayerTradingService>()?.ResetModeScopedState();
            FindAnyObjectByType<OnlineJobsMarketplaceService>()?.ResetModeScopedState();
            FindAnyObjectByType<SocialAndCompanyService>()?.ResetModeScopedState();
        }

        private void OnDestroy()
        {
            if (_providers != null)
            {
                foreach (var kvp in _providers)
                {
                    kvp.Value?.Disconnect("Application shutdown");
                }
            }
        }

        public void ConnectOnlineSession(string serverUrl = null, Action<bool, string> onDone = null)
        {
            EnsureProvidersInitialized();
            var prof = authService != null ? authService.CurrentProfile : new PlayerOnlineProfile();
            if (!string.IsNullOrWhiteSpace(serverUrl) && apiClient != null)
            {
                apiClient.SetBaseUrl(serverUrl);
                if (authService != null)
                {
                    authService.SaveConfig.serverBaseUrl = apiClient.BaseUrl;
                    authService.SaveAuthPreferences();
                }
            }

            _activeProvider.ConnectAndAuthenticate(prof, apiClient != null ? apiClient.BaseUrl : serverUrl, (ok, msg) =>
            {
                LastStatusMessage = msg;
                if (ok && authService != null && _activeProvider.ProviderKind == MultiplayerProviderKind.LocalSimulation)
                    authService.MarkLocalSimulationAuthenticated(prof.username);
                else if (ok && _activeProvider.IsLiveNetworkProvider)
                    SyncAuthoritativeServerSnapshot();
                onDone?.Invoke(ok, msg);
            });
        }

        public void SyncAuthoritativeServerSnapshot()
        {
            if (apiClient == null || !apiClient.IsOnline || !apiClient.HasAuthToken) return;
            apiClient.GetJson("/economy/me", (ok, json) =>
            {
                if (!ok || string.IsNullOrEmpty(json)) return;
                var dto = JsonUtility.FromJson<AuthLoginResponse>(json);
                if (dto != null)
                {
                    economy?.ApplyServerSnapshot(dto.cashBalance, dto.creditScore, dto.xp);
                    workers?.SetAuthoritativeUnlockedSlots(dto.unlockedWorkerSlots);
                }
            });
        }

        public void RefreshSessionBrowser(string search = "", bool includePrivate = false, string region = "", Action<bool, IReadOnlyList<MultiplayerSessionRoom>> onDone = null)
        {
            EnsureProvidersInitialized();
            _activeProvider.RefreshSessionBrowser(search, includePrivate, region, (ok, rooms) =>
            {
                onDone?.Invoke(ok, rooms);
            });
        }

        public void CreateSessionRoom(string roomName, bool isPrivate, string joinCode, int maxPlayers, string region, Action<bool, MultiplayerSessionRoom, string> onDone = null)
        {
            EnsureProvidersInitialized();
            _activeProvider.CreateRoom(roomName, isPrivate, joinCode, maxPlayers, region, (ok, room, msg) =>
            {
                LastStatusMessage = msg;
                if (ok && room != null)
                {
                    IsInMultiplayerSession = true;
                    ActiveRoomName = room.roomName;
                    _currentBackoffSeconds = 3f;
                    RegisterRoomPeerWorkers();
                    RefreshContractsFromServer();
                }
                onDone?.Invoke(ok, room, msg);
            });
        }

        public void JoinSessionRoom(string roomId, string joinCode = "", Action<bool, MultiplayerSessionRoom, string> onDone = null)
        {
            EnsureProvidersInitialized();
            _activeProvider.JoinRoom(roomId, joinCode, (ok, room, msg) =>
            {
                LastStatusMessage = msg;
                if (ok && room != null)
                {
                    IsInMultiplayerSession = true;
                    ActiveRoomName = room.roomName;
                    _currentBackoffSeconds = 3f;
                    RegisterRoomPeerWorkers();
                    RefreshContractsFromServer();
                }
                onDone?.Invoke(ok, room, msg);
            });
        }

        /// <summary>
        /// Backwards-compatible single-call session join preserved for existing Phase 8-10 callers & tests.
        /// Connects using active provider (or falls back to LocalSimulation if offline server unavailable) and joins/creates room.
        /// </summary>
        public void JoinOrCreateSession(string roomName)
        {
            EnsureProvidersInitialized();
            if (!string.IsNullOrWhiteSpace(roomName)) ActiveRoomName = roomName.Trim();
            IsInMultiplayerSession = true;

#if FUSION_WEAVER
            Debug.Log($"[MultiplayerManager] Photon Fusion adapter enabled for session: {ActiveRoomName}");
#endif

            if (_activeProvider.ConnectionPhase == NetworkConnectionPhase.Offline || _activeProvider.ConnectionPhase == NetworkConnectionPhase.Disconnected)
            {
                if (_activeProvider.ProviderKind == MultiplayerProviderKind.NestBackendRestWs && (apiClient == null || !apiClient.IsOnline))
                {
                    // Never silently swap to LocalSimulation and masquerade as live multiplayer
                    LastStatusMessage = "Live backend unreachable — stay in disconnected state or switch explicitly to [SIMULATED].";
                    IsInMultiplayerSession = false;
                    EventBus.Publish(new MultiplayerSessionChangedEvent(_activeProvider.ConnectionPhase, string.Empty, LastStatusMessage));
                    return;
                }
                var prof = authService != null ? authService.CurrentProfile : new PlayerOnlineProfile();
                _activeProvider.ConnectAndAuthenticate(prof, apiClient != null ? apiClient.BaseUrl : null, (_, _) => { });
            }

            _activeProvider.JoinRoom(ActiveRoomName, string.Empty, (ok, room, msg) =>
            {
                if (!ok && _activeProvider.ProviderKind == MultiplayerProviderKind.LocalSimulation)
                {
                    _activeProvider.CreateRoom(ActiveRoomName, false, string.Empty, 16, "local", (_, __, m) => LastStatusMessage = m);
                }
                else
                {
                    LastStatusMessage = msg;
                }
            });

            if (IsSimulatedSession) RegisterRoomPeerWorkers();
            RefreshContractsFromServer();
        }

        public void LeaveSession()
        {
            EnsureProvidersInitialized();
            IsInMultiplayerSession = false;
            _activeProvider.LeaveRoom((_, msg) => LastStatusMessage = msg);
        }

        public void SimulateDisconnect(string reason = "Network timeout")
        {
            EnsureProvidersInitialized();
            _activeProvider.SimulateOrHandleDisconnect(reason);
            LastStatusMessage = $"Disconnected: {reason}";
        }

        public void TryReconnectSession(Action<bool, string> onDone = null)
        {
            EnsureProvidersInitialized();
            _activeProvider.TryReconnect((ok, msg) =>
            {
                LastStatusMessage = msg;
                if (ok)
                {
                    _currentBackoffSeconds = 3f;
                    IsInMultiplayerSession = _activeProvider.ActiveRoom != null;
                    if (_activeProvider.IsLiveNetworkProvider)
                    {
                        SyncAuthoritativeServerSnapshot();
                        FindAnyObjectByType<CoopConstructionManager>()?.RefreshProjects();
                        FindAnyObjectByType<PlayerTradingService>()?.RefreshMarketplace();
                        FindAnyObjectByType<OnlineJobsMarketplaceService>()?.RefreshAllFromBackend();
                        FindAnyObjectByType<SocialAndCompanyService>()?.RefreshAll();
                    }
                }
                onDone?.Invoke(ok, msg);
            });
        }

        public void SyncLocalPlayerSnapshot(Vector3 pos, float rotY, string activePlotId = "")
        {
            EnsureProvidersInitialized();
            if (!IsInMultiplayerSession || _activeProvider.ActiveRoom == null) return;
            _stateTick++;
            var snap = new NetworkStateSnapshot
            {
                roomId = _activeProvider.ActiveRoom.roomId,
                senderPlayerId = authService != null ? authService.CurrentProfile.playerId : (apiClient != null ? apiClient.PlayerId : "local-player"),
                tick = _stateTick,
                serverUtc = DateTime.UtcNow.ToString("O"),
                posX = pos.x,
                posY = pos.y,
                posZ = pos.z,
                rotY = rotY,
                activePlotId = activePlotId ?? string.Empty,
                stateSummary = $"Phase:{ConnectionPhase}"
            };
            _activeProvider.SendHeartbeatAndSyncState(snap);
        }

        public bool TryPostContract(string plotId, string title, double budget, int floors, bool coop, out MultiplayerContract contract)
        {
            contract = null;
            if (economy != null && !economy.TryDebit(budget, $"Contract Escrow: {title}")) return false;

            var plot = landManager != null ? landManager.GetPlotById(plotId) : null;
            contract = new MultiplayerContract
            {
                contractId = $"CTR-{UnityEngine.Random.Range(1000, 9999)}",
                issuerName = economy != null ? economy.CompanyName : "Owner",
                plotId = plotId,
                title = title,
                zone = plot != null ? plot.Zone : ZoneType.Commercial,
                rewardBudget = budget,
                requiredFloors = Math.Max(1, floors),
                isCooperative = coop,
                isCompleted = false
            };

            _contracts.Add(contract);
            EventBus.Publish(new ContractsUpdatedEvent());

            if (apiClient != null && apiClient.HasAuthToken)
            {
                apiClient.PostAction("/contracts", contract);
            }
            return true;
        }

        public bool TryPlaceBid(string contractId, double bidAmount, string bidderName)
        {
            for (int i = 0; i < _contracts.Count; i++)
            {
                var c = _contracts[i];
                if (c.contractId != contractId || c.isCompleted) continue;
                if (bidAmount <= 0 || bidAmount > c.rewardBudget) return false;

                c.winningBidderId = apiClient != null ? apiClient.PlayerId : "local-player";
                c.winningBidderName = string.IsNullOrWhiteSpace(bidderName) ? "My Crew" : bidderName;
                c.winningBidAmount = bidAmount;
                EventBus.Publish(new ContractsUpdatedEvent());

                if (apiClient != null && apiClient.HasAuthToken)
                {
                    apiClient.PostAction($"/contracts/{contractId}/bid", $"{{\"bidAmount\":{bidAmount}}}");
                }
                return true;
            }
            return false;
        }

        public bool TryCompleteContract(string contractId)
        {
            for (int i = 0; i < _contracts.Count; i++)
            {
                var c = _contracts[i];
                if (c.contractId != contractId || c.isCompleted) continue;
                c.isCompleted = true;
                double payout = c.winningBidAmount > 0 ? c.winningBidAmount : c.rewardBudget;
                if (economy != null)
                {
                    economy.Credit(payout, $"Contract Payout: {c.title}");
                    economy.AddPlayerXp(180);
                }
                EventBus.Publish(new ContractsUpdatedEvent());
                return true;
            }
            return false;
        }

        public void BroadcastConstructionProgress(string plotId, ConstructionStageType stage, float progress01, bool completed)
        {
            if (!IsInMultiplayerSession || apiClient == null || !apiClient.HasAuthToken) return;
            string room = ActiveRoom != null ? ActiveRoom.roomId : ActiveRoomName;
            string payload = $"{{\"room\":\"{room}\",\"plotId\":\"{plotId}\",\"stage\":{(int)stage},\"progress\":{progress01.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)},\"completed\":{completed.ToString().ToLowerInvariant()}}}";
            apiClient.PostAction("/multiplayer/progress", payload, enqueueIfOffline: false);
        }

        public void RefreshContractsFromServer()
        {
            if (apiClient == null || !apiClient.IsOnline) return;
            apiClient.GetJson("/contracts", (ok, json) =>
            {
                if (!ok || string.IsNullOrEmpty(json)) return;
                var wrapped = JsonUtility.FromJson<ContractListWrapper>("{\"items\":" + json + "}");
                if (wrapped?.items != null && wrapped.items.Length > 0)
                {
                    _contracts.Clear();
                    _contracts.AddRange(wrapped.items);
                    EventBus.Publish(new ContractsUpdatedEvent());
                }
            });
        }

        private void Update()
        {
            EnsureProvidersInitialized();
            _activeProvider.Tick(Time.deltaTime);

            if (AutoReconnectEnabled && _activeProvider.ConnectionPhase == NetworkConnectionPhase.Reconnecting)
            {
                _reconnectBackoffTimer += Time.deltaTime;
                if (_reconnectBackoffTimer >= _currentBackoffSeconds)
                {
                    _reconnectBackoffTimer = 0f;
                    _currentBackoffSeconds = Mathf.Min(30f, _currentBackoffSeconds * 2f);
                    TryReconnectSession();
                }
            }

            if (!IsInMultiplayerSession) return;
            _syncTimer += Time.deltaTime;
            if (_syncTimer >= 10f)
            {
                _syncTimer = 0f;
                RefreshContractsFromServer();
            }
        }

        private void RegisterRoomPeerWorkers()
        {
            if (workers == null) return;
            workers.RegisterOnlineWorkerCandidate("online_p_101", "Alex Rivera", WorkerProfession.SiteSupervisor, 4);
            workers.RegisterOnlineWorkerCandidate("online_p_102", "Sora Takahashi", WorkerProfession.Electrician, 5);
        }

        private void SeedLocalContracts()
        {
            _contracts.Clear();
            _contracts.AddRange(new[]
            {
                new MultiplayerContract
                {
                    contractId = "CTR-1001",
                    issuerName = "Metro Civic Authority",
                    plotId = "PLOT-COM-01",
                    title = "Downtown Retail Annex (3 Floors)",
                    zone = ZoneType.Commercial,
                    rewardBudget = 68000,
                    requiredFloors = 3,
                    isCooperative = true
                },
                new MultiplayerContract
                {
                    contractId = "CTR-1002",
                    issuerName = "Oakwood Housing Co.",
                    plotId = "PLOT-RES-02",
                    title = "Suburban Duplex Build",
                    zone = ZoneType.Residential,
                    rewardBudget = 42000,
                    requiredFloors = 2,
                    isCooperative = false
                }
            });
        }
    }
}
