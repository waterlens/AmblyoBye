using System;
using UnityEngine.XR.OpenXR;

namespace AmblyoBye.Gabor
{
    // Notices when the viewer takes off the headset or a menu of the system comes up.
    internal sealed class GaborViewerWatch
    {
        // The sensor flickers when the headset is pushed up for a moment.
        private const float AbsentSeconds = 0.5f;

        private bool _canAsk = true;
        private bool _hadFocus;
        private bool _wasThere;
        private float _absentSeconds;

        public bool IsThere { get; private set; } = true;

        public void Reset()
        {
            _hadFocus = false;
            _wasThere = false;
            _absentSeconds = 0f;
            IsThere = true;
        }

        // True once, when the viewer has gone. Only a change counts: without a headset, as in the Editor, focus and presence
        // are never reported, and the arena runs all the same.
        public bool HasLeft(float deltaTime)
        {
            if (!_canAsk)
            {
                return false;
            }

            try
            {
                bool hasFocus = OpenXRUtility.IsSessionFocused;
                bool isPresent = OpenXRUtility.IsUserPresent;
                bool hasLostFocus = _hadFocus && !hasFocus;
                _hadFocus = hasFocus;

                _wasThere |= isPresent;
                IsThere = isPresent || !_wasThere;
                _absentSeconds = IsThere ? 0f : _absentSeconds + deltaTime;
                bool hasGone = _absentSeconds >= AbsentSeconds;
                if (hasGone)
                {
                    _wasThere = false;
                }

                return hasLostFocus || hasGone;
            }
            catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
            {
                _canAsk = false;
                IsThere = true;
                return false;
            }
        }
    }
}
