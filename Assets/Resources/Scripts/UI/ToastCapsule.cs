using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>What a toast says, offers and how long it stays.</summary>
    internal sealed class ToastMessage
    {
        public ToastKind Kind;

        /// <summary>None shows the icon of the kind.</summary>
        public UIIcon Icon;
        public string Title;

        /// <summary>Optional second line.</summary>
        public string Detail;
        public LocText ActionLabel;

        /// <summary>Null leaves the button out.</summary>
        public Action Action;
        public float Seconds;
        public bool HasGlow;

        /// <summary>Asked in every frame. The toast leaves as soon as its button would do the wrong thing. Null = always valid.</summary>
        public Func<bool> IsValid;
    }

    /// <summary>One message. Its button never outlives it: whoever dismisses the capsule takes the pointer away first.</summary>
    internal sealed class ToastCapsule : MonoBehaviour, IUILayout, IPointerDownHandler, IScrollHandler
    {
        private const float Pad = 24f;
        private const float IconSize = 26f;
        private const float IconGap = 14f;

        // Text, thin upright line, button.
        private const float LineGap = 22f;
        private const float LineHeight = 28f;
        private const float ButtonGap = 8f;
        private const float ButtonHeight = 50f;
        private const float MaxTextWidth = 640f;

        // Four lines. What is still longer ends in three dots.
        private const float MaxTextHeight = 124f;
        private const float InSeconds = 0.18f;
        private const float OutSeconds = 0.3f;

        // A ray that rests on the capsule stops its clock, but not for ever: a sleeping controller leaves its ray behind.
        private const float MaxPauseSeconds = 10f;

        // XRI has to see a target disappear before it is switched off, see ToastView.
        private const float SwitchOffDelay = 0.1f;

        private RectTransform _rect;
        private CanvasGroup _group;
        private UISurface _halo;
        private UISurface _glass;
        private UISurface _line;
        private Image _icon;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _detail;
        private UIButton _button;
        private UIHoverSensor _hover;
        private Action<PointerEventData> _onScroll;
        private ToastMessage _message;
        private float _bottom;
        private float _time;
        private float _pause;
        private bool _isLeaving;

        /// <summary>The message that is shown, or null as soon as the capsule starts to leave.</summary>
        public ToastMessage Message => _isLeaving ? null : _message;

        /// <param name="onScroll">Receives the thumbstick, which would otherwise move the viewer.</param>
        /// <param name="onUsed">The button was pressed.</param>
        public static ToastCapsule Create(RectTransform canvas, string name, Action<PointerEventData> onScroll, Action onUsed)
        {
            RectTransform rect = UIBuilder.CreateRect(canvas, name, 0f, 0f, 400f, 64f);
            var capsule = rect.gameObject.AddComponent<ToastCapsule>();
            capsule._onScroll = onScroll;
            capsule.Build(rect);
            capsule._button.Clicked += onUsed;
            return capsule;
        }

        /// <param name="bottom">Lower edge in pixels above the lower edge of the canvas.</param>
        public void Show(ToastMessage message, float bottom)
        {
            // Before the button asks for its own layout, so that it finds its final size.
            UIRuntime.RequestLayout(this);
            _message = message;
            _bottom = bottom;
            _time = message.Seconds;
            _pause = MaxPauseSeconds;
            _isLeaving = false;

            UIIcon icon = message.Icon == UIIcon.None ? UITheme.ToneIcon(message.Kind) : message.Icon;
            UIBuilder.SetIcon(_icon, icon);
            _icon.color = message.Kind == ToastKind.Info ? UITheme.Glyph : UITheme.ToneColor(message.Kind);
            bool hasDetail = !string.IsNullOrEmpty(message.Detail);
            _title.textWrappingMode = TextWrappingModes.NoWrap;
            _title.fontSize = hasDetail ? UITheme.SecondarySize : UITheme.BodySize;
            _title.fontStyle = hasDetail ? FontStyles.Bold : FontStyles.Normal;
            UIBuilder.SetPlainText(_title, message.Title);
            UIBuilder.SetPlainText(_detail, message.Detail);
            _detail.gameObject.SetActive(hasDetail);
            _glass.SetGlow(message.HasGlow ? UITheme.Veil(UITheme.Success, 0.28f) : Color.clear, message.HasGlow ? 32f : 0f);

            // Without a button the ray goes through to the picture.
            bool hasAction = message.Action != null;
            _glass.raycastTarget = hasAction;
            _line.enabled = hasAction;
            _button.gameObject.SetActive(hasAction);
            if (hasAction)
            {
                _button.SetText(message.ActionLabel);
            }

            _group.alpha = 0f;
            _group.blocksRaycasts = hasAction;
            gameObject.SetActive(true);
            UIAnimator.Alpha(_group, 1f, InSeconds);
        }

        /// <summary>Takes the message away. The button is dead from this moment on.</summary>
        public void Dismiss(float seconds = OutSeconds)
        {
            if (_message == null)
            {
                return;
            }

            _message = null;
            _isLeaving = true;
            _group.blocksRaycasts = false;
            UIAnimator.Alpha(_group, 0f, seconds, 0f, SwitchOff);
        }

        /// <summary>Makes room for something below. It never sinks again: nothing should move without a reason.</summary>
        public void Raise(float bottom)
        {
            if (bottom > _bottom)
            {
                _bottom = bottom;
                UIRuntime.RequestLayout(this);
            }
        }

        /// <summary>Returns false once the message has left by itself.</summary>
        public bool Tick(float deltaTime)
        {
            if (_message == null)
            {
                return false;
            }

            if (_message.IsValid != null && !_message.IsValid())
            {
                Dismiss();
                return false;
            }

            if (_hover.IsHovered && _pause > 0f && _message.Action != null)
            {
                _pause -= deltaTime;
                if (_isLeaving)
                {
                    // Came back in time.
                    _isLeaving = false;
                    UIAnimator.Alpha(_group, 1f, InSeconds);
                }

                _time = Mathf.Max(_time, 1f);
                return true;
            }

            _time -= deltaTime;
            if (_time <= 0f && !_isLeaving)
            {
                // The button still works while it fades.
                _isLeaving = true;
                UIAnimator.Alpha(_group, 0f, OutSeconds, 0f, FinishFade);
            }

            return true;
        }

        // Keeps a press beside the button from reaching anything else.
        public void OnPointerDown(PointerEventData eventData)
        {
        }

        public void OnScroll(PointerEventData eventData)
        {
            _onScroll(eventData);
        }

        void IUILayout.Relayout()
        {
            if (_message == null)
            {
                return;
            }

            bool hasDetail = !string.IsNullOrEmpty(_message.Detail);
            bool hasAction = _message.Action != null;
            float button = hasAction ? Mathf.Clamp(Mathf.Ceil(_button.Label.GetPreferredValues().x) + 36f, 96f, 240f) : 0f;
            float wanted = Mathf.Ceil(_title.GetPreferredValues().x) + 2f;
            float text = Mathf.Min(Mathf.Max(wanted, hasDetail ? Mathf.Ceil(_detail.GetPreferredValues().x) + 2f : 0f), MaxTextWidth);

            // A long text of another view takes more lines, and the capsule grows with them.
            bool isWrapped = !hasDetail && wanted > MaxTextWidth;
            _title.textWrappingMode = isWrapped ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            float height = hasDetail ? 76f : 64f;
            if (isWrapped)
            {
                height = Mathf.Min(Mathf.Ceil(_title.GetPreferredValues(text, MaxTextHeight).y), MaxTextHeight) + 32f;
            }

            float left = Pad + IconSize + IconGap;
            float buttonX = left + text + LineGap + 1f + ButtonGap;
            float width = hasAction ? buttonX + button + ButtonGap : left + text + Pad + 4f;
            Vector2 canvas = ((RectTransform)_rect.parent).rect.size;
            UIBuilder.Place(_rect, (canvas.x - width) * 0.5f, canvas.y - _bottom - height, width, height);
            UIBuilder.Place(_halo.rectTransform, 0f, 10f, width, height);
            UIBuilder.Place(_glass.rectTransform, 0f, 0f, width, height);
            float radius = Mathf.Min(height * 0.5f, 38f);
            _halo.Radius = radius;
            _glass.Radius = radius;
            UIBuilder.Place(_icon.rectTransform, Pad, (height - IconSize) * 0.5f, IconSize, IconSize);
            if (hasDetail)
            {
                UIBuilder.Place(_title.rectTransform, left, 12f, text, 30f);
                UIBuilder.Place(_detail.rectTransform, left, 40f, text, 27f);
            }
            else
            {
                UIBuilder.Place(_title.rectTransform, left, 0f, text, height);
            }

            if (hasAction)
            {
                UIBuilder.Place(_line.rectTransform, left + text + LineGap, (height - LineHeight) * 0.5f, 1f, LineHeight);
                UIBuilder.Place((RectTransform)_button.transform, buttonX, (height - ButtonHeight) * 0.5f, button, ButtonHeight);
            }
        }

        private void Build(RectTransform rect)
        {
            _rect = rect;
            _group = rect.gameObject.AddComponent<CanvasGroup>();
            _hover = rect.gameObject.AddComponent<UIHoverSensor>();
            _halo = UIBuilder.CreateHalo(rect, "Halo", 0f, 0f, 400f, 64f, 32f, 30f, 0.60f);
            _glass = UIBuilder.CreateSurface(rect, "Glass", 0f, 0f, 400f, 64f, UITheme.Popover, 32f);
            _glass.SetBorder(UITheme.Hairline);
            _line = UIBuilder.CreateDivider(rect, "Line", 280f, 18f, 1f, LineHeight);
            _icon = UIBuilder.CreateIcon(rect, "Icon", Pad, 19f, IconSize, UIIcon.Info);
            _title = UIBuilder.CreateLabel(rect, "Title", 64f, 0f, 300f, 64f, string.Empty, UITheme.BodySize);
            _detail = UIBuilder.CreateLabel(rect, "Detail", 64f, 40f, 300f, 27f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
            _button = UIBuilder.CreateButton(rect, "ToastActionButton", 290f, 7f, 110f, ButtonHeight, default, Act);
            _button.Surface.SetMargin(0f, 3f);
            _button.Surface.Radius = (ButtonHeight - 6f) * 0.5f;
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            rect.gameObject.SetActive(false);
        }

        // Cleared before it runs, because the action may show the next toast.
        private void Act()
        {
            Action action = _message?.Action;
            Dismiss();
            action?.Invoke();
        }

        private void FinishFade()
        {
            if (_isLeaving)
            {
                Dismiss(0f);
            }
        }

        private void SwitchOff()
        {
            UIAnimator.Alpha(_group, 0f, 0f, SwitchOffDelay, Deactivate);
        }

        private void Deactivate()
        {
            if (_message == null)
            {
                gameObject.SetActive(false);
            }
        }
    }
}
