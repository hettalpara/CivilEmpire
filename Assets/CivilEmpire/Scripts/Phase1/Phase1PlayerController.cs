using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Phase1
{
    public enum PlayerMotionState
    {
        Idle = 0,
        Walking = 1,
        Running = 2,
        Jumping = 3
    }

    public readonly struct Phase1PlayerStatsChangedEvent : IGameEvent
    {
        public readonly PlayerMotionState MotionState;
        public readonly float SpeedMps;
        public readonly bool IsRunToggled;

        public Phase1PlayerStatsChangedEvent(PlayerMotionState state, float speed, bool runToggled)
        {
            MotionState = state;
            SpeedMps = speed;
            IsRunToggled = runToggled;
        }
    }

    /// <summary>
    /// Playable Phase 1 character controller with smooth acceleration/deceleration,
    /// Humanoid Animator driving, First/Third-Person head hiding, raycast+proximity
    /// interaction, XP/Level progression, character switching, and versioned local persistence.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class Phase1PlayerController : MonoBehaviour
    {
        [Header("Identity & Progression")]
        [SerializeField] private string playerName = "Alex Mercer";
        [SerializeField] private string playerTitle = "Site Owner / Civil Engineer";
        [SerializeField] private PlayerRole currentRole = PlayerRole.OwnerEngineer;
        [SerializeField] private int playerXp = 0;

        [Header("Locomotion")]
        [SerializeField] private float walkSpeed = 4.6f;
        [SerializeField] private float runSpeed = 8.4f;
        [SerializeField] private float acceleration = 22.0f;
        [SerializeField] private float deceleration = 28.0f;
        [SerializeField] private float airControlFactor = 0.65f;
        [SerializeField] private float jumpHeight = 1.35f;
        [SerializeField] private float gravity = -20.0f;
        [SerializeField] private float turnSmoothSpeed = 14f;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Interaction")]
        [SerializeField] private float probeRadius = 4.2f;
        [SerializeField] private float raycastRange = 6.0f;
        [SerializeField] private LayerMask interactMask = ~0;

        [Header("Persistence")]
        [SerializeField] private bool autoLoadSavedProfile = true;
        [SerializeField] private float autosaveIntervalSeconds = 15f;

        [Header("References")]
        [SerializeField] private Phase1CameraRig cameraRig;
        [SerializeField] private PlayerProceduralAnimator proceduralAnimator;
        [SerializeField] private PlayerAnimatorBridge animatorBridge;
        [SerializeField] private GameObject visualRoot;
        [SerializeField] private GameObject engineerRigPrefab;
        [SerializeField] private GameObject workerRigPrefab;
        [SerializeField] private RuntimeAnimatorController characterAnimatorController;

        private CharacterController _cc;
        private Vector3 _horizontalVelocity;
        private Vector3 _verticalVelocity;
        private Vector2 _virtualMove;
        private bool _runToggled;
        private bool _jumpQueued;
        private float _prevYaw;
        private bool _wasGrounded = true;
        private float _airTime;
        private float _autosaveTimer;
        private InteractableObject _focusedTarget;
        private IWorldInteractable _focusedGeneric;
        private PlayerMotionState _lastPublishedState = (PlayerMotionState)(-1);
        private float _statsPublishTimer;
        private InteractableObject[] _cachedPlots;
        private float _plotCacheTimer;

        public string PlayerName => playerName;
        public string PlayerTitle => currentRole == PlayerRole.OwnerEngineer ? "Site Owner / Civil Engineer" : "Construction Worker";
        public PlayerRole CurrentRole => currentRole;
        public int PlayerXp => playerXp;
        public int PlayerLevel => EconomyMath.CalculateWorkerLevel(playerXp);
        public bool IsRunToggled => _runToggled;
        public bool IsGrounded { get; private set; } = true;
        public bool JustLanded { get; private set; }
        public string LastCollisionName { get; private set; } = string.Empty;
        public string CurrentLocationName { get; private set; } = "Oakwood Avenue";
        public PlayerMotionState MotionState { get; private set; } = PlayerMotionState.Idle;
        public float CurrentHorizontalSpeed { get; private set; }
        public InteractableObject FocusedTarget => _focusedTarget;
        public int InspectedObjectsCount { get; private set; }

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            cameraRig ??= FindAnyObjectByType<Phase1CameraRig>();
            animatorBridge ??= GetComponent<PlayerAnimatorBridge>() ?? gameObject.AddComponent<PlayerAnimatorBridge>();
            proceduralAnimator ??= GetComponentInChildren<PlayerProceduralAnimator>();
            if (visualRoot == null && transform.childCount > 0)
            {
                visualRoot = transform.GetChild(0).gameObject;
            }
            if (visualRoot != null && animatorBridge != null)
            {
                animatorBridge.BindRig(visualRoot, characterAnimatorController);
            }
            _prevYaw = transform.eulerAngles.y;
        }

        private void Start()
        {
            if (autoLoadSavedProfile)
            {
                LoadPlayerProfile();
            }
            UpdateLocationName();
            ApplyCameraVisualVisibility();
            PublishProfile();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<Phase1CameraChangedEvent>(OnCameraChanged);
            EventBus.Subscribe<Phase1ObjectInteractedEvent>(OnInteracted);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<Phase1CameraChangedEvent>(OnCameraChanged);
            EventBus.Unsubscribe<Phase1ObjectInteractedEvent>(OnInteracted);
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus) SavePlayerProfile();
        }

        public void SetVirtualMove(Vector2 move) => _virtualMove = Vector2.ClampMagnitude(move, 1f);
        public void SetRunToggled(bool running)
        {
            _runToggled = running;
            PublishStats();
        }
        public void ToggleRun() => SetRunToggled(!_runToggled);
        public void RequestJump() => _jumpQueued = true;

        public void SetPlayerName(string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) return;
            playerName = newName.Trim();
            PublishProfile();
        }

        public void AwardXp(int amount)
        {
            if (amount <= 0) return;
            playerXp += amount;
            PublishProfile();
        }

        public void ToggleCharacterRole()
        {
            SetRole(currentRole == PlayerRole.OwnerEngineer ? PlayerRole.Worker : PlayerRole.OwnerEngineer);
        }

        public void SetRole(PlayerRole role)
        {
            currentRole = role;
            playerTitle = PlayerTitle;
            SwapCharacterVisual(role == PlayerRole.OwnerEngineer ? engineerRigPrefab : workerRigPrefab);
            PublishProfile();
        }

        public void SwapCharacterVisual(GameObject rigPrefab)
        {
            if (rigPrefab == null) return;
            if (visualRoot != null)
            {
                Destroy(visualRoot);
            }
            visualRoot = Instantiate(rigPrefab, transform);
            visualRoot.name = "VisualRig";
            visualRoot.transform.localPosition = Vector3.zero;
            visualRoot.transform.localRotation = Quaternion.identity;

            if (animatorBridge != null)
            {
                animatorBridge.BindRig(visualRoot, characterAnimatorController);
                ApplyCameraVisualVisibility();
            }
            proceduralAnimator = visualRoot.GetComponentInChildren<PlayerProceduralAnimator>();
        }

        public bool TriggerInteract()
        {
            if (_focusedTarget != null)
            {
                _focusedTarget.Interact(gameObject);
                return true;
            }
            if (_focusedGeneric != null)
            {
                _focusedGeneric.Interact(gameObject);
                return true;
            }
            return false;
        }

        public bool SavePlayerProfile(string slotName = PlayerProfileSaveService.DefaultSlotName)
        {
            var data = new PlayerProfileSaveData
            {
                saveVersion = PlayerProfileSaveData.CurrentSchemaVersion,
                playerName = playerName,
                playerLevel = PlayerLevel,
                playerXp = playerXp,
                cameraMode = (cameraRig != null ? cameraRig.Mode : CameraViewMode.ThirdPerson).ToString(),
                sceneName = CitySceneLoader.ActiveSceneName,
                posX = transform.position.x,
                posY = transform.position.y,
                posZ = transform.position.z,
                yaw = transform.eulerAngles.y,
                role = currentRole.ToString()
            };
            return PlayerProfileSaveService.Save(data, slotName);
        }

        public bool LoadPlayerProfile(string slotName = PlayerProfileSaveService.DefaultSlotName)
        {
            if (!PlayerProfileSaveService.TryLoad(out var data, slotName)) return false;

            playerName = data.playerName;
            playerXp = data.playerXp;

            if (Enum.TryParse<PlayerRole>(data.role, out var parsedRole) && parsedRole != currentRole)
            {
                currentRole = parsedRole;
                playerTitle = PlayerTitle;
                SwapCharacterVisual(currentRole == PlayerRole.OwnerEngineer ? engineerRigPrefab : workerRigPrefab);
            }

            if (cameraRig != null && Enum.TryParse<CameraViewMode>(data.cameraMode, out var parsedCam))
            {
                cameraRig.SetMode(parsedCam);
            }

            if (string.Equals(data.sceneName, CitySceneLoader.ActiveSceneName, StringComparison.OrdinalIgnoreCase))
            {
                bool wasEnabled = _cc.enabled;
                _cc.enabled = false;
                transform.SetPositionAndRotation(
                    new Vector3(data.posX, data.posY, data.posZ),
                    Quaternion.Euler(0f, data.yaw, 0f));
                _cc.enabled = wasEnabled;
                if (cameraRig != null) cameraRig.SetYawPitch(data.yaw, 14f);
            }

            PublishProfile();
            return true;
        }

        private void Update()
        {
            JustLanded = false;
            Vector2 input = ReadInput();
            bool isRunning = _runToggled || (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed);

            bool grounded = CheckGrounded();
            IsGrounded = grounded;

            if (!grounded)
            {
                _airTime += Time.deltaTime;
            }
            else
            {
                if (!_wasGrounded && _airTime > 0.14f)
                {
                    JustLanded = true;
                    animatorBridge?.TriggerLand();
                }
                _airTime = 0f;
                if (_verticalVelocity.y < 0f) _verticalVelocity.y = -2.2f;
            }
            _wasGrounded = grounded;

            float camYaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            Vector3 moveDir = Quaternion.Euler(0f, camYaw, 0f) * new Vector3(input.x, 0f, input.y);
            float targetSpeed = moveDir.sqrMagnitude > 0.002f ? (isRunning ? runSpeed : walkSpeed) * input.magnitude : 0f;
            Vector3 targetHorizVel = moveDir.sqrMagnitude > 0.001f ? moveDir.normalized * targetSpeed : Vector3.zero;

            float rate = (targetSpeed > 0.05f ? acceleration : deceleration) * (grounded ? 1.0f : airControlFactor);
            _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHorizVel, rate * Time.deltaTime);

            if (moveDir.sqrMagnitude > 0.005f)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSmoothSpeed * Time.deltaTime);
            }
            else if (cameraRig != null && cameraRig.Mode == CameraViewMode.FirstPerson)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, camYaw, 0f), turnSmoothSpeed * Time.deltaTime);
            }

            bool jump = _jumpQueued || (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame);
            _jumpQueued = false;
            if (jump && grounded)
            {
                _verticalVelocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
                grounded = false;
                IsGrounded = false;
                _wasGrounded = false;
                animatorBridge?.TriggerJump();
            }

            _verticalVelocity.y += gravity * Time.deltaTime;
            _cc.Move((_horizontalVelocity + _verticalVelocity) * Time.deltaTime);

            CurrentHorizontalSpeed = _horizontalVelocity.magnitude;
            float turnRate = Mathf.DeltaAngle(_prevYaw, transform.eulerAngles.y) / Mathf.Max(0.0001f, Time.deltaTime);
            _prevYaw = transform.eulerAngles.y;

            if (animatorBridge != null && animatorBridge.TargetAnimator != null && animatorBridge.TargetAnimator.runtimeAnimatorController != null)
            {
                animatorBridge.UpdateLocomotion(CurrentHorizontalSpeed, runSpeed, IsGrounded, _verticalVelocity.y, turnRate);
            }
            else if (proceduralAnimator != null)
            {
                proceduralAnimator.UpdateAnimation(CurrentHorizontalSpeed, runSpeed, isRunning, IsGrounded, turnRate);
            }

            MotionState = !IsGrounded
                ? PlayerMotionState.Jumping
                : (CurrentHorizontalSpeed > walkSpeed + 0.5f ? PlayerMotionState.Running :
                    (CurrentHorizontalSpeed > 0.15f ? PlayerMotionState.Walking : PlayerMotionState.Idle));

            _statsPublishTimer += Time.deltaTime;
            if (MotionState != _lastPublishedState || _statsPublishTimer >= 0.25f)
            {
                _statsPublishTimer = 0f;
                UpdateLocationName();
                PublishStats();
            }

            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame) TriggerInteract();
            if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame && cameraRig != null) cameraRig.ToggleFirstThirdPerson();
            if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame) ToggleCharacterRole();

            UpdateInteractionProbe();

            if (autoLoadSavedProfile && autosaveIntervalSeconds > 0f)
            {
                _autosaveTimer += Time.deltaTime;
                if (_autosaveTimer >= autosaveIntervalSeconds)
                {
                    _autosaveTimer = 0f;
                    SavePlayerProfile();
                }
            }
        }

        private bool CheckGrounded()
        {
            if (_cc.isGrounded) return true;
            if (_verticalVelocity.y > 0.5f) return false;
            Vector3 origin = transform.position + Vector3.up * (_cc.radius + 0.08f);
            return Physics.SphereCast(origin, _cc.radius * 0.85f, Vector3.down, out _, 0.20f, groundMask, QueryTriggerInteraction.Ignore);
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.collider != null)
            {
                LastCollisionName = hit.collider.gameObject.name;
            }
        }

        public string GetNearestPlotNavigationSummary()
        {
            _plotCacheTimer -= Time.deltaTime;
            if (_cachedPlots == null || _plotCacheTimer <= 0f)
            {
                _plotCacheTimer = 2.0f;
                var all = FindObjectsByType<InteractableObject>();
                var list = new List<InteractableObject>();
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].IsLandPlot) list.Add(all[i]);
                }
                _cachedPlots = list.ToArray();
            }

            if (_cachedPlots == null || _cachedPlots.Length == 0) return "No surveyed plots nearby";

            InteractableObject nearest = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < _cachedPlots.Length; i++)
            {
                if (_cachedPlots[i] == null) continue;
                float d = Vector3.Distance(transform.position, _cachedPlots[i].transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    nearest = _cachedPlots[i];
                }
            }

            if (nearest == null) return "No surveyed plots nearby";
            Vector3 delta = nearest.transform.position - transform.position;
            string dir = Mathf.Abs(delta.z) >= Mathf.Abs(delta.x)
                ? (delta.z >= 0 ? "N" : "S")
                : (delta.x >= 0 ? "E" : "W");
            string code = string.IsNullOrEmpty(nearest.PlotCode) ? nearest.ObjectName : nearest.PlotCode;
            return bestDist < 12f ? $"{code} (ON SITE)" : $"{code} ({bestDist:F0}m {dir})";
        }

        private void UpdateLocationName()
        {
            Vector3 p = transform.position;
            if (p.z >= 3f && p.z <= 45f && p.x >= -27f && p.x <= 27f)
            {
                CurrentLocationName = "Oakwood Construction Site";
            }
            else if (p.z < -2f && p.z > -16f)
            {
                CurrentLocationName = "Oakwood Main Avenue";
            }
            else if (p.x > 42f)
            {
                CurrentLocationName = "East Commercial Strip";
            }
            else if (p.x < -42f)
            {
                CurrentLocationName = "West Logistics Corridor";
            }
            else
            {
                CurrentLocationName = "Oakwood District";
            }
        }

        private Vector2 ReadInput()
        {
            Vector2 kb = Vector2.zero;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) kb.y += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) kb.y -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) kb.x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) kb.x -= 1f;
            }
            return _virtualMove.sqrMagnitude > 0.001f ? _virtualMove : Vector2.ClampMagnitude(kb, 1f);
        }

        private void UpdateInteractionProbe()
        {
            InteractableObject best = null;
            IWorldInteractable bestGeneric = null;
            float bestScore = float.MaxValue;

            Camera cam = cameraRig != null ? cameraRig.TargetCamera : Camera.main;
            if (cam != null)
            {
                Ray ray = new(cam.transform.position, cam.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, raycastRange, interactMask, QueryTriggerInteraction.Collide))
                {
                    if (hit.transform != transform && !hit.transform.IsChildOf(transform))
                    {
                        var candidate = hit.collider.GetComponentInParent<InteractableObject>();
                        if (candidate != null && Vector3.Distance(transform.position, hit.point) <= candidate.InteractionRadius + 1.5f)
                        {
                            best = candidate;
                            bestGeneric = candidate;
                        }
                        else
                        {
                            bestGeneric = hit.collider.GetComponentInParent<IWorldInteractable>();
                        }
                    }
                }
            }

            if (best == null)
            {
                Collider[] hits = Physics.OverlapSphere(transform.position + Vector3.up, probeRadius, interactMask, QueryTriggerInteraction.Collide);
                for (int i = 0; i < hits.Length; i++)
                {
                    var candidate = hits[i].GetComponentInParent<InteractableObject>();
                    if (candidate == null) continue;
                    float dist = Vector3.Distance(transform.position, hits[i].ClosestPoint(transform.position));
                    if (dist <= candidate.InteractionRadius && dist < bestScore)
                    {
                        bestScore = dist;
                        best = candidate;
                        bestGeneric = candidate;
                    }
                }
            }

            _focusedGeneric = bestGeneric;
            if (best != _focusedTarget)
            {
                _focusedTarget = best;
                EventBus.Publish(new Phase1FocusChangedEvent(best));
            }
        }

        private void ApplyCameraVisualVisibility()
        {
            bool fp = cameraRig != null && cameraRig.Mode == CameraViewMode.FirstPerson;
            if (animatorBridge != null)
            {
                animatorBridge.SetFirstPersonHeadHidden(fp);
            }
            if (visualRoot != null && (animatorBridge == null || animatorBridge.TargetAnimator == null))
            {
                visualRoot.SetActive(!fp);
            }
        }

        private void PublishStats()
        {
            _lastPublishedState = MotionState;
            EventBus.Publish(new Phase1PlayerStatsChangedEvent(MotionState, CurrentHorizontalSpeed, _runToggled));
        }

        private void PublishProfile()
        {
            EventBus.Publish(new PlayerProfileChangedEvent(playerName, PlayerLevel, playerXp, currentRole, CurrentLocationName));
        }

        private void OnCameraChanged(Phase1CameraChangedEvent evt)
        {
            ApplyCameraVisualVisibility();
        }

        private void OnInteracted(Phase1ObjectInteractedEvent evt)
        {
            InspectedObjectsCount++;
            if (evt.Target != null && evt.Target.TimesInspected == 1)
            {
                AwardXp(25);
            }
            PublishStats();
        }
    }
}
