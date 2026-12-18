using System;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Player
{
    public readonly struct FocusedPlotChangedEvent : IGameEvent
    {
        public readonly LandPlot Plot;
        public FocusedPlotChangedEvent(LandPlot plot) => Plot = plot;
    }

    public readonly struct RoleChangedEvent : IGameEvent
    {
        public readonly PlayerRole Role;
        public RoleChangedEvent(PlayerRole role) => Role = role;
    }

    public readonly struct InteractableFocusedEvent : IGameEvent
    {
        public readonly string Prompt;
        public readonly bool HasTarget;
        public InteractableFocusedEvent(bool hasTarget, string prompt)
        {
            HasTarget = hasTarget;
            Prompt = prompt;
        }
    }

    /// <summary>
    /// Mobile + desktop player character controller supporting Owner/Engineer & Worker roles,
    /// smooth acceleration/deceleration, Humanoid Animator driving, First/Third-Person cameras,
    /// hybrid raycast+proximity interaction, and versioned local player persistence.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerController : MonoBehaviour
    {
        [Header("Identity & Progression")]
        [SerializeField] private string playerName = "Alex Mercer";
        [SerializeField] private int playerXp = 0;

        [Header("Movement")]
        [SerializeField] private float walkSpeed = 5.2f;
        [SerializeField] private float sprintSpeed = 9.0f;
        [SerializeField] private float acceleration = 22.0f;
        [SerializeField] private float deceleration = 28.0f;
        [SerializeField] private float airControlFactor = 0.65f;
        [SerializeField] private float jumpHeight = 1.35f;
        [SerializeField] private float gravity = -19.6f;
        [SerializeField] private float rotationSpeed = 14f;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Interaction")]
        [SerializeField] private float interactRange = 5.0f;
        [SerializeField] private LayerMask interactMask = ~0;

        [Header("Persistence")]
        [SerializeField] private bool autoLoadSavedProfile = true;
        [SerializeField] private float autosaveIntervalSeconds = 15f;

        [Header("References")]
        [SerializeField] private CameraRigController cameraRig;
        [SerializeField] private GameObject visualRoot;
        [SerializeField] private PlayerAnimatorBridge animatorBridge;
        [SerializeField] private GameObject engineerRigPrefab;
        [SerializeField] private GameObject workerRigPrefab;
        [SerializeField] private RuntimeAnimatorController characterAnimatorController;

        private CharacterController _cc;
        private Vector3 _horizontalVelocity;
        private Vector3 _velocity;
        private Vector2 _virtualMove;
        private bool _virtualSprint;
        private bool _jumpRequested;
        private bool _wasGrounded = true;
        private float _airTime;
        private float _prevYaw;
        private float _autosaveTimer;
        private IWorldInteractable _focused;
        private LandPlot _focusedPlot;
        private string _lastPrompt;
        private readonly Collider[] _overlapBuffer = new Collider[24];

        public string PlayerName => playerName;
        public LandPlot FocusedPlot => _focusedPlot;
        public int PlayerXp => playerXp;
        public int PlayerLevel => EconomyMath.CalculateWorkerLevel(playerXp);
        public PlayerRole CurrentRole { get; private set; } = PlayerRole.OwnerEngineer;
        public bool IsDriving { get; private set; }
        public bool IsGrounded { get; private set; } = true;
        public bool JustLanded { get; private set; }
        public float CurrentHorizontalSpeed { get; private set; }
        public Vector3 HorizontalVelocityVector => _horizontalVelocity;
        public float VerticalVelocityValue => _velocity.y;
        public float SprintSpeed => sprintSpeed;
        public float TurnRateDegPerSec { get; private set; }
        public string CurrentAnimStateLabel
        {
            get
            {
                if (!IsGrounded) return "Jump";
                if (CurrentHorizontalSpeed >= sprintSpeed * 0.72f) return "Run";
                if (CurrentHorizontalSpeed > 0.15f) return "Walk";
                return "Idle";
            }
        }
        public string CurrentLocationName { get; private set; } = "Central Plaza";
        public string LastCollisionName { get; private set; } = string.Empty;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRigController>();
            animatorBridge ??= GetComponent<PlayerAnimatorBridge>() ?? gameObject.AddComponent<PlayerAnimatorBridge>();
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
            EventBus.Subscribe<CameraModeChangedEvent>(OnCameraModeChanged);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<CameraModeChangedEvent>(OnCameraModeChanged);
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus) SavePlayerProfile();
        }

        public void SetVirtualMove(Vector2 move) => _virtualMove = Vector2.ClampMagnitude(move, 1f);
        public void SetVirtualSprint(bool sprint) => _virtualSprint = sprint;
        public void ToggleSprint() => _virtualSprint = !_virtualSprint;
        public bool IsSprintToggled => _virtualSprint;
        public void RequestJump() => _jumpRequested = true;

        public void SetPlayerName(string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) return;
            playerName = newName.Trim();
            PublishProfile();
        }

        public void AwardXp(int xp)
        {
            if (xp <= 0) return;
            playerXp += xp;
            PublishProfile();
        }

        public void SetRole(PlayerRole role)
        {
            CurrentRole = role;
            SwapCharacterVisual(role == PlayerRole.OwnerEngineer ? engineerRigPrefab : workerRigPrefab);
            EventBus.Publish(new RoleChangedEvent(role));
            PublishProfile();
        }

        public void ToggleRole()
        {
            SetRole(CurrentRole == PlayerRole.OwnerEngineer ? PlayerRole.Worker : PlayerRole.OwnerEngineer);
        }

        public void SwapCharacterVisual(GameObject rigPrefab)
        {
            if (rigPrefab == null) return;
            if (visualRoot != null)
            {
                Destroy(visualRoot);
            }
            visualRoot = Instantiate(rigPrefab, transform);
            visualRoot.name = "Visual";
            visualRoot.transform.localPosition = Vector3.zero;
            visualRoot.transform.localRotation = Quaternion.identity;
            if (animatorBridge != null)
            {
                animatorBridge.BindRig(visualRoot, characterAnimatorController);
                ApplyCameraVisualVisibility();
            }
        }

        public void SetDrivingState(bool driving)
        {
            IsDriving = driving;
            _cc.enabled = !driving;
            if (visualRoot != null) visualRoot.SetActive(!driving);
        }

        public void TriggerInteract()
        {
            IWorldInteractable target = _focused ?? _focusedPlot;
            if (target == null) return;
            target.Interact(gameObject);
            AwardXp(15);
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
                role = CurrentRole.ToString()
            };
            return PlayerProfileSaveService.Save(data, slotName);
        }

        public bool LoadPlayerProfile(string slotName = PlayerProfileSaveService.DefaultSlotName)
        {
            if (!PlayerProfileSaveService.TryLoad(out var data, slotName)) return false;

            playerName = data.playerName;
            playerXp = data.playerXp;

            if (Enum.TryParse<PlayerRole>(data.role, out var parsedRole) && parsedRole != CurrentRole)
            {
                SetRole(parsedRole);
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
            }

            PublishProfile();
            return true;
        }

        private void Update()
        {
            if (IsDriving) return;
            JustLanded = false;

            Vector2 input = ReadCombinedMoveInput();
            if (cameraRig != null && cameraRig.Mode == CameraViewMode.FreeCamera)
            {
                float vert = 0f;
                if (Keyboard.current != null)
                {
                    if (Keyboard.current.eKey.isPressed) vert += 1f;
                    if (Keyboard.current.qKey.isPressed) vert -= 1f;
                }
                cameraRig.MoveFreeCamera(input, vert);
                return;
            }

            UpdateLocomotion(input);
            UpdateLocationName();
            UpdateInteractionProbe();

            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
            {
                TriggerInteract();
            }
            if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame && cameraRig != null)
            {
                cameraRig.ToggleFirstThirdPerson();
            }
            if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame)
            {
                ToggleRole();
            }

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

        private Vector2 ReadCombinedMoveInput()
        {
            Vector2 kb = Vector2.zero;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) kb.y += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) kb.y -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) kb.x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) kb.x -= 1f;
            }
            Vector2 combined = _virtualMove.sqrMagnitude > 0.001f ? _virtualMove : kb;
            return Vector2.ClampMagnitude(combined, 1f);
        }

        private void UpdateLocomotion(Vector2 input)
        {
            bool isGrounded = CheckGrounded();
            IsGrounded = isGrounded;

            if (!isGrounded)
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
                if (_velocity.y < 0f) _velocity.y = -2f;
            }
            _wasGrounded = isGrounded;

            float yaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 moveDir = yawRot * new Vector3(input.x, 0f, input.y);

            bool sprinting = _virtualSprint || (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed);
            float targetSpeed = moveDir.sqrMagnitude > 0.002f ? (sprinting ? sprintSpeed : walkSpeed) * input.magnitude : 0f;
            Vector3 targetHoriz = moveDir.sqrMagnitude > 0.001f ? moveDir.normalized * targetSpeed : Vector3.zero;

            float rate = (targetSpeed > 0.05f ? acceleration : deceleration) * (isGrounded ? 1.0f : airControlFactor);
            _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHoriz, rate * Time.deltaTime);

            if (moveDir.sqrMagnitude > 0.01f)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
            }
            else if (cameraRig != null && cameraRig.Mode == CameraViewMode.FirstPerson)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, yaw, 0f), rotationSpeed * Time.deltaTime);
            }

            bool jumpPressed = _jumpRequested || (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame);
            _jumpRequested = false;
            if (jumpPressed && isGrounded)
            {
                _velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
                isGrounded = false;
                IsGrounded = false;
                _wasGrounded = false;
                animatorBridge?.TriggerJump();
            }

            _velocity.y += gravity * Time.deltaTime;
            _cc.Move((_horizontalVelocity + _velocity) * Time.deltaTime);

            CurrentHorizontalSpeed = _horizontalVelocity.magnitude;
            float turnRate = Mathf.DeltaAngle(_prevYaw, transform.eulerAngles.y) / Mathf.Max(0.0001f, Time.deltaTime);
            TurnRateDegPerSec = turnRate;
            _prevYaw = transform.eulerAngles.y;

            if (animatorBridge != null)
            {
                animatorBridge.UpdateLocomotion(CurrentHorizontalSpeed, sprintSpeed, IsGrounded, _velocity.y, turnRate);
            }
        }

        private bool CheckGrounded()
        {
            if (_cc.isGrounded) return true;
            if (_velocity.y > 0.5f) return false;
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

        private void UpdateLocationName()
        {
            Vector3 p = transform.position;
            if (p.x < -64f && p.z < 0f) CurrentLocationName = "Greenbelt Agricultural Belt";
            else if (Mathf.Abs(p.x) <= 22f && p.z > 42f) CurrentLocationName = "Crosstown Mixed-Use Corridor";
            else if (p.z > 8f && p.x < -8f) CurrentLocationName = "Oakwood Residential District";
            else if (p.z > 8f && p.x > 8f) CurrentLocationName = "Metro Commercial Plaza";
            else if (p.z < -8f) CurrentLocationName = "Ironworks Industrial Park";
            else CurrentLocationName = "Central Civic Avenue";
        }

        private void UpdateInteractionProbe()
        {
            Camera cam = cameraRig != null ? cameraRig.TargetCamera : Camera.main;

            IWorldInteractable next = null;
            if (cam != null)
            {
                Ray ray = new(cam.transform.position, cam.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, interactRange + 6f, interactMask, QueryTriggerInteraction.Collide))
                {
                    if (hit.transform != transform && !hit.transform.IsChildOf(transform))
                    {
                        next = hit.collider.GetComponentInParent<IWorldInteractable>();
                    }
                }
            }

            if (next == null)
            {
                int hitCount = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up, 4.2f, _overlapBuffer, interactMask, QueryTriggerInteraction.Collide);
                float bestDist = float.MaxValue;
                for (int i = 0; i < hitCount; i++)
                {
                    var candidate = _overlapBuffer[i].GetComponentInParent<IWorldInteractable>();
                    if (candidate == null) continue;
                    float d = Vector3.Distance(transform.position, _overlapBuffer[i].ClosestPoint(transform.position));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        next = candidate;
                    }
                }
            }

            _focused = next;

            LandPlot nextPlot = next as LandPlot;
            if (nextPlot == null)
            {
                int plotCount = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up, 3.5f, _overlapBuffer, interactMask, QueryTriggerInteraction.Collide);
                float bestDist = float.MaxValue;
                for (int i = 0; i < plotCount; i++)
                {
                    var lp = _overlapBuffer[i].GetComponentInParent<LandPlot>();
                    if (lp == null) continue;
                    float d = Vector3.Distance(transform.position, lp.InteractionPoint.position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        nextPlot = lp;
                    }
                }
            }

            if (nextPlot != _focusedPlot)
            {
                if (_focusedPlot != null) _focusedPlot.SetHighlighted(false);
                _focusedPlot = nextPlot;
                if (_focusedPlot != null) _focusedPlot.SetHighlighted(true);
                EventBus.Publish(new FocusedPlotChangedEvent(_focusedPlot));
            }

            if (_focused == null && _focusedPlot != null) _focused = _focusedPlot;

            string prompt = _focused != null ? _focused.InteractionPrompt : string.Empty;
            if (prompt != _lastPrompt)
            {
                _lastPrompt = prompt;
                EventBus.Publish(new InteractableFocusedEvent(_focused != null, prompt));
            }
        }

        private void ApplyCameraVisualVisibility()
        {
            if (IsDriving) return;
            bool fp = cameraRig != null && cameraRig.Mode == CameraViewMode.FirstPerson;
            if (animatorBridge != null)
            {
                animatorBridge.SetFirstPersonHeadHidden(fp);
            }
        }

        private void PublishProfile()
        {
            EventBus.Publish(new PlayerProfileChangedEvent(playerName, PlayerLevel, playerXp, CurrentRole, CurrentLocationName));
        }

        private void OnCameraModeChanged(CameraModeChangedEvent evt)
        {
            ApplyCameraVisualVisibility();
        }
    }
}
