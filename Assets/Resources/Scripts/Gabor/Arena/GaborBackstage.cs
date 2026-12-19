using System.Collections.Generic;
using AmblyoBye.Cinema;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace AmblyoBye.Gabor
{
    // Keeps the rest of the app out of the arena: what the camera draws, what the rays can reach, and the screen itself.
    internal sealed class GaborBackstage
    {
        // A layer nobody else uses. The rays of XRI can only click on the layers 0, 5 and 31.
        public const int Layer = 31;

        // The controllers and their rays are on the default layer. The only other thing there is the filter, which is stowed away
        // together with the screen.
        private const int StageOnly = 1 << Layer;
        private const int StageAndHands = StageOnly | 1;

        private const float SampleRayWidth = 0.005f;

        private readonly List<XRBaseInteractor> _interactors = new List<XRBaseInteractor>();
        private Camera _camera;
        private CinemaScreenController _cinema;
        private int _cullingMask;
        private bool _isHidden;
        private GameObject _sampleRays;

        // From now on only the stage is drawn, and no ray reaches anything.
        public void Hide(Camera camera, CinemaScreenController cinema)
        {
            if (_isHidden)
            {
                return;
            }

            // Opened again before the rays were back.
            ReturnRays();
            _isHidden = true;
            _camera = camera;
            _cullingMask = camera.cullingMask;
            _cinema = cinema;
            if (cinema != null)
            {
                cinema.SetStowed(true);
            }

            // Also the inactive ones: XRI switches the whole object of a ray off and on again when the stick is pushed up. A
            // component that is off stays off.
            foreach (XRBaseInteractor interactor in Object.FindObjectsByType<XRBaseInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (interactor.enabled)
                {
                    _interactors.Add(interactor);
                }
            }

            SetHandsVisible(false);
        }

        // Controllers and rays, for the bar and the cards. Not from within a click: XRI writes back the state of the ray it is
        // working on and would forget that it was switched off.
        public void SetHandsVisible(bool isVisible)
        {
            if (!_isHidden)
            {
                return;
            }

            if (_camera != null)
            {
                _camera.cullingMask = isVisible ? StageAndHands : StageOnly;
            }

            SetRays(isVisible);
        }

        // Draws controllers and rays for the first time while nobody can see it. The rays stay off, so they click nothing.
        public void WarmUpHands(bool isOn)
        {
            if (!_isHidden || _camera == null || isOn == (_sampleRays != null))
            {
                return;
            }

            _camera.cullingMask = isOn ? StageAndHands : StageOnly;
            if (isOn)
            {
                AddSampleRays();
            }
            else
            {
                RemoveSampleRays();
            }
        }

        // Everything but the rays.
        public void Restore()
        {
            RemoveSampleRays();
            if (!_isHidden)
            {
                return;
            }

            _isHidden = false;
            if (_camera != null)
            {
                _camera.cullingMask = _cullingMask;
            }

            if (_cinema != null)
            {
                _cinema.SetStowed(false);
            }
        }

        // Only when the viewer can see again what a click would hit.
        public void ReturnRays()
        {
            SetRays(true);
            _interactors.Clear();
        }

        // The script of a real one hides its line as long as the ray is off.
        private void AddSampleRays()
        {
            _sampleRays = new GameObject("Gabor Sample Rays");
            Transform head = _camera.transform;
            foreach (XRBaseInteractor interactor in _interactors)
            {
                foreach (LineRenderer line in interactor.GetComponentsInChildren<LineRenderer>(true))
                {
                    var host = new GameObject("Ray") { layer = Layer };
                    host.transform.SetParent(_sampleRays.transform, false);
                    LineRenderer sample = host.AddComponent<LineRenderer>();
                    sample.sharedMaterials = line.sharedMaterials;
                    sample.startWidth = sample.endWidth = SampleRayWidth;
                    sample.positionCount = 2;
                    sample.SetPosition(0, head.position + head.forward);
                    sample.SetPosition(1, head.position + head.forward * 2f + head.up);
                }
            }
        }

        private void RemoveSampleRays()
        {
            if (_sampleRays != null)
            {
                Object.Destroy(_sampleRays);
            }

            _sampleRays = null;
        }

        private void SetRays(bool areOn)
        {
            foreach (XRBaseInteractor interactor in _interactors)
            {
                if (interactor != null)
                {
                    interactor.enabled = areOn;
                }
            }
        }

        public static void SetLayer(Transform root)
        {
            root.gameObject.layer = Layer;
            for (int i = 0; i < root.childCount; i++)
            {
                SetLayer(root.GetChild(i));
            }
        }
    }
}
