using UnityEngine;
using UnityEngine.EventSystems;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Responsive virtual thumbstick for mobile Android movement.
    /// </summary>
    public sealed class Phase1Joystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private RectTransform handle;
        [SerializeField] private float handleRange = 64f;
        [SerializeField] private Phase1PlayerController player;

        public Vector2 Value { get; private set; }

        public void Bind(RectTransform bg, RectTransform knob, Phase1PlayerController target)
        {
            background = bg;
            handle = knob;
            player = target;
        }

        public void OnPointerDown(PointerEventData eventData) => OnDrag(eventData);

        public void OnDrag(PointerEventData eventData)
        {
            if (background == null || handle == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(background, eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                return;
            }
            Vector2 clamped = Vector2.ClampMagnitude(local, handleRange);
            handle.anchoredPosition = clamped;
            Value = clamped / Mathf.Max(1f, handleRange);
            if (player != null) player.SetVirtualMove(Value);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            Value = Vector2.zero;
            if (handle != null) handle.anchoredPosition = Vector2.zero;
            if (player != null) player.SetVirtualMove(Vector2.zero);
        }
    }

    /// <summary>
    /// Touch-drag surface for responsive mobile camera rotation.
    /// </summary>
    public sealed class Phase1LookPad : MonoBehaviour, IDragHandler
    {
        [SerializeField] private Phase1CameraRig cameraRig;

        public void Bind(Phase1CameraRig rig) => cameraRig = rig;

        public void OnDrag(PointerEventData eventData)
        {
            if (cameraRig != null)
            {
                cameraRig.AddLookDelta(eventData.delta);
            }
        }
    }
}
