using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace AmblyoBye.Cinema
{
    // Reads the viewer's head from the main camera and tells how far that pose can be trusted.
    internal sealed class HeadTracker
    {
        private const float SearchIntervalSeconds = 0.5f;
        private const InputTrackingState CompletePose = InputTrackingState.Position | InputTrackingState.Rotation;

        private static readonly List<XRInputSubsystem> FoundSubsystems = new List<XRInputSubsystem>();

        private Camera _camera;
        private Transform _cameraTransform;
        private XRInputSubsystem _input;
        private float _nextSearchTime;
        private bool _hasOriginMoved;

        public Camera MainCamera
        {
            get
            {
                if (_camera == null)
                {
                    _camera = Camera.main;
                    _cameraTransform = _camera != null ? _camera.transform : null;
                }

                return _camera;
            }
        }

        public bool TryGetPose(out HeadPose pose)
        {
            if (MainCamera == null)
            {
                pose = default;
                return false;
            }

            _cameraTransform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
            pose = new HeadPose(position, rotation * Vector3.forward, rotation * Vector3.up);
            return true;
        }

        public HeadTracking GetTracking()
        {
            if (MainCamera == null)
            {
                return HeadTracking.None;
            }

            // Without a headset, as in the Editor, the camera is all there is.
            if (_input == null)
            {
                return HeadTracking.Worn;
            }

            InputDevice device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            bool isPoseKnown = device.isValid
                && (!device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) || (state & CompletePose) == CompletePose)
                && (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool isTracked) || isTracked)
                && _cameraTransform.localPosition != Vector3.zero; // exactly zero: no pose has reached the camera yet
            if (!isPoseKnown)
            {
                return HeadTracking.Estimated;
            }

            return device.TryGetFeatureValue(CommonUsages.userPresence, out bool isWorn) && !isWorn
                ? HeadTracking.Tracked
                : HeadTracking.Worn;
        }

        // The input subsystem can appear late, and a restarted XR session brings a new one.
        public void FindHeadset()
        {
            if (Time.unscaledTime < _nextSearchTime)
            {
                return;
            }

            _nextSearchTime = Time.unscaledTime + SearchIntervalSeconds;
            SubsystemManager.GetSubsystems(FoundSubsystems);
            XRInputSubsystem input = FoundSubsystems.Count > 0 ? FoundSubsystems[0] : null;
            FoundSubsystems.Clear();
            if (input == _input)
            {
                return;
            }

            Forget();
            _input = input;
            if (_input != null)
            {
                _input.trackingOriginUpdated += OnTrackingOriginUpdated;
                _hasOriginMoved = true;
            }
        }

        // True once after the system has recentred the view.
        public bool TakeOriginMoved()
        {
            bool hasMoved = _hasOriginMoved;
            _hasOriginMoved = false;
            return hasMoved;
        }

        public void Forget()
        {
            if (_input != null)
            {
                _input.trackingOriginUpdated -= OnTrackingOriginUpdated;
                _input = null;
            }
        }

        private void OnTrackingOriginUpdated(XRInputSubsystem input)
        {
            _hasOriginMoved = true;
        }
    }
}
