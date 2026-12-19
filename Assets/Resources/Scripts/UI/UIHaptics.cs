using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.UI
{
    /// <summary>Short controller pulses on the hand that points. Silent for mouse, hand tracking and devices without a motor.</summary>
    public static class UIHaptics
    {
        private const float HoverPause = 0.06f;

        private static readonly Dictionary<int, XRNode?> NodeByInteractor = new Dictionary<int, XRNode?>();
        private static float _nextHoverTime;
        private static bool _failed;

        public static bool IsEnabled { get; set; } = true;

        public static void Hover(PointerEventData eventData)
        {
            float now = Time.unscaledTime;
            if (now < _nextHoverTime)
            {
                return;
            }

            if (Pulse(eventData, 0.08f, 0.015f))
            {
                _nextHoverTime = now + HoverPause;
            }
        }

        public static void Click(PointerEventData eventData)
        {
            Pulse(eventData, 0.20f, 0.025f);
        }

        /// <summary>Returns true when a pulse was sent.</summary>
        public static bool Pulse(PointerEventData eventData, float amplitude, float seconds)
        {
            if (!IsEnabled || !TryGetDevice(eventData, out InputDevice device))
            {
                return false;
            }

            try
            {
                return device.TryGetHapticCapabilities(out HapticCapabilities capabilities) && capabilities.supportsImpulse
                    && device.SendHapticImpulse(0u, amplitude, seconds);
            }
            catch (Exception exception)
            {
                Fail(exception);
                return false;
            }
        }

        /// <summary>The connected controller behind a pointer event. False for mouse and tracked hands.</summary>
        internal static bool TryGetDevice(PointerEventData eventData, out InputDevice device)
        {
            device = default;
            if (_failed)
            {
                return false;
            }

            try
            {
                XRNode? node = ResolveNode(eventData);
                if (node == null)
                {
                    return false;
                }

                device = InputDevices.GetDeviceAtXRNode(node.Value);
                return device.isValid;
            }
            catch (Exception exception)
            {
                Fail(exception);
                return false;
            }
        }

        private static void Fail(Exception exception)
        {
            _failed = true;
            Debug.LogWarning("[UIHaptics] Controller access is off: " + exception.Message);
        }

        private static XRNode? ResolveNode(PointerEventData eventData)
        {
            if (!(eventData is TrackedDeviceEventData tracked) || !(tracked.interactor is Component interactor) || interactor == null)
            {
                return null;
            }

            int id = interactor.GetInstanceID();
            if (!NodeByInteractor.TryGetValue(id, out XRNode? node))
            {
                node = FindNode(interactor);
                NodeByInteractor.Add(id, node);
            }

            return node;
        }

        private static XRNode? FindNode(Component interactor)
        {
            if (interactor is XRBaseInteractor xrInteractor)
            {
                if (xrInteractor.handedness == InteractorHandedness.Left)
                {
                    return XRNode.LeftHand;
                }

                if (xrInteractor.handedness == InteractorHandedness.Right)
                {
                    return XRNode.RightHand;
                }
            }

            // Rigs without handedness still name their controllers.
            for (Transform t = interactor.transform; t != null; t = t.parent)
            {
                if (t.name.IndexOf("left", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return XRNode.LeftHand;
                }

                if (t.name.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return XRNode.RightHand;
                }
            }

            return null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            NodeByInteractor.Clear();
            _nextHoverTime = 0f;
            _failed = false;
        }
    }

    /// <summary>The click of every control, played through one shared AudioSource.</summary>
    public static class UISound
    {
        private static bool _failed;

        public static bool IsEnabled { get; set; } = true;

        public static float Volume { get; set; } = 0.35f;

        public static void Click()
        {
            if (!IsEnabled || Volume <= 0f || _failed)
            {
                return;
            }

            try
            {
                UIRuntime.PlaySound(UIAssets.ClickClip, Volume);
            }
            catch (Exception exception)
            {
                // The sound comes before the action of a button and must never prevent it.
                _failed = true;
                Debug.LogWarning("[UISound] Clicks are silent: " + exception.Message);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _failed = false;
        }
    }
}
