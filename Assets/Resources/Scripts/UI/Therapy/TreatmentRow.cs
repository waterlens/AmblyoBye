using System;
using AmblyoBye.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>Slider row for one value of the treatment. Shows the exact stored value and reports deliberate changes only.</summary>
    internal sealed class TreatmentRow
    {
        public const float Height = 56f;

        private const float LabelWidth = 176f;
        private const float ValueWidth = 72f;
        private const float DeadZonePx = 10f;

        private readonly UIStepperSlider _row;
        private readonly TremorGuard _guard;
        private readonly Action<TreatmentValue, float> _onChanged;
        private float _stored;

        public TreatmentRow(Transform parent, float x, float y, TreatmentValue value, in TherapyParameters parameters,
            Action<TreatmentValue, float> onChanged, Action onCommitted)
        {
            Value = value;
            _onChanged = onChanged;
            _stored = value.Read(parameters);
            _row = UIBuilder.CreateStepperSlider(parent, value.Name, x, y, PageGrid.HalfWidth, Height, value.Label, new UISliderSpec
            {
                Min = value.Min,
                Max = value.Max,
                Value = _stored,
                Step = value.Step,
                Curve = value.Curve,
                CenterTick = value.CenterTick,
                Format = (label, number) =>
                    UIFormat.SetNumber(label, number * value.DisplayScale, value.GetDecimals(number), value.Unit.Value),
                StripFrom = value.IsGrey ? Color.black : (Color?)null,
                StripTo = value.IsGrey ? Color.white : (Color?)null,
                DeadZone = DeadZonePx,
                TrackJumps = false,
                OnChanged = OnChanged,
                OnCommitted = _ => onCommitted()
            }, LabelWidth, ValueWidth);
            _guard = _row.Slider.gameObject.AddComponent<TremorGuard>();
            _guard.Watch(_row.Slider);
        }

        public TreatmentValue Value { get; }

        public bool Interactable
        {
            set => _row.Interactable = value;
        }

        public void Show(in TherapyParameters parameters)
        {
            _stored = Value.Read(parameters);
            _row.SetWithoutNotify(_stored);
        }

        private void OnChanged(float number)
        {
            // The slider waits for the dead zone itself. Should that ever fail, a trembling ray still changes no treatment.
            if (_row.Slider.IsDragging && !_guard.HasTravelled)
            {
                _row.SetWithoutNotify(_stored);
                return;
            }

            _onChanged(Value, number);
        }

        /// <summary>Tells a drag from a press with a trembling hand.</summary>
        [AddComponentMenu("")]
        private sealed class TremorGuard : MonoBehaviour, IPointerDownHandler, IDragHandler
        {
            private const float TravelPx = 6f;

            private bool _isNewPress;
            private int _pointerId;
            private float _start;

            public bool HasTravelled { get; private set; }

            public void Watch(UISlider slider)
            {
                slider.DragStateChanged += isDragging => _isNewPress = isDragging;
            }

            // Runs after the slider took the press. A press of the other hand starts no drag and is ignored.
            public void OnPointerDown(PointerEventData eventData)
            {
                if (!_isNewPress || !UIPointer.TryGetLocalPoint((RectTransform)transform, eventData, out Vector2 point))
                {
                    return;
                }

                _isNewPress = false;
                _pointerId = eventData.pointerId;
                _start = point.x;
                HasTravelled = false;
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (!HasTravelled && eventData.pointerId == _pointerId
                    && UIPointer.TryGetLocalPoint((RectTransform)transform, eventData, out Vector2 point))
                {
                    HasTravelled = Mathf.Abs(point.x - _start) >= TravelPx;
                }
            }
        }
    }
}
