using AmblyoBye.UI;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.Gabor
{
    // Fades the whole view to the grey of the arena and back. Behind it the room, the resolution and the stage can change
    // without anybody seeing it. Fixed to the head, so it never has an edge.
    internal sealed class GaborCover
    {
        // sRGB 0.5 is the mean luminance of the stage, so taking the cover away from it changes nothing.
        private static readonly Color Grey = new Color(0.5f, 0.5f, 0.5f, 1f);

        private const float FadeSeconds = 0.35f;
        private const float DistanceMetres = 0.25f;

        // 80 degrees to every side.
        private const float SizePx = 100f;
        private const float MetresPerPx = 0.03f;
        private const int Order = 200;

        // The display is a little behind the script.
        private const int FramesToBeSeen = 3;

        private RectTransform _canvas;
        private CanvasGroup _group;
        private float _amount;
        private int _closedFrames;
        private bool _closes;

        // Nothing of the world can be seen any more.
        public bool IsClosed => _closedFrames >= FramesToBeSeen;

        public bool IsGone => _amount <= 0f && !_closes;

        // A new camera (after a fault of the XR session, for example) gets a new cover.
        public void Prepare(Camera camera)
        {
            if (_canvas != null && _canvas.parent == camera.transform)
            {
                return;
            }

            Remove();
            _canvas = UIBuilder.CreateWorldCanvas(camera.transform, "GaborCover", new Vector2(SizePx, SizePx), MetresPerPx, Order,
                new Vector2(0.5f, 0.5f), interactive: false);
            _canvas.localPosition = new Vector3(0f, 0f, DistanceMetres);
            GaborBackstage.SetLayer(_canvas);
            var image = UIBuilder.CreateStretched(_canvas, "Grey").gameObject.AddComponent<Image>();
            image.color = Grey;
            image.raycastTarget = false;
            _group = _canvas.gameObject.AddComponent<CanvasGroup>();
            Show();
        }

        public void Close()
        {
            _closes = true;
        }

        public void Open()
        {
            _closes = false;
            _closedFrames = 0;
        }

        public void Step(float deltaTime)
        {
            float target = _closes ? 1f : 0f;
            if (_amount != target)
            {
                _amount = Mathf.MoveTowards(_amount, target, deltaTime / FadeSeconds);
                Show();
            }
            else if (_closes)
            {
                _closedFrames++;
            }
        }

        public void Remove()
        {
            if (_canvas != null)
            {
                _canvas.gameObject.SetActive(false);
                Object.Destroy(_canvas.gameObject);
            }

            _canvas = null;
            _group = null;
            _amount = 0f;
            Open();
        }

        private void Show()
        {
            if (_canvas == null)
            {
                return;
            }

            bool isVisible = _amount > 0f;
            if (_canvas.gameObject.activeSelf != isVisible)
            {
                _canvas.gameObject.SetActive(isVisible);
            }

            _group.alpha = Mathf.SmoothStep(0f, 1f, _amount);
        }
    }
}
