using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmblyoBye.Gabor
{
    // The buttons of both controllers while the arena is open. It only reads along: everything else keeps its own actions.
    internal sealed class GaborInput : IDisposable
    {
        private readonly GaborPressReader _reader = new GaborPressReader();
        private readonly HandActions _left = new HandActions("LeftHand");
        private readonly HandActions _right = new HandActions("RightHand");

        public GaborHand LastHand => _reader.LastHand;

        public void Enable()
        {
            _left.Enable();
            _right.Enable();
            _reader.RequireRelease();
        }

        public void Disable()
        {
            _left.Disable();
            _right.Disable();
        }

        public void Dispose()
        {
            _left.Dispose();
            _right.Dispose();
        }

        // What is held now has to be let go before it counts.
        public void RequireRelease()
        {
            _reader.RequireRelease();
        }

        // Once per frame.
        public GaborPress Read()
        {
            return _reader.Read(_left.Read(), _right.Read());
        }

        private sealed class HandActions
        {
            private readonly InputAction _trigger;
            private readonly InputAction _stick;
            private readonly InputAction _stickClick;
            private readonly InputAction _primary;
            private readonly InputAction _secondary;
            private readonly InputAction _menu;

            // Usages instead of names: these match every controller with the XRController layout.
            public HandActions(string hand)
            {
                string device = "<XRController>{" + hand + "}/";
                _trigger = Create(device + "{Trigger}");
                _stick = Create(device + "{Primary2DAxis}");
                _stickClick = Create(device + "{Primary2DAxisClick}");
                _primary = Create(device + "{PrimaryButton}");
                _secondary = Create(device + "{SecondaryButton}");
                _menu = Create(device + "{MenuButton}");
            }

            public void Enable()
            {
                _trigger.Enable();
                _stick.Enable();
                _stickClick.Enable();
                _primary.Enable();
                _secondary.Enable();
                _menu.Enable();
            }

            public void Disable()
            {
                _trigger.Disable();
                _stick.Disable();
                _stickClick.Disable();
                _primary.Disable();
                _secondary.Disable();
                _menu.Disable();
            }

            public void Dispose()
            {
                _trigger.Dispose();
                _stick.Dispose();
                _stickClick.Dispose();
                _primary.Dispose();
                _secondary.Dispose();
                _menu.Dispose();
            }

            public GaborHandState Read()
            {
                return new GaborHandState
                {
                    Trigger = _trigger.ReadValue<float>(),
                    Stick = _stick.ReadValue<Vector2>(),
                    StickClick = _stickClick.ReadValue<float>(),
                    Primary = _primary.ReadValue<float>(),
                    Secondary = _secondary.ReadValue<float>(),
                    Menu = _menu.ReadValue<float>(),
                };
            }

            private static InputAction Create(string binding)
            {
                return new InputAction("Gabor " + binding, InputActionType.Value, binding);
            }
        }
    }
}
