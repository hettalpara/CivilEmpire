using System;
using System.Collections.Generic;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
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
    /// Multiplayer Contracts, Bidding, Hiring Online Workers, and Cooperative Construction Sync.
    /// Includes conditional Photon Fusion runner bridge (#if FUSION_WEAVER) plus NestJS REST/WebSocket fallback.
    /// </summary>
    public sealed class MultiplayerManager : MonoBehaviour
    {
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private WorkerManager workers;
        [SerializeField] private LandManager landManager;

        private readonly List<MultiplayerContract> _contracts = new();
        private float _syncTimer;

        public bool IsInMultiplayerSession { get; private set; }
        public string ActiveRoomName { get; private set; } = "CivilCity-Global-01";
        public IReadOnlyList<MultiplayerContract> Contracts => _contracts;

        private void Awake()
        {
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (workers == null) workers = FindAnyObjectByType<WorkerManager>();
            if (landManager == null) landManager = FindAnyObjectByType<LandManager>();
            SeedLocalContracts();
        }

        public void JoinOrCreateSession(string roomName)
        {
            if (!string.IsNullOrWhiteSpace(roomName)) ActiveRoomName = roomName.Trim();
            IsInMultiplayerSession = true;

            // Photon Fusion Drop-In Hook (active when Fusion SDK + FUSION_WEAVER scripting define is present)
#if FUSION_WEAVER
            Debug.Log($"[MultiplayerManager] Starting Photon Fusion Shared Session: {ActiveRoomName}");
#endif

            // Register simulated online peer workers when offline, or pull from backend when online
            if (workers != null)
            {
                workers.RegisterOnlineWorkerCandidate("online_p_101", "Alex Rivera", WorkerProfession.SiteSupervisor, 4);
                workers.RegisterOnlineWorkerCandidate("online_p_102", "Sora Takahashi", WorkerProfession.Electrician, 5);
            }

            RefreshContractsFromServer();
        }

        public void LeaveSession()
        {
            IsInMultiplayerSession = false;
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

            if (apiClient != null)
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

                if (apiClient != null)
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
            if (!IsInMultiplayerSession || apiClient == null) return;
            string payload = $"{{\"room\":\"{ActiveRoomName}\",\"plotId\":\"{plotId}\",\"stage\":{(int)stage},\"progress\":{progress01:F3},\"completed\":{completed.ToString().ToLowerInvariant()}}}";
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
            if (!IsInMultiplayerSession) return;
            _syncTimer += Time.deltaTime;
            if (_syncTimer >= 10f)
            {
                _syncTimer = 0f;
                RefreshContractsFromServer();
            }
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
