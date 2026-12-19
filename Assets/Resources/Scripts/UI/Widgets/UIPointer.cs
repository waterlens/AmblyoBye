using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.UI
{
    /// <summary>Pointer geometry for drags.</summary>
    internal static class UIPointer
    {
        /// <summary>
        /// Where the pointer meets the plane of a rect, in pixels from its TOP-LEFT corner with y down. Uses the controller ray
        /// itself: the screen position of XRI events jumps as soon as the ray leaves the panel.
        /// </summary>
        public static bool TryGetLocalPoint(RectTransform rect, PointerEventData eventData, out Vector2 point)
        {
            Vector3 local;
            if (eventData is TrackedDeviceEventData tracked && tracked.rayPoints != null && tracked.rayPoints.Count > 1)
            {
                if (!TryIntersect(rect, tracked, out local))
                {
                    point = default;
                    return false;
                }
            }
            else
            {
                Camera camera = eventData.pressEventCamera != null ? eventData.pressEventCamera : eventData.enterEventCamera;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, camera, out Vector2 onScreen))
                {
                    point = default;
                    return false;
                }

                local = onScreen;
            }

            Rect area = rect.rect;
            point = new Vector2(local.x - area.xMin, area.yMax - local.y);
            return true;
        }

        private static bool TryIntersect(RectTransform rect, TrackedDeviceEventData eventData, out Vector3 local)
        {
            local = default;
            for (int i = 1; i < eventData.rayPoints.Count; i++)
            {
                Vector3 from = rect.InverseTransformPoint(eventData.rayPoints[i - 1]);
                Vector3 to = rect.InverseTransformPoint(eventData.rayPoints[i]);
                float depth = to.z - from.z;
                if (Mathf.Abs(depth) < 1e-5f)
                {
                    continue;
                }

                // The last segment may end in front of the plane when the ray stops at something nearer.
                float t = -from.z / depth;
                bool isLast = i == eventData.rayPoints.Count - 1;
                if (t >= 0f && (t <= 1f || isLast))
                {
                    local = Vector3.LerpUnclamped(from, to, t);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Thumbstick deflection, right and up are +1. XRI multiplies it by its tracked scroll multiplier of 5, and the action
        /// "UI Scroll" of the default input asset inverts x.
        /// </summary>
        public static Vector2 GetStick(PointerEventData eventData)
        {
            Vector2 delta = eventData.scrollDelta;
            if (eventData is TrackedDeviceEventData)
            {
                delta = new Vector2(-delta.x, delta.y) / 5f;
            }

            return new Vector2(Mathf.Clamp(delta.x, -1f, 1f), Mathf.Clamp(delta.y, -1f, 1f));
        }
    }

    /// <summary>Remembers who pressed, to notice during a long press that the controller has gone.</summary>
    internal readonly struct UIPointerLink
    {
        private readonly int _pointerId;
        private readonly Behaviour _interactor;
        private readonly InputDevice _device;
        private readonly bool _hasInteractor;
        private readonly bool _hasDevice;

        public UIPointerLink(PointerEventData eventData)
        {
            _pointerId = eventData.pointerId;
            _interactor = eventData is TrackedDeviceEventData tracked ? tracked.interactor as Behaviour : null;
            _hasInteractor = _interactor != null;

            // Tracked hands have no device here. They are covered by the interactor, which the rig switches off.
            _hasDevice = UIHaptics.TryGetDevice(eventData, out _device);
        }

        /// <summary>
        /// Lost tracking does not count as absent: someone lying down may hold the controller where the cameras cannot see it.
        /// </summary>
        public bool IsPresent => (!_hasInteractor || (_interactor != null && _interactor.isActiveAndEnabled)) && (!_hasDevice || _device.isValid);

        public bool Is(PointerEventData eventData)
        {
            return eventData.pointerId == _pointerId;
        }
    }

    /// <summary>
    /// Swallows thumbstick input over a panel. XRI switches locomotion off while the pointer is over anything that can scroll.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class UIScrollSink : MonoBehaviour, IScrollHandler
    {
        public void OnScroll(PointerEventData eventData)
        {
        }
    }

    /// <summary>Thumbstick over an object, for example to seek. The event arrives once per frame while the stick is deflected.</summary>
    public sealed class UIScrollSensor : MonoBehaviour, IScrollHandler
    {
        /// <summary>Deflection, each axis between -1 and 1. Right and up are positive.</summary>
        public event Action<Vector2> Scrolled;

        public void OnScroll(PointerEventData eventData)
        {
            Scrolled?.Invoke(UIPointer.GetStick(eventData));
        }
    }
}
