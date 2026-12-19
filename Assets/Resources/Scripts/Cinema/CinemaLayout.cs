using System;
using UnityEngine;

namespace AmblyoBye.Cinema
{
    // Knows where the screen, the HUD and the Control Center are and moves them to where they should be. The controller feeds
    // it the head and the hands and copies the result to the scene. No scene access.
    internal sealed class CinemaLayout
    {
        [Flags]
        public enum Parts
        {
            None = 0,
            Screen = 1,
            Panel = 2,
        }

        // Larger changes of direction jump, sweeping the screen around the viewer would be unpleasant.
        private const float MaxGlideDegrees = 100f;

        // Everything that can be clicked is nearer to the line of sight to the screen.
        private const float AsideDegrees = 30f;
        private const float PanelAsideDegrees = 5f;
        private const float PanelToleranceMetres = 0.05f;
        private const float MovedByHandMetres = 0.02f;
        private const float ResizedByHand = 0.005f;

        // Looking at the picture: less than 8 degrees beside its vertical middle and less than 40 above or below.
        private const float WatchingAside = 0.14f;
        private const float WatchingAhead = 0.77f;
        private const float WatchingSeconds = 0.6f;

        // A larger difference means that the viewer has moved or turned and not only the head.
        private const float WatchingMetres = 0.2f;
        private const float WatchingDegrees = 12f;

        private GlidingStance _screen;
        private GlidingStance _panel;
        private GlidingFloat _size;
        private GlidingFloat _panelScale;

        // The distance the HUD is made for. Constant while the viewer moves, so the HUD does not breathe.
        private GlidingFloat _hudDistance;

        // All stances are seen from here: the place of the head at the last deliberate change.
        private Vector3 _viewpoint;
        private Vector3 _heading = Vector3.forward;

        // Heading of the last placement or Recenter. Dragging the screen aside does not change where the front is.
        private Vector3 _front = Vector3.forward;
        private float _pictureHeight;

        // How the viewer holds the head while looking at the picture, on average.
        private HeadPose _watchingHead;
        private float _watchedSeconds;
        private Vector3 _grabbedPosition;
        private float _grabbedSize;
        private bool _isHeld;
        private bool _isScreenMoving;
        private bool _isPanelMoving;
        private Parts _moved;

        public float Distance { get; private set; } = CinemaGeometry.ReferenceDistance;

        // Size chosen in the settings or, after a two-handed grab, by hand.
        public float Scale { get; private set; } = 1f;

        public int Pitch { get; private set; }

        public bool IsPlaced { get; private set; }

        // True after a hand has moved the screen, until it is placed again.
        public bool IsPlacedByHand { get; private set; }

        public bool IsLocked { get; set; }

        public SurfacePose Screen => GetPose(_screen.Value, _size.Value * CinemaGeometry.ReferenceRootScale);

        public SurfacePose Hud => CinemaGeometry.GetHud(Screen, _pictureHeight * Screen.Scale, _hudDistance.Value);

        public SurfacePose Panel => GetPose(_panel.Value, _panelScale.Value);

        // In units of the root canvas.
        public void SetPictureHeight(float height)
        {
            if (_pictureHeight != height)
            {
                _pictureHeight = height;
                _moved |= Parts.Screen;
            }
        }

        // Takes over the pose the scene gave the screen, so that the HUD and the panel fit to it until the head is known.
        public void Adopt(Vector3 position, Vector3 forward, Vector3 up, float scale)
        {
            Scale = scale;
            _viewpoint = position - forward * CinemaGeometry.ReferenceDistance;
            _screen.Jump(new Stance { Direction = forward, Distance = CinemaGeometry.ReferenceDistance, Forward = forward, Up = up });
            _size.Jump(1f);
            _hudDistance.Jump(CinemaGeometry.ReferenceDistance);
            PlacePanel(_viewpoint);
        }

        // Puts everything where the viewer is looking, at once.
        public void Place(in HeadPose head, float distance, int pitch)
        {
            Distance = distance;
            Pitch = pitch;
            _front = CinemaGeometry.GetHeading(head, pitch);
            MoveTo(head.Position, _front, false);
            _watchedSeconds = 0f;
            IsPlaced = true;
        }

