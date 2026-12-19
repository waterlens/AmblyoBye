using AmblyoBye.Cinema;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    // Where the bar and the cards are: in front of the gaze when they open, then still, like an object in the room. If the
    // viewer turns away for good, they come after. No scene access.
    internal sealed class GaborCardPlace
    {
        public const float DistanceMetres = 1.5f;

        private const float AsideDegrees = 30f;
        private const float AsideSeconds = 0.6f;

        // Larger ways jump, sweeping the card around the viewer would be unpleasant.
        private const float MaxGlideDegrees = 90f;

        // Steeper than this, "up" in the room says nothing about how the viewer is holding the head.
        private const float SteepGazeSine = 0.866f;

        private GlidingStance _stance;
        private Vector3 _viewpoint;
        private float _asideSeconds;
        private bool _isGliding;

        public Vector3 Position => _viewpoint + Direction * _stance.Value.Distance;

        public Vector3 Direction => _stance.Value.Direction.normalized;

        public Vector3 Up => GetAcross(_stance.Value.Up, Direction);

        // The direction of the crown for something that the viewer looks at in this direction: upright in the room as long as
        // the viewer sits, along the body as soon as they lie.
        public static Vector3 GetUp(in HeadPose head, Vector3 direction)
        {
            bool isLevel = CinemaGeometry.IsUpright(head) && Mathf.Abs(direction.y) < SteepGazeSine;
            return GetAcross(isLevel ? Vector3.up : head.Up, direction);
        }

        public void Place(in HeadPose head)
        {
            _viewpoint = head.Position;
            _stance.Jump(CreateStance(head));
            _asideSeconds = 0f;
            _isGliding = false;
        }

        // Returns true when the card has moved.
        public bool Follow(in HeadPose head, float deltaTime)
        {
            Vector3 line = _viewpoint + _stance.Target.Direction.normalized * _stance.Target.Distance - head.Position;
            bool isAside = Vector3.Angle(line, head.Forward) > AsideDegrees;
            _asideSeconds = isAside ? _asideSeconds + deltaTime : 0f;
            if (_asideSeconds >= AsideSeconds)
            {
                if (Vector3.Angle(line, head.Forward) > MaxGlideDegrees)
                {
                    Place(head);
                    return true;
                }

                _asideSeconds = 0f;
                _stance.ShiftViewpoint(head.Position - _viewpoint);
                _viewpoint = head.Position;
                _stance.Target = CreateStance(head);
                _isGliding = true;
            }

            if (!_isGliding)
            {
                return false;
            }

            _isGliding = _stance.Step(deltaTime);
            return true;
        }

        private static Stance CreateStance(in HeadPose head)
        {
            return new Stance
            {
                Direction = head.Forward,
                Distance = DistanceMetres,
                Forward = head.Forward,
                Up = GetUp(head, head.Forward),
            };
        }

        // The part of a vector that is perpendicular to the direction.
        public static Vector3 GetAcross(Vector3 vector, Vector3 direction)
        {
            Vector3 across = vector - direction * Vector3.Dot(vector, direction);
            if (across.sqrMagnitude < 1e-4f)
            {
                across = Vector3.Cross(direction, Mathf.Abs(direction.x) < 0.9f ? Vector3.right : Vector3.forward);
            }

            return across.normalized;
        }
    }
}
