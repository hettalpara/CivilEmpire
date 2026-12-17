using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Player;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    /// <summary>
    /// Phase 11B Player Synchronization & Remote Avatar Coordinator.
    /// Samples local PlayerController state cleanly at configurable sync rate (10/15/20 Hz)
    /// and manages non-duplicated RemotePlayerAvatar lifecycle for active multiplayer sessions.
    /// </summary>
    public sealed class NetworkPlayerSyncController : MonoBehaviour
    {
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private PlayerController localPlayer;
        [SerializeField] private int syncRateHz = 15;
        [SerializeField] private float idleHeartbeatSeconds = 1.0f;

        private readonly Dictionary<string, RemotePlayerAvatar> _avatars = new();
        private Transform _avatarsContainer;
        private float _sendAccumulator;
        private float _idleAccumulator;
        private Vector3 _lastSentPos;
        private float _lastSentRotY;
        private string _lastSentAnim = "Idle";
        private bool _lastSentGrounded = true;
        private int _seqTick;
        private IMultiplayerProvider _boundProvider;

        public int ActiveRemoteAvatarCount => _avatars.Count;
        public int SyncRateHz
        {
            get => syncRateHz;
            set => syncRateHz = Mathf.Clamp(value, 5, 30);
        }

        private void Awake()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (localPlayer == null) localPlayer = FindAnyObjectByType<PlayerController>();

            var holder = new GameObject("RemotePlayersRoot");
            holder.transform.SetParent(transform, false);
            _avatarsContainer = holder.transform;
        }

        private void OnEnable()
        {
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            BindProviderEvents();
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            UnbindProviderEvents();
        }

        private void OnDestroy()
        {
            ClearAllRemoteAvatars();
        }

        public RemotePlayerAvatar GetRemoteAvatar(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return null;
            _avatars.TryGetValue(playerId, out var avatar);
            return avatar;
        }

        public void BindProviderEvents()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (multiplayer == null) return;
            var provider = multiplayer.ActiveProvider;
            if (_boundProvider == provider) return;

            UnbindProviderEvents();
            _boundProvider = provider;
            if (_boundProvider == null) return;

            _boundProvider.OnRoomSnapshotReceived += HandleRoomSnapshot;
            _boundProvider.OnPeerJoined += HandlePeerJoined;
            _boundProvider.OnPeerLeft += HandlePeerLeft;
            _boundProvider.OnPeerReconnecting += HandlePeerReconnecting;
            _boundProvider.OnRemoteTransformReceived += HandleRemoteTransform;
        }

        private void UnbindProviderEvents()
        {
            if (_boundProvider == null) return;
            _boundProvider.OnRoomSnapshotReceived -= HandleRoomSnapshot;
            _boundProvider.OnPeerJoined -= HandlePeerJoined;
            _boundProvider.OnPeerLeft -= HandlePeerLeft;
            _boundProvider.OnPeerReconnecting -= HandlePeerReconnecting;
            _boundProvider.OnRemoteTransformReceived -= HandleRemoteTransform;
            _boundProvider = null;
        }

        private void Update()
        {
            if (multiplayer == null) return;
            BindProviderEvents();

            if (!multiplayer.IsInMultiplayerSession || multiplayer.ActiveRoom == null) return;
            if (localPlayer == null) localPlayer = FindAnyObjectByType<PlayerController>();
            if (localPlayer == null) return;

            float interval = 1f / Mathf.Clamp(syncRateHz, 5, 30);
            _sendAccumulator += Time.deltaTime;
            _idleAccumulator += Time.deltaTime;

            if (_sendAccumulator < interval) return;
            _sendAccumulator = 0f;

            Vector3 pos = localPlayer.transform.position;
            float rotY = localPlayer.transform.eulerAngles.y;
            string anim = localPlayer.CurrentAnimStateLabel;
            bool grounded = localPlayer.IsGrounded;

            bool moved = (pos - _lastSentPos).sqrMagnitude > 0.0025f
                         || Mathf.Abs(Mathf.DeltaAngle(rotY, _lastSentRotY)) > 1.5f
                         || anim != _lastSentAnim
                         || grounded != _lastSentGrounded;

            if (!moved && _idleAccumulator < idleHeartbeatSeconds) return;

            _idleAccumulator = 0f;
            _lastSentPos = pos;
            _lastSentRotY = rotY;
            _lastSentAnim = anim;
            _lastSentGrounded = grounded;
            _seqTick++;

            var vel = localPlayer.HorizontalVelocityVector;
            var dto = new RoomAvatarTransformDto
            {
                roomId = multiplayer.ActiveRoom.roomId,
                room = multiplayer.ActiveRoom.roomId,
                playerId = ResolveLocalPlayerId(),
                displayName = multiplayer.AuthService != null ? multiplayer.AuthService.CurrentProfile.displayName : localPlayer.PlayerName,
                profession = multiplayer.AuthService != null ? multiplayer.AuthService.CurrentProfile.primaryProfession.ToString() : "CivilEngineer",
                role = localPlayer.CurrentRole.ToString(),
                level = localPlayer.PlayerLevel,
                x = pos.x,
                y = pos.y,
                z = pos.z,
                rotY = rotY,
                vx = vel.x,
                vy = localPlayer.VerticalVelocityValue,
                vz = vel.z,
                speed = localPlayer.CurrentHorizontalSpeed,
                grounded = grounded,
                animState = anim,
                seqTick = _seqTick
            };
            multiplayer.ActiveProvider.SendTransformSync(dto);
        }

        private void OnSessionChanged(MultiplayerSessionChangedEvent evt)
        {
            BindProviderEvents();
            if (evt.Phase == NetworkConnectionPhase.Offline || evt.Phase == NetworkConnectionPhase.Disconnected || string.IsNullOrEmpty(evt.RoomId))
            {
                ClearAllRemoteAvatars();
            }
            else if (evt.Phase == NetworkConnectionPhase.JoinedRoom && multiplayer != null)
            {
                // Spawn any roster peers currently present
                var members = multiplayer.RoomMembers;
                if (members != null && members.Count > 0)
                {
                    var arr = new RoomMemberPresence[members.Count];
                    for (int i = 0; i < members.Count; i++) arr[i] = members[i];
                    HandleRoomSnapshot(arr);
                }
            }
        }

        private void HandleRoomSnapshot(RoomMemberPresence[] members)
        {
            if (members == null) return;
            string localPid = ResolveLocalPlayerId();

            var seen = new HashSet<string>();
            for (int i = 0; i < members.Length; i++)
            {
                var m = members[i];
                if (m == null || string.IsNullOrEmpty(m.playerId) || IsLocalMemberId(m.playerId)) continue;
                seen.Add(m.playerId);
                SpawnOrUpdateRemoteMember(m);
            }

            // Despawn stale avatars no longer in the room snapshot
            var toRemove = new List<string>();
            foreach (var kvp in _avatars)
            {
                if (!seen.Contains(kvp.Key)) toRemove.Add(kvp.Key);
            }
            for (int i = 0; i < toRemove.Count; i++) DespawnRemoteAvatar(toRemove[i]);
        }

        private void HandlePeerJoined(RoomMemberPresence member)
        {
            if (member == null || string.IsNullOrEmpty(member.playerId)) return;
            if (IsLocalMemberId(member.playerId)) return; // Never overwrite or clone local player
            SpawnOrUpdateRemoteMember(member);
        }

        private void HandlePeerLeft(string playerId)
        {
            DespawnRemoteAvatar(playerId);
        }

        private void HandlePeerReconnecting(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return;
            if (_avatars.TryGetValue(playerId, out var avatar) && avatar != null)
            {
                avatar.SetConnectionState("Reconnecting");
            }
        }

        private void HandleRemoteTransform(RoomAvatarTransformDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.playerId)) return;
            if (IsLocalMemberId(dto.playerId)) return; // Never apply remote transform onto local player

            if (!_avatars.TryGetValue(dto.playerId, out var avatar) || avatar == null)
            {
                avatar = SpawnOrUpdateRemoteMember(new RoomMemberPresence
                {
                    playerId = dto.playerId,
                    username = dto.displayName,
                    displayName = dto.displayName,
                    profession = dto.profession,
                    level = Math.Max(1, dto.level),
                    x = dto.x,
                    y = dto.y,
                    z = dto.z,
                    rotY = dto.rotY,
                    grounded = dto.grounded,
                    animState = dto.animState
                });
            }
            avatar?.ApplySnapshot(dto);
        }

        private RemotePlayerAvatar SpawnOrUpdateRemoteMember(RoomMemberPresence member)
        {
            if (member == null || string.IsNullOrEmpty(member.playerId)) return null;
            if (_avatars.TryGetValue(member.playerId, out var existing) && existing != null)
            {
                existing.SetConnectionState(member.connectionState);
                return existing;
            }

            var go = new GameObject($"RemotePlayer_{member.playerId}");
            go.transform.SetParent(_avatarsContainer, false);
            var avatar = go.AddComponent<RemotePlayerAvatar>();
            avatar.Initialize(member);
            _avatars[member.playerId] = avatar;
            return avatar;
        }

        private void DespawnRemoteAvatar(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return;
            if (_avatars.TryGetValue(playerId, out var avatar))
            {
                if (avatar != null) Destroy(avatar.gameObject);
                _avatars.Remove(playerId);
            }
        }

        public void ClearAllRemoteAvatars()
        {
            foreach (var kvp in _avatars)
            {
                if (kvp.Value != null) Destroy(kvp.Value.gameObject);
            }
            _avatars.Clear();
        }

        private bool IsLocalMemberId(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return true;
            if (playerId == ResolveLocalPlayerId()) return true;
            if (multiplayer != null && multiplayer.ApiClient != null && playerId == multiplayer.ApiClient.PlayerId) return true;
            if (multiplayer != null && multiplayer.AuthService != null && playerId == multiplayer.AuthService.CurrentProfile.playerId) return true;
            return false;
        }

        private string ResolveLocalPlayerId()
        {
            if (multiplayer != null && multiplayer.ActiveProviderKind == MultiplayerProviderKind.NestBackendRestWs
                && multiplayer.ApiClient != null && !string.IsNullOrEmpty(multiplayer.ApiClient.PlayerId))
                return multiplayer.ApiClient.PlayerId;
            if (multiplayer != null && multiplayer.AuthService != null && !string.IsNullOrEmpty(multiplayer.AuthService.CurrentProfile.playerId))
                return multiplayer.AuthService.CurrentProfile.playerId;
            if (multiplayer != null && multiplayer.ApiClient != null && !string.IsNullOrEmpty(multiplayer.ApiClient.PlayerId))
                return multiplayer.ApiClient.PlayerId;
            return "local-player";
        }
    }
}
