using System;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Multiplayer;
using UnityEngine;

namespace CivilEmpire.Network
{
    public readonly struct OnlineAuthChangedEvent : IGameEvent
    {
        public readonly bool IsAuthenticated;
        public readonly string PlayerId;
        public readonly string DisplayName;
        public readonly string StatusMessage;

        public OnlineAuthChangedEvent(bool ok, string playerId, string displayName, string msg)
        {
            IsAuthenticated = ok;
            PlayerId = playerId;
            DisplayName = displayName;
            StatusMessage = msg;
        }
    }

    /// <summary>
    /// Phase 11A Authentication & Player Profile service supporting registered credentials,
    /// guest login, external token delegation (when server-configured), and local SHA-256 profile caching.
    /// Never persists plaintext passwords or authoritative currency locally.
    /// </summary>
    public sealed class OnlineAuthService : MonoBehaviour
    {
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private PlayerEconomyManager economy;

        private OnlineAuthSaveService _saveService;
        private OnlineAuthSaveData _saveData = new();
        private string _saveSlot = OnlineAuthSaveService.DefaultSlotName;

        private OnlineAuthSaveService SaveSvc => _saveService ??= new OnlineAuthSaveService();
        public PlayerOnlineProfile CurrentProfile => _saveData.cachedProfile;
        public OnlineAuthSaveData SaveConfig => _saveData;
        public bool IsAuthenticated { get; private set; }
        public string ActiveAuthMethod { get; private set; } = "guest";
        public string LastAuthMessage { get; private set; } = "Not signed in";

        private void Awake()
        {
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            LoadSavedProfile();
        }

        public void ConfigureForTests(string slotName, BackendApiClient clientOverride = null, PlayerEconomyManager econOverride = null)
        {
            _saveSlot = string.IsNullOrWhiteSpace(slotName) ? OnlineAuthSaveService.DefaultSlotName : slotName;
            _saveService = new OnlineAuthSaveService();
            if (clientOverride != null) apiClient = clientOverride;
            if (econOverride != null) economy = econOverride;
            LoadSavedProfile();
        }

        public void LoadSavedProfile()
        {
            if (SaveSvc.TryLoad(out var loaded, _saveSlot) && loaded != null)
            {
                _saveData = loaded;
                if (_saveData.cachedProfile == null) _saveData.cachedProfile = new PlayerOnlineProfile();
                ActiveAuthMethod = string.IsNullOrEmpty(_saveData.authProvider) ? "guest" : _saveData.authProvider;
                if (apiClient != null && !string.IsNullOrEmpty(_saveData.serverBaseUrl))
                    apiClient.SetBaseUrl(_saveData.serverBaseUrl);
            }
            else
            {
                _saveData = new OnlineAuthSaveData();
            }
        }

        public bool SaveAuthPreferences()
        {
            return SaveSvc.Save(_saveData, _saveSlot);
        }

        public void RegisterAccount(string email, string password, string username, WorkerProfession profession, Action<bool, string> onDone)
        {
            string cleanEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanEmail) || !cleanEmail.Contains("@"))
            {
                onDone?.Invoke(false, "Please enter a valid email address.");
                return;
            }
            if (string.IsNullOrEmpty(password) || password.Length < 6)
            {
                onDone?.Invoke(false, "Password must be at least 6 characters.");
                return;
            }

            string cleanUser = string.IsNullOrWhiteSpace(username) ? cleanEmail.Split('@')[0] : username.Trim();
            if (apiClient == null)
            {
                onDone?.Invoke(false, "BackendApiClient missing.");
                return;
            }

            apiClient.RegisterAccount(cleanEmail, password, cleanUser, profession.ToString(), (ok, resp, err) =>
            {
                if (ok && resp != null)
                {
                    ApplyAuthenticatedProfile(resp, "registered", cleanEmail, profession);
                    onDone?.Invoke(true, $"Registered and signed in as {CurrentProfile.displayName}");
                    return;
                }

                LastAuthMessage = $"Registration failed: {err}";
                EventBus.Publish(new OnlineAuthChangedEvent(false, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
                onDone?.Invoke(false, LastAuthMessage);
            });
        }

        public void LoginRegistered(string email, string password, Action<bool, string> onDone)
        {
            string cleanEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanEmail) || string.IsNullOrEmpty(password))
            {
                onDone?.Invoke(false, "Email and password are required.");
                return;
            }

