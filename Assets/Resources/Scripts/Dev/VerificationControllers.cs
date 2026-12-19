#if AMBLYOBYE_VERIFY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;

namespace AmblyoBye.Dev
{
    /// <summary>
    /// A left and a right controller that nobody holds. They go through the Input System like real ones, so every binding of the app
    /// and of the XR rig hears them.
    /// </summary>
    internal sealed class VerificationControllers
    {
        // The layouts of the OpenXR package for the controllers of a Quest 3. Only those whose profile is switched on in the project
        // exist, and real controllers come with the same one.
        private static readonly string[] Layouts = { "QuestTouchPlusController", "OculusTouchController" };
        // The actions of the app. All others belong to the rig.
        private const string ArenaActions = "Gabor ";
        private static readonly string[] SceneActions = { "Control Center", "Clear View" };

        private static readonly string[] Names = { "VerificationLeft", "VerificationRight" };
        private static readonly string[] Hands = { "LeftHand", "RightHand" };

        // The runtime reports a pulled trigger twice: how far, and as a button.
        private static readonly Dictionary<string, string[]> Usages = new Dictionary<string, string[]>
        {
            { "trigger", new[] { "{Trigger}", "{TriggerButton}" } },
            { "primary", new[] { "{PrimaryButton}" } },
            { "secondary", new[] { "{SecondaryButton}" } },
            { "stickclick", new[] { "{Primary2DAxisClick}" } },
            { "menu", new[] { "{MenuButton}" } },
            { "stick", new[] { "{Primary2DAxis}" } }
        };

        private readonly InputDevice[] _devices = new InputDevice[2];

        internal static string ButtonNames => "trigger, primary, secondary, stickclick or menu";

        internal bool IsConnected => _devices[0] != null;

        internal static bool IsButton(string name)
        {
            return name != "stick" && Usages.ContainsKey(name);
        }

        internal string Connect()
        {
            string real = DescribeDevices();
            string layout = Array.Find(Layouts, name => InputSystem.LoadLayout(name) != null);
            if (layout == null)
            {
                throw new VerifyException("the OpenXR package has registered no layout for Touch controllers");
            }

            for (int i = 0; i < _devices.Length; i++)
            {
                _devices[i] = InputSystem.AddDevice(layout, Names[i]);
                InputSystem.SetDeviceUsage(_devices[i], Hands[i]);
            }

            Release(false);
            Release(true);

            return $"two controllers with the layout {layout} added, before that there were: {real}";
        }

        internal string Remove()
        {
            for (int i = 0; i < _devices.Length; i++)
            {
                if (_devices[i] != null && _devices[i].added)
                {
                    InputSystem.RemoveDevice(_devices[i]);
                }

                _devices[i] = null;
            }

            return "controllers now: " + DescribeDevices();
        }

        /// <param name="button">A button, or "stick".</param>
        internal void Press(bool isRight, string button, Vector2 stick)
        {
            Send(isRight, GetControls(isRight, button), stick);
        }

        /// <summary>Lets go of everything.</summary>
        internal void Release(bool isRight)
        {
            if (IsConnected)
            {
                Send(isRight, Array.Empty<InputControl>(), Vector2.zero);
            }
        }

        private void Send(bool isRight, InputControl[] pressed, Vector2 stick)
        {
            InputDevice device = GetDevice(isRight);

            // Without the focus of the window the Input System switches off every device that does not say it works in the
            // background. The controllers of the runtime say so, these cannot.
            if (!device.enabled)
            {
                InputSystem.EnableDevice(device);
            }

            using (StateEvent.FromDefaultStateFor(device, out InputEventPtr state))
            {
                WriteTracking(device, isRight, state);
                foreach (InputControl control in pressed)
                {
                    if (control is InputControl<Vector2> axes)
                    {
                        axes.WriteValueIntoEvent(stick, state);
                    }
                    else
                    {
                        Write(control, 1f, state);
                    }
                }

                InputSystem.QueueEvent(state);
            }
        }

