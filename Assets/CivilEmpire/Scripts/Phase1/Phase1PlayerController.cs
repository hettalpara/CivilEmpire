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
    /// Phase 1 playable character controller: walking, running, smooth turning, jumping,
    /// procedural rig animation, first/third person visibility, and proximity interaction probe.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class Phase1PlayerController : MonoBehaviour
    {
        [Header("Identity")]
        [SerializeField] private string playerName = "Alex Mercer";
        [SerializeField] private string playerTitle = "Site Owner / Civil Engineer";

        [Header("Locomotion")]
        [SerializeField] private float walkSpeed = 4.6f;
        [SerializeField] private float runSpeed = 8.4f;
        [SerializeField] private float jumpHeight = 1.35f;
        [SerializeField] private float gravity = -20.0f;
        [SerializeField] private float turnSmoothSpeed = 14f;

        [Header("Interaction")]
        [SerializeField] private float probeRadius = 4.2f;
        [SerializeField] private LayerMask interactMask = ~0;

        [Header("References")]
        [SerializeField] private Phase1CameraRig cameraRig;
        [SerializeField] private PlayerProceduralAnimator proceduralAnimator;
        [SerializeField] private GameObject visualRoot;

        private CharacterController _cc;
        private Vector3 _verticalVelocity;
        private Vector2 _virtualMove;
        private bool _runToggled;
        private bool _jumpQueued;
        private float _prevYaw;
        private InteractableObject _focusedTarget;
        private PlayerMotionState _lastPublishedState = (PlayerMotionState)(-1);
        private float _statsPublishTimer;
        private InteractableObject[] _cachedPlots;
        private float _plotCacheTimer;

        public string PlayerName => playerName;
        public string PlayerTitle => playerTitle;
        public bool IsRunToggled => _runToggled;
        public PlayerMotionState MotionState { get; private set; } = PlayerMotionState.Idle;
        public float CurrentHorizontalSpeed { get; private set; }
        public InteractableObject FocusedTarget => _focusedTarget;
        public int InspectedObjectsCount { get; private set; }

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            cameraRig ??= FindAnyObjectByType<Phase1CameraRig>();
            proceduralAnimator ??= GetComponentInChildren<PlayerProceduralAnimator>();
            _prevYaw = transform.eulerAngles.y;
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

        public void SetVirtualMove(Vector2 move) => _virtualMove = Vector2.ClampMagnitude(move, 1f);
        public void SetRunToggled(bool running)
        {
            _runToggled = running;
            PublishStats();
        }
        public void ToggleRun() => SetRunToggled(!_runToggled);
        public void RequestJump() => _jumpQueued = true;

        public bool TriggerInteract()
        {
            if (_focusedTarget == null) return false;
            _focusedTarget.Interact(gameObject);
            return true;
        }

        private void Update()
        {
            Vector2 input = ReadInput();
            bool isRunning = _runToggled || (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed);

            bool grounded = _cc.isGrounded;
            if (grounded && _verticalVelocity.y < 0f)
            {
                _verticalVelocity.y = -2.2f;
            }

            float camYaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            Vector3 moveDir = Quaternion.Euler(0f, camYaw, 0f) * new Vector3(input.x, 0f, input.y);
            float targetSpeed = moveDir.sqrMagnitude > 0.002f ? (isRunning ? runSpeed : walkSpeed) * input.magnitude : 0f;

            Vector3 horizontalMove = moveDir.sqrMagnitude > 0.001f ? moveDir.normalized * targetSpeed : Vector3.zero;
            _cc.Move(horizontalMove * Time.deltaTime);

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
            }

            _verticalVelocity.y += gravity * Time.deltaTime;
            _cc.Move(_verticalVelocity * Time.deltaTime);

            CurrentHorizontalSpeed = horizontalMove.magnitude;
            float turnRate = Mathf.DeltaAngle(_prevYaw, transform.eulerAngles.y) / Mathf.Max(0.0001f, Time.deltaTime);
            _prevYaw = transform.eulerAngles.y;

            if (proceduralAnimator != null)
            {
                proceduralAnimator.UpdateAnimation(CurrentHorizontalSpeed, runSpeed, isRunning, grounded, turnRate);
            }

            MotionState = !grounded
                ? PlayerMotionState.Jumping
                : (CurrentHorizontalSpeed > walkSpeed + 0.5f ? PlayerMotionState.Running :
                    (CurrentHorizontalSpeed > 0.15f ? PlayerMotionState.Walking : PlayerMotionState.Idle));

            _statsPublishTimer += Time.deltaTime;
            if (MotionState != _lastPublishedState || _statsPublishTimer >= 0.25f)
            {
                _statsPublishTimer = 0f;
                PublishStats();
            }

            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame) TriggerInteract();
            if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame && cameraRig != null) cameraRig.ToggleFirstThirdPerson();

            UpdateInteractionProbe();
        }

        public string GetNearestPlotNavigationSummary()
        {
            _plotCacheTimer -= Time.deltaTime;
            if (_cachedPlots == null || _plotCacheTimer <= 0f)
            {
                _plotCacheTimer = 2.0f;
                var all = FindObjectsByType<InteractableObject>(FindObjectsSortMode.None);
                var list = new System.Collections.Generic.List<InteractableObject>();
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

        private Vector2 ReadInput()
        {
            Vector2 kb = Vector2.zero;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed) kb.y += 1f;
                if (Keyboard.current.sKey.isPressed) kb.y -= 1f;
                if (Keyboard.current.dKey.isPressed) kb.x += 1f;
                if (Keyboard.current.aKey.isPressed) kb.x -= 1f;
            }
            return _virtualMove.sqrMagnitude > 0.001f ? _virtualMove : Vector2.ClampMagnitude(kb, 1f);
        }

        private void UpdateInteractionProbe()
        {
            InteractableObject best = null;
            float bestScore = float.MaxValue;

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
                }
            }

            if (best != _focusedTarget)
            {
                _focusedTarget = best;
                EventBus.Publish(new Phase1FocusChangedEvent(best));
            }
        }

        private void PublishStats()
        {
            _lastPublishedState = MotionState;
            EventBus.Publish(new Phase1PlayerStatsChangedEvent(MotionState, CurrentHorizontalSpeed, _runToggled));
        }

        private void OnCameraChanged(Phase1CameraChangedEvent evt)
        {
            if (visualRoot != null)
            {
                visualRoot.SetActive(evt.Mode != CameraViewMode.FirstPerson);
            }
        }

        private void OnInteracted(Phase1ObjectInteractedEvent evt)
        {
            InspectedObjectsCount++;
            PublishStats();
        }
    }
}
