using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>On/off switch. The side of the dot shows the state as clearly as the colour.</summary>
    public sealed class UISwitch : UIInteractable
    {
        public const float Width = 46f;
        public const float Height = 26f;

        private const float DotSize = 16f;
        private const float RowOverhang = 12f;

        private UISurface _track;
        private UISurface _dot;
        private UISurface _row;
        private CanvasGroup _group;
        private Action<bool> _onChanged;

        /// <summary>Raised when the user flips the switch, not by <see cref="SetValue"/>.</summary>
        public event Action<bool> Changed;

        public bool Value => IsSelected;

        /// <summary>Sets the state without raising an event.</summary>
        public void SetValue(bool value)
        {
            IsSelected = value;
        }

        internal static UISwitch Create(RectTransform rect, bool value, Action<bool> onChanged)
        {
            var hit = rect.gameObject.AddComponent<NonDrawingGraphic>();
            hit.raycastPadding = new Vector4(-15f, -12f, -15f, -12f);
            return Build(rect, 0f, 0f, value, onChanged);
        }

        internal static UISwitch CreateRow(RectTransform rect, LocText title, LocText hint, bool value, Action<bool> onChanged)
        {
            Vector2 size = rect.rect.size;
            var surface = rect.gameObject.AddComponent<UISurface>();
            surface.Radius = UITheme.RadiusControl;
            surface.SetFill(Color.clear);

            // Text and switch stand flush with their column, so the veil and the hit area reach beyond them.
            surface.SetMargin(-RowOverhang, 0f);
            surface.raycastPadding = new Vector4(-RowOverhang, 0f, -RowOverhang, 0f);
            surface.raycastTarget = true;

            float textWidth = size.x - Width - 24f;
            bool hasHint = !string.IsNullOrEmpty(hint.Zh) || !string.IsNullOrEmpty(hint.En);
            float titleHeight = hasHint ? size.y * 0.5f : size.y;
            UIBuilder.CreateLabel(rect, "Title", 0f, hasHint ? 3f : 0f, textWidth, titleHeight, title, UITheme.SecondarySize);
            if (hasHint)
            {
                UIBuilder.CreateLabel(rect, "Hint", 0f, size.y * 0.5f - 3f, textWidth, size.y * 0.5f, hint, UITheme.SmallSize, UITheme.TextSecondary);
            }

            UISwitch control = Build(rect, size.x - Width, (size.y - Height) * 0.5f, value, onChanged);
            control._row = surface;
            return control;
        }

        protected override void OnClicked(PointerEventData eventData)
        {
            Feedback(eventData);
            IsSelected = !IsSelected;
            _onChanged?.Invoke(IsSelected);
            Changed?.Invoke(IsSelected);
        }

        protected override void ApplyState(float hover, float press, float selection, float enabledness)
        {
            if (_track == null)
            {
                return;
            }

            Color off = Color.LerpUnclamped(UITheme.Rgb(0x252B35), UITheme.Rgb(0x333B48), hover);
            Color on = Color.LerpUnclamped(UITheme.Rgb(0x16394F), UITheme.Rgb(0x1C4A67), hover);
            _track.SetFill(Color.LerpUnclamped(off, on, selection));
            _dot.SetFill(Color.LerpUnclamped(Color.LerpUnclamped(UITheme.Glyph, UITheme.GlyphHover, hover), UITheme.Accent, selection));
            float size = DotSize + 2f * hover - 2f * press + 2f * selection;
            float center = Mathf.LerpUnclamped(Height * 0.5f, Width - Height * 0.5f, selection);
            UIBuilder.Place(_dot.rectTransform, center - size * 0.5f, (Height - size) * 0.5f, size, size);
            _dot.Radius = size * 0.5f;
            _group.alpha = Mathf.LerpUnclamped(UITheme.DisabledAlpha, 1f, enabledness);
            if (_row != null)
            {
                Color veil = UITheme.HoverVeil;
                veil.a *= hover;
                _row.SetFill(veil);
            }
        }

        private static UISwitch Build(RectTransform rect, float x, float y, bool value, Action<bool> onChanged)
        {
            var control = rect.gameObject.AddComponent<UISwitch>();
            control._onChanged = onChanged;
            control._group = rect.gameObject.AddComponent<CanvasGroup>();
            control._track = UIBuilder.CreateSurface(rect, "Track", x, y, Width, Height, UITheme.SwitchOff, Height * 0.5f);
            control._dot = UIBuilder.CreateSurface(control._track.transform, "Dot", 5f, 5f, DotSize, DotSize, UITheme.Glyph, DotSize * 0.5f);
            control.IsSelected = value;
            control.SnapState();
            return control;
        }
    }
}
