using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Undo for the value rows. Steps on one row that follow each other count as one change: a single undo goes back to the value
    /// before the first of them. The toast waits until the hand rests, so holding the plus button does not make it flicker.
    /// </summary>
    internal sealed class RowUndo
    {
        private const float QuietSeconds = 0.8f;

        // As long as the toast offers the button.
        private const float SeriesSeconds = 6f;

        private readonly AppServices _services;

        private TreatmentChange _change;
        private TreatmentValue _value;
        private TherapyParameters _after;
        private float _announceAt = float.PositiveInfinity;
        private float _seriesEnd;

        public RowUndo(AppServices services)
        {
            _services = services;
        }

        /// <summary>Changes one value of the engine and keeps the state from before the series.</summary>
        public void Apply(TreatmentValue value, float number)
        {
            bool continues = _change != null && _value == value && Time.unscaledTime < _seriesEnd && _services.Therapy.Parameters == _after;
            if (!continues)
            {
                _change = TreatmentChange.Begin(_services);
                _value = value;
            }

            value.Write(_services.Therapy, number);
            _after = _services.Therapy.Parameters;
            _seriesEnd = Time.unscaledTime + SeriesSeconds;
            _announceAt = float.PositiveInfinity;
        }

        /// <summary>The user let go.</summary>
        public void Commit()
        {
            if (_change != null)
            {
                _announceAt = Time.unscaledTime + QuietSeconds;
            }
        }

        /// <summary>Every frame while the page is open.</summary>
        public void Tick()
        {
            if (Time.unscaledTime >= _announceAt)
            {
                Flush();
            }
        }

        /// <summary>Announces a finished change now.</summary>
        public void Flush()
        {
            if (float.IsPositiveInfinity(_announceAt))
            {
                return;
            }

            _announceAt = float.PositiveInfinity;
            _seriesEnd = Time.unscaledTime + SeriesSeconds;
            if (_change.HasEffect)
            {
                _change.Announce(_value.DescribeChange(_value.Read(_change.Before), _value.Read(_after)));
            }
        }

        /// <summary>Another change comes first; its own toast replaces the one of the row.</summary>
        public void Forget()
        {
            _change = null;
            _announceAt = float.PositiveInfinity;
        }
    }
}
