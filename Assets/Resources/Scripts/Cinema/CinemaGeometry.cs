using UnityEngine;

namespace AmblyoBye.Cinema
{
    // The viewer's head in world space: the point between the eyes, the gaze and the direction of the crown.
    internal readonly struct HeadPose
    {
        public readonly Vector3 Position;
        public readonly Vector3 Forward;
        public readonly Vector3 Up;

        public HeadPose(Vector3 position, Vector3 forward, Vector3 up)
        {
            Position = position;
            Forward = forward;
            Up = up;
        }
    }

    // World pose of a surface. +Z points away from the viewer, like on every Unity canvas.
    internal readonly struct SurfacePose
    {
        public readonly Vector3 Position;
        public readonly Vector3 Forward;
        public readonly Vector3 Up;
        public readonly float Scale;

        public SurfacePose(Vector3 position, Vector3 forward, Vector3 up, float scale)
        {
            Position = position;
            Forward = forward;
            Up = up;
            Scale = scale;
        }
    }

    // A surface as seen from a viewpoint: in which direction, how far away and how it is turned.
    internal struct Stance
    {
        public Vector3 Direction;
        public float Distance;
        public Vector3 Forward;
        public Vector3 Up;
    }

    // Where the screen, the HUD and the Control Center belong. Metres and degrees, no scene access.
    // Offsets are given for the reference distance and grow with the distance, so every angle stays the same.
    internal static class CinemaGeometry
    {
        public const float ReferenceDistance = 2f;
        public const float ReferenceRootScale = 0.0025f;
        public const float PanelReferenceDistance = 1.5f;
        public const float DeadBandDegrees = 0.25f;

        // Slightly less than the dead band, otherwise rounding would keep the screen turning forever.
        private const float PlayAfterTurnDegrees = 0.24f;

        private const float HudGap = 0.03f;
        private const float HudDepth = 0.04f;

        // Just enough to hang below a picture of 200 %, the largest size two hands can give it. The HUD only comes in front of
        // the picture when the screen is pulled so near that its lower edge is further down than this.
        private const float HudLowestDegrees = 29f;
        private const float HudTiltDegrees = 16f;
        private const float PanelClearance = 0.25f;
        private const float PanelMinShare = 0.6f;
        private const float PanelDropDegrees = 2f;
        private const float SteepGazeDegrees = 60f;
        private const float OverheadPitch = 45f;

        // Sine and cosine of 45 degrees.
        private const float HalfUpright = 0.7071f;

        private static readonly float SteepGazeSine = Mathf.Sin(SteepGazeDegrees * Mathf.Deg2Rad);
        private static readonly float HudLowestTangent = Mathf.Tan(HudLowestDegrees * Mathf.Deg2Rad);

        // A screen that high is meant for somebody lying down or leaning far back.
        public static bool IsOverhead(float pitchDegrees)
        {
            return pitchDegrees > OverheadPitch;
        }

        public static bool IsUpright(in HeadPose head)
        {
            return head.Up.y > HalfUpright;
        }

