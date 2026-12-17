using UnityEngine;
using UnityEngine.EventSystems;

namespace CivilEmpire.Player
{
    /// <summary>
    /// On-screen virtual thumbstick for mobile Android locomotion.
    /// </summary>
    public sealed class MobileJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private RectTransform handle;
        [SerializeField] private float handleRange = 55f;
        [SerializeField] private PlayerController player;

        private Vector2 _value;

        public Vector2 Value => _value;

        public void Bind(RectTransform bg, RectTransform knob, PlayerController target)
        {
            background = bg;
            handle = knob;
            player = target;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (background == null || handle == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(background, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                return;
            }

            Vector2 clamped = Vector2.ClampMagnitude(localPoint, handleRange);
            handle.anchoredPosition = clamped;
            _value = clamped / handleRange;
            if (player != null) player.SetVirtualMove(_value);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _value = Vector2.zero;
            if (handle != null) handle.anchoredPosition = Vector2.zero;
            if (player != null) player.SetVirtualMove(Vector2.zero);
        }
    }

    /// <summary>
    /// Touch-drag surface on the right half of the screen for camera look & orbit.
    /// </summary>
    public sealed class TouchLookPad : MonoBehaviour, IDragHandler
    {
        [SerializeField] private CameraRigController cameraRig;

        public void Bind(CameraRigController rig) => cameraRig = rig;

        public void OnDrag(PointerEventData eventData)
        {
            if (cameraRig != null)
            {
                cameraRig.AddLookDelta(eventData.delta);
            }
        }
    }
}
