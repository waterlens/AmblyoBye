using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>Range, steps and look of a slider. Create it with an object initializer.</summary>
    public sealed class UISliderSpec
    {
        public float Min = 0f;
        public float Max = 1f;

        /// <summary>The start value is kept exactly, even when it lies between two steps.</summary>
        public float Value = 0f;

        /// <summary>Grid for dragging and for the minus and plus buttons. 0 = continuous.</summary>
        public float Step = 0f;

        /// <summary>1 = linear. 2 gives small values more room: position = sqrt(normalized value).</summary>
        public float Curve = 1f;

        /// <summary>Marked value with a small notch. Dragging snaps to it softly, and the light part of the track starts there.</summary>
        public float? CenterTick = null;

        /// <summary>Read-out of the stepper slider: decimals and unit.</summary>
        public int Decimals = 0;
        public string Unit = null;

        /// <summary>Factor for the read-out only, for example 100 for percent.</summary>
        public float DisplayScale = 1f;

        /// <summary>Replaces the number format. Use the UIFormat methods inside to stay free of garbage.</summary>
        public Action<TMP_Text, float> Format = null;

        /// <summary>Optional colour strip instead of a filled track, from left to right.</summary>
        public Color? StripFrom = null;
        public Color? StripTo = null;

        /// <summary>Optional plain colours on the two sides of the needle, for the share of the two eyes.</summary>
        public Color? LeftColor = null;
        public Color? RightColor = null;

        /// <summary>Thinner track and smaller needle, for the player bar.</summary>
        public bool IsPlayback = false;

        /// <summary>
        /// Pixels the pointer has to travel sideways after a press before the value follows. The needle then continues from where it
        /// is. Protects stored values from a trembling ray; about 12 fits the panel distance of 1.5 m.
        /// </summary>
        public float DeadZone = 0f;

        /// <summary>False: pressing beside the needle changes nothing, and a drag from there moves the needle relatively.</summary>
        public bool TrackJumps = true;

        /// <summary>Live while dragging.</summary>
        public Action<float> OnChanged = null;

        /// <summary>Once, when the user lets go or a button press ends, and only if the user changed the value.</summary>
        public Action<float> OnCommitted = null;
    }

    /// <summary>
    /// Slider for a laser pointer: the whole height is the target, pressing the track jumps, pressing the needle does not move it,
    /// and dragging follows the ray on the plane of the slider even outside of its rect. Callbacks report changes made by the
    /// user only: never creating, refreshing or merely touching the slider.
    /// </summary>
    public sealed class UISlider : UIInteractable, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // The needle is thin, so it may be grabbed from further away than it looks.
        private const float GrabRange = 20f;

        // Dark room between track and needle: both are light, and the gap keeps the needle apart.
        private const float NeedleGap = 2f;
        private const float Padding = 4f;

        private UISliderSpec _spec;
        private RectTransform _rect;
        private UISurface _left;
        private UISurface _right;
        private UISurface _fill;
        private UISurface _needle;
        private Vector2 _needleSize;
        private Vector2 _needleHover;
        private float _thickness;
        private float _grabOffset;
        private float _pressX;
        private bool _isInDeadZone;
        private bool _isUncommitted;
        private float _drawnNeedle = float.NaN;
        private float _drawnGrowth = float.NaN;
        private float _growth;
        private float _enabledness = 1f;

        /// <summary>Live while dragging.</summary>
        public event Action<float> Changed;

        /// <summary>Once, when the user lets go after a change.</summary>
        public event Action<float> Committed;

        public event Action<bool> DragStateChanged;

        public float Value { get; private set; }

        public bool IsDragging { get; private set; }

        /// <summary>Horizontal centre of the needle from the left edge, for a bubble above it.</summary>
        public float KnobX => Padding + Position01(Value) * Span;

        public RectTransform Rect => _rect;

        private float Span => Mathf.Max(_rect.rect.width - Padding * 2f, 1f);

        /// <summary>Stores the exact value without raising events. Safe to call every frame: unchanged pixels are not touched.</summary>
        public void SetWithoutNotify(float value)
        {
            Value = Mathf.Clamp(value, _spec.Min, _spec.Max);
            Draw(false);
        }

        /// <summary>Changes the range, for example when another movie is loaded. Does not raise events.</summary>
        public void SetRange(float min, float max)
        {
            _spec.Min = min;
            _spec.Max = Mathf.Max(max, min + 0.0001f);
            Value = Mathf.Clamp(Value, _spec.Min, _spec.Max);
            Draw(true);
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            eventData.useDragThreshold = false;
        }

        // Claims the drag, so that a surrounding list does not scroll.
        public void OnBeginDrag(PointerEventData eventData)
        {
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!IsDragging || !IsPressedBy(eventData) || !UIPointer.TryGetLocalPoint(_rect, eventData, out Vector2 point))
            {
                return;
            }

            if (_isInDeadZone)
            {
                if (Mathf.Abs(point.x - _pressX) >= _spec.DeadZone)
                {
                    _isInDeadZone = false;
                    _grabOffset = point.x - KnobX;
                }

                return;
            }

            MoveTo(point.x - _grabOffset);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (IsPressedBy(eventData))
            {
                Finish();
            }
        }

        internal static UISlider Create(RectTransform rect, UISliderSpec spec)
        {
            var slider = rect.gameObject.AddComponent<UISlider>();
            slider.Build(rect, spec ?? new UISliderSpec());
            return slider;
        }

        /// <summary>One step up or down, to the next multiple of the step.</summary>
        internal void Nudge(int direction)
        {
            float step = _spec.Step > 0f ? _spec.Step : (_spec.Max - _spec.Min) * 0.05f;
            float units = (Value - _spec.Min) / step;
            float next = direction > 0 ? Mathf.Floor(units + 0.001f) + 1f : Mathf.Ceil(units - 0.001f) - 1f;
            Apply(_spec.Min + next * step);
        }

        /// <summary>Reports the end of an interaction, unless nothing was changed since the last report.</summary>
        internal void Commit()
        {
            if (_isUncommitted)
            {
                _isUncommitted = false;
                _spec.OnCommitted?.Invoke(Value);
                Committed?.Invoke(Value);
            }
        }

        internal void WriteValue(TMP_Text label)
        {
            if (_spec.Format != null)
            {
                _spec.Format(label, Value);
            }
            else
            {
                UIFormat.SetNumber(label, Value * _spec.DisplayScale, _spec.Decimals, _spec.Unit);
            }
        }

        protected override void OnPressed(PointerEventData eventData)
        {
            if (!UIPointer.TryGetLocalPoint(_rect, eventData, out Vector2 point))
            {
                return;
            }

            float fromNeedle = point.x - KnobX;
            bool isOnNeedle = Mathf.Abs(fromNeedle) <= GrabRange;
            bool jumps = !isOnNeedle && _spec.TrackJumps;
            IsDragging = true;
            _pressX = point.x;
            _isInDeadZone = _spec.DeadZone > 0f;
            _grabOffset = jumps ? 0f : fromNeedle;
            DragStateChanged?.Invoke(true);
            if (isOnNeedle || jumps)
            {
                Feedback(eventData);
            }

            if (jumps)
            {
                MoveTo(point.x);
            }
        }

        protected override void OnReleased(PointerEventData eventData)
        {
            Finish();
        }

        protected override void OnInteractableChanged()
        {
            if (!Interactable)
            {
                Finish();
            }
        }

        protected override void ApplyState(float hover, float press, float selection, float enabledness)
        {
            if (_needle == null)
            {
                return;
            }

            // Opaque colours instead of a faded group: the track must not shine through the needle.
            _growth = Mathf.Max(hover, press);
            _needle.SetFill(Color.LerpUnclamped(UITheme.Rgb(0x566070), UITheme.Needle, enabledness));
            Color track = Color.LerpUnclamped(UITheme.Track, UITheme.Rgb(0x3B4557), _growth);
            Color fill = Color.LerpUnclamped(UITheme.Rgb(0x434B59), UITheme.TrackFill, enabledness);
            if (_fill != null)
            {
                _left.SetFill(track);
                _right.SetFill(track);
                _fill.SetFill(fill);
            }
            else if (!HasStrip)
            {
                _left.SetFill(_spec.LeftColor.HasValue ? Dim(_spec.LeftColor.Value, enabledness) : fill);
                _right.SetFill(_spec.RightColor.HasValue ? Dim(_spec.RightColor.Value, enabledness) : track);
            }

            bool isStripDirty = HasStrip && _enabledness != enabledness;
            _enabledness = enabledness;
            Draw(isStripDirty);
        }

        protected override void OnDisable()
        {
            Finish();
            base.OnDisable();
        }

        private void Build(RectTransform rect, UISliderSpec spec)
        {
            _rect = rect;
            _spec = spec;
            Value = Mathf.Clamp(spec.Value, spec.Min, spec.Max);
            rect.gameObject.AddComponent<NonDrawingGraphic>();

            bool isPlayback = spec.IsPlayback;
            _thickness = isPlayback ? 3f : 4f;
            _needleSize = isPlayback ? new Vector2(4f, 18f) : new Vector2(5f, 20f);
            _needleHover = isPlayback ? new Vector2(5f, 24f) : new Vector2(6f, 26f);
            float middle = rect.rect.height * 0.5f;
            _left = AddPiece("TrackLeft", middle);
            _right = AddPiece("TrackRight", middle);
            if (spec.CenterTick.HasValue)
            {
                if (!HasStrip && !spec.LeftColor.HasValue)
                {
                    _fill = AddPiece("Fill", middle);
                }

                float x = Padding + Position01(spec.CenterTick.Value) * Span;
                UIBuilder.CreateSurface(rect, "Tick", x - 1f, middle - 5f, 2f, 10f, UITheme.Glyph, 1f);
            }

            _needle = UIBuilder.CreateSurface(rect, "Needle", 0f, 0f, _needleSize.x, _needleSize.y, UITheme.Needle, _needleSize.x * 0.5f);
            SnapState();
            Draw(true);
        }

        private bool HasStrip => _spec.StripFrom.HasValue && _spec.StripTo.HasValue;

        private UISurface AddPiece(string pieceName, float middle)
        {
            return UIBuilder.CreateSurface(_rect, pieceName, Padding, middle - _thickness * 0.5f, 1f, _thickness, UITheme.Track, _thickness * 0.5f);
        }

        private void MoveTo(float x)
        {
            float t = Mathf.Clamp01((x - Padding) / Span);
            float target = _spec.Min + Mathf.Pow(t, _spec.Curve) * (_spec.Max - _spec.Min);
            float value = target;
            if (_spec.CenterTick.HasValue && Mathf.Abs(t - Position01(_spec.CenterTick.Value)) < 0.018f)
            {
                value = _spec.CenterTick.Value;
            }
            else if (_spec.Step > 0f)
            {
                value = _spec.Min + Mathf.Round((value - _spec.Min) / _spec.Step) * _spec.Step;
            }

            // Rounding a stored value between two steps must not move the needle against the hand.
            if (_spec.DeadZone > 0f && (target - Value) * (value - Value) < 0f)
            {
                return;
            }

            Apply(value);
        }

        private void Apply(float value)
        {
            value = Mathf.Clamp(value, _spec.Min, _spec.Max);
            if (value == Value)
            {
                return;
            }

            Value = value;
            _isUncommitted = true;
            Draw(false);
            _spec.OnChanged?.Invoke(value);
            Changed?.Invoke(value);
        }

        private void Finish()
        {
            if (IsDragging)
            {
                IsDragging = false;
                DragStateChanged?.Invoke(false);
                Commit();
            }
        }

        private static Color Dim(Color color, float enabledness)
        {
            return Color.LerpUnclamped(Color.LerpUnclamped(UITheme.ControlDisabled, color, 0.35f), color, enabledness);
        }

        private float Position01(float value)
        {
            float t = Mathf.Clamp01((value - _spec.Min) / (_spec.Max - _spec.Min));
            return _spec.Curve == 1f ? t : Mathf.Pow(t, 1f / _spec.Curve);
        }

        private void Draw(bool force)
        {
            float x = KnobX;

            // Playback moves the needle by fractions of a pixel per frame. Only visible steps may touch the canvas.
            if (!force && Mathf.Abs(x - _drawnNeedle) < 0.4f && _drawnGrowth == _growth)
            {
                return;
            }

            _drawnNeedle = x;
            _drawnGrowth = _growth;
            Vector2 size = Vector2.LerpUnclamped(_needleSize, _needleHover, _growth);
            UIBuilder.Place(_needle.rectTransform, x - size.x * 0.5f, (_rect.rect.height - size.y) * 0.5f, size.x, size.y);
            _needle.Radius = size.x * 0.5f;

            float gap = size.x * 0.5f + NeedleGap;
            float end = Padding + Span;
            DrawPiece(_left, Padding, x - gap);
            DrawPiece(_right, x + gap, end);
            if (_fill != null)
            {
                float tick = Padding + Position01(_spec.CenterTick.Value) * Span;
                DrawPiece(_fill, x < tick ? x + gap : tick, x < tick ? tick : x - gap);
            }

            if (HasStrip)
            {
                Color from = Dim(_spec.StripFrom.Value, _enabledness);
                Color to = Dim(_spec.StripTo.Value, _enabledness);
                _left.SetGradient(from, Color.LerpUnclamped(from, to, (x - gap - Padding) / Span), true);
                _right.SetGradient(Color.LerpUnclamped(from, to, (x + gap - Padding) / Span), to, true);
            }
        }

        private void DrawPiece(UISurface piece, float from, float to)
        {
            bool isVisible = to - from > 0.5f;
            if (piece.enabled != isVisible)
            {
                piece.enabled = isVisible;
            }

            if (isVisible)
            {
                UIBuilder.Place(piece.rectTransform, from, (_rect.rect.height - _thickness) * 0.5f, to - from, _thickness);
            }
        }
    }

    /// <summary>Slider row with bare minus and plus, label and read-out. Holding a button repeats.</summary>
    public sealed class UIStepperSlider : MonoBehaviour
    {
        private TextMeshProUGUI _value;
        private RepeatButton _minus;
        private RepeatButton _plus;

        public UISlider Slider { get; private set; }

        /// <summary>Null when the row was created without a label.</summary>
        public TextMeshProUGUI Label { get; private set; }

        public float Value => Slider.Value;

        public bool Interactable
        {
            get => Slider.Interactable;
            set
            {
                Slider.Interactable = value;
                _minus.Button.Interactable = value;
                _plus.Button.Interactable = value;
                float alpha = value ? 1f : UITheme.DisabledAlpha;
                if (Label != null)
                {
                    Label.alpha = alpha;
                }

                if (_value != null)
                {
                    _value.alpha = alpha;
                }
            }
        }

        /// <summary>Shows and stores the exact value without raising events.</summary>
        public void SetWithoutNotify(float value)
        {
            if (Slider.Value != value)
            {
                Slider.SetWithoutNotify(value);
                Refresh();
            }
        }

        /// <summary>Writes the read-out again, for example after the language changed.</summary>
        public void Refresh()
        {
            if (_value != null)
            {
                Slider.WriteValue(_value);
            }
        }

        internal static UIStepperSlider Create(RectTransform rect, LocText label, UISliderSpec spec, float labelWidth, float valueWidth)
        {
            var row = rect.gameObject.AddComponent<UIStepperSlider>();
            row.Build(rect, label, spec ?? new UISliderSpec(), labelWidth, valueWidth);
            return row;
        }

        private void Build(RectTransform rect, LocText label, UISliderSpec spec, float labelWidth, float valueWidth)
        {
            const float button = 48f;
            Vector2 size = rect.rect.size;
            float top = (size.y - button) * 0.5f;
            if (labelWidth > 0f)
            {
                Label = UIBuilder.CreateLabel(rect, "Label", 0f, 0f, labelWidth - 10f, size.y, label, UITheme.SecondarySize);
                Label.enableAutoSizing = true;
                Label.fontSizeMin = UITheme.SmallSize;
                Label.fontSizeMax = UITheme.SecondarySize;
            }

            float right = size.x - valueWidth;
            _minus = AddButton(rect, name + "Minus", labelWidth, top, button, UIIcon.Minus, -1);
            _plus = AddButton(rect, name + "Plus", right - button - (valueWidth > 0f ? 4f : 0f), top, button, UIIcon.Plus, 1);
            float left = labelWidth + button + 2f;
            float width = right - button - (valueWidth > 0f ? 4f : 0f) - 2f - left;
            Slider = UIBuilder.CreateSlider(rect, name + "Slider", left, 0f, width, size.y, spec);
            if (valueWidth > 0f)
            {
                _value = UIBuilder.CreateLabel(rect, "Value", right, 0f, valueWidth, size.y, string.Empty, UITheme.SecondarySize, null,
                    TextAlignmentOptions.Right);
                _value.overflowMode = TextOverflowModes.Overflow;
            }

            Slider.Changed += _ => Refresh();
            Refresh();
        }

        private RepeatButton AddButton(RectTransform parent, string buttonName, float x, float y, float size, UIIcon icon, int direction)
        {
            UIButton button = UIButton.Create(UIBuilder.CreateRect(parent, buttonName, x, y, size, size), UIButtonStyle.Ghost, 22f, false, true);
            button.SetIcon(icon);
            var repeat = button.gameObject.AddComponent<RepeatButton>();
            repeat.Button = button;
            repeat.Owner = this;
            repeat.Direction = direction;
            return repeat;
        }

        private void OnEnable()
        {
            I18n.LanguageChanged += Refresh;

            // The unit may have changed its language while the row was hidden.
            Refresh();
        }

        private void OnDisable()
        {
            I18n.LanguageChanged -= Refresh;
        }

        /// <summary>
        /// Steps once on press and, after a pause, repeatedly while held. Leaving the button, disabling it or losing the controller
        /// ends the press, so the value can never run to its limit on its own.
        /// </summary>
        [AddComponentMenu("")]
        private sealed class RepeatButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler, IUITickable
        {
            private const float FirstPause = 0.45f;
            private const float NextPause = 0.09f;

            public UIButton Button;
            public UIStepperSlider Owner;
            public int Direction;

            private UIPointerLink _pointer;
            private float _wait;
            private bool _isHeld;

            public void OnPointerDown(PointerEventData eventData)
            {
                if (!_isHeld && Button.Interactable && eventData.button == PointerEventData.InputButton.Left)
                {
                    _isHeld = true;
                    _pointer = new UIPointerLink(eventData);
                    _wait = FirstPause;
                    Owner.Slider.Nudge(Direction);
                    UIAnimator.Add(this);
                }
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (_pointer.Is(eventData))
                {
                    Release();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (_pointer.Is(eventData))
                {
                    Release();
                }
            }

            bool IUITickable.Tick(float deltaTime)
            {
                if (!_isHeld)
                {
                    return false;
                }

                if (!Button.Interactable || !Button.IsHovered || !_pointer.IsPresent)
                {
                    Release();
                    return false;
                }

                _wait -= deltaTime;
                if (_wait <= 0f)
                {
                    // Not added up: a long frame must not be followed by a burst of steps.
                    _wait = NextPause;
                    Owner.Slider.Nudge(Direction);
                }

                return true;
            }

            private void OnDisable()
            {
                Release();
            }

            // The system menu takes the controllers away without a release.
            private void OnApplicationFocus(bool hasFocus)
            {
                if (!hasFocus)
                {
                    Release();
                }
            }

            private void Release()
            {
                if (_isHeld)
                {
                    _isHeld = false;
                    Owner.Slider.Commit();
                }
            }
        }
    }
}