        // Called in every frame, because at the click on a button the head is already turned to it.
        public void Watch(in HeadPose head, float deltaTime)
        {
            Stance screen = _screen.Value;
            Vector3 line = (GetPosition(screen) - head.Position).normalized;
            float aside = Mathf.Abs(Vector3.Dot(head.Forward - line, Vector3.Cross(screen.Up, screen.Forward)));
            float weight = deltaTime * (1f - aside / WatchingAside);
            bool isWatching = weight > 0f && Vector3.Dot(head.Forward, line) > WatchingAhead;
            bool isElsewhere = Vector3.Distance(head.Position, _watchingHead.Position) > WatchingMetres;
            bool hasTurned = isWatching
                && Vector3.Angle(CinemaGeometry.GetHeading(head, Pitch), CinemaGeometry.GetHeading(_watchingHead, Pitch)) > WatchingDegrees;
            if (isElsewhere || hasTurned)
            {
                _watchedSeconds = 0f;
            }

            if (!isWatching)
            {
                return;
            }

            _watchedSeconds = Mathf.Min(_watchedSeconds + weight, WatchingSeconds);
            float share = weight / _watchedSeconds;
            _watchingHead = new HeadPose(
                Vector3.Lerp(_watchingHead.Position, head.Position, share),
                Vector3.Lerp(_watchingHead.Forward, head.Forward, share),
                Vector3.Lerp(_watchingHead.Up, head.Up, share));
        }

        // Brings everything back to the front of a viewer who has asked for it.
        public void Recenter(in HeadPose head, float distance, int pitch)
        {
            Distance = distance;
            Pitch = pitch;
            _front = GetHeadingAfterClick(head, _front);
            MoveTo(head.Position, _front, true);
        }

        public void SetPitch(in HeadPose head, float distance, int pitch)
        {
            Vector3 heading = GetHeadingToScreen(head.Position);
            Distance = distance;
            Pitch = pitch;
            MoveTo(head.Position, GetHeadingAfterClick(head, heading), true);
        }

        public void SetDistance(Vector3 viewer, float distance)
        {
            Distance = distance;
            MoveTo(viewer, GetHeadingToScreen(viewer), true);
        }

        // Whether the viewer is looking past the screen and everything that belongs to it.
        public bool IsFacingElsewhere(in HeadPose head)
        {
            return Vector3.Angle(_heading, CinemaGeometry.GetHeading(head, Pitch)) > AsideDegrees;
        }

        public void SetScale(float scale)
        {
            Scale = scale;
            if (IsPlaced && !_isHeld)
            {
                _size.Target = GetSize();
                _isScreenMoving = true;
            }
        }

        // Puts the Control Center between the viewer and the screen.
        public void PlacePanel(Vector3 viewer)
        {
            SeeFrom(viewer);
            Stance stance = CinemaGeometry.GetPanel(viewer, GetPose(_screen.Target, 1f));
            _panel.Jump(stance);
            _panelScale.Jump(stance.Distance / CinemaGeometry.PanelReferenceDistance);
            _isPanelMoving = false;
            _moved |= Parts.Panel;
        }

        // A hand holds the screen, so the scene says where it is and how large. Only the HUD is still worked out here.
        public void Hold(Vector3 viewer, Vector3 position, float rootScale, float deltaTime)
        {
            if (!_isHeld)
            {
                _isHeld = true;
                _grabbedPosition = GetPosition(_screen.Target);
                _grabbedSize = _size.Value;
            }

            _size.Jump(rootScale / CinemaGeometry.ReferenceRootScale);
            Vector3 line = position - _viewpoint;
            _screen.Carry(line.normalized, line.magnitude);
            _hudDistance.Target = Vector3.Distance(position, viewer);
            _hudDistance.Step(deltaTime);
        }

        // Keeps what the hands did. Returns true when they changed the size.
        public bool Release(Vector3 viewer)
        {
            bool isResized = Mathf.Abs(_size.Value - _grabbedSize) > ResizedByHand * _grabbedSize;
            if (isResized)
            {
                Scale = _size.Value * CinemaGeometry.ReferenceDistance / Distance;
            }

            _isHeld = false;
            _size.Target = GetSize();
            _isScreenMoving = true;
            SeeFrom(viewer);
            if (Vector3.Distance(GetPosition(_screen.Value), _grabbedPosition) > MovedByHandMetres)
            {
                IsPlacedByHand = true;

                // A raised screen was tilted for its old place. A level one always stays upright and only turns sideways.
                if (Pitch != 0)
                {
                    CinemaGeometry.Face(ref _screen.Target, CinemaGeometry.IsOverhead(Pitch));
                }
            }

            KeepPanelInFront(false);
            return isResized;
        }

