using System;
using UnityEngine.Video;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Runs one seek at a time. While the viewer scrubs or skips repeatedly, only the latest target counts.
    /// </summary>
    /// <remarks>
    /// VideoPlayer.time keeps showing the old picture for a while after seekCompleted, quick seeks can end in fewer events
    /// than were started, and in a 4K file with rare key frames one seek takes seconds. A seek is therefore over when the event
    /// has arrived and the time is clearly nearer to the target than to the starting point.
    /// </remarks>
    internal sealed class VideoSeeker
    {
        // Starting a slow seek again would only delay it, so it gets one long wait. A newer target does not wait that long.
        private const float GiveUpSec = 12f;
        private const float TimeoutSec = 5f;
        private const float SettleSec = 1f;

        private readonly VideoPlayer _player;
        private double _issuedTarget;
        private double _timeBefore;
        private float _elapsed;
        private float _settleElapsed;
        private bool _hasCompleted;
        private bool _hasRetried;
        private bool _mustArrive;

        public VideoSeeker(VideoPlayer player)
        {
            _player = player;
        }

        public bool IsActive { get; private set; }

        /// <summary>The player did not get there. The seek stays active until Cancel().</summary>
        public bool HasGivenUp { get; private set; }

        /// <summary>Where the viewer wants to go.</summary>
        public double Target { get; private set; }

        /// <param name="mustArrive">
        /// The player stands where the viewer has not been: at the beginning of a file that was just opened. Otherwise the seek
        /// may also end where the player goes on by itself.
        /// </param>
        public void Start(double target, bool mustArrive = false)
        {
            Target = target;
            if (!IsActive)
            {
                IsActive = true;
                _mustArrive = mustArrive;
                _hasRetried = false;
                Issue();
            }
        }

        public void Cancel()
        {
            IsActive = false;
            HasGivenUp = false;
        }

        public void OnSeekCompleted()
        {
            _hasCompleted = true;
        }

        public void Update(float elapsed)
        {
            if (!IsActive)
            {
                return;
            }

            _elapsed += elapsed;
            _settleElapsed = _hasCompleted ? _settleElapsed + elapsed : 0f;
            bool isTimedOut = _elapsed > TimeoutSec;

            double time = _player.time;
            double tolerance = Math.Max(0.1, Math.Min(1.0, Math.Abs(_issuedTarget - _timeBefore) * 0.5));
            bool hasArrived = time >= _issuedTarget - tolerance && time <= _issuedTarget + 3.0;
            bool isCloser = Math.Abs(time - _issuedTarget) < Math.Abs(time - _timeBefore);
            bool wasIgnored = !_hasCompleted && !hasArrived && time > _timeBefore + 1.0;

            if (Target != _issuedTarget && (_hasCompleted || isTimedOut))
            {
                _hasRetried = false;
                Issue();
            }
            else if (hasArrived ? _hasCompleted || isTimedOut : _settleElapsed > SettleSec && (isCloser || !_mustArrive))
            {
                IsActive = false;
            }
            else if (wasIgnored && !_hasRetried)
            {
                _hasRetried = true;
                Issue();
            }
            else if (wasIgnored && !_mustArrive)
            {
                IsActive = false;
            }
            else if (_elapsed > GiveUpSec)
            {
                HasGivenUp = true;
            }
        }

        private void Issue()
        {
            _issuedTarget = Target;
            _timeBefore = _player.time;
            _settleElapsed = 0f;
            _elapsed = 0f;
            _hasCompleted = false;
            _player.time = Target;
        }
    }
}
