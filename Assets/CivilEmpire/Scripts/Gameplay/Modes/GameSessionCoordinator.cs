using System;
using CivilEmpire.Banking;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Modes
{
    [Serializable]
    public sealed class GameSnapshotDto
    {
        public string companyName;
        public string mode;
        public double cashBalance;
        public int creditScore;
        public int playerXp;
        public int completedBuildings;
        public int unlockedWorkerSlots;
        public string savedUtc;
    }

    /// <summary>
    /// Coordinates game modes (Career, Multiplayer, FreeBuild), autosave, and backend reconciliation.
    /// </summary>
    public sealed class GameSessionCoordinator : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private MaterialsMarketManager market;
        [SerializeField] private WorkerManager workers;
        [SerializeField] private BankingManager banking;
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private float autosaveIntervalSeconds = 15f;

        private LocalSaveService _localSave;
        private float _autosaveTimer;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (market == null) market = FindAnyObjectByType<MaterialsMarketManager>();
            if (workers == null) workers = FindAnyObjectByType<WorkerManager>();
            if (banking == null) banking = FindAnyObjectByType<BankingManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();

            _localSave = new LocalSaveService();
        }

        private void Start()
        {
            bool liveMultiplayerActive = multiplayer != null && !multiplayer.IsSimulatedSession &&
                (multiplayer.AuthService != null && multiplayer.AuthService.IsAuthenticated);

            if (!liveMultiplayerActive)
            {
                LoadLocalAutosaveIfAny();
            }

            // Never clobber an explicit registered session with anonymous CivilBuilder guest auth
            bool hasRegisteredEmail = multiplayer?.AuthService != null &&
                !string.IsNullOrWhiteSpace(multiplayer.AuthService.SaveConfig.lastAccountEmail);
            if (apiClient != null && !hasRegisteredEmail && !liveMultiplayerActive &&
                (multiplayer == null || multiplayer.ActiveProviderKind == MultiplayerProviderKind.NestBackendRestWs))
            {
                // Preserve existing guest session only when backend is intentionally queried; do not overwrite server state offline
                if (multiplayer != null && !multiplayer.IsSimulatedSession && apiClient.HasAuthToken)
                {
                    apiClient.GetJson("/economy/me", (ok, json) =>
                    {
                        if (!ok || string.IsNullOrEmpty(json)) return;
                        var resp = JsonUtility.FromJson<AuthLoginResponse>(json);
                        if (resp != null)
                        {
                            if (economy != null) economy.ApplyServerSnapshot(resp.cashBalance, resp.creditScore, resp.xp);
                            if (workers != null) workers.SetAuthoritativeUnlockedSlots(resp.unlockedWorkerSlots);
                        }
                    });
                }
            }
        }

        private void Update()
        {
            _autosaveTimer += Time.deltaTime;
            if (_autosaveTimer >= autosaveIntervalSeconds)
            {
                _autosaveTimer = 0f;
                SaveSession();
            }
        }

        public void SwitchMode(GameModeType mode)
        {
            if (economy != null) economy.ResetForMode(mode);
            if (mode == GameModeType.Multiplayer && multiplayer != null)
            {
                multiplayer.JoinOrCreateSession("CivilCity-Global-01");
            }
            else if (multiplayer != null)
            {
                multiplayer.LeaveSession();
            }

            if (mode == GameModeType.Career && market != null)
            {
                market.GrantInitialStarterStock();
            }
            SaveSession();
        }

        public void SaveSession()
        {
            if (economy == null || _localSave == null) return;
            bool isLiveMode = economy.ActiveMode == GameModeType.Multiplayer ||
                (multiplayer != null && !multiplayer.IsSimulatedSession && apiClient != null && apiClient.HasAuthToken);

            // Never let offline autosave snapshots overwrite or mix with live backend authoritative state
            if (!isLiveMode)
            {
                var snap = new GameSnapshotDto
                {
                    companyName = economy.CompanyName,
                    mode = economy.ActiveMode.ToString(),
                    cashBalance = economy.CashBalance,
                    creditScore = economy.CreditScore,
                    playerXp = economy.PlayerXp,
                    completedBuildings = economy.CompletedBuildings,
                    unlockedWorkerSlots = workers != null ? workers.UnlockedSlots : EconomyMath.BaseFreeWorkerSlots,
                    savedUtc = DateTime.UtcNow.ToString("O")
                };
                _localSave.SaveJson("autosave", JsonUtility.ToJson(snap));
                return;
            }

            if (apiClient != null && apiClient.IsOnline && apiClient.HasAuthToken)
            {
                var sync = new AutosavePayload
                {
                    playerId = apiClient.PlayerId,
                    gameMode = economy.ActiveMode.ToString(),
                    role = "OwnerEngineer",
                    clientCashEstimate = economy.CashBalance,
                    completedBuildings = economy.CompletedBuildings,
                    clientTimestampUtc = DateTime.UtcNow.ToString("O")
                };
                apiClient.PostAction("/player/autosave", sync, null, enqueueIfOffline: false);
            }
        }

        private void LoadLocalAutosaveIfAny()
        {
            if (_localSave == null || !_localSave.TryLoadJson("autosave", out string json)) return;
            var snap = JsonUtility.FromJson<GameSnapshotDto>(json);
            if (snap == null || economy == null) return;
            if (Enum.TryParse(snap.mode, out GameModeType parsedMode) && parsedMode == GameModeType.Multiplayer) return;

            economy.SetCompanyName(snap.companyName);
            if (Enum.TryParse(snap.mode, out GameModeType modeVal))
            {
                economy.ResetForMode(modeVal);
            }
            economy.ApplyServerSnapshot(snap.cashBalance, snap.creditScore, snap.playerXp);
            if (workers != null) workers.SetAuthoritativeUnlockedSlots(snap.unlockedWorkerSlots);
        }
    }
}