        // Advances everything that is moving and returns what has to be written to the scene.
        public Parts Update(Vector3 viewer, float deltaTime)
        {
            if (IsPlaced && !IsLocked && CinemaGeometry.TurnToViewer(ref _screen.Target.Forward, _screen.Target.Up,
                    GetPosition(_screen.Target) - viewer))
            {
                _isScreenMoving = true;
            }

            Parts moved = _moved;
            _moved = Parts.None;
            if (_isScreenMoving)
            {
                moved |= Parts.Screen;
                _isScreenMoving = _screen.Step(deltaTime) | _size.Step(deltaTime) | _hudDistance.Step(deltaTime);
            }

            if (_isPanelMoving)
            {
                moved |= Parts.Panel;
                _isPanelMoving = _panel.Step(deltaTime) | _panelScale.Step(deltaTime);
            }

            return moved;
        }

        private void MoveTo(Vector3 viewer, Vector3 heading, bool isGliding)
        {
            SeeFrom(viewer);
            _heading = heading;
            IsPlacedByHand = false;

            Stance stance = CinemaGeometry.GetScreen(heading, Pitch, Distance);
            if (isGliding && Vector3.Angle(_screen.Value.Direction, stance.Direction) <= MaxGlideDegrees)
            {
                _screen.Target = stance;
                _size.Target = GetSize();
                _hudDistance.Target = Distance;
                _isScreenMoving = true;
                KeepPanelInFront(true);
                return;
            }

            _screen.Jump(stance);
            _size.Jump(GetSize());
            _hudDistance.Jump(Distance);
            _isScreenMoving = false;
            _moved |= Parts.Screen;
            PlacePanel(viewer);
        }

        // An open Control Center stays where it is, unless the screen would end up beside it or in front of it.
        private void KeepPanelInFront(bool isTurning)
        {
            Stance stance = CinemaGeometry.GetPanel(_viewpoint, GetPose(_screen.Target, 1f));
            if (isTurning && Vector3.Angle(_panel.Target.Direction, stance.Direction) > PanelAsideDegrees)
            {
                _panel.Target = stance;
            }
            else if (Mathf.Abs(_panel.Target.Distance - stance.Distance) > PanelToleranceMetres)
            {
                _panel.Target.Distance = stance.Distance;
            }
            else
            {
                return;
            }

            _panelScale.Target = stance.Distance / CinemaGeometry.PanelReferenceDistance;
            _isPanelMoving = true;
        }

        private Vector3 GetHeadingToScreen(Vector3 viewer)
        {
            // Overhead, the direction to the screen says nothing about the heading.
            Vector3 line = GetPosition(_screen.Target) - viewer;
            Vector3 flat = CinemaGeometry.Flatten(line);
            return flat.sqrMagnitude > 0.5f * line.sqrMagnitude ? flat.normalized : _heading;
        }

        // At the moment of a click the viewer is looking at the button, so the gaze only counts if it is clearly somewhere else.
        // For somebody lying down only the head tells which way round a picture overhead has to be. A head turned to the button
        // would turn the picture with it, so the one that was looking at the picture counts.
        private Vector3 GetHeadingAfterClick(in HeadPose head, Vector3 heading)
        {
            Vector3 fromHead = CinemaGeometry.GetHeading(head, Pitch);
            HeadPose lying = _watchedSeconds > 0f && !CinemaGeometry.IsUpright(_watchingHead) ? _watchingHead : head;
            if (CinemaGeometry.IsOverhead(Pitch) && !CinemaGeometry.IsUpright(lying))
            {
                heading = CinemaGeometry.GetHeading(lying, Pitch);
            }

            return Vector3.Angle(heading, fromHead) > AsideDegrees ? fromHead : heading;
        }

        private float GetSize()
        {
            return Scale * Distance / CinemaGeometry.ReferenceDistance;
        }

        private void SeeFrom(Vector3 viewpoint)
        {
            Vector3 shift = viewpoint - _viewpoint;
            _screen.ShiftViewpoint(shift);
            _panel.ShiftViewpoint(shift);
            _viewpoint = viewpoint;
        }

        private Vector3 GetPosition(in Stance stance)
        {
            return _viewpoint + stance.Direction.normalized * stance.Distance;
        }

        private SurfacePose GetPose(in Stance stance, float scale)
        {
            Vector3 forward = stance.Forward.normalized;
            Vector3 up = (stance.Up - forward * Vector3.Dot(stance.Up, forward)).normalized;
            return new SurfacePose(GetPosition(stance), forward, up, scale);
        }
    }
}
