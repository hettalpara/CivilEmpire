using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Phase 11A-11D Multiplayer Dashboard embedded inside CivilEmpireHUD.
    /// Provides Online Home, Auth & Profile, Session Browser, Co-op Projects (Phase 11D), and Settings.
    /// </summary>
    public sealed class MultiplayerSessionPanel
    {
        public enum MultiSubTab
        {
            OnlineHome,
            AuthProfile,
            SessionBrowser,
            CoopProjects,
            PlayerTrading,
            SocialCompanies,
            MultiSettings
        }

        private readonly MultiplayerManager _mp;
        private readonly OnlineAuthService _auth;
        private readonly BackendApiClient _api;
        private readonly PlayerEconomyManager _economy;
        private readonly LandManager _land;
        private readonly CoopConstructionManager _coop;
        private readonly CoopProjectDashboardView _coopView;
        private readonly PlayerTradingService _trading;
        private readonly PlayerTradingDashboardView _tradingView;
        private readonly SocialAndCompanyService _social;
        private readonly SocialCompanyDashboardView _socialView;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildParent;

        private MultiSubTab _subTab = MultiSubTab.OnlineHome;
        private string _roomSearch = string.Empty;
        private bool _includePrivateInSearch = true;
        private string _newRoomName = "Oakwood Co-op Builders";
        private bool _newRoomPrivate;
        private string _newRoomPasscode = "1234";
        private int _newRoomMaxPlayers = 8;
        private string _joinCodeAttempt = string.Empty;

        private string _loginEmail = string.Empty;
        private string _loginPassword = string.Empty;
        private string _guestUsername = "CivilBuilder";
        private string _editDisplayName = string.Empty;
        private string _editBio = string.Empty;
        private int _editProfessionIdx = 0;
        private bool _editPublicProfile = true;
        private string _serverUrlDraft = BackendApiClient.GetBuildDefaultApiUrl();

        public MultiSubTab ActiveSubTab => _subTab;
        public CoopProjectDashboardView CoopView => _coopView;
        public PlayerTradingDashboardView TradingView => _tradingView;
        public SocialCompanyDashboardView SocialView => _socialView;

        public MultiplayerSessionPanel(
            MultiplayerManager mp,
            OnlineAuthService auth,
            BackendApiClient api,
            PlayerEconomyManager economy,
            LandManager land,
            Action<string> setBanner,
            Action rebuildParent,
            CoopConstructionManager coop = null,
            PlayerTradingService trading = null,
            SocialAndCompanyService social = null)
        {
            _mp = mp;
            _auth = auth;
            _api = api;
            _economy = economy;
            _land = land;
            _coop = coop ?? UnityEngine.Object.FindAnyObjectByType<CoopConstructionManager>();
            _trading = trading ?? UnityEngine.Object.FindAnyObjectByType<PlayerTradingService>();
            _social = social ?? UnityEngine.Object.FindAnyObjectByType<SocialAndCompanyService>();
            _setBanner = setBanner;
            _rebuildParent = rebuildParent;
            var marketMgr = UnityEngine.Object.FindAnyObjectByType<MaterialsMarketManager>();
            var fleetMgr = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            _coopView = new CoopProjectDashboardView(
                _coop,
                _land,
                marketMgr,
                fleetMgr,
                UnityEngine.Object.FindAnyObjectByType<OnlineJobsMarketplaceService>(),
                _setBanner,
                _rebuildParent);
            _tradingView = new PlayerTradingDashboardView(
                _trading,
                marketMgr,
                fleetMgr,
                _setBanner,
                _rebuildParent);
            _socialView = new SocialCompanyDashboardView(
                _social,
                _mp,
                _coop,
                _setBanner,
                OpenSubTab,
                _rebuildParent);

            if (_auth != null && _auth.CurrentProfile != null)
            {
                _guestUsername = _auth.CurrentProfile.username;
                _editDisplayName = _auth.CurrentProfile.displayName;
                _editBio = _auth.CurrentProfile.bio;
                _editProfessionIdx = (int)_auth.CurrentProfile.primaryProfession;
                _editPublicProfile = _auth.CurrentProfile.isPublicProfile;
            }
            if (_api != null && !string.IsNullOrEmpty(_api.BaseUrl))
            {
                _serverUrlDraft = _api.BaseUrl;
            }
        }

        public void OpenSubTab(MultiSubTab tab)
        {
            _subTab = tab;
            _rebuildParent?.Invoke();
        }

        public void BuildUI(Transform contentRoot, Text headerText)
        {
            if (headerText != null)
                headerText.text = "MULTIPLAYER FOUNDATION (PHASE 11A) — AUTH, SESSIONS, ROOMS & PRESENCE";

            if (_mp == null)
            {
                UIBuilderHelper.CreateText("NoMp", contentRoot, "MultiplayerManager not initialized.", 16, Color.red);
                return;
            }

            _mp.EnsureProvidersInitialized();

            // Sub-tab navigation strip
            var strip = UIBuilderHelper.CreatePanel("MultiSubTabs", contentRoot, new Color(0.08f, 0.11f, 0.16f, 0.96f),
                new Vector2(0.01f, 0.89f), new Vector2(0.99f, 0.985f), Vector2.zero, Vector2.zero);
            var hlg = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6;
            hlg.padding = new RectOffset(6, 6, 4, 4);
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddSubBtn(strip, "Online Home", MultiSubTab.OnlineHome);
            AddSubBtn(strip, "Auth & Profile", MultiSubTab.AuthProfile);
            AddSubBtn(strip, $"Sessions ({_mp.BrowserRooms.Count})", MultiSubTab.SessionBrowser);
            int coopCount = _coop != null ? _coop.Projects.Count : 0;
            AddSubBtn(strip, $"Co-op Projects ({coopCount})", MultiSubTab.CoopProjects);
            AddSubBtn(strip, "Trading & Rentals", MultiSubTab.PlayerTrading);
            int unreadNotifs = _social != null ? _social.UnreadNotificationCount : 0;
            AddSubBtn(strip, unreadNotifs > 0 ? $"Social & Co. ({unreadNotifs})" : "Social & Co.", MultiSubTab.SocialCompanies);
            AddSubBtn(strip, "Multi Settings", MultiSubTab.MultiSettings);

            // Status strip
            var statusBar = UIBuilderHelper.CreatePanel("MultiStatusStrip", contentRoot, new Color(0.12f, 0.17f, 0.24f, 0.96f),
                new Vector2(0.01f, 0.81f), new Vector2(0.99f, 0.88f), Vector2.zero, Vector2.zero);
            string authTxt = _auth != null && _auth.IsAuthenticated ? $"Signed In: {_auth.CurrentProfile.displayName} ({_auth.ActiveAuthMethod})" : "Signed Out / Offline";
            string modeTag = _mp.IsSimulatedSession ? "SIMULATED" : (_mp.IsRealTimeSocketActive ? "WS+REST LIVE" : "REST ONLY");
            string roomTxt = _mp.ActiveRoom != null ? $"Room: {_mp.ActiveRoom.roomName} [{_mp.ActiveRoom.roomId}] ({_mp.RoomMembers.Count}/{_mp.ActiveRoom.maxPlayers})" : "No Active Room";
            string pingTxt = _mp.ConnectionPhase == NetworkConnectionPhase.Reconnecting
                ? "<color=#FBBF24>RECONNECTING...</color>"
                : $"Ping: {_mp.Telemetry.lastPingMs}ms";
            UIBuilderHelper.CreateText("StatusInfo", statusBar,
                $"Provider: <b>{_mp.ActiveProvider.ProviderDisplayName}</b> [{modeTag}]  |  Phase: <b>{_mp.ConnectionPhase}</b>  |  {pingTxt}  |  {authTxt}  |  {roomTxt}",
                12, new Color(0.86f, 0.94f, 1f), TextAnchor.MiddleLeft);

            var body = UIBuilderHelper.CreatePanel("MultiBody", contentRoot, new Color(0.09f, 0.12f, 0.17f, 0.65f),
                new Vector2(0.01f, 0.015f), new Vector2(0.99f, 0.795f), Vector2.zero, Vector2.zero);

            switch (_subTab)
            {
                case MultiSubTab.OnlineHome:
                    BuildOnlineHome(body);
                    break;
                case MultiSubTab.AuthProfile:
                    BuildAuthProfile(body);
                    break;
                case MultiSubTab.SessionBrowser:
                    BuildSessionBrowser(body);
                    break;
                case MultiSubTab.CoopProjects:
                    _coopView?.BuildCoopUI(body);
                    break;
                case MultiSubTab.PlayerTrading:
                    _tradingView?.BuildTradingUI(body);
                    break;
                case MultiSubTab.SocialCompanies:
                    _socialView?.BuildSocialUI(body);
                    break;
                case MultiSubTab.MultiSettings:
                    BuildMultiSettings(body);
                    break;
            }
        }

        private void AddSubBtn(Transform parent, string label, MultiSubTab tab)
        {
            bool active = _subTab == tab;
            var btn = UIBuilderHelper.CreateButton($"Sub_{tab}", parent, label,
                active ? new Color(0.16f, 0.50f, 0.72f) : new Color(0.18f, 0.24f, 0.34f),
                () => OpenSubTab(tab), 14);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
        }

        private void BuildOnlineHome(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("HomeLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 8);
            var right = UIBuilderHelper.CreateScrollColumn("HomeRight", body, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 8);

            AddHdr(left, "ONLINE CONNECTION & SESSION CONTROLS");
            string note = _mp.IsSimulatedSession
                ? "Mode Notice: Local Simulation active (no remote server connection required; multiplayer peers are simulated locally)."
                : _mp.ActiveProvider.ConfigurationStatusMessage;
            AddInfo(left, note, _mp.ActiveProvider.RequiresConfiguration ? new Color(1f, 0.72f, 0.4f) : new Color(0.82f, 0.92f, 1f));

            AddBtn(left, "Connect & Authenticate Active Provider", new Color(0.16f, 0.54f, 0.38f), () =>
            {
                _mp.ConnectOnlineSession(_serverUrlDraft, (ok, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    if (ok) _mp.RefreshSessionBrowser(_roomSearch, _includePrivateInSearch, string.Empty, (_, __) => _rebuildParent?.Invoke());
                    else _rebuildParent?.Invoke();
                });
            });

            AddBtn(left, "Quick Join Default Hub (CivilCity-Global-01)", new Color(0.20f, 0.42f, 0.68f), () =>
            {
                _mp.JoinOrCreateSession("CivilCity-Global-01");
                _setBanner?.Invoke(_mp.LastStatusMessage);
                _rebuildParent?.Invoke();
            });

            if (_mp.ConnectionPhase == NetworkConnectionPhase.JoinedRoom)
            {
                AddBtn(left, "Sync Player Snapshot Now", new Color(0.24f, 0.48f, 0.64f), () =>
                {
                    _mp.SyncLocalPlayerSnapshot(Vector3.zero, 0f, _land?.SelectedPlot?.PlotId ?? string.Empty);
                    _setBanner?.Invoke("State snapshot & heartbeat sent.");
                    _rebuildParent?.Invoke();
                });
                AddBtn(left, "Simulate Network Drop (Test Reconnect)", new Color(0.68f, 0.42f, 0.16f), () =>
                {
                    _mp.SimulateDisconnect("Simulated mobile signal drop");
                    _setBanner?.Invoke(_mp.LastStatusMessage);
                    _rebuildParent?.Invoke();
                });
                AddBtn(left, "Leave Active Room", new Color(0.68f, 0.24f, 0.24f), () =>
                {
                    _mp.LeaveSession();
                    _setBanner?.Invoke("Left multiplayer room.");
                    _rebuildParent?.Invoke();
                });
            }
            else if (_mp.ConnectionPhase == NetworkConnectionPhase.Reconnecting || _mp.ConnectionPhase == NetworkConnectionPhase.Disconnected)
            {
                AddBtn(left, "Attempt Manual Reconnect", new Color(0.18f, 0.56f, 0.40f), () =>
                {
                    _mp.TryReconnectSession((ok, msg) =>
                    {
                        _setBanner?.Invoke(msg);
                        _rebuildParent?.Invoke();
                    });
                });
            }

            var tel = _mp.Telemetry;
            AddInfo(left,
                $"Telemetry — Sent: {tel.packetsSent} pkts ({tel.bytesSent} B) | Recv: {tel.packetsReceived} pkts ({tel.bytesReceived} B)\n" +
                $"Reconnects: {tel.reconnectAttempts} | Last Ping: {tel.lastPingMs} ms | Last Sync: {(string.IsNullOrEmpty(tel.lastSyncUtc) ? "None" : tel.lastSyncUtc)}",
                new Color(0.78f, 0.85f, 0.94f));

            AddHdr(right, "EXISTING CO-OP CONSTRUCTION CONTRACTS (PRESERVED)");
            AddBtn(right, "Post Co-op Construction Contract ($25,000)", new Color(0.62f, 0.40f, 0.16f), () =>
            {
                string pid = _land?.SelectedPlot != null ? _land.SelectedPlot.PlotId : "PLOT-COM-01";
                _mp.TryPostContract(pid, $"Co-op Build on {pid}", 25000, 3, true, out _);
                _rebuildParent?.Invoke();
            });

            foreach (var c in _mp.Contracts)
            {
                string status = c.isCompleted ? "COMPLETED" : $"Budget ${c.rewardBudget:N0} | Bid: {c.winningBidderName ?? "None"}";
                AddBtn(right, $"{c.title} ({c.zone}) — {status}", new Color(0.20f, 0.28f, 0.38f), () =>
                {
                    if (string.IsNullOrEmpty(c.winningBidderId))
                        _mp.TryPlaceBid(c.contractId, c.rewardBudget * 0.92, _economy?.CompanyName ?? "Builder");
                    else if (!c.isCompleted)
                        _mp.TryCompleteContract(c.contractId);
                    _rebuildParent?.Invoke();
                }, 13, 44f);
            }
        }

        private void BuildAuthProfile(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("AuthLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 8);
            var right = UIBuilderHelper.CreateScrollColumn("AuthRight", body, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 8);

            AddHdr(left, "ACCOUNT AUTHENTICATION");
            AddInfo(left,
                _auth != null
                    ? $"Player ID: {_auth.CurrentProfile.playerId}\nAuth Method: {_auth.ActiveAuthMethod}\nStatus: {_auth.LastAuthMessage}"
                    : "OnlineAuthService unavailable",
                new Color(0.84f, 0.94f, 1f));

            var userInput = AddInput(left, "Guest / Account Username...", _guestUsername);
            userInput.onValueChanged.AddListener(v => _guestUsername = v);

            var emailInput = AddInput(left, "Email (for Register / Login)...", _loginEmail);
            emailInput.onValueChanged.AddListener(v => _loginEmail = v);

            var passInput = AddInput(left, "Password (>= 6 chars)...", _loginPassword);
            passInput.inputType = InputField.InputType.Password;
            passInput.onValueChanged.AddListener(v => _loginPassword = v);

            AddBtn(left, "Register New Account (Server Auth)", new Color(0.18f, 0.56f, 0.36f), () =>
            {
                var prof = (WorkerProfession)Mathf.Clamp(_editProfessionIdx, 0, 9);
                _auth?.RegisterAccount(_loginEmail, _loginPassword, _guestUsername, prof, (ok, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildParent?.Invoke();
                });
            });

            AddBtn(left, "Sign In With Email & Password", new Color(0.20f, 0.44f, 0.70f), () =>
            {
                _auth?.LoginRegistered(_loginEmail, _loginPassword, (ok, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildParent?.Invoke();
                });
            });

            AddBtn(left, "Sign In as Guest (or Offline Mode Fallback)", new Color(0.30f, 0.40f, 0.54f), () =>
            {
                _auth?.LoginGuest(_guestUsername, (ok, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildParent?.Invoke();
                });
            });

            AddBtn(left, "Switch to Local Simulation Sandbox", new Color(0.45f, 0.34f, 0.62f), () =>
            {
                _mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);
                _auth?.MarkLocalSimulationAuthenticated(_guestUsername);
                _mp.ConnectOnlineSession(null, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            });

            if (_auth != null && _auth.IsAuthenticated)
            {
                AddBtn(left, "Sign Out", new Color(0.68f, 0.24f, 0.24f), () =>
                {
                    _mp.LeaveSession();
                    _auth.Logout(_ => { _setBanner?.Invoke("Signed out safely."); _rebuildParent?.Invoke(); });
                });
            }

            AddHdr(right, "ONLINE PLAYER PROFILE");
            if (_auth != null)
            {
                var p = _auth.CurrentProfile;
                var dispInput = AddInput(right, "Public Display Name...", string.IsNullOrEmpty(_editDisplayName) ? p.displayName : _editDisplayName);
                dispInput.onValueChanged.AddListener(v => _editDisplayName = v);

                var bioInput = AddInput(right, "Short Builder Bio...", string.IsNullOrEmpty(_editBio) ? p.bio : _editBio);
                bioInput.onValueChanged.AddListener(v => _editBio = v);

                var professions = (WorkerProfession[])Enum.GetValues(typeof(WorkerProfession));
                var curProf = professions[Mathf.Abs(_editProfessionIdx) % professions.Length];
                AddBtn(right, $"Preferred Role: {curProf} (Tap to Cycle)", new Color(0.24f, 0.34f, 0.48f), () =>
                {
                    _editProfessionIdx = (_editProfessionIdx + 1) % professions.Length;
                    _rebuildParent?.Invoke();
                });

                AddBtn(right, $"Profile Visibility: {(_editPublicProfile ? "Public" : "Private")} (Tap to Toggle)", new Color(0.24f, 0.34f, 0.48f), () =>
                {
                    _editPublicProfile = !_editPublicProfile;
                    _rebuildParent?.Invoke();
                });

                AddBtn(right, "Save & Sync Profile", new Color(0.16f, 0.54f, 0.38f), () =>
                {
                    var selectedProf = professions[Mathf.Abs(_editProfessionIdx) % professions.Length];
                    bool ok = _auth.UpdateLocalProfileAndSync(_editDisplayName, _economy?.CompanyName ?? p.companyName, selectedProf, _editBio, _editPublicProfile, (_, msg) =>
                    {
                        _setBanner?.Invoke(msg);
                    });
                    if (!ok) _setBanner?.Invoke("Display name must be at least 2 characters.");
                    _rebuildParent?.Invoke();
                });

                AddInfo(right, $"Level {p.level} ({p.xp} XP) | Presence: {p.presenceState} | Active Room: {(string.IsNullOrEmpty(p.activeRoomId) ? "None" : p.activeRoomId)}", new Color(0.8f, 0.9f, 1f));
            }
        }

        private void BuildSessionBrowser(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("BrowserLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.55f, 0.99f), 8);
            var right = UIBuilderHelper.CreateScrollColumn("BrowserRight", body, new Vector2(0.56f, 0.01f), new Vector2(0.995f, 0.99f), 8);

            AddHdr(left, "SESSION & ROOM BROWSER");
            var searchIn = AddInput(left, "Search room name or ID...", _roomSearch);
            searchIn.onValueChanged.AddListener(v => _roomSearch = v);

            var codeIn = AddInput(left, "Join Code (for Private rooms)...", _joinCodeAttempt);
            codeIn.onValueChanged.AddListener(v => _joinCodeAttempt = v);

            AddBtn(left, "Refresh Available Rooms", new Color(0.20f, 0.44f, 0.70f), () =>
            {
                _mp.RefreshSessionBrowser(_roomSearch, _includePrivateInSearch, string.Empty, (ok, rooms) =>
                {
                    _setBanner?.Invoke(ok ? $"Found {rooms.Count} sessions." : "Authenticate / connect first to query live server rooms.");
                    _rebuildParent?.Invoke();
                });
            });

            foreach (var r in _mp.BrowserRooms)
            {
                if (!string.IsNullOrWhiteSpace(_roomSearch) &&
                    !r.roomName.Contains(_roomSearch, StringComparison.OrdinalIgnoreCase) &&
                    !r.roomId.Contains(_roomSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                string priv = r.isPrivate ? "[PRIVATE] " : "[PUBLIC] ";
                string fullTag = r.isFull ? " [FULL]" : string.Empty;
                AddBtn(left,
                    $"{priv}{r.roomName} ({r.roomId})\nHost: {r.hostDisplayName} | {r.memberCount}/{r.maxPlayers} | {r.region}{fullTag}",
                    _mp.ActiveRoom?.roomId == r.roomId ? new Color(0.16f, 0.56f, 0.36f) : new Color(0.20f, 0.28f, 0.38f),
                    () =>
                    {
                        _mp.JoinSessionRoom(r.roomId, _joinCodeAttempt, (_, __, msg) =>
                        {
                            _setBanner?.Invoke(msg);
                            _rebuildParent?.Invoke();
                        });
                    }, 12, 52f);
            }

            AddHdr(right, "CREATE ROOM & LIVE PRESENCE ROSTER");
            var rNameIn = AddInput(right, "New Room Name...", _newRoomName);
            rNameIn.onValueChanged.AddListener(v => _newRoomName = v);

            var rCodeIn = AddInput(right, "Private Passcode (>= 4 chars)...", _newRoomPasscode);
            rCodeIn.onValueChanged.AddListener(v => _newRoomPasscode = v);

            AddBtn(right, $"Privacy: {(_newRoomPrivate ? "Private (Code Required)" : "Public")} (Tap to Toggle)", new Color(0.24f, 0.34f, 0.48f), () =>
            {
                _newRoomPrivate = !_newRoomPrivate;
                _rebuildParent?.Invoke();
            });

            AddBtn(right, $"Max Players: {_newRoomMaxPlayers} (Tap +4)", new Color(0.24f, 0.34f, 0.48f), () =>
            {
                _newRoomMaxPlayers = _newRoomMaxPlayers >= 16 ? 4 : _newRoomMaxPlayers + 4;
                _rebuildParent?.Invoke();
            });

            AddBtn(right, "Create & Host Session Room", new Color(0.16f, 0.54f, 0.38f), () =>
            {
                _mp.CreateSessionRoom(_newRoomName, _newRoomPrivate, _newRoomPasscode, _newRoomMaxPlayers, "global", (_, __, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildParent?.Invoke();
                });
            });

            AddHdr(right, $"ROOM PRESENCE ({_mp.RoomMembers.Count})");
            if (_mp.RoomMembers.Count == 0)
            {
                AddInfo(right, "Join a room to inspect connected players and live presence heartbeats.", new Color(0.75f, 0.82f, 0.90f));
            }
            else
            {
                foreach (var m in _mp.RoomMembers)
                {
                    string hostTag = m.isHost ? " [HOST]" : string.Empty;
                    AddInfo(right, $"{m.displayName}{hostTag} • {m.profession} • {m.connectionState} ({m.pingMs} ms)", new Color(0.84f, 0.96f, 0.88f));
                }
            }
        }

        private void BuildMultiSettings(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("SettingsLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 8);
            var right = UIBuilderHelper.CreateScrollColumn("SettingsRight", body, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 8);

            AddHdr(left, "PLUGGABLE NETWORKING PROVIDER (PHASE 11A)");
            foreach (MultiplayerProviderKind kind in Enum.GetValues(typeof(MultiplayerProviderKind)))
            {
                bool selected = _mp.ActiveProviderKind == kind;
                AddBtn(left, $"{(selected ? "[ACTIVE] " : "")}Use Provider: {kind}",
                    selected ? new Color(0.16f, 0.54f, 0.38f) : new Color(0.22f, 0.30f, 0.42f),
                    () =>
                    {
                        _mp.SelectProvider(kind, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildParent?.Invoke();
                    });
            }

            AddInfo(left, $"Provider Status: {_mp.ActiveProvider.ConfigurationStatusMessage}", new Color(0.86f, 0.92f, 1f));

            AddHdr(right, "BACKEND SERVER URL & RECONNECTION");
            var urlIn = AddInput(right, "Backend API Base URL...", _serverUrlDraft);
            urlIn.onValueChanged.AddListener(v => _serverUrlDraft = v);

            AddBtn(right, "Apply URL & Probe /health", new Color(0.20f, 0.44f, 0.70f), () =>
            {
                if (_api != null)
                {
                    _api.SetBaseUrl(_serverUrlDraft);
                    _api.ProbeHealth(ok =>
                    {
                        _setBanner?.Invoke(ok ? $"Backend healthy at {_api.BaseUrl}" : $"Backend unreachable at {_api.BaseUrl}");
                        _rebuildParent?.Invoke();
                    });
                }
            });

            var syncCtrl = UnityEngine.Object.FindAnyObjectByType<NetworkPlayerSyncController>();
            int hz = syncCtrl != null ? syncCtrl.SyncRateHz : 15;
            AddBtn(right, $"Movement Sync Rate: {hz} Hz (Tap 10 / 15 / 20 Hz)", new Color(0.24f, 0.34f, 0.48f), () =>
            {
                if (syncCtrl != null)
                {
                    syncCtrl.SyncRateHz = hz == 10 ? 15 : (hz == 15 ? 20 : 10);
                    _setBanner?.Invoke($"Multiplayer transform sync rate set to {syncCtrl.SyncRateHz} Hz.");
                }
                _rebuildParent?.Invoke();
            });

            AddBtn(right, $"Auto-Reconnect Backoff: {(_mp.AutoReconnectEnabled ? "Enabled" : "Disabled")}", new Color(0.24f, 0.34f, 0.48f), () =>
            {
                _mp.AutoReconnectEnabled = !_mp.AutoReconnectEnabled;
                _rebuildParent?.Invoke();
            });
        }

        private static void AddHdr(Transform p, string text)
        {
            var t = UIBuilderHelper.CreateText("Hdr", p, text, 14, new Color(1f, 0.85f, 0.35f), TextAnchor.MiddleLeft);
            t.fontStyle = FontStyle.Bold;
            t.gameObject.AddComponent<LayoutElement>().minHeight = 28f;
        }

        private static void AddInfo(Transform p, string text, Color color)
        {
            var t = UIBuilderHelper.CreateText("Info", p, text, 12, color, TextAnchor.UpperLeft);
            t.gameObject.AddComponent<LayoutElement>().minHeight = 36f;
        }

        private static void AddBtn(Transform p, string label, Color col, Action onClick, int fontSize = 13, float height = 42f)
        {
            var b = UIBuilderHelper.CreateButton("Btn", p, label, col, () => onClick?.Invoke(), fontSize);
            b.gameObject.AddComponent<LayoutElement>().minHeight = height;
        }

        private static InputField AddInput(Transform p, string placeholder, string initialValue)
        {
            var field = UIBuilderHelper.CreateInputField("Input", p, placeholder, initialValue, 13);
            field.gameObject.AddComponent<LayoutElement>().minHeight = 40f;
            return field;
        }
    }
}
