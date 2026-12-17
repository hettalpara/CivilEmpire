using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using CivilEmpire.Core;
using CivilEmpire.Network;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    /// <summary>
    /// Live NestJS REST + WebSocket backend provider for Phase 11A sessions, rooms, presence, and snapshots.
    /// </summary>
    public sealed class NestBackendMultiplayerProvider : IMultiplayerProvider
    {
        private readonly BackendApiClient _api;
        private readonly List<RoomMemberPresence> _presence = new();
        private readonly List<MultiplayerSessionRoom> _rooms = new();
        private PlayerOnlineProfile _localProfile;
        private float _heartbeatTimer;

        public MultiplayerProviderKind ProviderKind => MultiplayerProviderKind.NestBackendRestWs;
        public string ProviderDisplayName => "NestJS Authoritative Backend (REST/WS)";
        public bool IsLiveNetworkProvider => true;
        public bool RequiresConfiguration => _api == null;
        public string ConfigurationStatusMessage => _api != null && _api.IsOnline
            ? $"Connected to {_api.BaseUrl}"
            : (_api != null ? $"Configured ({_api.BaseUrl}) — Offline or waiting for server" : "BackendApiClient missing");

        public NetworkConnectionPhase ConnectionPhase { get; private set; } = NetworkConnectionPhase.Offline;
        public MultiplayerSessionRoom ActiveRoom { get; private set; }
        public IReadOnlyList<RoomMemberPresence> RoomPresence => _presence;
        public IReadOnlyList<MultiplayerSessionRoom> DiscoveredRooms => _rooms;
        public MultiplayerBandwidthTelemetry Telemetry { get; } = new();
        public NetworkStateSnapshot LatestSnapshot { get; private set; }

        public NestBackendMultiplayerProvider(BackendApiClient api)
        {
            _api = api;
        }

        public void ConnectAndAuthenticate(PlayerOnlineProfile profile, string serverUrl, Action<bool, string> onComplete)
        {
            _localProfile = profile ?? new PlayerOnlineProfile();
            if (_api == null)
            {
                ConnectionPhase = NetworkConnectionPhase.Offline;
                onComplete?.Invoke(false, "BackendApiClient is not attached.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(serverUrl))
            {
                _api.SetBaseUrl(serverUrl);
            }

            if (_api.HasAuthToken && _api.IsOnline)
            {
                ConnectionPhase = NetworkConnectionPhase.ConnectedOnline;
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, ActiveRoom?.roomId ?? string.Empty, "Authenticated with NestJS Backend"));
                onComplete?.Invoke(true, "Already authenticated with backend.");
                return;
            }

            ConnectionPhase = NetworkConnectionPhase.Authenticating;
            _api.AuthenticateGuestOrFirebase(_localProfile.username, null, (ok, resp) =>
            {
                Telemetry.packetsSent++;
                Telemetry.bytesSent += 180;
                if (ok && resp != null)
                {
                    Telemetry.packetsReceived++;
                    Telemetry.bytesReceived += 256;
                    _localProfile.playerId = resp.playerId;
                    _localProfile.presenceState = OnlinePresenceStatus.Online;
                    ConnectionPhase = NetworkConnectionPhase.ConnectedOnline;
                    EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, $"Online as {resp.username}"));
                    onComplete?.Invoke(true, $"Connected as {resp.username}");
                }
                else
                {
                    ConnectionPhase = NetworkConnectionPhase.Disconnected;
                    EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, "Backend server unreachable."));
                    onComplete?.Invoke(false, "Unable to reach backend server.");
                }
            });
        }

        public void Disconnect(string reason)
        {
            if (ActiveRoom != null && _api != null && _api.IsOnline)
            {
                string rid = ActiveRoom.roomId;
                _api.PostAction($"/multiplayer/sessions/{rid}/leave", "{}", null, enqueueIfOffline: false);
            }
            ActiveRoom = null;
            _presence.Clear();
            ConnectionPhase = NetworkConnectionPhase.Offline;
            if (_localProfile != null)
            {
                _localProfile.activeRoomId = string.Empty;
                _localProfile.presenceState = OnlinePresenceStatus.Offline;
            }
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, string.IsNullOrEmpty(reason) ? "Disconnected" : reason));
        }

        public void RefreshSessionBrowser(string search, bool includePrivate, string region, Action<bool, IReadOnlyList<MultiplayerSessionRoom>> onComplete)
        {
            if (_api == null || !_api.HasAuthToken)
            {
                onComplete?.Invoke(false, _rooms);
                return;
            }

            string q = Uri.EscapeDataString(search ?? string.Empty);
            string reg = Uri.EscapeDataString(region ?? string.Empty);
            string url = $"/multiplayer/sessions?search={q}&includePrivate={(includePrivate ? "true" : "false")}&region={reg}";
            Telemetry.packetsSent++;
            _api.GetJson(url, (ok, json) =>
            {
                if (!ok || string.IsNullOrEmpty(json))
                {
                    onComplete?.Invoke(false, _rooms);
                    return;
                }
                Telemetry.packetsReceived++;
                Telemetry.bytesReceived += json.Length;
                try
                {
                    var wrapped = JsonUtility.FromJson<SessionRoomListWrapper>("{\"items\":" + json + "}");
                    _rooms.Clear();
                    if (wrapped?.items != null) _rooms.AddRange(wrapped.items);
                    onComplete?.Invoke(true, _rooms);
                }
                catch
                {
                    onComplete?.Invoke(false, _rooms);
                }
            });
        }

        public void CreateRoom(string roomName, bool isPrivate, string joinCode, int maxPlayers, string region, Action<bool, MultiplayerSessionRoom, string> onComplete)
        {
            if (_api == null || !_api.HasAuthToken)
            {
                onComplete?.Invoke(false, null, "Sign in / connect to backend first.");
                return;
            }

            var req = new CreateRoomDto
            {
                roomName = roomName,
                isPrivate = isPrivate,
                joinCode = joinCode ?? string.Empty,
                maxPlayers = Mathf.Clamp(maxPlayers, 2, 32),
                region = string.IsNullOrWhiteSpace(region) ? "global" : region,
                gameMode = "Multiplayer",
                providerKind = ProviderKind.ToString()
            };

            string body = JsonUtility.ToJson(req);
            Telemetry.packetsSent++;
            Telemetry.bytesSent += body.Length;
            _api.PostAction("/multiplayer/sessions", body, (ok, resp) =>
            {
                if (!ok || string.IsNullOrEmpty(resp))
                {
                    onComplete?.Invoke(false, null, "Room creation rejected by server.");
                    return;
                }
                Telemetry.packetsReceived++;
                Telemetry.bytesReceived += resp.Length;
                var room = JsonUtility.FromJson<MultiplayerSessionRoom>(resp);
                ActiveRoom = room;
                ConnectionPhase = NetworkConnectionPhase.JoinedRoom;
                if (_localProfile != null)
                {
                    _localProfile.activeRoomId = room.roomId;
                    _localProfile.presenceState = OnlinePresenceStatus.InSession;
                }
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, room.roomId, $"Created & joined {room.roomName}"));
                onComplete?.Invoke(true, room, $"Created room {room.roomName}");
            }, enqueueIfOffline: false);
        }

        public void JoinRoom(string roomId, string joinCode, Action<bool, MultiplayerSessionRoom, string> onComplete)
        {
            if (_api == null || !_api.HasAuthToken)
            {
                onComplete?.Invoke(false, null, "Not authenticated.");
                return;
            }

            string payload = JsonUtility.ToJson(new JoinCodeDto { joinCode = joinCode ?? string.Empty });
            Telemetry.packetsSent++;
            Telemetry.bytesSent += payload.Length;
            _api.PostAction($"/multiplayer/sessions/{Uri.EscapeDataString(roomId)}/join", payload, (ok, resp) =>
            {
                if (!ok || string.IsNullOrEmpty(resp))
                {
                    onComplete?.Invoke(false, null, "Unable to join room (wrong code, full, or offline).");
                    return;
                }
                Telemetry.packetsReceived++;
                Telemetry.bytesReceived += resp.Length;
                var room = JsonUtility.FromJson<MultiplayerSessionRoom>(resp);
                ActiveRoom = room;
                ConnectionPhase = NetworkConnectionPhase.JoinedRoom;
                if (_localProfile != null)
                {
                    _localProfile.activeRoomId = room.roomId;
                    _localProfile.presenceState = OnlinePresenceStatus.InSession;
                }
                FetchPresenceNow();
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, room.roomId, $"Joined {room.roomName}"));
                onComplete?.Invoke(true, room, $"Joined {room.roomName}");
            }, enqueueIfOffline: false);
        }

        public void LeaveRoom(Action<bool, string> onComplete)
        {
            if (ActiveRoom == null)
            {
                onComplete?.Invoke(true, "Not in a room.");
                return;
            }
            string rid = ActiveRoom.roomId;
            ActiveRoom = null;
            _presence.Clear();
            ConnectionPhase = _api != null && _api.HasAuthToken ? NetworkConnectionPhase.ConnectedOnline : NetworkConnectionPhase.Offline;
            if (_localProfile != null)
            {
                _localProfile.activeRoomId = string.Empty;
                _localProfile.presenceState = _api != null && _api.IsOnline ? OnlinePresenceStatus.Online : OnlinePresenceStatus.Offline;
            }
            _api?.PostAction($"/multiplayer/sessions/{Uri.EscapeDataString(rid)}/leave", "{}", (ok, _) =>
            {
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, "Left multiplayer room."));
                onComplete?.Invoke(ok, "Left room.");
            }, enqueueIfOffline: false);
        }

        public void SimulateOrHandleDisconnect(string reason)
        {
            ConnectionPhase = NetworkConnectionPhase.Reconnecting;
            if (_localProfile != null) _localProfile.presenceState = OnlinePresenceStatus.Reconnecting;
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, ActiveRoom?.roomId ?? string.Empty, $"Disconnected: {reason}. Reconnecting..."));
        }

        public void TryReconnect(Action<bool, string> onComplete)
        {
            if (_api == null || !_api.HasAuthToken)
            {
                onComplete?.Invoke(false, "Cannot reconnect without valid session token.");
                return;
            }
            Telemetry.reconnectAttempts++;
            string body = JsonUtility.ToJson(new ReconnectDto { roomId = ActiveRoom?.roomId ?? _localProfile?.activeRoomId ?? string.Empty });
            _api.PostAction("/multiplayer/reconnect", body, (ok, resp) =>
            {
                if (ok)
                {
                    ConnectionPhase = ActiveRoom != null ? NetworkConnectionPhase.JoinedRoom : NetworkConnectionPhase.ConnectedOnline;
                    if (_localProfile != null)
                    {
                        _localProfile.presenceState = ActiveRoom != null ? OnlinePresenceStatus.InSession : OnlinePresenceStatus.Online;
                    }
                    FetchPresenceNow();
                    EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, ActiveRoom?.roomId ?? string.Empty, "Reconnected cleanly."));
                    onComplete?.Invoke(true, "Reconnected to backend.");
                }
                else
                {
                    ConnectionPhase = NetworkConnectionPhase.Disconnected;
                    onComplete?.Invoke(false, "Reconnect failed.");
                }
            }, enqueueIfOffline: false);
        }

        public void SendHeartbeatAndSyncState(NetworkStateSnapshot snapshot, Action<bool> onAck = null)
        {
            LatestSnapshot = snapshot;
            if (ActiveRoom == null || _api == null || !_api.IsOnline)
            {
                onAck?.Invoke(false);
                return;
            }

            string hbPayload = $"{{\"pingMs\":{Math.Max(15, Telemetry.lastPingMs)}}}";
            Telemetry.packetsSent++;
            Telemetry.bytesSent += hbPayload.Length;
            _api.PostAction($"/multiplayer/sessions/{Uri.EscapeDataString(ActiveRoom.roomId)}/heartbeat", hbPayload, (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    Telemetry.packetsReceived++;
                    Telemetry.bytesReceived += json.Length;
                    Telemetry.lastSyncUtc = DateTime.UtcNow.ToString("O");
                    try
                    {
                        var wrapped = JsonUtility.FromJson<RoomPresenceListWrapper>("{\"items\":" + json + "}");
                        if (wrapped?.items != null)
                        {
                            _presence.Clear();
                            _presence.AddRange(wrapped.items);
                            EventBus.Publish(new MultiplayerPresenceUpdatedEvent(ActiveRoom.roomId, _presence.Count));
                        }
                    }
                    catch { /* ignore malformed presence parse */ }
                }
                onAck?.Invoke(ok);
            }, enqueueIfOffline: false);
        }

        public void Tick(float deltaTime)
        {
            if (ConnectionPhase != NetworkConnectionPhase.JoinedRoom || ActiveRoom == null) return;
            _heartbeatTimer += deltaTime;
            if (_heartbeatTimer >= 6f)
            {
                _heartbeatTimer = 0f;
                SendHeartbeatAndSyncState(LatestSnapshot);
            }
        }

        private void FetchPresenceNow()
        {
            if (ActiveRoom == null || _api == null || !_api.IsOnline) return;
            _api.GetJson($"/multiplayer/sessions/{Uri.EscapeDataString(ActiveRoom.roomId)}/presence", (ok, json) =>
            {
                if (!ok || string.IsNullOrEmpty(json)) return;
                try
                {
                    var wrapped = JsonUtility.FromJson<RoomPresenceListWrapper>("{\"items\":" + json + "}");
                    if (wrapped?.items != null)
                    {
                        _presence.Clear();
                        _presence.AddRange(wrapped.items);
                        EventBus.Publish(new MultiplayerPresenceUpdatedEvent(ActiveRoom.roomId, _presence.Count));
                    }
                }
                catch { }
            });
        }

        [Serializable] private sealed class CreateRoomDto { public string roomName; public bool isPrivate; public string joinCode; public int maxPlayers; public string region; public string gameMode; public string providerKind; }
        [Serializable] private sealed class JoinCodeDto { public string joinCode; }
        [Serializable] private sealed class ReconnectDto { public string roomId; }
    }

    /// <summary>
    /// Deterministic Local Simulation provider for offline sessions and automated EditMode/PlayMode testing
    /// when external live NestJS/Photon servers are not running. Always clearly reports IsLiveNetworkProvider = false.
    /// </summary>
    public sealed class LocalSimulationMultiplayerProvider : IMultiplayerProvider
    {
        private readonly List<MultiplayerSessionRoom> _rooms = new();
        private readonly List<RoomMemberPresence> _presence = new();
        private PlayerOnlineProfile _localProfile;
        private string _droppedRoomId = string.Empty;

        public MultiplayerProviderKind ProviderKind => MultiplayerProviderKind.LocalSimulation;
        public string ProviderDisplayName => "Local Simulation Provider (Offline / Test Sandbox)";
        public bool IsLiveNetworkProvider => false;
        public bool RequiresConfiguration => false;
        public string ConfigurationStatusMessage => "Local simulation active (no live network transport).";

        public NetworkConnectionPhase ConnectionPhase { get; private set; } = NetworkConnectionPhase.Offline;
        public MultiplayerSessionRoom ActiveRoom { get; private set; }
        public IReadOnlyList<RoomMemberPresence> RoomPresence => _presence;
        public IReadOnlyList<MultiplayerSessionRoom> DiscoveredRooms => _rooms;
        public MultiplayerBandwidthTelemetry Telemetry { get; } = new();
        public NetworkStateSnapshot LatestSnapshot { get; private set; }

        public LocalSimulationMultiplayerProvider()
        {
            SeedDefaultRooms();
        }

        private void SeedDefaultRooms()
        {
            _rooms.Clear();
            _rooms.Add(new MultiplayerSessionRoom
            {
                roomId = "CivilCity-Global-01",
                roomName = "CivilCity Simulated Public Hub",
                hostPlayerId = "sim-host-01",
                hostDisplayName = "Sim Relay",
                isPrivate = false,
                memberCount = 2,
                maxPlayers = 16,
                region = "local",
                gameMode = "Multiplayer",
                providerKind = nameof(MultiplayerProviderKind.LocalSimulation),
                state = "Active"
            });
            _rooms.Add(new MultiplayerSessionRoom
            {
                roomId = "BuildCoop-Plaza-02",
                roomName = "Suburban Co-op Simulator",
                hostPlayerId = "sim-host-02",
                hostDisplayName = "Maya Patel",
                isPrivate = false,
                memberCount = 1,
                maxPlayers = 8,
                region = "local",
                gameMode = "Multiplayer",
                providerKind = nameof(MultiplayerProviderKind.LocalSimulation),
                state = "Lobby"
            });
        }

        public void ConnectAndAuthenticate(PlayerOnlineProfile profile, string serverUrl, Action<bool, string> onComplete)
        {
            _localProfile = profile ?? new PlayerOnlineProfile();
            _localProfile.presenceState = OnlinePresenceStatus.Online;
            ConnectionPhase = NetworkConnectionPhase.ConnectedOnline;
            Telemetry.packetsSent++;
            Telemetry.packetsReceived++;
            Telemetry.lastPingMs = 12;
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, $"Local Simulation Authenticated ({_localProfile.displayName})"));
            onComplete?.Invoke(true, $"Connected in Local Simulation mode as {_localProfile.displayName}");
        }

        public void Disconnect(string reason)
        {
            ActiveRoom = null;
            _droppedRoomId = string.Empty;
            _presence.Clear();
            ConnectionPhase = NetworkConnectionPhase.Offline;
            if (_localProfile != null)
            {
                _localProfile.activeRoomId = string.Empty;
                _localProfile.presenceState = OnlinePresenceStatus.Offline;
            }
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, reason ?? "Disconnected"));
        }

        public void RefreshSessionBrowser(string search, bool includePrivate, string region, Action<bool, IReadOnlyList<MultiplayerSessionRoom>> onComplete)
        {
            string q = (search ?? string.Empty).Trim().ToLowerInvariant();
            string reg = (region ?? string.Empty).Trim().ToLowerInvariant();
            var list = new List<MultiplayerSessionRoom>();
            for (int i = 0; i < _rooms.Count; i++)
            {
                var r = _rooms[i];
                if (r.isPrivate && !includePrivate) continue;
                if (!string.IsNullOrEmpty(reg) && r.region.ToLowerInvariant() != reg) continue;
                if (!string.IsNullOrEmpty(q) && !r.roomName.ToLowerInvariant().Contains(q) && !r.roomId.ToLowerInvariant().Contains(q)) continue;
                list.Add(r);
            }
            onComplete?.Invoke(true, list);
        }

        public void CreateRoom(string roomName, bool isPrivate, string joinCode, int maxPlayers, string region, Action<bool, MultiplayerSessionRoom, string> onComplete)
        {
            if (ConnectionPhase == NetworkConnectionPhase.Offline || ConnectionPhase == NetworkConnectionPhase.Disconnected)
            {
                onComplete?.Invoke(false, null, "Authenticate before creating a room.");
                return;
            }
            string cleanName = (roomName ?? string.Empty).Trim();
            if (cleanName.Length < 3)
            {
                onComplete?.Invoke(false, null, "Room name must be at least 3 characters.");
                return;
            }
            if (isPrivate && (string.IsNullOrWhiteSpace(joinCode) || joinCode.Trim().Length < 4))
            {
                onComplete?.Invoke(false, null, "Private rooms require a join code of >= 4 characters.");
                return;
            }

            var room = new MultiplayerSessionRoom
            {
                roomId = $"SIM-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                roomName = cleanName,
                hostPlayerId = _localProfile?.playerId ?? "local-player",
                hostDisplayName = _localProfile?.displayName ?? "CivilBuilder",
                isPrivate = isPrivate,
                joinCodeHash = isPrivate ? HashCode(joinCode.Trim()) : string.Empty,
                memberCount = 0,
                maxPlayers = Mathf.Clamp(maxPlayers, 2, 32),
                region = string.IsNullOrWhiteSpace(region) ? "local" : region,
                gameMode = "Multiplayer",
                providerKind = nameof(MultiplayerProviderKind.LocalSimulation),
                state = "Lobby"
            };
            _rooms.Add(room);
            JoinRoom(room.roomId, joinCode, onComplete);
        }

        public void JoinRoom(string roomId, string joinCode, Action<bool, MultiplayerSessionRoom, string> onComplete)
        {
            if (ConnectionPhase == NetworkConnectionPhase.Offline || ConnectionPhase == NetworkConnectionPhase.Disconnected)
            {
                onComplete?.Invoke(false, null, "Authenticate before joining a room.");
                return;
            }

            var room = _rooms.Find(r => r.roomId == roomId);
            if (room == null)
            {
                onComplete?.Invoke(false, null, $"Room '{roomId}' not found.");
                return;
            }
            if (room.isPrivate && HashCode((joinCode ?? string.Empty).Trim()) != room.joinCodeHash)
            {
                onComplete?.Invoke(false, null, "Invalid private room join code.");
                return;
            }
            if (room.memberCount >= room.maxPlayers && ActiveRoom?.roomId != room.roomId)
            {
                onComplete?.Invoke(false, null, "Room is full.");
                return;
            }

            if (ActiveRoom != null && ActiveRoom.roomId != roomId)
            {
                ActiveRoom.memberCount = Math.Max(0, ActiveRoom.memberCount - 1);
            }

            ActiveRoom = room;
            _droppedRoomId = room.roomId;
            if (room.memberCount == 0 || ActiveRoom != room) room.memberCount++;
            room.isFull = room.memberCount >= room.maxPlayers;
            room.state = "Active";
            ConnectionPhase = NetworkConnectionPhase.JoinedRoom;

            _presence.Clear();
            _presence.Add(new RoomMemberPresence
            {
                playerId = _localProfile?.playerId ?? "local-player",
                username = _localProfile?.username ?? "CivilBuilder",
                displayName = _localProfile?.displayName ?? "CivilBuilder",
                profession = (_localProfile?.primaryProfession ?? WorkerProfession.CivilEngineer).ToString(),
                isHost = room.hostPlayerId == _localProfile?.playerId,
                connectionState = "Connected",
                pingMs = 12,
                joinedUtc = DateTime.UtcNow.ToString("O"),
                lastHeartbeatUtc = DateTime.UtcNow.ToString("O")
            });
            if (room.hostPlayerId != _localProfile?.playerId)
            {
                _presence.Add(new RoomMemberPresence
                {
                    playerId = room.hostPlayerId,
                    username = "sim_host",
                    displayName = $"{room.hostDisplayName} (Sim)",
                    profession = WorkerProfession.SiteSupervisor.ToString(),
                    isHost = true,
                    connectionState = "Connected",
                    pingMs = 18,
                    joinedUtc = DateTime.UtcNow.ToString("O"),
                    lastHeartbeatUtc = DateTime.UtcNow.ToString("O")
                });
            }

            if (_localProfile != null)
            {
                _localProfile.activeRoomId = room.roomId;
                _localProfile.presenceState = OnlinePresenceStatus.InSession;
            }

            Telemetry.packetsSent++;
            Telemetry.packetsReceived++;
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, room.roomId, $"Joined Simulated Room {room.roomName}"));
            EventBus.Publish(new MultiplayerPresenceUpdatedEvent(room.roomId, _presence.Count));
            onComplete?.Invoke(true, room, $"Joined {room.roomName} (Simulated)");
        }

        public void LeaveRoom(Action<bool, string> onComplete)
        {
            if (ActiveRoom != null)
            {
                ActiveRoom.memberCount = Math.Max(0, ActiveRoom.memberCount - 1);
                ActiveRoom.isFull = false;
            }
            ActiveRoom = null;
            _droppedRoomId = string.Empty;
            _presence.Clear();
            ConnectionPhase = NetworkConnectionPhase.ConnectedOnline;
            if (_localProfile != null)
            {
                _localProfile.activeRoomId = string.Empty;
                _localProfile.presenceState = OnlinePresenceStatus.Online;
            }
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, "Left simulated session."));
            onComplete?.Invoke(true, "Left room.");
        }

        public void SimulateOrHandleDisconnect(string reason)
        {
            if (ActiveRoom != null) _droppedRoomId = ActiveRoom.roomId;
            ConnectionPhase = NetworkConnectionPhase.Reconnecting;
            if (_localProfile != null) _localProfile.presenceState = OnlinePresenceStatus.Reconnecting;
            for (int i = 0; i < _presence.Count; i++)
            {
                if (_presence[i].playerId == _localProfile?.playerId)
                    _presence[i].connectionState = "Reconnecting";
            }
            EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, _droppedRoomId, $"Simulated network drop: {reason}"));
        }

        public void TryReconnect(Action<bool, string> onComplete)
        {
            if (_localProfile == null)
            {
                onComplete?.Invoke(false, "No active profile to reconnect.");
                return;
            }
            Telemetry.reconnectAttempts++;
            if (!string.IsNullOrEmpty(_droppedRoomId) && _rooms.Exists(r => r.roomId == _droppedRoomId))
            {
                ActiveRoom = _rooms.Find(r => r.roomId == _droppedRoomId);
                ConnectionPhase = NetworkConnectionPhase.JoinedRoom;
                _localProfile.presenceState = OnlinePresenceStatus.InSession;
                for (int i = 0; i < _presence.Count; i++)
                {
                    if (_presence[i].playerId == _localProfile.playerId)
                    {
                        _presence[i].connectionState = "Connected";
                        _presence[i].lastHeartbeatUtc = DateTime.UtcNow.ToString("O");
                    }
                }
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, ActiveRoom.roomId, $"Reconnected to {ActiveRoom.roomName}"));
                onComplete?.Invoke(true, $"Reconnected to {ActiveRoom.roomName} (Simulated)");
            }
            else
            {
                ConnectionPhase = NetworkConnectionPhase.ConnectedOnline;
                _localProfile.presenceState = OnlinePresenceStatus.Online;
                EventBus.Publish(new MultiplayerSessionChangedEvent(ConnectionPhase, string.Empty, "Reconnected to lobby."));
                onComplete?.Invoke(true, "Reconnected to lobby.");
            }
        }

        public void SendHeartbeatAndSyncState(NetworkStateSnapshot snapshot, Action<bool> onAck = null)
        {
            LatestSnapshot = snapshot;
            if (ConnectionPhase != NetworkConnectionPhase.JoinedRoom)
            {
                onAck?.Invoke(false);
                return;
            }
            Telemetry.packetsSent++;
            Telemetry.bytesSent += snapshot != null ? JsonUtility.ToJson(snapshot).Length : 64;
            Telemetry.packetsReceived++;
            Telemetry.bytesReceived += 48;
            Telemetry.lastSyncUtc = DateTime.UtcNow.ToString("O");
            onAck?.Invoke(true);
        }

        public void Tick(float deltaTime) { }

        private static string HashCode(string code)
        {
            using var sha = SHA256.Create();
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes("ce-room:" + code));
            return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }
    }

    /// <summary>
    /// Photon Fusion SDK Adapter (#if FUSION_WEAVER). When Fusion SDK is absent or App ID is unconfigured,
    /// explicitly reports missing configuration instead of fabricating live cloud connectivity.
    /// </summary>
    public sealed class PhotonFusionMultiplayerProvider : IMultiplayerProvider
    {
        private readonly List<RoomMemberPresence> _presence = new();
        private readonly List<MultiplayerSessionRoom> _rooms = new();

        public MultiplayerProviderKind ProviderKind => MultiplayerProviderKind.PhotonFusion;
        public string ProviderDisplayName => "Photon Fusion SDK Provider";
        public bool IsLiveNetworkProvider => true;

#if FUSION_WEAVER
        public bool RequiresConfiguration => string.IsNullOrEmpty(FusionAppIdConfigured);
        public string FusionAppIdConfigured { get; set; } = string.Empty;
        public string ConfigurationStatusMessage => RequiresConfiguration
            ? "Photon Fusion App ID is not configured in PhotonAppSettings."
            : "Photon Fusion SDK Ready";
#else
        public bool RequiresConfiguration => true;
        public string ConfigurationStatusMessage => "Photon Fusion SDK (FUSION_WEAVER) is not installed in Packages/manifest.json.";
#endif

        public NetworkConnectionPhase ConnectionPhase { get; private set; } = NetworkConnectionPhase.Offline;
        public MultiplayerSessionRoom ActiveRoom { get; private set; }
        public IReadOnlyList<RoomMemberPresence> RoomPresence => _presence;
        public IReadOnlyList<MultiplayerSessionRoom> DiscoveredRooms => _rooms;
        public MultiplayerBandwidthTelemetry Telemetry { get; } = new();
        public NetworkStateSnapshot LatestSnapshot { get; private set; }

        public void ConnectAndAuthenticate(PlayerOnlineProfile profile, string serverUrl, Action<bool, string> onComplete)
        {
            ConnectionPhase = NetworkConnectionPhase.Offline;
            onComplete?.Invoke(false, ConfigurationStatusMessage);
        }

        public void Disconnect(string reason)
        {
            ActiveRoom = null;
            ConnectionPhase = NetworkConnectionPhase.Offline;
        }

        public void RefreshSessionBrowser(string search, bool includePrivate, string region, Action<bool, IReadOnlyList<MultiplayerSessionRoom>> onComplete)
            => onComplete?.Invoke(false, _rooms);

        public void CreateRoom(string roomName, bool isPrivate, string joinCode, int maxPlayers, string region, Action<bool, MultiplayerSessionRoom, string> onComplete)
            => onComplete?.Invoke(false, null, ConfigurationStatusMessage);

        public void JoinRoom(string roomId, string joinCode, Action<bool, MultiplayerSessionRoom, string> onComplete)
            => onComplete?.Invoke(false, null, ConfigurationStatusMessage);

        public void LeaveRoom(Action<bool, string> onComplete)
            => onComplete?.Invoke(false, ConfigurationStatusMessage);

        public void SimulateOrHandleDisconnect(string reason)
            => ConnectionPhase = NetworkConnectionPhase.Disconnected;

        public void TryReconnect(Action<bool, string> onComplete)
            => onComplete?.Invoke(false, ConfigurationStatusMessage);

        public void SendHeartbeatAndSyncState(NetworkStateSnapshot snapshot, Action<bool> onAck = null)
            => onAck?.Invoke(false);

        public void Tick(float deltaTime) { }
    }
}