        // Whether the viewer is looking about as high as a screen at this pitch is.
        public static bool IsLookingThere(in HeadPose head, float pitchDegrees, float toleranceDegrees)
        {
            float gaze = Mathf.Asin(Mathf.Clamp(head.Forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            return Mathf.Abs(gaze - pitchDegrees) < toleranceDegrees;
        }

        // Horizontal direction in which the screen is placed, before the pitch is applied.
        public static Vector3 GetHeading(in HeadPose head, float pitchDegrees)
        {
            Vector3 heading = Flatten(head.Forward);
            if (IsOverhead(pitchDegrees) || Mathf.Abs(head.Forward.y) > SteepGazeSine)
            {
                // A steep gaze has no reliable horizontal direction, but the axis from ear to ear has one. It shows how the
                // viewer is lying and so which way round a picture overhead has to be, and it stays the same when somebody
                // lying down turns or nods the head toward a button. Only with the head turned far aside the ears are above
                // each other; then the crown still points along the body.
                Vector3 ears = Vector3.Cross(head.Up, head.Forward);
                heading = Mathf.Abs(ears.y) < HalfUpright ? Vector3.Cross(ears, Vector3.up) : -Flatten(head.Up);
            }

            heading = heading.normalized;
            return heading == Vector3.zero ? Vector3.forward : heading;
        }

        public static Stance GetScreen(Vector3 heading, float pitchDegrees, float distance)
        {
            float sine = Mathf.Sin(pitchDegrees * Mathf.Deg2Rad);
            float cosine = Mathf.Cos(pitchDegrees * Mathf.Deg2Rad);
            Vector3 direction = heading * cosine + Vector3.up * sine;
            return new Stance
            {
                Direction = direction,
                Distance = distance,
                Forward = direction,
                Up = Vector3.up * cosine - heading * sine,
            };
        }

        // The result is the top centre of the HUD. The picture height is in metres.
        public static SurfacePose GetHud(in SurfacePose screen, float pictureHeight, float viewingDistance)
        {
            float scale = viewingDistance / ReferenceDistance;
            float depth = HudDepth * scale;
            float lowest = (viewingDistance - depth) * HudLowestTangent;
            float drop = Mathf.Min(pictureHeight * 0.5f + HudGap * scale, lowest);

            Tilt(screen.Forward, screen.Up, HudTiltDegrees, out Vector3 forward, out Vector3 up);
            return new SurfacePose(screen.Position - screen.Forward * depth - screen.Up * drop, forward, up, scale);
        }

        // The Control Center, seen from the viewer: always in front of the screen and facing the viewer.
        public static Stance GetPanel(Vector3 viewer, in SurfacePose screen)
        {
            Vector3 line = screen.Position - viewer;
            float distance = line.magnitude;
            Vector3 direction = distance > 0.01f ? line / distance : screen.Forward;

            // Right below or above the screen its up axis is the line of sight itself. Seen from there, the top of the panel
            // points away from the side the screen is facing.
            float slope = Vector3.Dot(direction, screen.Up);
            Vector3 up = Mathf.Abs(slope) < 0.97f ? screen.Up : screen.Forward * -Mathf.Sign(slope);
            up = (up - direction * Vector3.Dot(up, direction)).normalized;

            Tilt(direction, up, PanelDropDegrees, out Vector3 forward, out up);
            return new Stance
            {
                Direction = forward,
                // The share keeps the panel in front of a screen that was pulled very close.
                Distance = Mathf.Min(PanelReferenceDistance, Mathf.Max(distance - PanelClearance, distance * PanelMinShare)),
                Forward = forward,
                Up = up,
            };
        }

        // Turns the screen about its own up axis until it faces the viewer. Returns false inside the dead band.
        public static bool TurnToViewer(ref Vector3 forward, Vector3 up, Vector3 viewerToScreen)
        {
            Vector3 facing = viewerToScreen - up * Vector3.Dot(viewerToScreen, up);
            if (facing.sqrMagnitude < 0.001f)
            {
                return false;
            }

            float error = Mathf.Atan2(Vector3.Dot(Vector3.Cross(forward, facing), up), Vector3.Dot(forward, facing)) * Mathf.Rad2Deg;
            if (Mathf.Abs(error) <= DeadBandDegrees)
            {
                return false;
            }

            float turn = (error - Mathf.Sign(error) * PlayAfterTurnDegrees) * Mathf.Deg2Rad;
            forward = (forward * Mathf.Cos(turn) + Vector3.Cross(up, forward) * Mathf.Sin(turn)).normalized;
            return true;
        }

        // Tilts and turns a screen that was dragged elsewhere until it faces the viewpoint.
        public static void Face(ref Stance screen, bool isOverhead)
        {
            Vector3 forward = screen.Direction;
            if (isOverhead)
            {
                // The shortest way, like a head that looks there. So the picture stays upright for somebody lying down.
                float bend = Vector3.Dot(screen.Up, forward) / Mathf.Max(0.01f, 1f + Vector3.Dot(screen.Forward, forward));
                screen.Up = (screen.Up - (screen.Forward + forward) * bend).normalized;
            }
            else
            {
                float elevation = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                screen.Up = GetScreen(Flatten(forward).normalized, elevation, screen.Distance).Up;
            }

            screen.Forward = forward;
        }

        public static Vector3 Flatten(Vector3 direction)
        {
            return new Vector3(direction.x, 0f, direction.z);
        }

        // Lowers the gaze of a surface: its lower edge comes toward the viewer.
        private static void Tilt(Vector3 forward, Vector3 up, float degrees, out Vector3 tiltedForward, out Vector3 tiltedUp)
        {
            float sine = Mathf.Sin(degrees * Mathf.Deg2Rad);
            float cosine = Mathf.Cos(degrees * Mathf.Deg2Rad);
            tiltedForward = forward * cosine - up * sine;
            tiltedUp = up * cosine + forward * sine;
        }
    }
}