            if (apiClient == null)
            {
                onDone?.Invoke(false, "BackendApiClient missing.");
                return;
            }

            apiClient.LoginWithEmailPassword(cleanEmail, password, (ok, resp, err) =>
            {
                if (ok && resp != null)
                {
                    ApplyAuthenticatedProfile(resp, "registered", cleanEmail, CurrentProfile.primaryProfession);
                    onDone?.Invoke(true, $"Signed in as {CurrentProfile.displayName}");
                    return;
                }

                LastAuthMessage = $"Sign-in rejected: {err}";
                EventBus.Publish(new OnlineAuthChangedEvent(false, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
                onDone?.Invoke(false, LastAuthMessage);
            });
        }

        public void LoginGuest(string username, Action<bool, string> onDone)
        {
            string cleanUser = string.IsNullOrWhiteSpace(username) ? CurrentProfile.username : username.Trim();
            if (string.IsNullOrWhiteSpace(cleanUser)) cleanUser = "CivilBuilder";

            if (apiClient != null)
            {
                apiClient.AuthenticateGuestOrFirebase(cleanUser, null, (ok, resp) =>
                {
                    if (ok && resp != null)
                    {
                        ApplyAuthenticatedProfile(resp, "guest", string.Empty, CurrentProfile.primaryProfession);
                        onDone?.Invoke(true, $"Authenticated guest '{CurrentProfile.displayName}' with backend");
                        return;
                    }

                    // Graceful offline local identity without pretending server auth succeeded
                    CurrentProfile.username = cleanUser;
                    CurrentProfile.displayName = cleanUser;
                    CurrentProfile.presenceState = OnlinePresenceStatus.Offline;
                    IsAuthenticated = false;
                    ActiveAuthMethod = "guest-offline";
                    LastAuthMessage = "Backend unreachable — operating in offline single-player mode.";
                    SaveAuthPreferences();
                    EventBus.Publish(new OnlineAuthChangedEvent(false, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
                    onDone?.Invoke(false, LastAuthMessage);
                });
            }
            else
            {
                onDone?.Invoke(false, "BackendApiClient unavailable.");
            }
        }

        public void LoginWithFirebaseToken(string firebaseIdToken, string username, Action<bool, string> onDone)
        {
            if (string.IsNullOrWhiteSpace(firebaseIdToken))
            {
                onDone?.Invoke(false, "Firebase ID token is empty. Firebase Auth SDK is not configured.");
                return;
            }
            if (apiClient == null)
            {
                onDone?.Invoke(false, "BackendApiClient unavailable.");
                return;
            }
            apiClient.AuthenticateGuestOrFirebase(username, firebaseIdToken, (ok, resp) =>
            {
                if (ok && resp != null)
                {
                    ApplyAuthenticatedProfile(resp, "firebase", string.Empty, CurrentProfile.primaryProfession);
                    onDone?.Invoke(true, $"Authenticated via Firebase as {CurrentProfile.displayName}");
                }
                else
                {
                    LastAuthMessage = "Firebase auth rejected (Firebase Admin not configured on server).";
                    onDone?.Invoke(false, LastAuthMessage);
                }
            });
        }

        public bool UpdateLocalProfileAndSync(string displayName, string companyName, WorkerProfession profession, string bio, bool isPublicProfile, Action<bool, string> onSyncDone = null)
        {
            if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length < 2)
                return false;

            CurrentProfile.displayName = displayName.Trim();
            CurrentProfile.companyName = string.IsNullOrWhiteSpace(companyName) ? CurrentProfile.companyName : companyName.Trim();
            CurrentProfile.primaryProfession = profession;
            CurrentProfile.bio = (bio ?? string.Empty).Trim();
            CurrentProfile.isPublicProfile = isPublicProfile;
            CurrentProfile.lastHeartbeatUtc = DateTime.UtcNow.ToString("O");

            if (economy != null)
            {
                economy.SetCompanyName(CurrentProfile.companyName);
                CurrentProfile.xp = economy.PlayerXp;
                CurrentProfile.level = EconomyMath.CalculateWorkerLevel(economy.PlayerXp);
            }

            SaveAuthPreferences();

            if (IsAuthenticated && apiClient != null && apiClient.IsOnline)
            {
                var dto = new ProfilePatchDto
                {
                    displayName = CurrentProfile.displayName,
                    companyName = CurrentProfile.companyName,
                    primaryProfession = profession.ToString(),
                    bio = CurrentProfile.bio,
                    isPublicProfile = isPublicProfile
                };
                apiClient.PatchJson("/players/me", dto, (ok, _) =>
                {
                    onSyncDone?.Invoke(ok, ok ? "Profile synced to server." : "Profile saved locally; server sync deferred.");
                });
            }
            else
            {
                onSyncDone?.Invoke(true, "Profile saved locally (offline).");
            }

            EventBus.Publish(new OnlineAuthChangedEvent(IsAuthenticated, CurrentProfile.playerId, CurrentProfile.displayName, "Profile updated"));
            return true;
        }

        public void Logout(Action<bool> onDone = null)
        {
            IsAuthenticated = false;
            CurrentProfile.presenceState = OnlinePresenceStatus.Offline;
            CurrentProfile.activeRoomId = string.Empty;
            LastAuthMessage = "Signed out";
            SaveAuthPreferences();

            if (apiClient != null)
            {
                apiClient.LogoutSession(ok =>
                {
                    EventBus.Publish(new OnlineAuthChangedEvent(false, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
                    onDone?.Invoke(ok);
                });
            }
            else
            {
                EventBus.Publish(new OnlineAuthChangedEvent(false, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
                onDone?.Invoke(true);
            }
        }

        public void MarkLocalSimulationAuthenticated(string username)
        {
            string clean = string.IsNullOrWhiteSpace(username) ? "CivilBuilder" : username.Trim();
            CurrentProfile.playerId = $"sim_{clean.ToLowerInvariant().Replace(" ", "_")}";
            CurrentProfile.username = clean;
            CurrentProfile.displayName = clean;
            CurrentProfile.presenceState = OnlinePresenceStatus.Online;
            IsAuthenticated = true;
            ActiveAuthMethod = "simulation";
            LastAuthMessage = "Local simulation session active";
            SaveAuthPreferences();
            EventBus.Publish(new OnlineAuthChangedEvent(true, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
        }

        private void ApplyAuthenticatedProfile(AuthLoginResponse resp, string method, string email, WorkerProfession profession)
        {
            IsAuthenticated = true;
            ActiveAuthMethod = method;
            _saveData.authProvider = method;
            if (!string.IsNullOrEmpty(email)) _saveData.lastAccountEmail = email;
            if (apiClient != null) _saveData.serverBaseUrl = apiClient.BaseUrl;

            CurrentProfile.playerId = resp.playerId;
            CurrentProfile.username = resp.username;
            if (string.IsNullOrWhiteSpace(CurrentProfile.displayName) || CurrentProfile.displayName == "CivilBuilder")
                CurrentProfile.displayName = resp.username;
            CurrentProfile.primaryProfession = profession;
            CurrentProfile.xp = resp.xp;
            CurrentProfile.level = EconomyMath.CalculateWorkerLevel(resp.xp);
            CurrentProfile.presenceState = OnlinePresenceStatus.Online;
            CurrentProfile.lastHeartbeatUtc = DateTime.UtcNow.ToString("O");

            LastAuthMessage = $"Signed in ({method})";
            SaveAuthPreferences();
            EventBus.Publish(new OnlineAuthChangedEvent(true, CurrentProfile.playerId, CurrentProfile.displayName, LastAuthMessage));
        }

        [Serializable]
        private sealed class ProfilePatchDto
        {
            public string displayName;
            public string companyName;
            public string primaryProfession;
            public string bio;
            public bool isPublicProfile;
        }
    }
}
