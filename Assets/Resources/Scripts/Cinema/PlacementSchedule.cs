using UnityEngine;

namespace AmblyoBye.Cinema
{
    // How much is known about the head, in rising order.
    internal enum HeadTracking
    {
        None = 0,
        Estimated = 1,
        Tracked = 2,
        Worn = 3,
    }

    // Decides when the screen is placed without being asked: as soon as the head is really known, once more when a headset
    // that was started on the table is put on, and again after the tracking origin has moved. No scene access.
    internal sealed class PlacementSchedule
    {
        private const int MinFrames = 3;

        // Without a tracked pose, for example in the dark, a rough placement is better than none.
        private const float EstimatedDelay = 3f;
        private const float TrackedDelay = 0.5f;
        private const float PuttingOnDelay = 1f;

        // The new origin can reach the head pose a few frames after it was announced, or at the start after the first poses.
        // No head moves that fast, so for a moment after each placement a leap means: place again.
        private const float WatchSeconds = 1f;
        private const float LeapMetres = 0.05f;
        private const float LeapMetresPerSecond = 2f;
        private const float LeapDegrees = 3f;
        private const float LeapDegreesPerSecond = 300f;

        // Between the table and the head there is more than that.
        private const float SamePlaceMetres = 0.3f;
        private const float SamePlaceDegrees = 30f;

        private HeadTracking _tracking;
        private HeadTracking _placedWith;
        private HeadPose _placedFor;
        private HeadPose _lastHead;
        private int _frames;
        private float _seconds;
        private float _watchSeconds;

        public bool IsFinished => _placedWith == HeadTracking.Worn && _watchSeconds <= 0f;

        public void Restart()
        {
            _placedWith = HeadTracking.None;
            _frames = 0;
            _seconds = 0f;
            _watchSeconds = 0f;
        }

        // The viewer has put the screen somewhere on purpose. From now on only Restart moves it.
        public void Finish()
        {
            _placedWith = HeadTracking.Worn;
            _watchSeconds = 0f;
        }

        // The viewer has moved the screen by hand. A better look at the head no longer counts, a moved origin still does.
        public void KeepPlacement()
        {
            if (_placedWith != HeadTracking.None)
            {
                Finish();
            }
        }

        // Called once per frame until finished. True: place the screen now.
        public bool Update(HeadTracking tracking, in HeadPose head, float deltaTime)
        {
            if (tracking != _tracking)
            {
                _tracking = tracking;
                _frames = 0;
                _seconds = 0f;
            }

            _frames++;
            _seconds += deltaTime;

            bool hasLeapt = _watchSeconds > 0f && tracking >= _placedWith && HasLeapt(_lastHead, head, deltaTime);
            _watchSeconds -= deltaTime;
            _lastHead = head;

            bool isBetterKnown = tracking > _placedWith && _frames >= MinFrames && _seconds >= GetDelay(tracking);
            if (!hasLeapt && !isBetterKnown)
            {
                return false;
            }

            // The headset was on the head all along and only reported it late.
            bool isSamePlace = !hasLeapt && _placedWith == HeadTracking.Tracked
                && Vector3.Distance(head.Position, _placedFor.Position) < SamePlaceMetres
                && Vector3.Angle(head.Forward, _placedFor.Forward) < SamePlaceDegrees;
            _placedWith = tracking;
            if (isSamePlace)
            {
                return false;
            }

            _placedFor = head;
            _watchSeconds = WatchSeconds;
            return true;
        }

        private float GetDelay(HeadTracking tracking)
        {
            switch (tracking)
            {
                case HeadTracking.Estimated:
                    return EstimatedDelay;
                case HeadTracking.Tracked:
                    return TrackedDelay;
                default:
                    return _placedWith == HeadTracking.Tracked ? PuttingOnDelay : 0f;
            }
        }

        private static bool HasLeapt(in HeadPose from, in HeadPose to, float deltaTime)
        {
            return Vector3.Distance(from.Position, to.Position) > LeapMetres + LeapMetresPerSecond * deltaTime
                || Vector3.Angle(from.Forward, to.Forward) > LeapDegrees + LeapDegreesPerSecond * deltaTime;
        }
    }
}
