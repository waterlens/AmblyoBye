using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.Cinema
{
    // Takes the movie screen out of sight and out of reach while something else has the room for itself. The objects stay
    // active: the video player below would lose its place in the movie otherwise.
    internal sealed class StowedScreen
    {
        private readonly List<Renderer> _renderers = new List<Renderer>();
        private readonly List<Collider> _colliders = new List<Collider>();
        private readonly List<XRGrabInteractable> _grabs = new List<XRGrabInteractable>();
        private readonly List<TrackedDeviceGraphicRaycaster> _raycasters = new List<TrackedDeviceGraphicRaycaster>();

        public bool IsStowed { get; private set; }

        public void Stow(Transform screen)
        {
            if (IsStowed || screen == null)
            {
                return;
            }

            IsStowed = true;

            // Only what is on now, so that Restore brings back the same.
            screen.GetComponentsInChildren(true, _renderers);
            _renderers.RemoveAll(renderer => renderer.forceRenderingOff);
            screen.GetComponentsInChildren(true, _colliders);
            _colliders.RemoveAll(collider => !collider.enabled);
            screen.GetComponentsInChildren(true, _grabs);
            _grabs.RemoveAll(grab => !grab.enabled);
            screen.GetComponentsInChildren(true, _raycasters);
            _raycasters.RemoveAll(raycaster => !raycaster.enabled);
            Apply();
        }

        public void Restore()
        {
            if (!IsStowed)
            {
                return;
            }

            IsStowed = false;
            Apply();
            _renderers.Clear();
            _colliders.Clear();
            _grabs.Clear();
            _raycasters.Clear();
        }

        private void Apply()
        {
            foreach (Renderer renderer in _renderers)
            {
                // The filter switches its own renderer on and off; this flag is nobody else's.
                if (renderer != null)
                {
                    renderer.forceRenderingOff = IsStowed;
                }
            }

            // First the hand lets go, then there is nothing left to take hold of.
            foreach (XRGrabInteractable grab in _grabs)
            {
                if (grab != null)
                {
                    grab.enabled = !IsStowed;
                }
            }

            foreach (Collider collider in _colliders)
            {
                if (collider != null)
                {
                    collider.enabled = !IsStowed;
                }
            }

            foreach (TrackedDeviceGraphicRaycaster raycaster in _raycasters)
            {
                if (raycaster != null)
                {
                    raycaster.enabled = !IsStowed;
                }
            }
        }
    }
}
