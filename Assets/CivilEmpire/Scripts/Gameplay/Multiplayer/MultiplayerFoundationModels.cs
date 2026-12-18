using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    public enum MultiplayerProviderKind
    {
        NestBackendRestWs,
        LocalSimulation,
        PhotonFusion
    }

    public enum NetworkConnectionPhase
    {
        Offline,
        Authenticating,
        ConnectedOnline,
        Reconnecting,
        JoinedRoom,
        Disconnected
    }

    public enum OnlinePresenceStatus
    {
        Offline,
        Online,
        InSession,
        Reconnecting
    }

    public readonly struct MultiplayerSessionChangedEvent : IGameEvent
    {
        public readonly NetworkConnectionPhase Phase;
        public readonly string RoomId;
        public readonly string StatusText;
        public MultiplayerSessionChangedEvent(NetworkConnectionPhase phase, string roomId, string statusText)
        {
            Phase = phase;
            RoomId = roomId;
            StatusText = statusText;
        }
    }

    public readonly struct MultiplayerPresenceUpdatedEvent : IGameEvent
    {
        public readonly string RoomId;
        public readonly int MemberCount;
        public MultiplayerPresenceUpdatedEvent(string roomId, int count)
        {
            RoomId = roomId;
            MemberCount = count;
        }
    }

    [Serializable]
    public sealed class PlayerOnlineProfile
    {
        public string playerId = "local-player";
        public string username = "CivilBuilder";
        public string displayName = "CivilBuilder";
        public string companyName = "CivilEmpire Builders";
        public WorkerProfession primaryProfession = WorkerProfession.CivilEngineer;
        public string bio = "Building quality residential & commercial landmarks.";
        public int level = 1;
        public int xp = 0;
        public OnlinePresenceStatus presenceState = OnlinePresenceStatus.Offline;
        public string activeRoomId = string.Empty;
        public string lastHeartbeatUtc = string.Empty;
        public bool isPublicProfile = true;

        public PlayerOnlineProfile Clone() => JsonUtility.FromJson<PlayerOnlineProfile>(JsonUtility.ToJson(this));
    }

    [Serializable]
    public sealed class MultiplayerSessionRoom
    {
        public string roomId;
        public string roomName;
        public string hostPlayerId;
        public string hostDisplayName;
        public bool isPrivate;
        public string joinCodeHash;
        public int memberCount;
        public int maxPlayers = 8;
        public string region = "global";
        public string gameMode = "Multiplayer";
        public string providerKind = "NestBackend";
        public string state = "Lobby";
        public bool isFull;
    }

    [Serializable]
    public sealed class SessionRoomListWrapper
    {
        public MultiplayerSessionRoom[] items;
    }

    [Serializable]
    public sealed class RoomMemberPresence
    {
        public string playerId;
        public string username;
        public string displayName;
        public string profession;
        public string role = "OwnerEngineer";
        public int level = 1;
        public bool isHost;
        public string connectionState = "Connected";
        public int pingMs = 35;
        public string joinedUtc;
        public string lastHeartbeatUtc;
        public float x;
        public float y = 0.25f;
        public float z;
        public float rotY;
        public float vx;
        public float vy;
        public float vz;
        public float speed;
        public bool grounded = true;
        public string animState = "Idle";
        public int seqTick;
    }

    [Serializable]
    public sealed class RoomPresenceListWrapper
    {
        public RoomMemberPresence[] items;
    }

    [Serializable]
    public sealed class RoomSnapshotPayload
    {
        public string roomId;
        public MultiplayerSessionRoom room;
        public RoomMemberPresence[] members;
    }

    [Serializable]
    public sealed class RoomAvatarTransformDto
    {
        public string roomId;
        public string room;
        public string playerId;
        public string displayName;
        public string profession;
        public string role;
        public int level = 1;
        public float x;
        public float y;
        public float z;
        public float rotY;
        public float vx;
        public float vy;
        public float vz;
        public float speed;
        public bool grounded = true;
        public string animState = "Idle";
        public int seqTick;
        public long serverTs;
    }

    [Serializable]
    public sealed class PeerLeftPayload
    {
        public string playerId;
        public string roomId;
    }

    [Serializable]
    public sealed class NetworkStateSnapshot
    {
        public string roomId;
        public string senderPlayerId;
        public long tick;
        public string serverUtc;
        public float posX;
        public float posY;
        public float posZ;
        public float rotY;
        public string activePlotId;
        public string stateSummary;
    }

    [Serializable]
    public sealed class MultiplayerBandwidthTelemetry
    {
        public long packetsSent;
        public long packetsReceived;
        public long bytesSent;
        public long bytesReceived;
        public int reconnectAttempts;
        public int lastPingMs;
        public string lastSyncUtc = string.Empty;
    }

    [Serializable]
    public sealed class OnlineAuthSaveData
    {
        public int schemaVersion = 1;
        public string preferredProvider = MultiplayerProviderKind.NestBackendRestWs.ToString();
        public string serverBaseUrl = CivilEmpire.Network.BackendApiClient.GetBuildDefaultApiUrl();
        public string lastAccountEmail = string.Empty;
        public string authProvider = "guest";
        public bool autoReconnect = true;
        public int syncRateHz = 15;
        public PlayerOnlineProfile cachedProfile = new();
    }

    public sealed class OnlineAuthSaveService
    {
        public const string DefaultSlotName = "civil_empire_online_auth_v1";
        private readonly ISaveStorage _storage;

        public OnlineAuthSaveService(ISaveStorage storage = null)
        {
            _storage = storage ?? new LocalSaveService("saves");
        }

        public bool Save(OnlineAuthSaveData data, string slot = DefaultSlotName)
        {
            if (data == null) return false;
            _storage.SaveJson(string.IsNullOrWhiteSpace(slot) ? DefaultSlotName : slot, JsonUtility.ToJson(data, true));
            return true;
        }

        public bool TryLoad(out OnlineAuthSaveData data, string slot = DefaultSlotName)
        {
            data = null;
            if (!_storage.TryLoadJson(string.IsNullOrWhiteSpace(slot) ? DefaultSlotName : slot, out string json) || string.IsNullOrEmpty(json))
                return false;
            try
            {
                data = JsonUtility.FromJson<OnlineAuthSaveData>(json);
                return data != null && data.schemaVersion == 1;
            }
            catch
            {
                data = null;
                return false;
            }
        }

        public void Delete(string slot = DefaultSlotName)
        {
            _storage.DeleteSlot(string.IsNullOrWhiteSpace(slot) ? DefaultSlotName : slot);
        }
    }

    /// <summary>
    /// Pluggable networking provider abstraction isolating authentication, session discovery,
    /// room lifecycle, presence, reconnection, and Phase 11B real-time player transform/animation sync.
    /// </summary>
    public interface IMultiplayerProvider
    {
        MultiplayerProviderKind ProviderKind { get; }
        string ProviderDisplayName { get; }
        bool IsLiveNetworkProvider { get; }
        bool IsRealTimeSocketActive { get; }
        bool RequiresConfiguration { get; }
        string ConfigurationStatusMessage { get; }

        NetworkConnectionPhase ConnectionPhase { get; }
        MultiplayerSessionRoom ActiveRoom { get; }
        IReadOnlyList<RoomMemberPresence> RoomPresence { get; }
        IReadOnlyList<MultiplayerSessionRoom> DiscoveredRooms { get; }
        MultiplayerBandwidthTelemetry Telemetry { get; }
        NetworkStateSnapshot LatestSnapshot { get; }

        event Action<RoomMemberPresence[]> OnRoomSnapshotReceived;
        event Action<RoomMemberPresence> OnPeerJoined;
        event Action<string> OnPeerLeft;
        event Action<string> OnPeerReconnecting;
        event Action<RoomAvatarTransformDto> OnRemoteTransformReceived;
        event Action<string, string> OnCustomSocketEvent;

        void ConnectAndAuthenticate(PlayerOnlineProfile profile, string serverUrl, Action<bool, string> onComplete);
        void Disconnect(string reason);
        void RefreshSessionBrowser(string search, bool includePrivate, string region, Action<bool, IReadOnlyList<MultiplayerSessionRoom>> onComplete);
        void CreateRoom(string roomName, bool isPrivate, string joinCode, int maxPlayers, string region, Action<bool, MultiplayerSessionRoom, string> onComplete);
        void JoinRoom(string roomId, string joinCode, Action<bool, MultiplayerSessionRoom, string> onComplete);
        void LeaveRoom(Action<bool, string> onComplete);
        void SimulateOrHandleDisconnect(string reason);
        void TryReconnect(Action<bool, string> onComplete);
        void SendHeartbeatAndSyncState(NetworkStateSnapshot snapshot, Action<bool> onAck = null);
        void SendTransformSync(RoomAvatarTransformDto transformDto);
        void SendSocketCustomEvent(string eventName, string jsonPayload);
        void Tick(float deltaTime);
    }
}
