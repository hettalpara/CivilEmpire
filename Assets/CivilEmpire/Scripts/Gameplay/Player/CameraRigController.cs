using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Player
{
    public readonly struct CameraModeChangedEvent : IGameEvent
    {
        public readonly CameraViewMode Mode;
        public CameraModeChangedEvent(CameraViewMode mode) => Mode = mode;
    }

    /// <summary>
    /// Supports First-Person, Third-Person, and Free-Camera modes with touch drag + mouse look + pinch/scroll zoom.
    /// </summary>
    public sealed class CameraRigController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform targetPivot;
        [SerializeField] private Camera targetCamera;

        [Header("Settings")]
        [SerializeField] private CameraViewMode mode = CameraViewMode.ThirdPerson;
        [SerializeField] private float lookSensitivity = 0.22f;
        [SerializeField] private float thirdPersonDistance = 6.5f;
        [SerializeField] private float minZoom = 2.8f;
        [SerializeField] private float maxZoom = 18.0f;
        [SerializeField] private float freeCamSpeed = 24f;
        [SerializeField] private float positionSmoothTime = 0.06f;
        [SerializeField] private float rotationSmoothSpeed = 24f;
        [SerializeField] private Vector3 firstPersonOffset = new(0f, 1.66f, 0.10f);
        [SerializeField] private Vector3 thirdPersonPivotOffset = new(0f, 1.48f, 0f);
        [SerializeField] private LayerMask collisionMask = ~0;

        private float _yaw;
        private float _pitch = 16f;
        private Vector2 _pendingTouchLook;
        private Vector3 _freeCamPos;
        private Vector3 _positionVelocity;
        private Quaternion _smoothedRotation;

        public CameraViewMode Mode => mode;
        public Camera TargetCamera => targetCamera;
        public float Yaw => _yaw;
        public float ThirdPersonDistance => thirdPersonDistance;

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (targetPivot != null) _yaw = targetPivot.eulerAngles.y;
            _freeCamPos = transform.position;
            _smoothedRotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        public void BindTarget(Transform pivot, Camera cam = null)
        {
            targetPivot = pivot;
            if (cam != null) targetCamera = cam;
            if (targetPivot != null)
            {
                _yaw = targetPivot.eulerAngles.y;
            }
        }

        public void SetThirdPersonDistance(float distance)
        {
            thirdPersonDistance = Mathf.Clamp(distance, minZoom, maxZoom);
        }

        public void ToggleFirstThirdPerson()
        {
            SetMode(mode == CameraViewMode.ThirdPerson ? CameraViewMode.FirstPerson : CameraViewMode.ThirdPerson);
        }

        public void SetMode(CameraViewMode nextMode)
        {
            if (mode == nextMode) return;
            mode = nextMode;
            if (mode == CameraViewMode.FreeCamera && targetCamera != null)
            {
                _freeCamPos = targetCamera.transform.position;
            }
            EventBus.Publish(new CameraModeChangedEvent(mode));
        }

        public void CycleMode()
        {
            int next = ((int)mode + 1) % 3;
            SetMode((CameraViewMode)next);
        }

        public void AddLookDelta(Vector2 delta)
        {
            _pendingTouchLook += delta;
        }

        public void AddZoomDelta(float delta)
        {
            thirdPersonDistance = Mathf.Clamp(thirdPersonDistance - delta, minZoom, maxZoom);
        }

        public void MoveFreeCamera(Vector2 moveInput, float verticalInput)
        {
            if (mode != CameraViewMode.FreeCamera) return;
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 move = (rot * new Vector3(moveInput.x, 0f, moveInput.y) + Vector3.up * verticalInput) * (freeCamSpeed * Time.deltaTime);
            _freeCamPos += move;
            _freeCamPos.y = Mathf.Clamp(_freeCamPos.y, 1.5f, 90f);
        }

        private void LateUpdate()
        {
            if (targetCamera == null) return;

            Vector2 look = _pendingTouchLook;
            _pendingTouchLook = Vector2.zero;

            // Optional right-mouse drag on desktop/editor for quick testing
            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                look += Mouse.current.delta.ReadValue();
            }
            if (Mouse.current != null)
            {
                float scroll = Mouse.current.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    AddZoomDelta(scroll * 0.015f);
                }
            }

            if (Touchscreen.current != null)
            {
                var touches = Touchscreen.current.touches;
                if (touches.Count >= 2 && touches[0].isInProgress && touches[1].isInProgress)
                {
                    Vector2 p0 = touches[0].position.ReadValue();
                    Vector2 p1 = touches[1].position.ReadValue();
                    Vector2 d0 = touches[0].delta.ReadValue();
                    Vector2 d1 = touches[1].delta.ReadValue();
                    float pinchDelta = Vector2.Distance(p0, p1) - Vector2.Distance(p0 - d0, p1 - d1);
                    if (Mathf.Abs(pinchDelta) > 0.25f)
                    {
                        AddZoomDelta(pinchDelta * 0.02f);
                    }
                }
            }

            _yaw += look.x * lookSensitivity;
            float pitchMin = mode == CameraViewMode.FirstPerson ? -75f : -28f;
            float pitchMax = mode == CameraViewMode.FirstPerson ? 75f : 65f;
            _pitch = Mathf.Clamp(_pitch - look.y * lookSensitivity, pitchMin, pitchMax);

            Quaternion targetRot = Quaternion.Euler(_pitch, _yaw, 0f);
            _smoothedRotation = Quaternion.Slerp(_smoothedRotation, targetRot, Mathf.Clamp01(rotationSmoothSpeed * Time.deltaTime));

            if (mode == CameraViewMode.FreeCamera)
            {
                targetCamera.transform.SetPositionAndRotation(_freeCamPos, _smoothedRotation);
                return;
            }

            if (targetPivot == null) return;

            if (mode == CameraViewMode.FirstPerson)
            {
                Vector3 eyePos = targetPivot.position + firstPersonOffset;
                targetCamera.transform.SetPositionAndRotation(eyePos, _smoothedRotation);
            }
            else
            {
                Vector3 pivot = targetPivot.position + thirdPersonPivotOffset;
                Vector3 desiredPos = pivot - _smoothedRotation * Vector3.forward * thirdPersonDistance;

                Vector3 dir = desiredPos - pivot;
                float dist = dir.magnitude;
                if (dist > 0.05f && Physics.SphereCast(pivot, 0.22f, dir.normalized, out RaycastHit hit, dist, collisionMask, QueryTriggerInteraction.Ignore))
                {
                    if (hit.transform != targetPivot && !hit.transform.IsChildOf(targetPivot))
                    {
                        desiredPos = pivot + dir.normalized * Mathf.Max(0.8f, hit.distance - 0.15f);
                    }
                }

                Vector3 smoothPos = Vector3.SmoothDamp(targetCamera.transform.position, desiredPos, ref _positionVelocity, positionSmoothTime);
                targetCamera.transform.SetPositionAndRotation(smoothPos, _smoothedRotation);
            }
        }
    }
}
