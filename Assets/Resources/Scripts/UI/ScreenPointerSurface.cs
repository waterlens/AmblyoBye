using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Invisible pointer surface exactly over the picture: click plays or pauses, the thumbstick seeks. It is level with the
    /// picture and behind the collider that the hands take hold of, so the grip button still moves the screen.
    /// </summary>
    public sealed class ScreenPointerSurface : MonoBehaviour, IPointerMoveHandler, IPointerDownHandler, IPointerClickHandler, IScrollHandler
    {
        private CinemaHudCommands _commands;
        private CinemaHudView _hud;
        private RectTransform _rect;
        private ScreenPointerFlash _flash;

        // The Control Center stands in front of the picture and leaves most of it uncovered.
        private bool IsIdle => _commands == null || (_hud != null && _hud.IsPanelOpen);

        /// <param name="videoPlayer">RectTransform of "Content/Video Player"; it always has the size of the picture.</param>
        /// <param name="hud">May be null when the HUD could not be built.</param>
        public static ScreenPointerSurface Create(RectTransform videoPlayer, AppServices services, CinemaHudView hud)
        {
            if (videoPlayer == null)
            {
                Debug.LogWarning("[ScreenPointerSurface] There is no picture to point at.");
                return null;
            }

            RectTransform rect = UIBuilder.CreateStretched(videoPlayer, "ScreenPointerSurface");
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.canvasRenderer.cullTransparentMesh = true;

            var surface = rect.gameObject.AddComponent<ScreenPointerSurface>();
            surface._rect = rect;
            surface._hud = hud;
            surface._commands = CinemaHudCommands.Get(services);
            surface._flash = ScreenPointerFlash.Create(rect, surface._commands);
            return surface;
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (_hud != null)
            {
                _hud.TrackPointer(eventData, _rect, CinemaHudView.PictureArea);
            }
        }

        // Without it a click would go to the nearest parent that handles presses.
        public void OnPointerDown(PointerEventData eventData)
        {
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (IsIdle || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            UIHaptics.Click(eventData);
            UISound.Click();
            _flash.ShowIcon(_commands.PressPicture());
            if (_hud != null)
            {
                _hud.Wake();
            }
        }

        // Taken even when it does nothing: otherwise the stick would move the viewer.
        public void OnScroll(PointerEventData eventData)
        {
            if (IsIdle)
            {
                return;
            }

            if (_hud != null)
            {
                _hud.Scroll(eventData);
            }
            else
            {
                _commands.Scroll(eventData);
            }
        }
    }
}
