using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>Thin progress line. Display only.</summary>
    public sealed class UIProgressBar : MonoBehaviour
    {
        private RectTransform _rect;
        private UISurface _track;
        private UISurface _fill;
        private float _drawnWidth = float.NaN;
        private float _value;

        /// <summary>0 to 1. Safe to set every frame: changes below half a pixel are not drawn.</summary>
        public float Value
        {
            get => _value;
            set
            {
                _value = float.IsNaN(value) ? 0f : Mathf.Clamp01(value);
                Draw();
            }
        }

        public Color Color
        {
            get => _fill.color;
            set
            {
                if (_fill.color != value)
                {
                    _fill.SetFill(value);
                }
            }
        }

        public UISurface Track => _track;

        internal static UIProgressBar Create(RectTransform rect, float value, Color color)
        {
            var bar = rect.gameObject.AddComponent<UIProgressBar>();
            Vector2 size = rect.rect.size;
            bar._rect = rect;
            bar._track = rect.gameObject.AddComponent<UISurface>();
            bar._track.raycastTarget = false;
            bar._track.Radius = size.y * 0.5f;
            bar._track.SetFill(UITheme.Track);
            bar._fill = UIBuilder.CreateSurface(rect, "Fill", 0f, 0f, size.y, size.y, color, size.y * 0.5f);
            bar.Value = value;
            return bar;
        }

        private void Draw()
        {
            Vector2 size = _rect.rect.size;

            // Never shorter than a dot, so a started movie is visible.
            float width = _value <= 0f ? 0f : Mathf.Max(size.y, size.x * _value);
            if (Mathf.Abs(width - _drawnWidth) < 0.5f && (width > 0f) == (_drawnWidth > 0f))
            {
                return;
            }

            _drawnWidth = width;
            _fill.enabled = width > 0f;
            UIBuilder.Place(_fill.rectTransform, 0f, 0f, Mathf.Max(width, 0.01f), size.y);
        }
    }

    /// <summary>Share of the picture that each eye sees: a thin line in the colours of the eyes with the needle of the sliders.</summary>
    public sealed class UIBalanceBar : MonoBehaviour, IUITickable
    {
        private const float Thickness = 4f;

        private RectTransform _rect;
        private UISurface _left;
        private UISurface _right;
        private UISurface _needle;
        private float _shown;
        private float _from;
        private float _goal;
        private float _progress = 1f;

        public float LeftShare => _goal;

        public void SetLeftShare(float share, bool animated = true)
        {
            share = Mathf.Clamp01(share);
            if (Mathf.Approximately(share, _goal) && _progress >= 1f)
            {
                return;
            }

            _goal = share;
            _from = _shown;
            _progress = animated && isActiveAndEnabled ? 0f : 1f;
            if (_progress >= 1f)
            {
                Draw(share);
            }
            else
            {
                UIAnimator.Add(this);
            }
        }

        bool IUITickable.Tick(float deltaTime)
        {
            _progress = Mathf.Min(1f, _progress + deltaTime / UITheme.PanelSeconds);
            Draw(Mathf.LerpUnclamped(_from, _goal, UIAnimator.EaseOut(_progress)));
            return _progress < 1f;
        }

        internal static UIBalanceBar Create(RectTransform rect, float leftShare)
        {
            var bar = rect.gameObject.AddComponent<UIBalanceBar>();
            Vector2 size = rect.rect.size;
            float middle = size.y * 0.5f;
            bar._rect = rect;
            bar._left = UIBuilder.CreateSurface(rect, "Left", 0f, middle - 2f, size.x * 0.5f, Thickness, UITheme.EyeLeft, 2f);
            bar._right = UIBuilder.CreateSurface(rect, "Right", 0f, middle - 2f, size.x * 0.5f, Thickness, UITheme.EyeRight, 2f);
            UIBuilder.CreateSurface(rect, "Center", size.x * 0.5f - 1f, middle - 5f, 2f, 10f, UITheme.Glyph, 1f);
            bar._needle = UIBuilder.CreateSurface(rect, "Needle", 0f, middle - 10f, 5f, 20f, UITheme.Needle, 2.5f);
            bar._goal = Mathf.Clamp01(leftShare);
            bar.Draw(bar._goal);
            return bar;
        }

        private void Draw(float share)
        {
            _shown = share;
            Vector2 size = _rect.rect.size;
            float x = Mathf.LerpUnclamped(2.5f, size.x - 2.5f, share);
            float left = x - 4.5f;
            float right = size.x - x - 4.5f;
            _left.enabled = left > 0.5f;
            _right.enabled = right > 0.5f;
            float top = (size.y - Thickness) * 0.5f;
            UIBuilder.Place(_left.rectTransform, 0f, top, Mathf.Max(left, 0.01f), Thickness);
            UIBuilder.Place(_right.rectTransform, size.x - right, top, Mathf.Max(right, 0.01f), Thickness);
            UIBuilder.Place(_needle.rectTransform, x - 2.5f, size.y * 0.5f - 10f, 5f, 20f);
        }

        private void OnDisable()
        {
            UIAnimator.Remove(this);
            if (_progress < 1f)
            {
                _progress = 1f;
                Draw(_goal);
            }
        }
    }

    /// <summary>Small pill with text and optional icon or logo.</summary>
    public sealed class UIBadge : MonoBehaviour, IUILayout
    {
        private const float IconGap = 8f;

        private RectTransform _rect;
        private Image _icon;
        private bool _fitsText;
        private float _iconSize;

        public UISurface Surface { get; private set; }

        public TextMeshProUGUI Label { get; private set; }

        public Image Icon => _icon;

        /// <summary>Current width in design pixels. Final one frame after the text was set.</summary>
        public float Width => _rect.sizeDelta.x;

        public void SetText(LocText text)
        {
            I18n.Bind(Label, text);
            UIRuntime.RequestLayout(this);
        }

        public void SetText(string text)
        {
            UIBuilder.SetPlainText(Label, text);
            UIRuntime.RequestLayout(this);
        }

        public void SetColors(Color fill, Color text)
        {
            Surface.SetFill(fill);
            Label.color = text;
            _icon.color = text;
        }

        public void SetIcon(UIIcon icon)
        {
            UIBuilder.SetIcon(_icon, icon);
            UIRuntime.RequestLayout(this);
        }

        /// <summary>Call after writing numbers into Label directly.</summary>
        public void Refresh()
        {
            UIRuntime.RequestLayout(this);
        }

        void IUILayout.Relayout()
        {
            float height = _rect.rect.height;
            float pad = height * 0.42f;
            float iconSpace = _icon.enabled ? _iconSize + IconGap : 0f;
            float textWidth = Mathf.Ceil(Label.GetPreferredValues().x) + 2f;
            if (_fitsText)
            {
                // Keeps the left edge, whatever the pivot is.
                float left = _rect.anchoredPosition.x - _rect.sizeDelta.x * _rect.pivot.x;
                float width = pad * 2f + iconSpace + textWidth;
                _rect.sizeDelta = new Vector2(width, height);
                _rect.anchoredPosition = new Vector2(left + width * _rect.pivot.x, _rect.anchoredPosition.y);
            }

            float room = Mathf.Max(_rect.sizeDelta.x - pad * 2f - iconSpace, 1f);
            float shownWidth = Mathf.Min(textWidth, room);
            float start = (_rect.sizeDelta.x - iconSpace - shownWidth) * 0.5f;
            UIBuilder.Place(_icon.rectTransform, start, (height - _iconSize) * 0.5f, _iconSize, _iconSize);
            UIBuilder.Place(Label.rectTransform, start + iconSpace, 0f, shownWidth, height);
        }

        internal static UIBadge Create(RectTransform rect, Color? fill, Color? textColor, UIIcon icon, bool bold)
        {
            var badge = rect.gameObject.AddComponent<UIBadge>();
            Vector2 size = rect.rect.size;
            Color text = textColor ?? UITheme.TextPrimary;
            badge._rect = rect;
            badge._fitsText = size.x < 1f;
            badge._iconSize = Mathf.Round(size.y * 0.6f);
            badge.Surface = rect.gameObject.AddComponent<UISurface>();
            badge.Surface.raycastTarget = false;
            badge.Surface.Radius = size.y * 0.5f;
            badge.Surface.SetFill(fill ?? Color.clear);
            badge._icon = UIBuilder.CreateIcon(rect, "Icon", 0f, 0f, badge._iconSize, icon, text);
            badge.Label = UIBuilder.CreateLabel(rect, "Label", 0f, 0f, size.x, size.y, string.Empty, UITheme.SmallSize, text,
                TextAlignmentOptions.Left, bold);
            return badge;
        }

        private void OnEnable()
        {
            I18n.LanguageChanged += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            I18n.LanguageChanged -= Refresh;
        }
    }

    /// <summary>Circular progress that starts at the top and runs clockwise.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UIRing : MaskableGraphic
    {
        private const int Segments = 64;

        private float _value = 1f;
        private float _thickness = 5f;
        private Color _trackColor = UITheme.Track;

        public override Texture mainTexture => UIAssets.Atlas != null ? UIAssets.Atlas : Texture2D.whiteTexture;

        /// <summary>0 to 1. Safe to set every frame: invisible changes are ignored.</summary>
        public float Value
        {
            get => _value;
            set
            {
                value = Mathf.Clamp01(value);
                if (Mathf.Abs(value - _value) > 0.002f || (value != _value && (value == 0f || value == 1f)))
                {
                    _value = value;
                    SetVerticesDirty();
                }
            }
        }

        public float Thickness
        {
            get => _thickness;
            set
            {
                _thickness = value;
                SetVerticesDirty();
            }
        }

        public Color TrackColor
        {
            get => _trackColor;
            set
            {
                _trackColor = value;
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            float radius = (Mathf.Min(rect.width, rect.height) - _thickness) * 0.5f;
            if (radius <= 0f || UIAssets.Atlas == null)
            {
                return;
            }

            AddArc(vh, rect.center, radius, 1f, _trackColor);
            if (_value > 0f)
            {
                AddArc(vh, rect.center, radius, _value, color);
                AddCap(vh, rect.center + new Vector2(0f, radius));
                float angle = _value * Mathf.PI * 2f;
                AddCap(vh, rect.center + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * radius);
            }
        }

        private void AddArc(VertexHelper vh, Vector2 center, float radius, float amount, Color tint)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Segments * amount));
            for (int i = 0; i <= steps; i++)
            {
                float angle = amount * i / steps * Mathf.PI * 2f;
                var direction = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                if (i == 0)
                {
                    UIStroke.Begin(vh, center + direction * radius, direction, _thickness, tint);
                }
                else
                {
                    UIStroke.Continue(vh, center + direction * radius, direction, _thickness, tint);
                }
            }
        }

        private void AddCap(VertexHelper vh, Vector2 center)
        {
            float half = _thickness * 0.5f;
            var rect = new Rect(center.x - half, center.y - half, _thickness, _thickness);
            UISurface.AddShape(vh, rect, half, UIAssets.GetFill(half), color, color, false);
        }
    }

    /// <summary>Dashed line or dashed rounded frame with soft edges.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UIDashes : MaskableGraphic
    {
        private const int CornerSteps = 5;

        private float _radius;
        private float _thickness = 1.5f;
        private float _dash = 7f;
        private float _gap = 6f;
        private bool _isFrame;

        public override Texture mainTexture => UIAssets.Atlas != null ? UIAssets.Atlas : Texture2D.whiteTexture;

        public float Radius
        {
            get => _radius;
            set
            {
                _radius = value;
                SetVerticesDirty();
            }
        }

        public float Thickness
        {
            get => _thickness;
            set
            {
                _thickness = value;
                SetVerticesDirty();
            }
        }

        public bool IsFrame
        {
            get => _isFrame;
            set
            {
                _isFrame = value;
                SetVerticesDirty();
            }
        }

        public void SetPattern(float dash, float gap)
        {
            _dash = Mathf.Max(dash, 1f);
            _gap = Mathf.Max(gap, 1f);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || UIAssets.Atlas == null)
            {
                return;
            }

            if (!_isFrame)
            {
                AddDashes(vh, new Vector2(rect.xMin, rect.center.y), new Vector2(rect.xMax, rect.center.y));
                return;
            }

            float inset = _thickness * 0.5f;
            rect = new Rect(rect.x + inset, rect.y + inset, rect.width - inset * 2f, rect.height - inset * 2f);
            float r = Mathf.Min(_radius, rect.width * 0.5f, rect.height * 0.5f);
            AddDashes(vh, new Vector2(rect.xMin + r, rect.yMax), new Vector2(rect.xMax - r, rect.yMax));
            AddDashes(vh, new Vector2(rect.xMin + r, rect.yMin), new Vector2(rect.xMax - r, rect.yMin));
            AddDashes(vh, new Vector2(rect.xMin, rect.yMin + r), new Vector2(rect.xMin, rect.yMax - r));
            AddDashes(vh, new Vector2(rect.xMax, rect.yMin + r), new Vector2(rect.xMax, rect.yMax - r));
            AddCorner(vh, new Vector2(rect.xMax - r, rect.yMax - r), r, 0f);
            AddCorner(vh, new Vector2(rect.xMin + r, rect.yMax - r), r, 90f);
            AddCorner(vh, new Vector2(rect.xMin + r, rect.yMin + r), r, 180f);
            AddCorner(vh, new Vector2(rect.xMax - r, rect.yMin + r), r, 270f);
        }

        /// <summary>Straight and parallel to an axis. The dashes have round ends.</summary>
        private void AddDashes(VertexHelper vh, Vector2 from, Vector2 to)
        {
            float length = Vector2.Distance(from, to);

            // Whole dashes with equal gaps at both ends.
            int count = Mathf.Max(1, Mathf.FloorToInt((length - _gap) / (_dash + _gap)));
            float gap = (length - count * _dash) / (count + 1);
            Vector2 direction = (to - from) / Mathf.Max(length, 0.001f);
            Vector2 size = direction.x > 0.5f ? new Vector2(_dash, _thickness) : new Vector2(_thickness, _dash);
            float radius = Mathf.Min(_dash, _thickness) * 0.5f;
            UIAssets.Cell cell = UIAssets.GetFill(radius);
            for (int i = 0; i < count; i++)
            {
                Vector2 middle = from + direction * (gap + i * (_dash + gap) + _dash * 0.5f);
                UISurface.AddShape(vh, new Rect(middle - size * 0.5f, size), radius, cell, color, color, false);
            }
        }

        private void AddCorner(VertexHelper vh, Vector2 center, float radius, float fromDegrees)
        {
            const float margin = 14f;
            for (int i = 0; i <= CornerSteps; i++)
            {
                float angle = (fromDegrees + Mathf.Lerp(margin, 90f - margin, i / (float)CornerSteps)) * Mathf.Deg2Rad;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (i == 0)
                {
                    UIStroke.Begin(vh, center + direction * radius, direction, _thickness, color);
                }
                else
                {
                    UIStroke.Continue(vh, center + direction * radius, direction, _thickness, color);
                }
            }
        }
    }
}
