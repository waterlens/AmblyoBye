using UnityEngine;

namespace AmblyoBye.Cinema
{
    // People press a button first and move afterwards: they pick "lying" on the edge of the bed, or "recentre" and then turn to
    // where they want the screen. Tells when the screen has to be brought to the front once more. No scene access.
    internal sealed class FollowUp
    {
        private const float TurnSeconds = 1.2f;
        private const float PostureSeconds = 60f;
        private const float MovedMetres = 0.25f;
        private const float RestSeconds = 1f;
        private const float RestMetres = 0.06f;
        private const float RestDegrees = 10f;
        private const float LookingThereDegrees = 45f;

        private float _turnSeconds;
        private float _postureSeconds;
        private bool _isPitchMissing;
        private Vector3 _place;
        private HeadPose _restingHead;
        private float _restSeconds;

        public bool IsWaiting => _turnSeconds > 0f || _postureSeconds > 0f;

        // After "recentre": the button hangs at the old place, the viewer turns to the new one after the click.
        public void ExpectTurn()
        {
            _turnSeconds = TurnSeconds;
        }

        // After a new pitch, which was applied for the place where the viewer was at the click.
        public void ExpectPosture(Vector3 place)
        {
            _isPitchMissing = false;
            _postureSeconds = PostureSeconds;
            _restSeconds = 0f;
            _place = place;
        }

        // The chosen pitch was not applied, because the screen would have been out of sight. It is as soon as the viewer looks up.
        public void ExpectLookingUp()
        {
            _isPitchMissing = true;
            _postureSeconds = float.PositiveInfinity;
            _restSeconds = 0f;
        }

        public void Cancel()
        {
            _turnSeconds = 0f;
            _postureSeconds = 0f;
        }

        // Called once per frame while waiting. True: bring the screen to the front now.
        public bool Update(in HeadPose head, int pitch, bool isFacingElsewhere, float deltaTime)
        {
            bool hasTurned = _turnSeconds > 0f && _turnSeconds <= deltaTime && isFacingElsewhere;
            _turnSeconds -= deltaTime;
            if (_postureSeconds <= 0f)
            {
                return hasTurned;
            }

            _postureSeconds -= deltaTime;
            return HasSettled(head, pitch, deltaTime) || hasTurned;
        }

        private bool HasSettled(in HeadPose head, int pitch, float deltaTime)
        {
            // With the screen still in front, only a gaze nearer to the place overhead counts: not one to the top of the picture.
            bool isInPlace = CinemaGeometry.IsLookingThere(head, pitch, _isPitchMissing ? pitch * 0.5f : LookingThereDegrees)
                && (_isPitchMissing || Vector3.Distance(head.Position, _place) > MovedMetres);
            bool isResting = Vector3.Distance(head.Position, _restingHead.Position) < RestMetres
                && Vector3.Angle(head.Forward, _restingHead.Forward) < RestDegrees;
            if (!isInPlace || !isResting)
            {
                _restingHead = head;
                _restSeconds = 0f;
                return false;
            }

            _restSeconds += deltaTime;
            if (_restSeconds < RestSeconds)
            {
                return false;
            }

            // Perhaps that was only a pause on the way down, so it may happen again within the same minute.
            _isPitchMissing = false;
            _postureSeconds = Mathf.Min(_postureSeconds, PostureSeconds);
            _restSeconds = 0f;
            _place = head.Position;
            return true;
        }
    }
}
