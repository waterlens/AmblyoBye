using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Clickable area of a movie or a folder. Nothing is drawn around its content at rest: a faint veil comes with the pointer
    /// and stays on what is selected, and the words that were given to <see cref="Light"/> get bright with it.
    /// </summary>
    internal sealed class LibraryTile : UIInteractable
    {
        private Graphic[] _lit = Array.Empty<Graphic>();
        private float _light;

        public event Action Clicked;

        public UISurface Surface { get; private set; }

        public RectTransform Rect => (RectTransform)transform;

        public static LibraryTile Create(Transform parent, string name, float x, float y, float width, float height,
            float radius = UITheme.RadiusControl)
        {
            RectTransform rect = UIBuilder.CreateRect(parent, name, x, y, width, height);
            var tile = rect.gameObject.AddComponent<LibraryTile>();
            tile.Surface = rect.gameObject.AddComponent<UISurface>();
            tile.Surface.Radius = radius;
            tile.Surface.raycastTarget = true;
            tile.SnapState();
            return tile;
        }

        /// <summary>Quiet words and glyphs, bright while the tile is hovered or selected.</summary>
        public void Light(params Graphic[] content)
        {
            _lit = content;
            _light = -1f;
            SnapState();
        }

        protected override void OnClicked(PointerEventData eventData)
        {
            Feedback(eventData);
            Clicked?.Invoke();
        }

        protected override void ApplyState(float hover, float press, float selection, float enabledness)
        {
            if (Surface == null)
            {
                return;
            }

            float veil = Mathf.LerpUnclamped(UITheme.HoverVeil.a * hover, UITheme.PressVeil.a, press);
            Surface.SetFill(UITheme.WithAlpha(UITheme.HoverVeil, Mathf.LerpUnclamped(veil, UITheme.ActiveVeil.a + veil * 0.6f, selection)));

            float light = Mathf.Max(hover, selection);
            if (light != _light)
            {
                _light = light;
                foreach (Graphic graphic in _lit)
                {
                    graphic.color = Color.LerpUnclamped(UITheme.Glyph, UITheme.GlyphHover, light);
                }
            }
        }
    }
}
