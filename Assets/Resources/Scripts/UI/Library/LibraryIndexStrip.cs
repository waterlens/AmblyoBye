using System;
using AmblyoBye.Media;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Initial letters at the right edge. Letters without a movie are dimmed.</summary>
    internal sealed class LibraryIndexStrip
    {
        private const float Left = 1112f;
        private const float Width = 52f;

        // In the order of InitialBucket.
        private static readonly LocText[] Letters =
        {
            LibraryText.All, new LocText("#", "#"), new LocText("A–D", "A–D"), new LocText("E–H", "E–H"), new LocText("I–L", "I–L"),
            new LocText("M–P", "M–P"), new LocText("Q–T", "Q–T"), new LocText("U–Z", "U–Z")
        };

        private readonly RectTransform _root;
        private readonly Action<InitialBucket> _onChosen;
        private UISelector _selector;
        private float _height;
        private int _available = -1;
        private InitialBucket _selected;

        public LibraryIndexStrip(Transform parent, Action<InitialBucket> onChosen)
        {
            _onChosen = onChosen;
            _root = UIBuilder.CreateRect(parent, "LetterStrip", Left, 0f, Width, 100f);
        }

        public void SetVisible(bool isVisible)
        {
            _root.gameObject.SetActive(isVisible);
        }

        public void SetArea(float top, float bottom)
        {
            float height = bottom - top;
            UIBuilder.Place(_root, Left, top, Width, height);
            if (height == _height)
            {
                return;
            }

            // The kit lays a strip out once, so another height needs another strip.
            _height = height;
            if (_selector != null)
            {
                UnityEngine.Object.Destroy(_selector.gameObject);
            }

            _selector = UIBuilder.CreateIndexStrip(_root, "Letters", 0f, 0f, Width, height, Letters, (int)_selected,
                index => _onChosen((InitialBucket)index));
            ApplyAvailable();
        }

        /// <param name="available">One bit per bucket that has movies.</param>
        public void Show(int available, InitialBucket selected)
        {
            _selected = selected;
            _selector?.SetSelected((int)selected);
            if (available != _available)
            {
                _available = available;
                ApplyAvailable();
            }
        }

        private void ApplyAvailable()
        {
            for (int i = 0; _selector != null && i < Letters.Length; i++)
            {
                _selector.SetInteractable(i, (_available & (1 << i)) != 0);
            }
        }
    }
}
