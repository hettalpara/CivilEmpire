using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Phase1
{
    public readonly struct Phase1CameraChangedEvent : IGameEvent
    {
        public readonly CameraViewMode Mode;
        public Phase1CameraChangedEvent(CameraViewMode mode) => Mode = mode;
    }

    /// <summary>
    /// Smooth and responsive First-Person <-> Third-Person camera rig with touch drag look,
    /// pinch/scroll zoom, and third-person wall collision avoidance.
    /// </summary>
    public sealed class Phase1CameraRig : MonoBehaviour
    {
        [Header("Target & Camera")]
        [SerializeField] private Transform targetPivot;
        [SerializeField] private Camera targetCamera;

        [Header("Camera Modes")]
        [SerializeField] private CameraViewMode mode = CameraViewMode.ThirdPerson;
        [SerializeField] private Vector3 firstPersonEyeOffset = new(0f, 1.66f, 0.10f);
        [SerializeField] private Vector3 thirdPersonPivotOffset = new(0f, 1.50f, 0f);
        [SerializeField] private float thirdPersonDistance = 5.5f;
        [SerializeField] private float minDistance = 2.6f;
        [SerializeField] private float maxDistance = 12.0f;

        [Header("Responsiveness & Smoothing")]
        [SerializeField] private float lookSensitivity = 0.24f;
        [SerializeField] private float positionSmoothTime = 0.06f;
        [SerializeField] private float rotationSmoothSpeed = 24f;
        [SerializeField] private LayerMask collisionMask = ~0;

        private float _yaw;
        private float _pitch = 14f;
        private Vector2 _touchLookDelta;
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
            _smoothedRotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        public void BindTarget(Transform pivot, Camera cam = null)
        {
            targetPivot = pivot;
            if (cam != null) targetCamera = cam;
            if (targetPivot != null) _yaw = targetPivot.eulerAngles.y;
        }

        public void SetThirdPersonDistance(float dist)
        {
            thirdPersonDistance = Mathf.Clamp(dist, minDistance, maxDistance);
        }

        public void SetYawPitch(float yaw, float pitch)
        {
            _yaw = yaw;
            _pitch = Mathf.Clamp(pitch, -65f, 65f);
            _smoothedRotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        public void SetMode(CameraViewMode nextMode)
        {
            // Phase 1 toggles cleanly between FirstPerson and ThirdPerson
            if (nextMode == CameraViewMode.FreeCamera) nextMode = CameraViewMode.ThirdPerson;
            if (mode == nextMode) return;
            mode = nextMode;
            EventBus.Publish(new Phase1CameraChangedEvent(mode));
        }

        public void ToggleFirstThirdPerson()
        {
            SetMode(mode == CameraViewMode.ThirdPerson ? CameraViewMode.FirstPerson : CameraViewMode.ThirdPerson);
        }

        public void AddLookDelta(Vector2 delta) => _touchLookDelta += delta;

        public void AddZoomDelta(float delta)
        {
            thirdPersonDistance = Mathf.Clamp(thirdPersonDistance - delta, minDistance, maxDistance);
        }

        private void LateUpdate()
        {
            if (targetCamera == null || targetPivot == null) return;

            Vector2 look = _touchLookDelta;
            _touchLookDelta = Vector2.zero;

            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                look += Mouse.current.delta.ReadValue();
            }
            if (Mouse.current != null)
            {
                float scroll = Mouse.current.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) AddZoomDelta(scroll * 0.015f);
            }

            // Mobile two-finger pinch zoom
            if (Touchscreen.current != null)
            {
                var touches = Touchscreen.current.touches;
                if (touches.Count >= 2 && touches[0].isInProgress && touches[1].isInProgress)
                {
                    Vector2 p0 = touches[0].position.ReadValue();
                    Vector2 p1 = touches[1].position.ReadValue();
                    Vector2 d0 = touches[0].delta.ReadValue();
                    Vector2 d1 = touches[1].delta.ReadValue();
                    float prevDist = Vector2.Distance(p0 - d0, p1 - d1);
                    float curDist = Vector2.Distance(p0, p1);
                    float pinchDelta = curDist - prevDist;
                    if (Mathf.Abs(pinchDelta) > 0.25f)
                    {
                        AddZoomDelta(pinchDelta * 0.02f);
                    }
                }
            }

            _yaw += look.x * lookSensitivity;
            float pitchLimitMin = mode == CameraViewMode.FirstPerson ? -75f : -28f;
            float pitchLimitMax = mode == CameraViewMode.FirstPerson ? 75f : 65f;
            _pitch = Mathf.Clamp(_pitch - look.y * lookSensitivity, pitchLimitMin, pitchLimitMax);

            Quaternion targetRot = Quaternion.Euler(_pitch, _yaw, 0f);
            _smoothedRotation = Quaternion.Slerp(_smoothedRotation, targetRot, Mathf.Clamp01(rotationSmoothSpeed * Time.deltaTime));

            Vector3 desiredPos;
            if (mode == CameraViewMode.FirstPerson)
            {
                desiredPos = targetPivot.position + firstPersonEyeOffset;
                targetCamera.transform.SetPositionAndRotation(desiredPos, _smoothedRotation);
                return;
            }

            Vector3 pivot = targetPivot.position + thirdPersonPivotOffset;
            desiredPos = pivot - _smoothedRotation * Vector3.forward * thirdPersonDistance;

            Vector3 rayDir = desiredPos - pivot;
            float dist = rayDir.magnitude;
            if (dist > 0.05f && Physics.SphereCast(pivot, 0.22f, rayDir.normalized, out RaycastHit hit, dist, collisionMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform != targetPivot && !hit.transform.IsChildOf(targetPivot))
                {
                    desiredPos = pivot + rayDir.normalized * Mathf.Max(0.9f, hit.distance - 0.15f);
                }
            }

            Vector3 smoothPos = Vector3.SmoothDamp(targetCamera.transform.position, desiredPos, ref _positionVelocity, positionSmoothTime);
            targetCamera.transform.SetPositionAndRotation(smoothPos, _smoothedRotation);
        }
    }
}
