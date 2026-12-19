using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>One line of text input with placeholder and clear button. Opens the system keyboard on the headset.</summary>
    public sealed class UITextField : MonoBehaviour
    {
        private const float IdleStrength = 0.055f;
        private const float LitStrength = 0.10f;

        private UIInputField _input;
        private UISurface _surface;
        private UIButton _clear;
        private UIHoverSensor _hover;
        private Image _icon;
        private Action<string> _onChanged;
        private Action<string> _onSubmit;

        /// <summary>Every change made by the user, including the clear button.</summary>
        public event Action<string> Changed;

        /// <summary>Enter on a keyboard, or Done on the system keyboard.</summary>
        public event Action<string> Submitted;

        public event Action<bool> FocusChanged;

        public string Text => _input.text;

        public bool IsFocused => _input.isFocused;

        public TMP_InputField Input => _input;

        /// <summary>Sets the text without raising an event.</summary>
        public void SetTextWithoutNotify(string text)
        {
            DynamicFontLoader.RequestGlyphs(text);
            _input.SetTextWithoutNotify(text ?? string.Empty);
            UpdateClearButton();
        }

        public void Clear()
        {
            if (_input.text.Length > 0)
            {
                _input.text = string.Empty;
            }
        }

        /// <summary>Puts the caret into the field, which also opens the keyboard on the headset.</summary>
        public void Focus()
        {
            if (EventSystem.current != null && isActiveAndEnabled)
            {
                _input.ActivateInputField();
            }
        }

        public void Unfocus()
        {
            _input.DeactivateInputField();
        }

        internal static UITextField Create(RectTransform rect, LocText placeholder, Action<string> onChanged, Action<string> onSubmit, UIIcon icon,
            int maxLength)
        {
            var field = rect.gameObject.AddComponent<UITextField>();
            field._onChanged = onChanged;
            field._onSubmit = onSubmit;
            field.Build(rect, placeholder, icon, maxLength);
            return field;
        }

        private void Build(RectTransform rect, LocText placeholder, UIIcon icon, int maxLength)
        {
            Vector2 size = rect.rect.size;
            _surface = rect.gameObject.AddComponent<UISurface>();
            _surface.Radius = UITheme.RadiusCard;
            _surface.SetFill(UITheme.Veil(UITheme.VeilTint, IdleStrength));
            _surface.raycastTarget = true;
            _hover = rect.gameObject.AddComponent<UIHoverSensor>();
            _hover.Changed += _ => UpdateFrame();

            float left = UITheme.Pad;
            if (icon != UIIcon.None)
            {
                _icon = UIBuilder.CreateIcon(rect, "Icon", 14f, (size.y - 24f) * 0.5f, 24f, icon, UITheme.Glyph);
                left = 50f;
            }

            RectTransform viewport = UIBuilder.CreateRect(rect, "Viewport", left, 0f, size.x - left - size.y, size.y);
            viewport.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI hint = UIBuilder.CreateLabel(viewport, "Placeholder", 0f, 0f, 10f, size.y, placeholder, UITheme.SecondarySize,
                UITheme.TextHint);
            TextMeshProUGUI text = UIBuilder.CreateLabel(viewport, "Text", 0f, 0f, 10f, size.y, string.Empty, UITheme.SecondarySize);
            text.overflowMode = TextOverflowModes.Overflow;
            Fill(hint.rectTransform);
            Fill(text.rectTransform);

            // The input component reads its references while it is enabled, so it is created on an inactive object.
            bool wasActive = rect.gameObject.activeSelf;
            rect.gameObject.SetActive(false);
            _input = rect.gameObject.AddComponent<UIInputField>();
            _input.textViewport = viewport;
            _input.textComponent = text;
            _input.placeholder = hint;
            _input.fontAsset = text.font;
            _input.pointSize = UITheme.SecondarySize;
            _input.targetGraphic = _surface;
            _input.transition = Selectable.Transition.None;
            _input.navigation = new Navigation { mode = Navigation.Mode.None };
            _input.lineType = TMP_InputField.LineType.SingleLine;
            _input.richText = false;
            _input.characterLimit = Mathf.Max(maxLength, 0);
            _input.customCaretColor = true;
            _input.caretColor = UITheme.Needle;
            _input.caretWidth = 3;
            _input.selectionColor = UITheme.Veil(UITheme.VeilTint, 0.30f);
            _input.onValueChanged.AddListener(OnValueChanged);
            _input.onSubmit.AddListener(OnSubmitted);
            _input.onSelect.AddListener(_ => OnFocus(true));
            _input.onDeselect.AddListener(_ => OnFocus(false));
            rect.gameObject.SetActive(wasActive);

            // Not a Selectable, and a child of the field: pressing it keeps the keyboard open.
            _clear = UIButton.Create(UIBuilder.CreateRect(rect, name + "Clear", size.x - size.y + 3f, 3f, size.y - 6f, size.y - 6f),
                UIButtonStyle.Ghost, 20f, false, true);
            _clear.SetIcon(UIIcon.Close);
            _clear.Clicked += Clear;
            UpdateClearButton();
        }

        private static void Fill(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void OnValueChanged(string text)
        {
            DynamicFontLoader.RequestGlyphs(text);
            UpdateClearButton();
            _onChanged?.Invoke(text);
            Changed?.Invoke(text);
        }

        private void OnSubmitted(string text)
        {
            _onSubmit?.Invoke(text);
            Submitted?.Invoke(text);
        }

        private void OnFocus(bool isFocused)
        {
            UpdateFrame();
            FocusChanged?.Invoke(isFocused);
        }

        private void UpdateFrame()
        {
            // Focus and hover look alike; with focus there is the caret as well.
            bool isFocused = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
            bool isLit = isFocused || _hover.IsHovered;
            _surface.SetFill(UITheme.Veil(UITheme.VeilTint, isLit ? LitStrength : IdleStrength));
            if (_icon != null)
            {
                _icon.color = isLit ? UITheme.GlyphHover : UITheme.Glyph;
            }
        }

        private void UpdateClearButton()
        {
            if (_clear != null)
            {
                _clear.gameObject.SetActive(_input.text.Length > 0);
            }
        }
    }

    /// <summary>
    /// TextMeshPro opens the system keyboard only on a device that reports exactly "Oculus Quest". Newer headsets claim to
    /// support in-place editing, so the field would get a caret but no keyboard.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class UIInputField : TMP_InputField
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private const float OpenGrace = 0.6f;

        private float _openedAt = float.NegativeInfinity;

        protected override void LateUpdate()
        {
            if (isFocused && !readOnly && m_SoftKeyboard == null && TouchScreenKeyboard.isSupported)
            {
                m_SoftKeyboard = TouchScreenKeyboard.Open(m_Text, TouchScreenKeyboardType.Default, false, false, false, false, string.Empty,
                    characterLimit);
                _openedAt = Time.unscaledTime;
            }

            // The overlay takes the focus for a moment. The base class would read that as "closed".
            if (m_SoftKeyboard != null && m_SoftKeyboard.status == TouchScreenKeyboard.Status.LostFocus
                && Time.unscaledTime - _openedAt < OpenGrace)
            {
                return;
            }

            base.LateUpdate();
        }
#endif
    }
}
