using AmblyoBye.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The movie as one eye sees it, and the name of the eye below. The picture itself is the window: its shader rounds the corners, and
    /// beside a 4:3 picture there is nothing but the panel. The engine animates texture and material by itself, so a running movie never
    /// touches the canvas.
    /// </summary>
    internal sealed class EyePreviewView
    {
        public const float Width = 448f;
        public const float Height = 252f;

        private const float WideAspect = 16f / 9f;

        private readonly Vector2 _origin;
        private readonly RawImage _picture;
        private readonly GameObject _missing;

        private float _aspect;

        /// <param name="name">LeftEye or RightEye, for the object names.</param>
        /// <param name="x">Left edge of the largest picture. A narrower one stands in its middle.</param>
        /// <param name="nameY">Middle of the line with the name of the eye.</param>
        public EyePreviewView(Transform parent, string name, float x, float y, float nameY, AmblyopicEye eye)
        {
            _origin = new Vector2(x, y);
            bool isLeft = eye == AmblyopicEye.Left;
            _picture = UIBuilder.CreateRawImage(parent, name + "Picture", x, y, Width, Height);
            _picture.enabled = false;
            _missing = UIBuilder.CreateLabel(parent, name + "Missing", x + 16f, y, Width - 32f, Height, new LocText("预览暂时不可用", "No preview available"),
                UITheme.SmallSize, UITheme.TextSecondary, TextAlignmentOptions.Center).gameObject;

            // The dot is part of the text, so that both stay centred in either language.
            string color = ColorUtility.ToHtmlStringRGB(isLeft ? UITheme.EyeLeft : UITheme.EyeRight);
            string dot = $"<size=16><color=#{color}>●</color></size>  ";
            UIBuilder.CreateLabel(parent, name + "Name", x, nameY - 16f, Width, 32f,
                new LocText(dot + (isLeft ? "左眼" : "右眼"), dot + (isLeft ? "Left eye" : "Right eye")), UITheme.SecondarySize, null,
                TextAlignmentOptions.Center);
        }

        /// <summary>Cheap when nothing changed, so it may be called to make sure.</summary>
        public void ShowPicture(Texture texture, Material material, float aspect)
        {
            // Without the filter material the window would show a picture that no eye sees.
            bool isVisible = texture != null && material != null;
            _picture.enabled = isVisible;
            _missing.SetActive(!isVisible);
            if (!isVisible)
            {
                _picture.texture = null;
                return;
            }

            _picture.texture = texture;
            _picture.material = material;
            FitPicture(aspect);
        }

        private void FitPicture(float aspect)
        {
            if (!(aspect > 0f) || float.IsInfinity(aspect))
            {
                aspect = WideAspect;
            }

            if (aspect == _aspect)
            {
                return;
            }

            _aspect = aspect;
            float width = Mathf.Min(Width, Height * aspect);
            float height = Mathf.Min(Height, Width / aspect);
            UIBuilder.Place(_picture.rectTransform, _origin.x + (Width - width) * 0.5f, _origin.y + (Height - height) * 0.5f, width, height);
        }
    }
}