        // The rig leaves a controller switched off until it is tracked, and a rig without controllers would prove nothing. The
        // hands hang down beside the head, so that their rays hit no panel.
        private static void WriteTracking(InputDevice device, bool isRight, InputEventPtr state)
        {
            const int PositionAndRotation = 3;
            Transform head = VerificationApp.Require(Camera.main, "a main camera").transform;
            Vector3 hand = head.localPosition + new Vector3(isRight ? 0.2f : -0.2f, -0.4f, 0f);
            Quaternion down = Quaternion.Euler(80f, 0f, 0f);
            Write(Find(device, "isTracked"), 1f, state);
            Write(Find(device, "trackingState"), PositionAndRotation, state);
            Write(Find(device, "devicePosition"), hand, state);
            Write(Find(device, "deviceRotation"), down, state);
            Write(Find(device, "pointerPosition"), hand, state);
            Write(Find(device, "pointerRotation"), down, state);
        }

        private static void Write<T>(InputControl control, T value, InputEventPtr state)
            where T : struct
        {
            ((InputControl<T>)control).WriteValueIntoEvent(value, state);
        }

        /// <summary>False when the Input System has thrown the event away, for example because the app has no focus.</summary>
        internal bool IsPressed(bool isRight, string button)
        {
            InputControl control = GetControls(isRight, button)[0];
            return control is InputControl<Vector2> axes ? axes.ReadValue().magnitude > 0.5f : ((InputControl<float>)control).ReadValue() > 0.5f;
        }

        /// <summary>All active actions that listen to this button, of the app and of the rig.</summary>
        internal string DescribeListeners(bool isRight, string button)
        {
            InputControl[] controls = GetControls(isRight, button);
            var names = new List<string>();
            foreach (InputAction action in InputSystem.ListEnabledActions())
            {
                foreach (InputControl control in action.controls)
                {
                    // Some listen only to one axis of the stick.
                    if (Array.IndexOf(controls, control) >= 0 || Array.IndexOf(controls, control.parent) >= 0)
                    {
                        names.Add(GetName(action));
                        break;
                    }
                }
            }

            return names.Count > 0 ? string.Join(", ", names) : "NOBODY";
        }

        /// <summary>The actions of arena and scene manager with all controls that they are bound to.</summary>
        internal static string DescribeBindings(out int unbound)
        {
            var lines = new List<string>();
            unbound = 0;
            foreach (InputAction action in InputSystem.ListEnabledActions())
            {
                if (Array.IndexOf(SceneActions, action.name) < 0 && !action.name.StartsWith(ArenaActions, StringComparison.Ordinal))
                {
                    continue;
                }

                var paths = new List<string>();
                foreach (InputControl control in action.controls)
                {
                    paths.Add(control.path);
                }

                unbound += paths.Count == 0 ? 1 : 0;
                lines.Add(GetName(action) + " = " + (paths.Count > 0 ? string.Join(" ", paths) : "NOTHING"));
            }

            return lines.Count > 0 ? string.Join(", ", lines) : "no action is active";
        }

        private static string GetName(InputAction action)
        {
            return action.actionMap?.asset != null ? action.actionMap.name + "/" + action.name : action.name;
        }

        private static string DescribeDevices()
        {
            var names = new List<string>();
            foreach (InputDevice device in InputSystem.devices)
            {
                if (device is XRController)
                {
                    names.Add($"{device.name} ({device.layout}, {string.Join(" ", device.usages)})");
                }
            }

            return names.Count > 0 ? string.Join(", ", names) : "none";
        }

        private InputDevice GetDevice(bool isRight)
        {
            return VerificationApp.Require(_devices[isRight ? 1 : 0], "the controllers, send gabor press on");
        }

        private InputControl[] GetControls(bool isRight, string button)
        {
            InputDevice device = GetDevice(isRight);
            return Array.ConvertAll(Usages[button], usage => Find(device, usage));
        }

        // Not InputControlPath.TryFindControl: that one compares the path with the device itself.
        private static InputControl Find(InputDevice device, string path)
        {
            return VerificationApp.Require(device.TryGetChildControl(path), "a control " + path + " on " + device.layout);
        }
    }
}
#endif
