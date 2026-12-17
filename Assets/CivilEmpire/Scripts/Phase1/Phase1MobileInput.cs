using UnityEngine;
using UnityEngine.EventSystems;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Multi-touch-safe virtual thumbstick for Android movement with deadzone and smooth reset.
    /// </summary>
    public sealed class Phase1Joystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerExitHandler
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private RectTransform handle;
        [SerializeField] private float handleRange = 64f;
        [SerializeField] private float deadzone = 0.08f;
        [SerializeField] private Phase1PlayerController player;

        private int _activePointerId = int.MinValue;

        public Vector2 Value { get; private set; }

        public void Bind(RectTransform bg, RectTransform knob, Phase1PlayerController target)
        {
            background = bg;
            handle = knob;
            player = target;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;
            _activePointerId = eventData.pointerId;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;
            if (background == null || handle == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(background, eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                return;
            }
            Vector2 clamped = Vector2.ClampMagnitude(local, handleRange);
            handle.anchoredPosition = clamped;
            Vector2 raw = clamped / Mathf.Max(1f, handleRange);
            Value = raw.magnitude < deadzone ? Vector2.zero : raw;
            if (player != null) player.SetVirtualMove(Value);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;
            ResetStick();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // Keep tracking while dragging outside the ring until finger lifts
        }

        private void OnDisable() => ResetStick();

        private void ResetStick()
        {
            _activePointerId = int.MinValue;
            Value = Vector2.zero;
            if (handle != null) handle.anchoredPosition = Vector2.zero;
            if (player != null) player.SetVirtualMove(Vector2.zero);
        }
    }

    /// <summary>
    /// Multi-touch-safe right-screen camera rotation pad; ignores drags started on UI buttons.
    /// </summary>
    public sealed class Phase1LookPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private Phase1CameraRig cameraRig;
        private int _activePointerId = int.MinValue;

        public void Bind(Phase1CameraRig rig) => cameraRig = rig;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;
            _activePointerId = eventData.pointerId;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId || cameraRig == null) return;
            Vector2 delta = Vector2.ClampMagnitude(eventData.delta, 120f);
            cameraRig.AddLookDelta(delta);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _activePointerId)
            {
                _activePointerId = int.MinValue;
            }
        }

        private void OnDisable() => _activePointerId = int.MinValue;
    }
}
