using UnityEngine;
using UnityEngine.EventSystems;

namespace CivilEmpire.Player
{
    /// <summary>
    /// Multi-touch-safe on-screen virtual thumbstick for Android locomotion.
    /// </summary>
    public sealed class MobileJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private RectTransform handle;
        [SerializeField] private float handleRange = 55f;
        [SerializeField] private float deadzone = 0.08f;
        [SerializeField] private PlayerController player;

        private Vector2 _value;
        private int _activePointerId = int.MinValue;

        public Vector2 Value => _value;

        public void Bind(RectTransform bg, RectTransform knob, PlayerController target)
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
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(background, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                return;
            }

            Vector2 clamped = Vector2.ClampMagnitude(localPoint, handleRange);
            handle.anchoredPosition = clamped;
            Vector2 raw = clamped / Mathf.Max(1f, handleRange);
            _value = raw.magnitude < deadzone ? Vector2.zero : raw;
            if (player != null) player.SetVirtualMove(_value);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;
            ResetStick();
        }

        private void OnDisable() => ResetStick();

        private void ResetStick()
        {
            _activePointerId = int.MinValue;
            _value = Vector2.zero;
            if (handle != null) handle.anchoredPosition = Vector2.zero;
            if (player != null) player.SetVirtualMove(Vector2.zero);
        }
    }

    /// <summary>
    /// Multi-touch-safe touch-drag surface on the right half of the screen for camera look & orbit.
    /// </summary>
    public sealed class TouchLookPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private CameraRigController cameraRig;
        private int _activePointerId = int.MinValue;

        public void Bind(CameraRigController rig) => cameraRig = rig;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;
            _activePointerId = eventData.pointerId;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId || cameraRig == null) return;
            cameraRig.AddLookDelta(Vector2.ClampMagnitude(eventData.delta, 120f));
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
