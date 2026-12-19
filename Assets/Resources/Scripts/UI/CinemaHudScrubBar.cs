using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Second row of the player bar on a canvas of its own: position, track and length. Above the track stands the time at the
    /// pointer. While the needle is held only the times move; the movie is sought once, when it is released.
    /// </summary>
    internal sealed class CinemaHudScrubBar : MonoBehaviour
    {
        private const string UnknownTime = "--:--";

        // The canvas begins above the track, where the time at the pointer stands.
        private const float Top = 64f;
        private const float Height = 60f;
        private const float Center = 35f;

        // Both times are equally wide and have room for "1:23:45".
        private const float Side = 24f;
        private const float TimeWidth = 76f;
        private const float TrackX = 104f;
        private const float SliderHeight = 50f;
        private const float TargetCenter = 14f;

        // A trembling hand must not move the target of a click.
        private const float DeadZone = 10f;

        // Less than this would redraw the time at the pointer for a ray that merely trembles.
        private const float SmallestStep = 2f;

        private static readonly Color TimeColor = UITheme.Rgb(0x9CA3AF);

        private UISlider _slider;
        private float _sliderPad;
        private Graphic _needle;
        private PointerWatch _pointer;
        private TextMeshProUGUI _position;
        private TextMeshProUGUI _duration;
        private TextMeshProUGUI _target;
        private float _targetX;
        private double _durationSec;
        private bool _isCancelling;

        /// <summary>The needle was taken or released.</summary>
        public event Action HoldChanged;

        /// <summary>Where the movie should go on, from 0 to 1.</summary>
        public event Action<float> Released;

        public TrackedDeviceGraphicRaycaster Raycaster { get; private set; }

        public bool IsHeld => _slider.IsDragging;

        public static CinemaHudScrubBar Create(RectTransform parent)
        {
            RectTransform rect = UIBuilder.CreateNestedCanvas(parent, "HudTimeCanvas", 0f, Top, UITheme.HudSize.x, Height);
            var bar = rect.gameObject.AddComponent<CinemaHudScrubBar>();
            bar.Build(rect);
            return bar;
        }

        /// <summary>Cheap when nothing visible has changed. A held needle stays where it is.</summary>
        /// <param name="durationSec">0 = unknown</param>
        public void Show(double positionSec, double durationSec, bool canSeek)
        {
            SetSeekable(canSeek);
            if (IsHeld)
            {
                return;
            }

            _durationSec = durationSec;
            UIFormat.SetClock(_position, positionSec);
            if (durationSec > 0.0)
            {
                UIFormat.SetClock(_duration, durationSec);
            }
            else
            {
                UIBuilder.SetPlainText(_duration, UnknownTime);
            }

            ShowNeedle(durationSec > 0.0);
            _slider.SetWithoutNotify(durationSec > 0.0 ? (float)(positionSec / durationSec) : 0f);
        }

        /// <summary>No movie is loaded, or its file is still being opened.</summary>
        public void ShowNothing()
        {
            SetSeekable(false);
            ShowNeedle(false);
            _slider.SetWithoutNotify(0f);
            UIBuilder.SetPlainText(_position, UnknownTime);
            UIBuilder.SetPlainText(_duration, UnknownTime);
        }

        /// <summary>
        /// Gives up when the controller fell asleep or took hold of the screen while the needle was held: XRI sends no release
        /// then. Call in every frame while <see cref="IsHeld"/>.
        /// </summary>
        public void CheckHold()
        {
            if (IsHeld && !_pointer.IsHeld)
            {
                Cancel();
            }
        }

        /// <summary>Lets go of the needle without seeking.</summary>
        public void Cancel()
        {
            if (!IsHeld)
            {
                return;
            }

            // Switching the slider off is the only way to end a drag from outside. It reports the value like a release.
            _isCancelling = true;
            _slider.Interactable = false;
            _slider.Interactable = true;
            _isCancelling = false;
        }

        private void Build(RectTransform rect)
        {
            Raycaster = rect.GetComponent<TrackedDeviceGraphicRaycaster>();
            float width = UITheme.HudSize.x;
            _position = CreateTime(rect, "Position", Side, Center, TextAlignmentOptions.Left, TimeColor);
            _duration = CreateTime(rect, "Duration", width - Side - TimeWidth, Center, TextAlignmentOptions.Right, TimeColor);

            // The slider keeps some pixels free at both ends of its track. At zero the needle stands at the first one.
            var spec = new UISliderSpec { IsPlayback = true, DeadZone = DeadZone };
            _slider = UIBuilder.CreateSlider(rect, "HudScrubBar", TrackX, Center - SliderHeight * 0.5f, width - TrackX * 2f, SliderHeight, spec);
            _sliderPad = _slider.KnobX;
            UIBuilder.Place(_slider.Rect, TrackX - _sliderPad, Center - SliderHeight * 0.5f, width - (TrackX - _sliderPad) * 2f, SliderHeight);

            // Draws the track again. A new size alone would not do that before the needle moves.
            _slider.SetRange(0f, 1f);
            _slider.HoverChanged += OnHoverChanged;
            _slider.DragStateChanged += OnHoldChanged;
            _slider.Changed += OnDragged;
            _slider.Committed += OnReleased;
            _pointer = _slider.gameObject.AddComponent<PointerWatch>();
            _pointer.Moved += OnPointerMoved;
            Transform needle = _slider.transform.Find("Needle");
            _needle = needle != null ? needle.GetComponent<Graphic>() : null;

            _target = CreateTime(rect, "TimeAtPointer", TrackX, TargetCenter, TextAlignmentOptions.Center, UITheme.GlyphHover);
            _target.enabled = false;
            ShowNothing();
        }

        private static TextMeshProUGUI CreateTime(RectTransform parent, string name, float x, float center, TextAlignmentOptions alignment, Color color)
        {
            TextMeshProUGUI label = UIBuilder.CreateLabel(parent, name, x, center - 14f, TimeWidth, 28f, string.Empty, UITheme.SmallSize, color,
                alignment);
            label.overflowMode = TextOverflowModes.Overflow;
            return label;
        }

        private void SetSeekable(bool canSeek)
        {
            if (!canSeek)
            {
                Cancel();
                HideTarget();
            }

            _slider.Interactable = canSeek;
        }

        // A needle without a movie would claim a position that nobody knows.
        private void ShowNeedle(bool isShown)
        {
            if (_needle != null)
            {
                _needle.enabled = isShown;
            }
        }

        private void OnHoverChanged(bool isHovered)
        {
            if (!isHovered && !IsHeld)
            {
                HideTarget();
            }
        }

        private void OnPointerMoved(PointerEventData eventData)
        {
            if (IsHeld || !_slider.Interactable || !UIPointer.TryGetLocalPoint(_slider.Rect, eventData, out Vector2 point))
            {
                return;
            }

            float span = _slider.Rect.rect.width - _sliderPad * 2f;
            float x = Mathf.Clamp(point.x - _sliderPad, 0f, span);
            if (!_target.enabled || Mathf.Abs(x - _targetX) >= SmallestStep)
            {
                ShowTarget(x, x / span);
            }
        }

        // The slider reports the end of the drag before it reports the value, so nothing may change the value here.
        private void OnHoldChanged(bool isHeld)
        {
            if (isHeld)
            {
                // The press that follows on the same object belongs to this drag.
                _pointer.Forget();
                OnDragged(_slider.Value);
            }
            else if (!_slider.IsHovered)
            {
                HideTarget();
            }

            HoldChanged?.Invoke();
        }

        private void OnDragged(float value)
        {
            UIFormat.SetClock(_position, value * _durationSec);
            ShowTarget(_slider.KnobX - _sliderPad, value);
        }

        private void OnReleased(float value)
        {
            if (!_isCancelling)
            {
                Released?.Invoke(value);
            }
        }

        /// <param name="x">From the start of the track.</param>
        private void ShowTarget(float x, float share)
        {
            _targetX = x;
            UIFormat.SetClock(_target, share * _durationSec);
            RectTransform rect = _target.rectTransform;
            UIBuilder.Place(rect, TrackX + x - TimeWidth * 0.5f, TargetCenter - rect.sizeDelta.y * 0.5f, TimeWidth, rect.sizeDelta.y);
            _target.enabled = true;
        }

        private void HideTarget()
        {
            _target.enabled = false;
        }

        /// <summary>Reports where the ray is, and remembers which controller presses the slider, to ask it whether it still does.</summary>
        [AddComponentMenu("")]
        private sealed class PointerWatch : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerDownHandler
        {
            private IUIInteractor _interactor;

            public event Action<PointerEventData> Moved;

            public bool IsHeld
            {
                get
                {
                    // A mouse always reports its release.
                    if (_interactor == null)
                    {
                        return true;
                    }

                    if (_interactor is Behaviour behaviour && (behaviour == null || !behaviour.isActiveAndEnabled))
                    {
                        return false;
                    }

                    return _interactor.TryGetUIModel(out TrackedDeviceModel model) && model.select;
                }
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                Moved?.Invoke(eventData);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                Moved?.Invoke(eventData);
            }

            // Runs after the slider has handled the same event. A second hand does not take over.
            public void OnPointerDown(PointerEventData eventData)
            {
                _interactor ??= (eventData as TrackedDeviceEventData)?.interactor;
            }

            public void Forget()
            {
                _interactor = null;
            }
        }
    }
}
