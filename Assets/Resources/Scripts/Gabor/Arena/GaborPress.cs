using System;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    // What the viewer means, whatever button it was.
    [Flags]
    internal enum GaborPress
    {
        None = 0,
        First = 1,
        Second = 2,
        Repeat = 4,
        Pause = 8,

        // A or X. In a trial it comes together with First or Second, on a card it stands for the blue button.
        Primary = 16,
    }

    internal enum GaborHand
    {
        Left = 0,
        Right = 1,
    }

    // One controller in one frame. Buttons are 0 or 1.
    internal struct GaborHandState
    {
        public float Trigger;
        public Vector2 Stick;
        public float StickClick;
        public float Primary;
        public float Secondary;
        public float Menu;
    }

    // Turns the state of both controllers into presses. Everything counts once and has to be let go before it counts again;
    // after RequireRelease also what is held at that moment, for example the trigger from the click on a card.
    internal sealed class GaborPressReader
    {
        public const float PressAt = 0.60f;
        public const float ReleaseBelow = 0.25f;

        // Up and left mean the first flash, down and right the second. Between up and right (or down and left) the stick says
        // both, so there one direction has to be clearly stronger.
        private const float ClearlyStronger = 1.25f;

        private Hand _left;
        private Hand _right;

        // The hand of the last press.
        public GaborHand LastHand { get; private set; }

        public void RequireRelease()
        {
            _left.Hold();
            _right.Hold();
        }

        public GaborPress Read(in GaborHandState left, in GaborHandState right)
        {
            GaborPress fromLeft = _left.Read(left, GaborPress.First);
            GaborPress fromRight = _right.Read(right, GaborPress.Second);
            if (fromRight != GaborPress.None)
            {
                LastHand = GaborHand.Right;
            }
            else if (fromLeft != GaborPress.None)
            {
                LastHand = GaborHand.Left;
            }

            return fromLeft | fromRight;
        }

        private struct Latch
        {
            public bool IsHeld;

            // True in the frame in which the press begins.
            public bool Press(float value)
            {
                if (IsHeld)
                {
                    IsHeld = value >= ReleaseBelow;
                    return false;
                }

                IsHeld = value >= PressAt;
                return IsHeld;
            }
        }

        private struct Hand
        {
            private Latch _trigger;
            private Latch _stick;
            private Latch _stickClick;
            private Latch _primary;
            private Latch _secondary;
            private Latch _menu;

            public void Hold()
            {
                _trigger.IsHeld = true;
                _stick.IsHeld = true;
                _stickClick.IsHeld = true;
                _primary.IsHeld = true;
                _secondary.IsHeld = true;
                _menu.IsHeld = true;
            }

            public GaborPress Read(in GaborHandState state, GaborPress ownInterval)
            {
                var press = GaborPress.None;
                if (_trigger.Press(state.Trigger))
                {
                    press |= ownInterval;
                }

                if (_primary.Press(state.Primary))
                {
                    press |= ownInterval | GaborPress.Primary;
                }

                press |= ReadStick(state.Stick);
                if (_secondary.Press(state.Secondary))
                {
                    press |= GaborPress.Repeat;
                }

                // No short circuit: both have to see every frame.
                if (_stickClick.Press(state.StickClick) | _menu.Press(state.Menu))
                {
                    press |= GaborPress.Pause;
                }

                return press;
            }

            private GaborPress ReadStick(Vector2 stick)
            {
                float across = Mathf.Abs(stick.x);
                float along = Mathf.Abs(stick.y);
                float strongest = Mathf.Max(across, along);

                // Right is positive and means the second flash, up is positive and means the first one.
                bool isContradicting = stick.x * stick.y > 0f;
                if (!_stick.IsHeld && isContradicting && strongest < Mathf.Min(across, along) * ClearlyStronger)
                {
                    return GaborPress.None;
                }

                if (!_stick.Press(strongest))
                {
                    return GaborPress.None;
                }

                bool isFirst = across > along ? stick.x < 0f : stick.y > 0f;
                return isFirst ? GaborPress.First : GaborPress.Second;
            }
        }
    }
}
