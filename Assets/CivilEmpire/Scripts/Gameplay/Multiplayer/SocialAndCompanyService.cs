using System;
using System.Collections.Generic;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    /// <summary>
    /// Phase 11F Social, Friends, Blocking, Companies, Real-Time Chat & Notifications coordinator.
    /// Reuses MultiplayerManager, BackendApiClient, OnlineAuthService, CoopConstructionManager, and Socket.IO transport
    /// without duplicating profiles, wallets, or authentication.
    /// </summary>
    public sealed class SocialAndCompanyService : MonoBehaviour
    {
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private OnlineAuthService authService;
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private CoopConstructionManager coopManager;

        private readonly List<PlayerSearchEntryDto> _searchResults = new();
        private readonly List<FriendSummaryDto> _friends = new();
        private readonly List<FriendRequestDto> _incomingRequests = new();
        private readonly List<FriendRequestDto> _outgoingRequests = new();
        private readonly List<BlockedPlayerDto> _blockedPlayers = new();

        private ConstructionCompanyDto _myCompany;
        private string _myCompanyRole = string.Empty;
        private readonly List<CompanyMemberDto> _companyMembers = new();
        private readonly List<CompanyInvitationDto> _incomingCompanyInvites = new();
        private readonly List<CompanyInvitationDto> _outgoingCompanyInvites = new();

        private readonly List<ChatMessageDto> _activeChatMessages = new();
        private readonly List<NotificationDto> _notifications = new();
        private readonly List<float> _simChatTimestamps = new();

        private IMultiplayerProvider _boundProvider;

        public bool IsLiveBackendMode =>
            multiplayer != null && !multiplayer.IsSimulatedSession && apiClient != null && apiClient.HasAuthToken;

        public bool IsSimulatedSandbox => !IsLiveBackendMode;
        public bool IsLoading { get; private set; }
        public string ActiveChatChannelType { get; private set; } = "Private";
        public string ActiveChatTargetId { get; private set; } = string.Empty;
        public int ActiveChatUnreadCount { get; private set; }
        public int UnreadNotificationCount { get; private set; }
        public string LastStatusMessage { get; private set; } = string.Empty;

        public IReadOnlyList<PlayerSearchEntryDto> SearchResults => _searchResults;
        public IReadOnlyList<FriendSummaryDto> Friends => _friends;
        public IReadOnlyList<FriendRequestDto> IncomingFriendRequests => _incomingRequests;
        public IReadOnlyList<FriendRequestDto> OutgoingFriendRequests => _outgoingRequests;
        public IReadOnlyList<BlockedPlayerDto> BlockedPlayers => _blockedPlayers;

        public ConstructionCompanyDto MyCompany => _myCompany;
        public string MyCompanyRole => _myCompanyRole;
        public IReadOnlyList<CompanyMemberDto> CompanyMembers => _companyMembers;
        public IReadOnlyList<CompanyInvitationDto> IncomingCompanyInvitations => _incomingCompanyInvites;
        public IReadOnlyList<CompanyInvitationDto> OutgoingCompanyInvitations => _outgoingCompanyInvites;

        public IReadOnlyList<ChatMessageDto> ActiveChatMessages => _activeChatMessages;
        public IReadOnlyList<NotificationDto> Notifications => _notifications;

        public string LocalPlayerId
        {
            get
            {
                if (IsLiveBackendMode && apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                if (authService != null && !string.IsNullOrEmpty(authService.CurrentProfile.playerId))
                    return authService.CurrentProfile.playerId;
                return "local-player";
            }
        }

        public string LocalPlayerName
        {
            get
            {
                if (authService != null && !string.IsNullOrWhiteSpace(authService.CurrentProfile.displayName))
                    return authService.CurrentProfile.displayName;
                return economy != null ? economy.CompanyName : "CivilBuilder";
            }
        }

        private void Awake() => ResolveDependencies();

        private void OnEnable()
        {
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            EventBus.Subscribe<OnlineHiringNotificationEvent>(OnHiringNotifBridge);
            EventBus.Subscribe<PlayerTradingNotificationEvent>(OnTradingNotifBridge);
            EventBus.Subscribe<CoopProjectActivityEvent>(OnCoopActivityNotifBridge);
            EventBus.Subscribe<ConstructionStageUpdatedEvent>(OnConstructionMilestoneBridge);
            BindProviderEvents();
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            EventBus.Unsubscribe<OnlineHiringNotificationEvent>(OnHiringNotifBridge);
            EventBus.Unsubscribe<PlayerTradingNotificationEvent>(OnTradingNotifBridge);
            EventBus.Unsubscribe<CoopProjectActivityEvent>(OnCoopActivityNotifBridge);
            EventBus.Unsubscribe<ConstructionStageUpdatedEvent>(OnConstructionMilestoneBridge);
            UnbindProviderEvents();
        }

        public void ConfigureForTests(
            MultiplayerManager mp,
            BackendApiClient api,
            OnlineAuthService auth,
            PlayerEconomyManager econ,
            CoopConstructionManager coop)
        {
            multiplayer = mp;
            apiClient = api;
            authService = auth;
            economy = econ;
            coopManager = coop;
            ClearAllState();
            BindProviderEvents();
        }

        private void ClearAllState()
        {
            _searchResults.Clear();
            _friends.Clear();
            _incomingRequests.Clear();
            _outgoingRequests.Clear();
            _blockedPlayers.Clear();
            _myCompany = null;
            _myCompanyRole = string.Empty;
            _companyMembers.Clear();
            _incomingCompanyInvites.Clear();
            _outgoingCompanyInvites.Clear();
            _activeChatMessages.Clear();
            _notifications.Clear();
            UnreadNotificationCount = 0;
            ActiveChatUnreadCount = 0;
        }

        private void ResolveDependencies()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (coopManager == null) coopManager = FindAnyObjectByType<CoopConstructionManager>();
        }

        public void SeedSimulatedSocialState()
        {
            if (_searchResults.Exists(x => x.isSimulated)) return;
            _searchResults.Add(new PlayerSearchEntryDto
            {
                playerId = "sim-peer-aria",
                username = "AriaStruct",
                displayName = "[SIM] Aria Structural",
                companyName = "Apex Towers Ltd",
                primaryProfession = "CivilEngineer",
                level = 6,
                presenceState = "Online",
                isSimulated = true
            });
            _searchResults.Add(new PlayerSearchEntryDto
            {
                playerId = "sim-peer-marcus",
                username = "MarcusMason",
                displayName = "[SIM] Marcus Masonry",
                companyName = "Metro Contractors",
                primaryProfession = "Mason",
                level = 4,
                presenceState = "InSession",
                activeRoomId = "CivilCity-Global-01",
                isSimulated = true
            });

            if (_friends.Count == 0)
            {
                _friends.Add(new FriendSummaryDto
                {
                    playerId = "sim-friend-elena",
                    username = "ElenaCrane",
                    displayName = "[SIM] Elena Crane",
                    profession = "SiteSupervisor",
                    level = 8,
                    presenceState = "InSession",
                    activeRoomId = "CivilCity-Global-01",
                    isSimulated = true
                });
            }

            if (_notifications.Count == 0)
            {
                PushSimulatedNotification("Friend", "[SIM] Welcome to Social Hub",
                    "Local simulation peers are available for offline UI verification.", "Friends", "sim-friend-elena");
            }
        }

        public void RefreshAll(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            BindProviderEvents();
            if (!IsLiveBackendMode)
            {
                SeedSimulatedSocialState();
                LastStatusMessage = $"[SIMULATED SANDBOX] {_friends.Count} friends, {UnreadNotificationCount} unread alerts.";
                EventBus.Publish(new SocialDataUpdatedEvent(LastStatusMessage));
                onDone?.Invoke(true, LastStatusMessage);
                return;
            }

            // Never leak simulated entries into Live Backend mode!
            _searchResults.RemoveAll(x => x.isSimulated);
            _friends.RemoveAll(x => x.isSimulated);
            _incomingRequests.RemoveAll(x => x.isSimulated);
            _outgoingRequests.RemoveAll(x => x.isSimulated);
            if (_myCompany != null && _myCompany.isSimulated) _myCompany = null;
            _companyMembers.RemoveAll(x => x.isSimulated);
            _activeChatMessages.RemoveAll(x => x.isSimulated);
            _notifications.RemoveAll(x => x.isSimulated);

            IsLoading = true;
            RefreshFriends((okF, msgF) =>
            {
                RefreshCompany((okC, msgC) =>
                {
                    RefreshNotifications((okN, msgN) =>
                    {
                        if (!string.IsNullOrEmpty(ActiveChatTargetId))
                        {
                            FetchChatHistory(ActiveChatChannelType, ActiveChatTargetId, null);
                        }
                        IsLoading = false;
                        LastStatusMessage = $"[LIVE BACKEND] Synced friends ({_friends.Count}), company ({(_myCompany != null ? _myCompany.name : "None")}), alerts ({UnreadNotificationCount}).";
                        onDone?.Invoke(okF || okC || okN, LastStatusMessage);
                    });
                });
            });
        }

        // ===== FRIENDS & BLOCKING =====

        public void SearchPlayers(string query, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.GetJson($"/social/search?q={Uri.EscapeDataString(query ?? string.Empty)}", (ok, json) =>
                {
                    if (ok && !string.IsNullOrEmpty(json))
                    {
                        var w = JsonUtility.FromJson<PlayerSearchWrapper>(json);
                        _searchResults.Clear();
                        if (w?.players != null) _searchResults.AddRange(w.players);
                    }
                    EventBus.Publish(new SocialDataUpdatedEvent("Search updated"));
                    onDone?.Invoke(ok, ok ? $"Found {_searchResults.Count} player(s)." : ExtractErr(json, "Search failed."));
                });
                return;
            }

            SeedSimulatedSocialState();
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Player search"));
            onDone?.Invoke(true, $"[SIM] {_searchResults.Count} player(s) found.");
        }

        public void RefreshFriends(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (!IsLiveBackendMode)
            {
                SeedSimulatedSocialState();
                onDone?.Invoke(true, $"[SIM] {_friends.Count} friends.");
                return;
            }
            apiClient.GetJson("/social/friends", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var ov = JsonUtility.FromJson<FriendsOverviewDto>(json);
                    if (ov != null)
                    {
                        _friends.Clear();
                        if (ov.friends != null) _friends.AddRange(ov.friends);
                        _incomingRequests.Clear();
                        if (ov.incomingRequests != null) _incomingRequests.AddRange(ov.incomingRequests);
                        _outgoingRequests.Clear();
                        if (ov.outgoingRequests != null) _outgoingRequests.AddRange(ov.outgoingRequests);
                        _blockedPlayers.Clear();
                        if (ov.blocked != null) _blockedPlayers.AddRange(ov.blocked);
                    }
                }
                EventBus.Publish(new SocialDataUpdatedEvent("Friends updated"));
                onDone?.Invoke(ok, ok ? $"Loaded {_friends.Count} friends." : ExtractErr(json, "Failed to load friends."));
            });
        }

        public void SendFriendRequest(string targetPlayerId, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/social/friends/request", $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\"}}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, "Friend request sent."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Friend request failed."));
                }, false);
                return;
            }

            if (string.IsNullOrWhiteSpace(targetPlayerId) || targetPlayerId == LocalPlayerId)
            {
                onDone?.Invoke(false, "Cannot send friend request to yourself.");
                return;
            }
            if (_blockedPlayers.Exists(b => b.playerId == targetPlayerId))
            {
                onDone?.Invoke(false, "Player is blocked.");
                return;
            }
            if (_friends.Exists(f => f.playerId == targetPlayerId) ||
                _outgoingRequests.Exists(r => r.recipientId == targetPlayerId && r.status == "Pending"))
            {
                onDone?.Invoke(false, "Already friends or request pending.");
                return;
            }

            var peer = _searchResults.Find(p => p.playerId == targetPlayerId);
            var req = new FriendRequestDto
            {
                requestId = $"SIM-FRQ-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                requesterId = LocalPlayerId,
                requesterName = LocalPlayerName,
                recipientId = targetPlayerId,
                recipientName = peer != null ? peer.displayName : targetPlayerId,
                status = "Pending",
                isSimulated = true
            };
            _outgoingRequests.Add(req);
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Friend request sent"));
            onDone?.Invoke(true, $"[SIM] Sent friend request to {req.recipientName}.");
        }

        public void RespondFriendRequest(string requestId, bool accept, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/social/friends/requests/{requestId}/respond", $"{{\"accept\":{(accept ? "true" : "false")}}}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, accept ? "Friend added." : "Request rejected."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Respond failed."));
                }, false);
                return;
            }

            var req = _incomingRequests.Find(r => r.requestId == requestId);
            if (req == null) { onDone?.Invoke(false, "Request not found."); return; }
            _incomingRequests.Remove(req);
            if (accept)
            {
                _friends.Add(new FriendSummaryDto
                {
                    playerId = req.requesterId,
                    username = req.requesterName,
                    displayName = req.requesterName,
                    profession = "Builder",
                    level = 3,
                    presenceState = "Online",
                    isSimulated = true
                });
            }
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Friend response processed"));
            onDone?.Invoke(true, accept ? $"[SIM] Added {req.requesterName} to friends." : "[SIM] Request rejected.");
        }

        public void CancelFriendRequest(string requestId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/social/friends/requests/{requestId}/cancel", "{}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, "Request cancelled."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Cancel failed."));
                }, false);
                return;
            }
            _outgoingRequests.RemoveAll(r => r.requestId == requestId);
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Cancelled request"));
            onDone?.Invoke(true, "[SIM] Request cancelled.");
        }

        public void RemoveFriend(string friendId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/social/friends/{friendId}/remove", "{}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, "Friend removed."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Remove failed."));
                }, false);
                return;
            }
            _friends.RemoveAll(f => f.playerId == friendId);
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Friend removed"));
            onDone?.Invoke(true, "[SIM] Friend removed.");
        }

        public void BlockPlayer(string targetPlayerId, string reason = "Blocked by player", Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/social/block", $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\",\"reason\":\"{Escape(reason)}\"}}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, "Player blocked."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Block failed."));
                }, false);
                return;
            }
            if (targetPlayerId == LocalPlayerId) { onDone?.Invoke(false, "Cannot block yourself."); return; }
            _friends.RemoveAll(f => f.playerId == targetPlayerId);
            _incomingRequests.RemoveAll(r => r.requesterId == targetPlayerId);
            _outgoingRequests.RemoveAll(r => r.recipientId == targetPlayerId);
            if (!_blockedPlayers.Exists(b => b.playerId == targetPlayerId))
                _blockedPlayers.Add(new BlockedPlayerDto { playerId = targetPlayerId, displayName = targetPlayerId, reason = reason });
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Player blocked"));
            onDone?.Invoke(true, $"[SIM] Blocked {targetPlayerId}.");
        }

        public void UnblockPlayer(string targetPlayerId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/social/unblock", $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\"}}", (ok, resp) =>
                {
                    if (ok) RefreshFriends((_, __) => onDone?.Invoke(true, "Player unblocked."));
                    else onDone?.Invoke(false, ExtractErr(resp, "Unblock failed."));
                }, false);
                return;
            }
            _blockedPlayers.RemoveAll(b => b.playerId == targetPlayerId);
            EventBus.Publish(new SocialDataUpdatedEvent("[SIM] Unblocked"));
            onDone?.Invoke(true, $"[SIM] Unblocked {targetPlayerId}.");
        }

        public void InviteFriendToActivity(string targetPlayerId, string inviteType, string targetId, string role = "Worker", Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string body = $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\",\"inviteType\":\"{Escape(inviteType)}\",\"targetId\":\"{Escape(targetId)}\",\"role\":\"{Escape(role)}\"}}";
                apiClient.PostAction("/social/invite", body, (ok, resp) => onDone?.Invoke(ok, ok ? $"Invited friend to {inviteType}." : ExtractErr(resp, "Invite failed.")), false);
                return;
            }
            PushSimulatedNotification("Project", $"[SIM] Sent {inviteType} Invite", $"Invited {targetPlayerId} to {targetId}.", inviteType == "CoopProject" ? "CoopProjects" : "SessionBrowser", targetId);
            onDone?.Invoke(true, $"[SIM] Sent {inviteType} invite.");
        }

        // ===== COMPANIES =====

        public void RefreshCompany(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, _myCompany != null ? $"[SIM] {_myCompany.name}" : "[SIM] No company");
                return;
            }
            apiClient.GetJson("/companies/me", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var d = JsonUtility.FromJson<CompanyDashboardDto>(json);
                    ApplyCompanyDashboard(d);
                }
                EventBus.Publish(new CompanyDataUpdatedEvent("Company refreshed"));
                onDone?.Invoke(ok, ok ? "Company loaded." : ExtractErr(json, "Failed to load company."));
            });
        }

        public void CreateCompany(string companyName, string logoCode, string specialization, string description, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (string.IsNullOrWhiteSpace(companyName) || companyName.Trim().Length < 3)
            {
                onDone?.Invoke(false, "Company name must be at least 3 characters.");
                return;
            }
            if (IsLiveBackendMode)
            {
                string body = $"{{\"name\":\"{Escape(companyName)}\",\"logoCode\":\"{Escape(logoCode)}\",\"specialization\":\"{Escape(specialization)}\",\"description\":\"{Escape(description)}\"}}";
                apiClient.PostAction("/companies", body, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        ApplyCompanyDashboard(JsonUtility.FromJson<CompanyDashboardDto>(resp));
                        SubscribeCompanySocket();
                        EventBus.Publish(new CompanyDataUpdatedEvent($"Created {_myCompany?.name}"));
                        onDone?.Invoke(true, $"Created company '{_myCompany?.name}'.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Company creation failed."));
                }, false);
                return;
            }

            if (_myCompany != null) { onDone?.Invoke(false, "Already in a company."); return; }
            _myCompany = new ConstructionCompanyDto
            {
                companyId = $"SIM-CMP-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                name = companyName.Trim(),
                logoCode = string.IsNullOrWhiteSpace(logoCode) ? "CIV-SIM" : logoCode.Trim(),
                specialization = string.IsNullOrWhiteSpace(specialization) ? "Commercial" : specialization.Trim(),
                description = description ?? string.Empty,
                ownerId = LocalPlayerId,
                ownerName = LocalPlayerName,
                reputationScore = 5.0f,
                isSimulated = true
            };
            _myCompanyRole = "Owner";
            _companyMembers.Clear();
            _companyMembers.Add(new CompanyMemberDto
            {
                id = $"{_myCompany.companyId}:{LocalPlayerId}",
                companyId = _myCompany.companyId,
                playerId = LocalPlayerId,
                username = LocalPlayerName,
                role = "Owner",
                presenceState = "Online",
                isSimulated = true
            });
            EventBus.Publish(new CompanyDataUpdatedEvent($"[SIM] Created {_myCompany.name}"));
            onDone?.Invoke(true, $"[SIM] Created '{_myCompany.name}'.");
        }

        public void InviteToCompany(string targetPlayerId, string proposedRole = "Worker", Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "Join or create a company first."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/{_myCompany.companyId}/invite",
                    $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\",\"proposedRole\":\"{Escape(proposedRole)}\"}}", (ok, resp) =>
                    {
                        if (ok) RefreshCompany((_, __) => onDone?.Invoke(true, "Company invitation sent."));
                        else onDone?.Invoke(false, ExtractErr(resp, "Invitation failed."));
                    }, false);
                return;
            }
            if (_myCompanyRole != "Owner" && _myCompanyRole != "Director" && _myCompanyRole != "Manager")
            {
                onDone?.Invoke(false, "Forbidden: company management role required.");
                return;
            }
            var inv = new CompanyInvitationDto
            {
                invitationId = $"SIM-CINV-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                companyId = _myCompany.companyId,
                companyName = _myCompany.name,
                inviterId = LocalPlayerId,
                inviterName = LocalPlayerName,
                inviteeId = targetPlayerId,
                inviteeName = targetPlayerId,
                proposedRole = proposedRole,
                status = "Pending",
                isSimulated = true
            };
            _outgoingCompanyInvites.Add(inv);
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Company invite sent"));
            onDone?.Invoke(true, $"[SIM] Invited {targetPlayerId} as {proposedRole}.");
        }

        public void RespondCompanyInvitation(string invitationId, bool accept, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/invitations/{invitationId}/respond", $"{{\"accept\":{(accept ? "true" : "false")}}}", (ok, resp) =>
                {
                    if (ok) RefreshCompany((_, __) => { SubscribeCompanySocket(); onDone?.Invoke(true, accept ? "Joined company." : "Declined invite."); });
                    else onDone?.Invoke(false, ExtractErr(resp, "Response failed."));
                }, false);
                return;
            }
            var inv = _incomingCompanyInvites.Find(i => i.invitationId == invitationId);
            if (inv == null) { onDone?.Invoke(false, "Invitation not found."); return; }
            _incomingCompanyInvites.Remove(inv);
            if (accept)
            {
                _myCompany = new ConstructionCompanyDto { companyId = inv.companyId, name = inv.companyName, ownerId = inv.inviterId, ownerName = inv.inviterName, isSimulated = true };
                _myCompanyRole = inv.proposedRole;
                _companyMembers.Clear();
                _companyMembers.Add(new CompanyMemberDto { playerId = LocalPlayerId, username = LocalPlayerName, role = inv.proposedRole, companyId = inv.companyId, isSimulated = true });
            }
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Responded to company invite"));
            onDone?.Invoke(true, accept ? $"[SIM] Joined {inv.companyName}." : "[SIM] Declined.");
        }

        public void ChangeMemberRole(string targetPlayerId, string newRole, Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "No active company."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/{_myCompany.companyId}/members/{targetPlayerId}/role", $"{{\"role\":\"{Escape(newRole)}\"}}", (ok, resp) =>
                {
                    if (ok) { ApplyCompanyDashboard(JsonUtility.FromJson<CompanyDashboardDto>(resp)); onDone?.Invoke(true, $"Role updated to {newRole}."); }
                    else onDone?.Invoke(false, ExtractErr(resp, "Role update failed."));
                }, false);
                return;
            }
            if (_myCompanyRole != "Owner" && _myCompanyRole != "Director") { onDone?.Invoke(false, "Forbidden."); return; }
            var m = _companyMembers.Find(x => x.playerId == targetPlayerId);
            if (m == null || m.role == "Owner") { onDone?.Invoke(false, "Invalid member target."); return; }
            m.role = newRole;
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Role changed"));
            onDone?.Invoke(true, $"[SIM] Updated {m.username} -> {newRole}.");
        }

        public void RemoveMember(string targetPlayerId, Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "No active company."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/{_myCompany.companyId}/members/{targetPlayerId}/remove", "{}", (ok, resp) =>
                {
                    if (ok) { ApplyCompanyDashboard(JsonUtility.FromJson<CompanyDashboardDto>(resp)); onDone?.Invoke(true, "Member removed."); }
                    else onDone?.Invoke(false, ExtractErr(resp, "Remove failed."));
                }, false);
                return;
            }
            if (_myCompanyRole != "Owner" && _myCompanyRole != "Director") { onDone?.Invoke(false, "Forbidden."); return; }
            _companyMembers.RemoveAll(m => m.playerId == targetPlayerId && m.role != "Owner");
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Member removed"));
            onDone?.Invoke(true, "[SIM] Member removed.");
        }

        public void TransferOwnership(string targetPlayerId, Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "No active company."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/{_myCompany.companyId}/transfer-ownership", $"{{\"targetPlayerId\":\"{Escape(targetPlayerId)}\"}}", (ok, resp) =>
                {
                    if (ok) { ApplyCompanyDashboard(JsonUtility.FromJson<CompanyDashboardDto>(resp)); onDone?.Invoke(true, "Ownership transferred."); }
                    else onDone?.Invoke(false, ExtractErr(resp, "Transfer failed."));
                }, false);
                return;
            }
            if (_myCompanyRole != "Owner") { onDone?.Invoke(false, "Only Owner can transfer ownership."); return; }
            var t = _companyMembers.Find(m => m.playerId == targetPlayerId);
            var selfM = _companyMembers.Find(m => m.playerId == LocalPlayerId);
            if (t == null) { onDone?.Invoke(false, "Target must be an active member."); return; }
            if (selfM != null) selfM.role = "Director";
            t.role = "Owner";
            _myCompany.ownerId = t.playerId;
            _myCompany.ownerName = t.username;
            _myCompanyRole = "Director";
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Ownership transferred"));
            onDone?.Invoke(true, $"[SIM] Transferred ownership to {t.username}.");
        }

        public void LeaveCompany(Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "No active company."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/companies/{_myCompany.companyId}/leave", "{}", (ok, resp) =>
                {
                    if (ok) { _myCompany = null; _myCompanyRole = string.Empty; _companyMembers.Clear(); EventBus.Publish(new CompanyDataUpdatedEvent("Left company")); onDone?.Invoke(true, "Left company."); }
                    else onDone?.Invoke(false, ExtractErr(resp, "Leave failed."));
                }, false);
                return;
            }
            if (_myCompanyRole == "Owner" && _companyMembers.Count > 1)
            {
                onDone?.Invoke(false, "Transfer ownership before leaving.");
                return;
            }
            _myCompany = null;
            _myCompanyRole = string.Empty;
            _companyMembers.Clear();
            EventBus.Publish(new CompanyDataUpdatedEvent("[SIM] Left company"));
            onDone?.Invoke(true, "[SIM] Left company.");
        }

        public void AssignMemberToCoopProject(string projectId, string targetPlayerId, string coopRole = "Engineer", Action<bool, string> onDone = null)
        {
            if (_myCompany == null) { onDone?.Invoke(false, "No active company."); return; }
            if (IsLiveBackendMode)
            {
                string body = $"{{\"projectId\":\"{Escape(projectId)}\",\"targetPlayerId\":\"{Escape(targetPlayerId)}\",\"coopRole\":\"{Escape(coopRole)}\"}}";
                apiClient.PostAction($"/companies/{_myCompany.companyId}/assign-project", body, (ok, resp) =>
                {
                    onDone?.Invoke(ok, ok ? $"Assigned member to project {projectId}." : ExtractErr(resp, "Assignment failed."));
                }, false);
                return;
            }
            if (coopManager == null) { onDone?.Invoke(false, "CoopConstructionManager unavailable."); return; }
            Enum.TryParse<CoopProjectRole>(coopRole, true, out var parsed);
            coopManager.InviteMember(projectId, targetPlayerId, targetPlayerId, parsed, "Assigned via Company", (ok, msg) =>
            {
                onDone?.Invoke(ok, msg);
            });
        }

        // ===== REAL-TIME CHAT =====

        public void SelectAndLoadChat(string channelType, string targetId, Action<bool, string> onDone = null)
        {
            ActiveChatChannelType = channelType;
            ActiveChatTargetId = targetId ?? string.Empty;
            FetchChatHistory(channelType, targetId, onDone);
        }

        public void FetchChatHistory(string channelType, string targetId, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            if (string.IsNullOrWhiteSpace(targetId))
            {
                _activeChatMessages.Clear();
                onDone?.Invoke(false, "Select a chat channel or recipient.");
                return;
            }

            if (IsLiveBackendMode)
            {
                apiClient.GetJson($"/chat/{Uri.EscapeDataString(channelType)}/{Uri.EscapeDataString(targetId)}/messages?limit=40&offset=0", (ok, json) =>
                {
                    if (ok && !string.IsNullOrEmpty(json))
                    {
                        var dto = JsonUtility.FromJson<ChatHistoryDto>(json);
                        if (dto?.messages != null)
                        {
                            _activeChatMessages.Clear();
                            _activeChatMessages.AddRange(dto.messages);
                            ActiveChatUnreadCount = dto.unreadCount;
                        }
                    }
                    EventBus.Publish(new ChatMessageUpdatedEvent(targetId, "History loaded"));
                    onDone?.Invoke(ok, ok ? $"Loaded {_activeChatMessages.Count} messages." : ExtractErr(json, "History blocked."));
                });
                return;
            }

            // Simulated sandbox check: verify block & channel rules identically!
            if (channelType == "Private" && _blockedPlayers.Exists(b => b.playerId == targetId))
            {
                _activeChatMessages.Clear();
                onDone?.Invoke(false, "Chat disabled: player is blocked.");
                return;
            }
            EventBus.Publish(new ChatMessageUpdatedEvent(targetId, "[SIM] History loaded"));
            onDone?.Invoke(true, $"[SIM] {_activeChatMessages.Count} messages.");
        }

        public void SendChatMessage(string channelType, string targetId, string content, Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            string clean = (content ?? string.Empty).Trim();
            if (clean.Length < 1 || clean.Length > 500)
            {
                onDone?.Invoke(false, "Message must be 1..500 characters.");
                return;
            }

            if (IsLiveBackendMode)
            {
                string body = $"{{\"channelType\":\"{Escape(channelType)}\",\"targetId\":\"{Escape(targetId)}\",\"content\":\"{Escape(clean)}\"}}";
                apiClient.PostAction("/chat/send", body, (ok, resp) =>
                {
                    if (ok && !string.IsNullOrEmpty(resp))
                    {
                        var msg = JsonUtility.FromJson<ChatMessageDto>(resp);
                        if (msg != null && !string.IsNullOrEmpty(msg.messageId))
                        {
                            AppendUniqueChatMessage(msg);
                            EventBus.Publish(new ChatMessageUpdatedEvent(msg.channelId, msg.content));
                            onDone?.Invoke(true, "Message sent.");
                            return;
                        }
                    }
                    onDone?.Invoke(false, ExtractErr(resp, "Message rejected."));
                }, false);
                return;
            }

            float now = Time.realtimeSinceStartup;
            _simChatTimestamps.RemoveAll(t => now - t > 10f);
            if (_simChatTimestamps.Count >= 12)
            {
                onDone?.Invoke(false, "Rate limit exceeded (max 12 messages / 10s).");
                return;
            }
            if (channelType == "Private" && _blockedPlayers.Exists(b => b.playerId == targetId))
            {
                onDone?.Invoke(false, "Cannot message a blocked player.");
                return;
            }
            if (channelType == "Company" && (_myCompany == null || _myCompany.companyId != targetId))
            {
                onDone?.Invoke(false, "Not a member of this company.");
                return;
            }

            _simChatTimestamps.Add(now);
            var simMsg = new ChatMessageDto
            {
                messageId = $"SIM-MSG-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                channelType = channelType,
                channelId = targetId,
                senderId = LocalPlayerId,
                senderName = LocalPlayerName,
                recipientId = channelType == "Private" ? targetId : null,
                content = clean,
                deliveryStatus = "Delivered",
                createdAt = DateTime.UtcNow.ToString("o"),
                isSimulated = true
            };
            AppendUniqueChatMessage(simMsg);
            EventBus.Publish(new ChatMessageUpdatedEvent(targetId, clean));
            onDone?.Invoke(true, "[SIM] Message delivered.");
        }

        public void MarkActiveChatRead(Action<bool, string> onDone = null)
        {
            if (string.IsNullOrEmpty(ActiveChatTargetId)) { onDone?.Invoke(false, "No active chat."); return; }
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/chat/read", $"{{\"channelType\":\"{Escape(ActiveChatChannelType)}\",\"targetId\":\"{Escape(ActiveChatTargetId)}\"}}", (ok, _) =>
                {
                    if (ok) ActiveChatUnreadCount = 0;
                    EventBus.Publish(new ChatMessageUpdatedEvent(ActiveChatTargetId, "Marked read"));
                    onDone?.Invoke(ok, ok ? "Marked read." : "Failed.");
                }, false);
                return;
            }
            ActiveChatUnreadCount = 0;
            EventBus.Publish(new ChatMessageUpdatedEvent(ActiveChatTargetId, "[SIM] Marked read"));
            onDone?.Invoke(true, "[SIM] Marked read.");
        }

        public void ReportMessage(string messageId, string reason, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/chat/report", $"{{\"messageId\":\"{Escape(messageId)}\",\"reason\":\"{Escape(reason)}\"}}", (ok, resp) =>
                {
                    onDone?.Invoke(ok, ok ? "Report logged." : ExtractErr(resp, "Report failed."));
                }, false);
                return;
            }
            PushSimulatedNotification("Chat", "[SIM] Message Reported", $"Reported {messageId}: {reason}", "Notifications", messageId);
            onDone?.Invoke(true, "[SIM] Report submitted.");
        }

        // ===== NOTIFICATIONS =====

        public void RefreshNotifications(Action<bool, string> onDone = null)
        {
            if (!IsLiveBackendMode)
            {
                SeedSimulatedSocialState();
                RecomputeSimUnread();
                EventBus.Publish(new NotificationsUpdatedEvent(UnreadNotificationCount, LastStatusMessage));
                onDone?.Invoke(true, $"[SIM] {UnreadNotificationCount} unread notifications.");
                return;
            }

            apiClient.GetJson("/notifications?limit=50", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var dto = JsonUtility.FromJson<NotificationsListDto>(json);
                    if (dto?.notifications != null)
                    {
                        _notifications.Clear();
                        _notifications.AddRange(dto.notifications);
                        UnreadNotificationCount = dto.unreadCount;
                    }
                }
                EventBus.Publish(new NotificationsUpdatedEvent(UnreadNotificationCount, "Synced"));
                onDone?.Invoke(ok, ok ? $"{UnreadNotificationCount} unread." : ExtractErr(json, "Failed."));
            });
        }

        public void MarkNotificationRead(string notificationId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/notifications/{notificationId}/read", "{}", (ok, _) =>
                {
                    if (ok) RefreshNotifications((_, __) => onDone?.Invoke(true, "Marked read."));
                    else onDone?.Invoke(false, "Failed.");
                }, false);
                return;
            }
            var n = _notifications.Find(x => x.notificationId == notificationId);
            if (n != null) n.isRead = true;
            RecomputeSimUnread();
            EventBus.Publish(new NotificationsUpdatedEvent(UnreadNotificationCount, n?.title ?? string.Empty));
            onDone?.Invoke(true, "[SIM] Read.");
        }

        public void MarkAllNotificationsRead(Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction("/notifications/read-all", "{}", (ok, _) =>
                {
                    if (ok)
                    {
                        foreach (var n in _notifications) n.isRead = true;
                        UnreadNotificationCount = 0;
                        EventBus.Publish(new NotificationsUpdatedEvent(0, "All read"));
                    }
                    onDone?.Invoke(ok, ok ? "All marked read." : "Failed.");
                }, false);
                return;
            }
            foreach (var n in _notifications) n.isRead = true;
            UnreadNotificationCount = 0;
            EventBus.Publish(new NotificationsUpdatedEvent(0, "All read"));
            onDone?.Invoke(true, "[SIM] All marked read.");
        }

        // ===== SOCKET & EVENTBUS BRIDGES =====

        private void OnSessionChanged(MultiplayerSessionChangedEvent _)
        {
            BindProviderEvents();
            if (IsLiveBackendMode) RefreshAll();
        }

        private void OnHiringNotifBridge(OnlineHiringNotificationEvent e)
        {
            if (!IsLiveBackendMode) PushSimulatedNotification("Labour", "Labour Marketplace", e.Message, "Workers");
        }

        private void OnTradingNotifBridge(PlayerTradingNotificationEvent e)
        {
            if (!IsLiveBackendMode) PushSimulatedNotification("Trading", "Player Trading", e.Message, "Trading");
        }

        private void OnCoopActivityNotifBridge(CoopProjectActivityEvent e)
        {
            if (!IsLiveBackendMode) PushSimulatedNotification("Project", "Co-op Project", e.Message, "CoopProjects");
        }

        private void OnConstructionMilestoneBridge(ConstructionStageUpdatedEvent e)
        {
            if (!IsLiveBackendMode)
                PushSimulatedNotification("Construction", $"Stage: {e.Stage}", $"Site {e.PlotId} reached {e.Stage}.", "Construction", e.PlotId);
        }

        public void ResetModeScopedState()
        {
            ClearAllState();
            ActiveChatTargetId = string.Empty;
            LastStatusMessage = IsLiveBackendMode ? "Switched to live mode — ready to sync." : "[SIMULATED SANDBOX] Offline sandbox active.";
            if (IsLiveBackendMode) RefreshAll();
            else SeedSimulatedSocialState();
            EventBus.Publish(new SocialDataUpdatedEvent(LastStatusMessage));
        }

        private void BindProviderEvents()
        {
            var provider = multiplayer != null ? multiplayer.ActiveProvider : null;
            if (_boundProvider == provider) return;
            UnbindProviderEvents();
            _boundProvider = provider;
            if (_boundProvider != null)
            {
                _boundProvider.OnCustomSocketEvent += HandleCustomSocketEvent;
                SubscribeCompanySocket();
            }
        }

        private void UnbindProviderEvents()
        {
            if (_boundProvider != null)
            {
                _boundProvider.OnCustomSocketEvent -= HandleCustomSocketEvent;
                _boundProvider = null;
            }
        }

        private void SubscribeCompanySocket()
        {
            if (IsLiveBackendMode && _myCompany != null && !string.IsNullOrEmpty(_myCompany.companyId))
            {
                multiplayer?.ActiveProvider?.SendSocketCustomEvent("subscribe_company", $"{{\"companyId\":\"{_myCompany.companyId}\"}}");
            }
        }

        private void HandleCustomSocketEvent(string evtName, string payloadJson)
        {
            if (string.IsNullOrEmpty(evtName)) return;
            if (evtName == "friend_updated")
            {
                RefreshFriends();
            }
            else if (evtName == "company_updated")
            {
                RefreshCompany();
            }
            else if (evtName == "chat_message_received")
            {
                try
                {
                    var msg = JsonUtility.FromJson<ChatMessageDto>(payloadJson);
                    if (msg != null && !string.IsNullOrEmpty(msg.messageId))
                    {
                        AppendUniqueChatMessage(msg);
                        if (msg.senderId != LocalPlayerId) ActiveChatUnreadCount++;
                        EventBus.Publish(new ChatMessageUpdatedEvent(msg.channelId, msg.content));
                    }
                }
                catch { }
            }
            else if (evtName == "notification_received")
            {
                try
                {
                    var n = JsonUtility.FromJson<NotificationDto>(payloadJson);
                    if (n != null && !string.IsNullOrEmpty(n.title))
                    {
                        if (string.IsNullOrEmpty(n.notificationId))
                            n.notificationId = $"LIVE-{Guid.NewGuid().ToString("N").Substring(0, 6)}";
                        _notifications.RemoveAll(x => x.notificationId == n.notificationId);
                        _notifications.Insert(0, n);
                        if (!n.isRead) UnreadNotificationCount++;
                        EventBus.Publish(new NotificationsUpdatedEvent(UnreadNotificationCount, n.title));
                    }
                }
                catch { }
            }
        }

        private void ApplyCompanyDashboard(CompanyDashboardDto d)
        {
            if (d == null) return;
            _myCompany = d.company != null && !string.IsNullOrEmpty(d.company.companyId) ? d.company : null;
            _myCompanyRole = d.myRole ?? string.Empty;
            _companyMembers.Clear();
            if (d.members != null) _companyMembers.AddRange(d.members);
            _incomingCompanyInvites.Clear();
            if (d.pendingInvitationsForMe != null) _incomingCompanyInvites.AddRange(d.pendingInvitationsForMe);
            _outgoingCompanyInvites.Clear();
            if (d.pendingOutgoingInvitations != null) _outgoingCompanyInvites.AddRange(d.pendingOutgoingInvitations);
            SubscribeCompanySocket();
        }

        private void AppendUniqueChatMessage(ChatMessageDto msg)
        {
            if (msg == null || string.IsNullOrEmpty(msg.messageId)) return;
            if (_activeChatMessages.Exists(m => m.messageId == msg.messageId)) return;
            _activeChatMessages.Add(msg);
        }

        private void PushSimulatedNotification(string category, string title, string message, string route, string refId = null)
        {
            _notifications.Insert(0, new NotificationDto
            {
                notificationId = $"SIM-NTF-{Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper()}",
                playerId = LocalPlayerId,
                category = category,
                title = title,
                message = message,
                targetRoute = route,
                referenceId = refId,
                isRead = false,
                createdAt = DateTime.UtcNow.ToString("o"),
                isSimulated = true
            });
            RecomputeSimUnread();
            EventBus.Publish(new NotificationsUpdatedEvent(UnreadNotificationCount, title));
        }

        private void RecomputeSimUnread()
        {
            int count = 0;
            for (int i = 0; i < _notifications.Count; i++)
            {
                if (!_notifications[i].isRead) count++;
            }
            UnreadNotificationCount = count;
        }

        private static string Escape(string s) => (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");

        private static string ExtractErr(string raw, string fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            int idx = raw.IndexOf("\"message\":\"", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int start = idx + 11;
                int end = raw.IndexOf('"', start);
                if (end > start) return raw.Substring(start, end - start);
            }
            return raw.Length > 140 ? raw.Substring(0, 140) : raw;
        }
    }
}
