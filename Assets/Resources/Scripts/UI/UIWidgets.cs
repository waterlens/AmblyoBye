using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Base of everything that can be pointed at. Tracks both controllers, plays haptics and sound, and animates four state
    /// values between 0 and 1. Disabled, hidden or destroyed controls never keep a stale hover state.
    /// </summary>
    public abstract class UIInteractable : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IUITickable
    {
        private const int NoPointer = int.MinValue;

        private int _firstPointer = NoPointer;
        private int _secondPointer = NoPointer;
        private int _pressPointer = NoPointer;
        private UIInteractable _outer;
        private int _pointersInside;
        private bool _isInteractable = true;
        private bool _isSelected;
        private float _hover;
        private float _cover;
        private float _press;
        private float _selection;
        private float _enabledness = 1f;

        /// <summary>True when the first pointer enters, false when the last one leaves. Also raised while disabled.</summary>
        public event Action<bool> HoverChanged;

        public bool IsHovered => _firstPointer != NoPointer || _secondPointer != NoPointer;

        public bool IsPressed => _pressPointer != NoPointer;

        /// <summary>
        /// Rises to 1 while the pointer is on a control inside this one, for example on the star of a row. That control takes the click,
        /// so this one must not look as if it would.
        /// </summary>
        protected float Cover => _cover;

        private int PointerCount => (_firstPointer != NoPointer ? 1 : 0) + (_secondPointer != NoPointer ? 1 : 0);

        public bool Interactable
        {
            get => _isInteractable;
            set
            {
                if (_isInteractable == value)
                {
                    return;
                }

                _isInteractable = value;
                if (!value)
                {
                    _pressPointer = NoPointer;
                }

                OnInteractableChanged();
                Animate();
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    Animate();
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            int id = eventData.pointerId;
            if (id == _firstPointer || id == _secondPointer)
            {
                return;
            }

            bool wasHovered = IsHovered;
            if (_firstPointer == NoPointer)
            {
                _firstPointer = id;
            }
            else
            {
                _secondPointer = id;
            }

            CoverOuter(1);
            if (_isInteractable)
            {
                UIHaptics.Hover(eventData);
            }

            if (!wasHovered)
            {
                OnHoverChanged(true);
                HoverChanged?.Invoke(true);
                Animate();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId == _firstPointer)
            {
                _firstPointer = NoPointer;
            }
            else if (eventData.pointerId == _secondPointer)
            {
                _secondPointer = NoPointer;
            }
            else
            {
                return;
            }

            CoverOuter(-1);
            if (!IsHovered)
            {
                OnHoverChanged(false);
                HoverChanged?.Invoke(false);
                Animate();
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            // The other hand cannot take over a press that is still held.
            bool isFree = _pressPointer == NoPointer || _pressPointer == eventData.pointerId;
            if (_isInteractable && isFree && eventData.button == PointerEventData.InputButton.Left)
            {
                _pressPointer = eventData.pointerId;
                OnPressed(eventData);
                Animate();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _pressPointer)
            {
                _pressPointer = NoPointer;
                OnReleased(eventData);
                Animate();
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_isInteractable && eventData.button == PointerEventData.InputButton.Left)
            {
                OnClicked(eventData);
            }
        }

        bool IUITickable.Tick(float deltaTime)
        {
            bool moves = Step(deltaTime / UITheme.HoverSeconds);
            Paint();
            return moves;
        }

        protected bool IsPressedBy(PointerEventData eventData)
        {
            return IsPressed && eventData.pointerId == _pressPointer;
        }

        protected static void Feedback(PointerEventData eventData)
        {
            UIHaptics.Click(eventData);
            UISound.Click();
        }

        protected abstract void ApplyState(float hover, float press, float selection, float enabledness);

        protected virtual void OnClicked(PointerEventData eventData)
        {
        }

        protected virtual void OnPressed(PointerEventData eventData)
        {
        }

        protected virtual void OnReleased(PointerEventData eventData)
        {
        }

        protected virtual void OnHoverChanged(bool isHovered)
        {
        }

        protected virtual void OnInteractableChanged()
        {
        }

        /// <summary>Jumps to the current state without a transition, for example when a pooled row gets new content.</summary>
        public void SnapState()
        {
            Step(float.MaxValue);
            Paint();
        }

        protected void Animate()
        {
            if (isActiveAndEnabled)
            {
                UIAnimator.Add(this);
            }
            else
            {
                SnapState();
            }
        }

        protected virtual void OnDisable()
        {
            bool wasHovered = IsHovered;
            if (wasHovered)
            {
                CoverOuter(-PointerCount);
            }

            _firstPointer = NoPointer;
            _secondPointer = NoPointer;
            _pressPointer = NoPointer;
            _pointersInside = 0;
            UIAnimator.Remove(this);
            SnapState();
            if (wasHovered)
            {
                OnHoverChanged(false);
                HoverChanged?.Invoke(false);
            }
        }

        private void CoverOuter(int change)
        {
            if (change > 0 && transform.parent != null)
            {
                _outer = transform.parent.GetComponentInParent<UIInteractable>();
            }

            if (_outer != null)
            {
                _outer._pointersInside = Mathf.Max(0, _outer._pointersInside + change);
                _outer.Animate();
            }
        }

        private bool Step(float step)
        {
            bool moves = UIAnimator.Approach(ref _hover, IsHovered && _isInteractable ? 1f : 0f, step);
            moves |= UIAnimator.Approach(ref _cover, _pointersInside > 0 && _pointersInside >= PointerCount ? 1f : 0f, step);
            moves |= UIAnimator.Approach(ref _press, IsPressed ? 1f : 0f, step);
            moves |= UIAnimator.Approach(ref _selection, _isSelected ? 1f : 0f, step);
            moves |= UIAnimator.Approach(ref _enabledness, _isInteractable ? 1f : 0f, step);
            return moves;
        }

        private void Paint()
        {
            ApplyState(UIAnimator.EaseOut(_hover), UIAnimator.EaseOut(_press), UIAnimator.EaseOut(_selection), _enabledness);
        }
    }

    public enum UIButtonStyle
    {
        /// <summary>The one main action of a page, in blue.</summary>
        Primary = 0,

        /// <summary>Bright word, quiet glyph. Nothing around them until the pointer comes.</summary>
        Secondary = 1,

        /// <summary>Like Secondary, but the word is as quiet as the glyph.</summary>
        Ghost = 2,

        /// <summary>Red word. For the answer in a dialog use <see cref="DangerFilled"/>.</summary>
        Danger = 3,

        /// <summary>Full-width list row.</summary>
        Row = 4,

        /// <summary>Large tile with its own content, for example a movie cover.</summary>
        Card = 5,

        /// <summary>Red surface, only inside dialogs.</summary>
        DangerFilled = 6
    }

    /// <summary>
    /// Button with optional icon and text, without a box of its own. Beside the colour every state changes a shape: hover lays a
    /// veil behind the content and lets the glyph grow, press shrinks it, selection keeps the veil, disabled fades.
    /// </summary>
    public sealed class UIButton : UIInteractable, IUILayout
    {
        private const float IconGap = 10f;

        // Enough to see which row a star belongs to, too little to look clickable.
        private const float CoveredHover = 0.4f;

        private UIButtonStyle _style;
        private CanvasGroup _content;
        private float _iconSize;
        private float _growth;
        private bool _hasVeil = true;
        private Color? _iconColor;
        private bool _isLeftAligned;

        public event Action Clicked;

        public UISurface Surface { get; private set; }

        /// <summary>Null on buttons without text.</summary>
        public TextMeshProUGUI Label { get; private set; }

        /// <summary>Null on buttons without an icon.</summary>
        public Image Icon { get; private set; }

        /// <summary>Parent for custom content. It fades with the disabled state.</summary>
        public RectTransform Content { get; private set; }

        internal static UIButton Create(RectTransform rect, UIButtonStyle style, float iconSize, bool hasLabel, bool hasIcon, bool hasVeil = true)
        {
            var button = rect.gameObject.AddComponent<UIButton>();
            button._hasVeil = hasVeil;
            button.Build(rect, style, iconSize, hasLabel, hasIcon);
            return button;
        }

        public void SetText(LocText text)
        {
            if (Label != null)
            {
                I18n.Bind(Label, text);
                RequestLayout();
            }
        }

        /// <summary>Plain text, for example a name from the file system. Tags are not interpreted.</summary>
        public void SetText(string text)
        {
            if (Label != null)
            {
                UIBuilder.SetPlainText(Label, text);
                RequestLayout();
            }
        }

        public void SetIcon(UIIcon icon)
        {
            if (Icon != null)
            {
                UIBuilder.SetIcon(Icon, icon);
                RequestLayout();
            }
        }

        /// <summary>Fixed icon colour, for example amber for a filled favourite star. Null returns to the colour of the style.</summary>
        public void SetIconColor(Color? color)
        {
            _iconColor = color;
            Animate();
        }

        public UIButton AlignLeft()
        {
            _isLeftAligned = true;
            RequestLayout();
            return this;
        }

        /// <summary>Short explanation above the button while it is hovered. Icon buttons should always have one.</summary>
        public UIButton SetTooltip(LocText text)
        {
            UITooltip.Attach(this, text);
            return this;
        }

        protected override void OnClicked(PointerEventData eventData)
        {
            Feedback(eventData);
            Clicked?.Invoke();
        }

        protected override void ApplyState(float hover, float press, float selection, float enabledness)
        {
            Look look = Look.Of(_style);
            float own = hover * Mathf.LerpUnclamped(1f, CoveredHover, Cover);
            if (look.IsFilled)
            {
                Color first = Color.LerpUnclamped(Color.LerpUnclamped(look.Fill, look.FillHover, hover), look.FillPressed, press);
                Color second = Color.LerpUnclamped(Color.LerpUnclamped(look.FillEnd, look.FillEndHover, hover), look.FillEndPressed, press);
                Surface.SetGradient(Color.LerpUnclamped(UITheme.ControlDisabled, first, enabledness),
                    Color.LerpUnclamped(UITheme.ControlDisabled, second, enabledness), true);
            }
            else
            {
                Color veil = Color.LerpUnclamped(look.Fill, UITheme.ActiveVeil, selection);
                float strength = Mathf.LerpUnclamped(look.Fill.a * own, UITheme.PressVeil.a, press);
                veil.a = _hasVeil ? Mathf.LerpUnclamped(strength, UITheme.ActiveVeil.a + strength * 0.6f, selection) * enabledness : 0f;
                Surface.SetFill(veil);
            }

            float light = Mathf.Max(own, selection);
            if (Label != null)
            {
                Label.color = PickContent(look, look.Text, light, enabledness);

                // Selected and merely pointed at must differ by more than brightness.
                FontStyles weight = IsSelected || _style == UIButtonStyle.Primary ? FontStyles.Bold : FontStyles.Normal;
                if (Label.fontStyle != weight)
                {
                    Label.fontStyle = weight;
                    RequestLayout();
                }
            }

            if (Icon != null)
            {
                Color glyph = PickContent(look, look.Glyph, light, enabledness);
                if (_iconColor.HasValue)
                {
                    glyph = Color.LerpUnclamped(_iconColor.Value, Color.white, 0.25f * hover);
                }
                else if (!_hasVeil)
                {
                    // Nothing around it can show that a mode is active, so the glyph does.
                    glyph = Color.LerpUnclamped(glyph, UITheme.Accent, selection);
                }

                Icon.color = glyph;
                Icon.transform.localScale = Vector3.one * (1f + 0.08f * hover - 0.12f * press);
            }

            _content.alpha = Mathf.LerpUnclamped(UITheme.DisabledAlpha, 1f, enabledness);
            transform.localScale = Vector3.one * Mathf.LerpUnclamped(1f + _growth * hover, 1f - _growth, press);
        }

        private static Color PickContent(in Look look, Color idle, float light, float enabledness)
        {
            // The dark text of a blue button would vanish on the dark surface of the disabled state.
            return look.IsFilled
                ? Color.LerpUnclamped(UITheme.TextPrimary, idle, enabledness)
                : Color.LerpUnclamped(idle, look.Bright, light);
        }

        void IUILayout.Relayout()
        {
            Vector2 size = ((RectTransform)transform).rect.size;
            bool hasIcon = Icon != null && Icon.enabled;
            float pad = _isLeftAligned ? UITheme.Pad : 12f;
            if (Label == null)
            {
                if (hasIcon)
                {
                    UIBuilder.Place(Icon.rectTransform, (size.x - _iconSize) * 0.5f, (size.y - _iconSize) * 0.5f, _iconSize, _iconSize);
                }

                return;
            }

            float iconSpace = hasIcon ? _iconSize + IconGap : 0f;
            float room = Mathf.Max(size.x - pad * 2f - iconSpace, 1f);
            float left = pad;
            float width = room;
            if (!_isLeftAligned && hasIcon)
            {
                // Icon and text are centred as one group.
                width = Mathf.Min(Mathf.Ceil(Label.GetPreferredValues().x) + 2f, room);
                left = (size.x - iconSpace - width) * 0.5f;
            }

            if (hasIcon)
            {
                UIBuilder.Place(Icon.rectTransform, left, (size.y - _iconSize) * 0.5f, _iconSize, _iconSize);
            }

            Label.alignment = _isLeftAligned || hasIcon ? TextAlignmentOptions.Left : TextAlignmentOptions.Center;
            UIBuilder.Place(Label.rectTransform, left + iconSpace, 0f, width, size.y);
        }

        protected override void OnDisable()
        {
            I18n.LanguageChanged -= RequestLayout;
            base.OnDisable();
            if (Surface != null)
            {
                transform.localScale = Vector3.one;
            }
        }

        private void OnEnable()
        {
            I18n.LanguageChanged += RequestLayout;
            RequestLayout();
        }

        private void RequestLayout()
        {
            UIRuntime.RequestLayout(this);
        }

        private void Build(RectTransform rect, UIButtonStyle style, float iconSize, bool hasLabel, bool hasIcon)
        {
            _style = style;
            _iconSize = iconSize;
            Vector2 size = rect.rect.size;

            // Only what has a body of its own grows; two percent of something wide would be too much.
            bool hasBody = style == UIButtonStyle.Primary || style == UIButtonStyle.DangerFilled || style == UIButtonStyle.Card;
            _growth = hasBody ? Mathf.Min(UITheme.HoverScale - 1f, 5f / Mathf.Max(size.x, size.y, 1f)) : 0f;

            Surface = rect.gameObject.AddComponent<UISurface>();
            Surface.Radius = hasLabel || style == UIButtonStyle.Row ? UITheme.RadiusControl : UITheme.RadiusCard;
            Surface.raycastTarget = true;
            float extraX = Mathf.Max(0f, (UITheme.HitMin - size.x) * 0.5f);
            float extraY = Mathf.Max(0f, (UITheme.HitMin - size.y) * 0.5f);
            Surface.raycastPadding = new Vector4(-extraX, -extraY, -extraX, -extraY);
            if (hasIcon && !hasLabel && !Look.Of(style).IsFilled)
            {
                // The whole rect reacts, the veil is a disc around the glyph. It may reach beyond a small rect, like the hit area.
                float disc = Mathf.Min(Mathf.Clamp(iconSize * 1.9f, 40f, 64f), Mathf.Max(Mathf.Min(size.x, size.y), UITheme.HitMin));
                Surface.Radius = disc * 0.5f;
                Surface.SetMargin((size.x - disc) * 0.5f, (size.y - disc) * 0.5f);
            }

            Content = UIBuilder.CreateStretched(rect, "Content");
            _content = Content.gameObject.AddComponent<CanvasGroup>();
            if (hasIcon)
            {
                Icon = UIBuilder.CreateIcon(Content, "Icon", 0f, 0f, iconSize, UIIcon.None, Color.white);
            }

            if (hasLabel)
            {
                Label = UIBuilder.CreateLabel(Content, "Label", 0f, 0f, size.x, size.y, string.Empty, UITheme.BodySize, Color.white,
                    TextAlignmentOptions.Center, style == UIButtonStyle.Primary);

                // Translations differ in length. Shrinking to the smallest allowed size beats an ellipsis.
                Label.enableAutoSizing = true;
                Label.fontSizeMin = UITheme.SmallSize;
                Label.fontSizeMax = UITheme.BodySize;
            }

            SnapState();
            RequestLayout();
        }

        private readonly struct Look
        {
            private static readonly Look Primary = new Look(UITheme.AccentFrom, UITheme.Accent, UITheme.TextOnAccent);
            private static readonly Look DangerFilled = new Look(UITheme.DangerDeep, UITheme.DangerDeep, Color.white);
            private static readonly Look Secondary = new Look(UITheme.HoverVeil, UITheme.TextPrimary, UITheme.Glyph, UITheme.GlyphHover);
            private static readonly Look Ghost = new Look(UITheme.HoverVeil, UITheme.Glyph, UITheme.Glyph, UITheme.GlyphHover);
            private static readonly Look Danger = new Look(UITheme.Veil(UITheme.Danger, 0.16f), UITheme.DangerText, UITheme.DangerText,
                UITheme.Rgb(0xFCA5A5));

            public readonly bool IsFilled;

            /// <summary>Left end of the surface, or the veil at full hover.</summary>
            public readonly Color Fill;
            public readonly Color FillHover;
            public readonly Color FillPressed;
            public readonly Color FillEnd;
            public readonly Color FillEndHover;
            public readonly Color FillEndPressed;
            public readonly Color Text;
            public readonly Color Glyph;
            public readonly Color Bright;

            private Look(Color from, Color to, Color content)
            {
                IsFilled = true;
                Fill = from;
                FillHover = Color.LerpUnclamped(from, Color.white, 0.16f);
                FillPressed = Color.LerpUnclamped(from, Color.black, 0.16f);
                FillEnd = to;
                FillEndHover = Color.LerpUnclamped(to, Color.white, 0.16f);
                FillEndPressed = Color.LerpUnclamped(to, Color.black, 0.16f);
                Text = content;
                Glyph = content;
                Bright = content;
            }

            private Look(Color veil, Color text, Color glyph, Color bright)
            {
                IsFilled = false;
                Fill = FillHover = FillPressed = FillEnd = FillEndHover = FillEndPressed = veil;
                Text = text;
                Glyph = glyph;
                Bright = bright;
            }

            public static Look Of(UIButtonStyle style)
            {
                switch (style)
                {
                    case UIButtonStyle.Primary:
                        return Primary;
                    case UIButtonStyle.DangerFilled:
                        return DangerFilled;
                    case UIButtonStyle.Danger:
                        return Danger;
                    case UIButtonStyle.Ghost:
                        return Ghost;
                    default:
                        return Secondary;
                }
            }
        }
    }

    /// <summary>Reports whether any pointer is over an object or its children.</summary>
    public sealed class UIHoverSensor : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private int _count;

        public event Action<bool> Changed;

        public bool IsHovered => _count > 0;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _count++;
            if (_count == 1)
            {
                Changed?.Invoke(true);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_count > 0 && --_count == 0)
            {
                Changed?.Invoke(false);
            }
        }

        private void OnDisable()
        {
            if (_count > 0)
            {
                _count = 0;
                Changed?.Invoke(false);
            }
        }
    }
}
