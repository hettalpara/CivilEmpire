using System;
using System.Globalization;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    /// <summary>
    /// Remote network player avatar with Humanoid Animator driving, overhead nameplate billboard,
    /// snapshot smoothing / dead-reckoning interpolation, and jump/land/work animation triggers.
    /// Completely decoupled from local PlayerController input so remote updates never overwrite local movement.
    /// </summary>
    public sealed class RemotePlayerAvatar : MonoBehaviour
    {
        private const float TeleportSnapThresholdMeters = 12f;
        private const float PositionLerpSpeed = 14f;
        private const float RotationLerpSpeed = 16f;
        private const float MaxExtrapolationSeconds = 0.18f;

        private PlayerAnimatorBridge _animBridge;
        private Animator _cachedAnimator;
        private bool _hasSpeed;
        private bool _hasSpeedNorm;
        private bool _hasIsGrounded;
        private bool _hasVertVel;
        private bool _hasTurnRate;
        private bool _hasJump;
        private bool _hasLand;
        private bool _hasIsWorking;
        private TextMesh _nameplateText;
        private Transform _nameplateTransform;
        private Camera _cachedCam;

        private Vector3 _targetPos;
        private Vector3 _targetVel;
        private float _targetRotY;
        private float _targetSpeed;
        private float _targetVertVel;
        private bool _targetGrounded = true;
        private bool _wasGrounded = true;
        private string _targetAnimState = "Idle";
        private int _lastSeqTick = -1;
        private float _lastPacketTime;
        private float _prevYaw;
        private string _connectionStatus = "Connected";
        private static readonly int AnimSpeedHash = Animator.StringToHash("Speed");
        private static readonly int AnimSpeedNormHash = Animator.StringToHash("SpeedNorm");
        private static readonly int AnimIsGroundedHash = Animator.StringToHash("IsGrounded");
        private static readonly int AnimIsWorkingHash = Animator.StringToHash("IsWorking");

        public string PlayerId { get; private set; }
        public string DisplayName { get; private set; }
        public int Level { get; private set; } = 1;
        public string Profession { get; private set; } = "CivilEngineer";
        public string CurrentAnimState => _targetAnimState;
        public bool IsInitialized { get; private set; }

        public void Initialize(RoomMemberPresence member)
        {
            if (member == null) return;
            PlayerId = member.playerId;
            DisplayName = string.IsNullOrWhiteSpace(member.displayName) ? member.username : member.displayName;
            Level = Math.Max(1, member.level);
            Profession = string.IsNullOrWhiteSpace(member.profession) ? "CivilEngineer" : member.profession;
            _connectionStatus = string.IsNullOrWhiteSpace(member.connectionState) ? "Connected" : member.connectionState;

            Vector3 spawnPos = new Vector3(member.x, member.y, member.z);
            transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, member.rotY, 0f));
            _targetPos = spawnPos;
            _targetRotY = member.rotY;
            _prevYaw = member.rotY;
            _lastPacketTime = Time.unscaledTime;

            SpawnVisualRig();
            BuildNameplate();
            RefreshNameplate();
            IsInitialized = true;
        }

        public void ApplySnapshot(RoomAvatarTransformDto dto)
        {
            if (dto == null || dto.playerId != PlayerId) return;
            if (dto.seqTick > 0 && dto.seqTick <= _lastSeqTick) return; // Reject stale out-of-order packets
            if (dto.seqTick > 0) _lastSeqTick = dto.seqTick;

            if (!string.IsNullOrWhiteSpace(dto.displayName)) DisplayName = dto.displayName;
            if (dto.level > 0) Level = dto.level;
            if (!string.IsNullOrWhiteSpace(dto.profession)) Profession = dto.profession;

            Vector3 incomingPos = new Vector3(dto.x, dto.y, dto.z);
            if ((incomingPos - transform.position).sqrMagnitude > TeleportSnapThresholdMeters * TeleportSnapThresholdMeters)
            {
                transform.position = incomingPos;
            }

            _targetPos = incomingPos;
            _targetVel = new Vector3(dto.vx, 0f, dto.vz);
            _targetRotY = dto.rotY;
            _targetSpeed = Mathf.Max(0f, dto.speed);
            _targetVertVel = dto.vy;

            bool nextGrounded = dto.grounded;
            if (!nextGrounded && _wasGrounded)
            {
                if (_hasJump && _hasLand) _animBridge?.TriggerJump();
            }
            else if (nextGrounded && !_wasGrounded)
            {
                if (_hasLand) _animBridge?.TriggerLand();
            }
            _targetGrounded = nextGrounded;
            _wasGrounded = nextGrounded;

            _targetAnimState = string.IsNullOrWhiteSpace(dto.animState) ? "Idle" : dto.animState;
            _connectionStatus = "Connected";
            _lastPacketTime = Time.unscaledTime;
            RefreshNameplate();
        }

        public void SetConnectionState(string state)
        {
            _connectionStatus = string.IsNullOrWhiteSpace(state) ? "Connected" : state;
            RefreshNameplate();
        }

        private void Update()
        {
            if (!IsInitialized) return;

            float dtSincePacket = Mathf.Clamp(Time.unscaledTime - _lastPacketTime, 0f, MaxExtrapolationSeconds);
            Vector3 predictedTarget = _targetPos + _targetVel * dtSincePacket;
            transform.position = Vector3.Lerp(transform.position, predictedTarget, 1f - Mathf.Exp(-PositionLerpSpeed * Time.deltaTime));

            Quaternion desiredRot = Quaternion.Euler(0f, _targetRotY, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-RotationLerpSpeed * Time.deltaTime));

            float turnRate = Mathf.DeltaAngle(_prevYaw, transform.eulerAngles.y) / Mathf.Max(0.0001f, Time.deltaTime);
            _prevYaw = transform.eulerAngles.y;

            if (_animBridge != null && _hasVertVel && _hasTurnRate)
            {
                _animBridge.UpdateLocomotion(_targetSpeed, 9.0f, _targetGrounded, _targetVertVel, turnRate);
            }
            else if (_cachedAnimator != null && _cachedAnimator.runtimeAnimatorController != null)
            {
                if (_hasSpeed) _cachedAnimator.SetFloat(AnimSpeedHash, _targetSpeed, 0.08f, Time.deltaTime);
                if (_hasSpeedNorm) _cachedAnimator.SetFloat(AnimSpeedNormHash, Mathf.Clamp01(_targetSpeed / 9.0f), 0.08f, Time.deltaTime);
                if (_hasIsGrounded) _cachedAnimator.SetBool(AnimIsGroundedHash, _targetGrounded);
            }

            if (_cachedAnimator != null && _cachedAnimator.runtimeAnimatorController != null && _hasIsWorking)
            {
                bool working = string.Equals(_targetAnimState, "Work", StringComparison.OrdinalIgnoreCase);
                _cachedAnimator.SetBool(AnimIsWorkingHash, working);
            }
        }

        private void LateUpdate()
        {
            if (_nameplateTransform == null) return;
            if (_cachedCam == null) _cachedCam = Camera.main;
            if (_cachedCam != null)
            {
                Vector3 fwd = _cachedCam.transform.forward;
                _nameplateTransform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            }
        }

        private void SpawnVisualRig()
        {
            string prefabPath = ResolveWorkerPrefabPath(Profession);
            GameObject prefab = Resources.Load<GameObject>(prefabPath) ?? Resources.Load<GameObject>("Characters/PFB_WorkerVisual");
            GameObject visual;
            if (prefab != null)
            {
                visual = Instantiate(prefab, transform);
                visual.name = "RemoteVisual";
                // Ensure remote avatar does not collide with local player's CharacterController or camera SphereCast
                foreach (var col in visual.GetComponentsInChildren<Collider>(true))
                {
                    col.isTrigger = true;
                }
            }
            else
            {
                visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.transform.SetParent(transform, false);
                visual.transform.localPosition = new Vector3(0f, 0.95f, 0f);
                var col = visual.GetComponent<Collider>();
                if (col != null) col.isTrigger = true;
            }

            _animBridge = gameObject.AddComponent<PlayerAnimatorBridge>();
            _animBridge.BindRig(visual);
            _cachedAnimator = _animBridge.TargetAnimator;
            CacheAnimatorParameters();
        }

        private void CacheAnimatorParameters()
        {
            _hasSpeed = false;
            _hasSpeedNorm = false;
            _hasIsGrounded = false;
            _hasVertVel = false;
            _hasTurnRate = false;
            _hasJump = false;
            _hasLand = false;
            _hasIsWorking = false;

            if (_cachedAnimator == null || _cachedAnimator.runtimeAnimatorController == null) return;
            for (int i = 0; i < _cachedAnimator.parameterCount; i++)
            {
                switch (_cachedAnimator.GetParameter(i).name)
                {
                    case "Speed": _hasSpeed = true; break;
                    case "SpeedNorm": _hasSpeedNorm = true; break;
                    case "IsGrounded": _hasIsGrounded = true; break;
                    case "VertVel": _hasVertVel = true; break;
                    case "TurnRate": _hasTurnRate = true; break;
                    case "Jump": _hasJump = true; break;
                    case "Land": _hasLand = true; break;
                    case "IsWorking": _hasIsWorking = true; break;
                }
            }
        }

        private void BuildNameplate()
        {
            var npGo = new GameObject("Nameplate");
            _nameplateTransform = npGo.transform;
            _nameplateTransform.SetParent(transform, false);
            _nameplateTransform.localPosition = new Vector3(0f, 2.25f, 0f);
            _nameplateTransform.localScale = Vector3.one * 0.08f;

            _nameplateText = npGo.AddComponent<TextMesh>();
            _nameplateText.alignment = TextAlignment.Center;
            _nameplateText.anchor = TextAnchor.MiddleCenter;
            _nameplateText.characterSize = 1f;
            _nameplateText.fontSize = 36;
            _nameplateText.fontStyle = FontStyle.Bold;
        }

        private void RefreshNameplate()
        {
            if (_nameplateText == null) return;
            string reconTag = _connectionStatus == "Reconnecting" ? " [RECONNECTING]" : string.Empty;
            _nameplateText.text = $"{DisplayName} (Lv.{Level})\n[{Profession}]{reconTag}";
            _nameplateText.color = _connectionStatus == "Reconnecting"
                ? new Color(1f, 0.72f, 0.28f)
                : new Color(0.86f, 0.96f, 1f);
        }

        private static string ResolveWorkerPrefabPath(string profession)
        {
            return profession switch
            {
                "CivilEngineer" => "Workers/PFB_Worker_CivilEngineer",
                "SiteSupervisor" => "Workers/PFB_Worker_SiteSupervisor",
                "Mason" => "Workers/PFB_Worker_Mason",
                "Carpenter" => "Workers/PFB_Worker_Carpenter",
                "Electrician" => "Workers/PFB_Worker_Electrician",
                "Plumber" => "Workers/PFB_Worker_Plumber",
                _ => "Characters/PFB_WorkerVisual"
            };
        }
    }
}
