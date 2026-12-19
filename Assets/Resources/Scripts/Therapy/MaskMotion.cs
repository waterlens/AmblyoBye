using UnityEngine;

namespace AmblyoBye.Therapy
{
    // Where the blobs are and where they are going. A shuffle during a running morph waits for its end: starting from a
    // half blended pattern would make the picture jump.
    internal sealed class MaskMotion
    {
        private const double OffsetRange = 32748 * 2.0;

        private readonly System.Random _random = new System.Random();

        private float _elapsedSec;
        private bool _isShuffleWaiting;

        public Vector2 Offset { get; private set; }

        public Vector2 PreviousOffset { get; private set; }

        // 0 = still the previous pattern, 1 = arrived at the current one.
        public float Progress { get; private set; } = 1f;

        public bool IsFrozen { get; set; }

        private bool IsMorphing => Progress < 1f;

        // For the app start. The pattern stored in the material would open every session, and in that one the covered eye
        // sees nothing until the first change.
        public void Begin()
        {
            Offset = NextOffset();
            PreviousOffset = Offset;
            Progress = 1f;
            _elapsedSec = 0f;
            _isShuffleWaiting = false;
        }

        public void Shuffle(bool isSmooth)
        {
            if (IsMorphing)
            {
                _isShuffleWaiting = true;
                return;
            }

            _isShuffleWaiting = false;
            _elapsedSec = 0f;
            PreviousOffset = Offset;
            Offset = NextOffset();
            Progress = isSmooth ? 0f : 1f;
        }

        public void FinishMorph()
        {
            Progress = 1f;
        }

        // Returns whether anything moved. Freezing stops new patterns; a morph that has begun still arrives.
        public bool Advance(float deltaTime, float intervalSec, bool isSmooth)
        {
            bool isMoving = IsMorphing;
            if (isMoving)
            {
                Progress = Mathf.Min(1f, Progress + deltaTime / DichopticController.MorphSeconds);
            }

            if (!IsFrozen)
            {
                _elapsedSec += deltaTime;
                _isShuffleWaiting |= _elapsedSec >= intervalSec;
            }

            if (!_isShuffleWaiting || IsMorphing)
            {
                return isMoving;
            }

            Shuffle(isSmooth);
            return true;
        }

        private Vector2 NextOffset()
        {
            return new Vector2(NextCoordinate(), NextCoordinate());
        }

        private float NextCoordinate()
        {
            return (float)(OffsetRange * (_random.NextDouble() - 0.5));
        }
    }
}
