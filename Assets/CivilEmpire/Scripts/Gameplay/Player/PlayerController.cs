using CivilEmpire.Core;
using CivilEmpire.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Player
{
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
    /// camera-relative locomotion, and world interaction raycasting.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerController : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField] private float walkSpeed = 5.5f;
        [SerializeField] private float sprintSpeed = 9.0f;
        [SerializeField] private float jumpHeight = 1.35f;
        [SerializeField] private float gravity = -19.6f;
        [SerializeField] private float rotationSpeed = 12f;

        [Header("Interaction")]
        [SerializeField] private float interactRange = 4.5f;
        [SerializeField] private LayerMask interactMask = ~0;

        [Header("References")]
        [SerializeField] private CameraRigController cameraRig;
        [SerializeField] private GameObject visualRoot;

        private CharacterController _cc;
        private Vector3 _velocity;
        private Vector2 _virtualMove;
        private bool _virtualSprint;
        private bool _jumpRequested;
        private IInteractable _focused;
        private string _lastPrompt;

        public PlayerRole CurrentRole { get; private set; } = PlayerRole.OwnerEngineer;
        public bool IsDriving { get; private set; }

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRigController>();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<CameraModeChangedEvent>(OnCameraModeChanged);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<CameraModeChangedEvent>(OnCameraModeChanged);
        }

        public void SetVirtualMove(Vector2 move) => _virtualMove = Vector2.ClampMagnitude(move, 1f);
        public void SetVirtualSprint(bool sprint) => _virtualSprint = sprint;
        public void RequestJump() => _jumpRequested = true;

        public void SetRole(PlayerRole role)
        {
            CurrentRole = role;
            EventBus.Publish(new RoleChangedEvent(role));
        }

        public void ToggleRole()
        {
            SetRole(CurrentRole == PlayerRole.OwnerEngineer ? PlayerRole.Worker : PlayerRole.OwnerEngineer);
        }

        public void SetDrivingState(bool driving)
        {
            IsDriving = driving;
            _cc.enabled = !driving;
            if (visualRoot != null) visualRoot.SetActive(!driving);
        }

        public void TriggerInteract()
        {
            _focused?.Interact(gameObject);
        }

        private void Update()
        {
            if (IsDriving) return;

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
            UpdateInteractionProbe();

            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
            {
                TriggerInteract();
            }
            if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame && cameraRig != null)
            {
                cameraRig.CycleMode();
            }
        }

        private Vector2 ReadCombinedMoveInput()
        {
            Vector2 kb = Vector2.zero;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed) kb.y += 1f;
                if (Keyboard.current.sKey.isPressed) kb.y -= 1f;
                if (Keyboard.current.dKey.isPressed) kb.x += 1f;
                if (Keyboard.current.aKey.isPressed) kb.x -= 1f;
            }
            Vector2 combined = _virtualMove.sqrMagnitude > 0.001f ? _virtualMove : kb;
            return Vector2.ClampMagnitude(combined, 1f);
        }

        private void UpdateLocomotion(Vector2 input)
        {
            bool isGrounded = _cc.isGrounded;
            if (isGrounded && _velocity.y < 0f) _velocity.y = -2f;

            float yaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 moveDir = yawRot * new Vector3(input.x, 0f, input.y);

            bool sprinting = _virtualSprint || (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed);
            float speed = sprinting ? sprintSpeed : walkSpeed;

            _cc.Move(moveDir * (speed * Time.deltaTime));

            if (moveDir.sqrMagnitude > 0.01f)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
            }
            else if (cameraRig != null && cameraRig.Mode == CameraViewMode.FirstPerson)
            {
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            bool jumpPressed = _jumpRequested || (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame);
            _jumpRequested = false;
            if (jumpPressed && isGrounded)
            {
                _velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }

            _velocity.y += gravity * Time.deltaTime;
            _cc.Move(_velocity * Time.deltaTime);
        }

        private void UpdateInteractionProbe()
        {
            Camera cam = cameraRig != null ? cameraRig.TargetCamera : Camera.main;
            if (cam == null) return;

            IInteractable next = null;
            Ray ray = new(cam.transform.position, cam.transform.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, interactRange + 4f, interactMask, QueryTriggerInteraction.Collide))
            {
                next = hit.collider.GetComponentInParent<IInteractable>();
            }

            if (next == null)
            {
                // Proximity fallback for third-person / mobile touch ergonomics
                Collider[] nearby = Physics.OverlapSphere(transform.position + Vector3.up, 2.8f, interactMask, QueryTriggerInteraction.Collide);
                float bestDist = float.MaxValue;
                for (int i = 0; i < nearby.Length; i++)
                {
                    var candidate = nearby[i].GetComponentInParent<IInteractable>();
                    if (candidate == null) continue;
                    float d = Vector3.Distance(transform.position, nearby[i].transform.position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        next = candidate;
                    }
                }
            }

            _focused = next;
            string prompt = next != null ? next.InteractionPrompt : string.Empty;
            if (prompt != _lastPrompt)
            {
                _lastPrompt = prompt;
                EventBus.Publish(new InteractableFocusedEvent(next != null, prompt));
            }
        }

        private void OnCameraModeChanged(CameraModeChangedEvent evt)
        {
            if (visualRoot != null && !IsDriving)
            {
                visualRoot.SetActive(evt.Mode != CameraViewMode.FirstPerson);
            }
        }
    }
}
