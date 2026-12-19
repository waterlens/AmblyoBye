using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Takes the pointer wherever no button of the HUD does, also while the HUD is hidden. It sits on the canvas itself: hiding
    /// the content then changes nothing for a ray that rests there, and the HUD does not wake itself up.
    /// </summary>
    /// <remarks>
    /// Not an IPointerDownHandler: XRI would take this canvas for the pressed object wherever a child only handles clicks, and
    /// drop the click. The area that closes an open popover is such a child.
    /// </remarks>
    [AddComponentMenu("")]
    internal sealed class CinemaHudSensor : MonoBehaviour, IPointerMoveHandler, IPointerClickHandler, IScrollHandler
    {
        private CinemaHudView _hud;
        private RectTransform _area;

        public static void Attach(RectTransform canvas, CinemaHudView hud)
        {
            var sensor = canvas.gameObject.AddComponent<CinemaHudSensor>();
            sensor._hud = hud;
            sensor._area = canvas;
        }

        // Also sent for every button and panel inside the canvas.
        public void OnPointerMove(PointerEventData eventData)
        {
            _hud.TrackPointer(eventData, _area, CinemaHudView.HudArea);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            _hud.Wake();
        }

        public void OnScroll(PointerEventData eventData)
        {
            _hud.Scroll(eventData);
        }
    }
}
