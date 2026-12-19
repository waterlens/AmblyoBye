using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Rounded rectangle with gradient fill, border, specular top edge and glow in a single mesh. Everything samples the kit
    /// atlas, so surfaces and icons of a canvas share one draw call. <see cref="Graphic.color"/> is the fill.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UISurface : MaskableGraphic
    {
        private const float Invisible = 0.002f;
        private const int MaxGradientParts = 12;

        private float _radius = UITheme.RadiusCard;
        private bool _hasGradient;
        private bool _isHorizontal;
        private Color _bottom;
        private Color _border;
        private Color _highlight;
        private Color _glow;
        private float _glowSize;
        private Vector2 _margin;

        public override Texture mainTexture => UIAssets.Atlas != null ? UIAssets.Atlas : Texture2D.whiteTexture;

        /// <summary>Corner radius in design pixels. Large values are limited to a pill or circle.</summary>
        public float Radius
        {
            get => _radius;
            set
            {
                if (!Mathf.Approximately(_radius, value))
                {
                    _radius = value;
                    SetVerticesDirty();
                }
            }
        }

        // The setters skip equal values: a pooled row repeats its whole look whenever it shows another item.
        public UISurface SetFill(Color fill)
        {
            if (_hasGradient)
            {
                _hasGradient = false;
                SetVerticesDirty();
            }

            color = fill;
            return this;
        }

        /// <summary>Top to bottom, or left to right.</summary>
        public UISurface SetGradient(Color first, Color second, bool horizontal = false)
        {
            if (!_hasGradient || _isHorizontal != horizontal || _bottom != second)
            {
                _hasGradient = true;
                _isHorizontal = horizontal;
                _bottom = second;
                SetVerticesDirty();
            }

            color = first;
            return this;
        }

        /// <summary>One pixel inside the edge. <paramref name="strong"/> no longer makes a difference.</summary>
        public UISurface SetBorder(Color border, bool strong = false)
        {
            if (_border != border)
            {
                _border = border;
                SetVerticesDirty();
            }

            return this;
        }

        /// <summary>One pixel of light along the upper edge.</summary>
        public UISurface SetHighlight(Color highlight)
        {
            if (_highlight != highlight)
            {
                _highlight = highlight;
                SetVerticesDirty();
            }

            return this;
        }

        /// <summary>Soft light or shadow around the shape.</summary>
        public UISurface SetGlow(Color glow, float size)
        {
            if (_glow != glow || _glowSize != size)
            {
                _glow = glow;
                _glowSize = size;
                SetVerticesDirty();
            }

            return this;
        }

        /// <summary>Draws the shape smaller than its rect. The whole rect still takes the pointer.</summary>
        public UISurface SetMargin(float x, float y)
        {
            var margin = new Vector2(x, y);
            if (_margin != margin)
            {
                _margin = margin;
                SetVerticesDirty();
            }

            return this;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            rect = new Rect(rect.x + _margin.x, rect.y + _margin.y, rect.width - _margin.x * 2f, rect.height - _margin.y * 2f);
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            if (UIAssets.Atlas == null)
            {
                // Flat and square, but every control can still be seen.
                AddQuad(vh, rect, default, color, _hasGradient ? _bottom : color, _isHorizontal);
                return;
            }

            float limit = Mathf.Min(rect.width, rect.height) * 0.5f;
            float radius = Mathf.Clamp(_radius, 0f, limit);
            if (_glowSize > 0f && _glow.a > Invisible)
            {
                // A shadow is the blurred shape, as in a design tool: half its strength at the edge, so it reaches as far in as out.
                // Light keeps close to the shape.
                bool isLight = _glow.maxColorComponent > 0.2f;
                float inset = Mathf.Min(isLight ? radius + _glowSize * 0.35f : Mathf.Max(radius, _glowSize), limit);
                AddNineSlice(vh, rect, _glowSize, inset, isLight ? UIAssets.GetGlow() : UIAssets.GetShadow(), _glow, _glow, false);
            }

            Color bottom = _hasGradient ? _bottom : color;
            if (color.a > Invisible || bottom.a > Invisible)
            {
                if (limit < 0.75f || (limit < 1.25f && radius < 0.5f))
                {
                    AddHairline(vh, rect);
                }
                else if (radius < 0.5f)
                {
                    UIAssets.Cell solid = UIAssets.GetSolid();
                    AddQuad(vh, rect, solid, color, bottom, _isHorizontal);
                }
                else
                {
                    AddShape(vh, rect, radius, UIAssets.GetFill(radius), color, bottom, _isHorizontal);
                }
            }

            if (_border.a > Invisible && limit > 2f)
            {
                AddShape(vh, rect, Mathf.Max(radius, 1f), UIAssets.GetRing(radius), _border, _border, false);
            }

            if (_highlight.a > Invisible && rect.width > radius * 2f + 4f)
            {
                AddHighlight(vh, rect, radius);
            }
        }

        internal static void AddShape(VertexHelper vh, Rect rect, float radius, UIAssets.Cell cell, Color first, Color second, bool horizontal)
        {
            // Between two generated radii the nearest corner is scaled by a few percent, including its soft edge.
            float pad = UIAssets.EdgePadPx * radius / cell.Radius;
            AddNineSlice(vh, rect, pad, radius, cell, first, second, horizontal);
        }

        private static void AddNineSlice(VertexHelper vh, Rect rect, float outset, float inset, UIAssets.Cell cell, Color first, Color second,
            bool horizontal)
        {
            bool hasWidth = rect.width - inset * 2f > 0.01f;
            bool hasHeight = rect.height - inset * 2f > 0.01f;

            // The GPU blends between two corners in linear space, which makes a wash from black to white far too bright. Several
            // stops keep it even to the eye.
            int parts = horizontal && hasWidth ? Mathf.Clamp(Mathf.CeilToInt(rect.width / 12f), 1, MaxGradientParts) : 1;
            int columns = parts + 3;
            int start = vh.currentVertCount;
            for (int row = 0; row < 4; row++)
            {
                float y = Stop(row, 1, rect.yMin, rect.yMax, outset, inset);
                float v = row == 0 || row == 3 ? cell.V0 : cell.V1;
                for (int column = 0; column < columns; column++)
                {
                    float x = Stop(column, parts, rect.xMin, rect.xMax, outset, inset);
                    float u = column == 0 || column == columns - 1 ? cell.U0 : cell.U1;
                    float t = horizontal ? (x - rect.xMin) / rect.width : (rect.yMax - y) / rect.height;
                    vh.AddVert(new Vector3(x, y), Color.LerpUnclamped(first, second, Mathf.Clamp01(t)), new Vector4(u, v));
                }
            }

            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < columns - 1; column++)
                {
                    bool isCenter = column > 0 && column < columns - 2;
                    if ((isCenter && !hasWidth) || (row == 1 && !hasHeight))
                    {
                        continue;
                    }

                    int corner = start + row * columns + column;
                    vh.AddTriangle(corner, corner + columns, corner + columns + 1);
                    vh.AddTriangle(corner + columns + 1, corner + 1, corner);
                }
            }
        }

        /// <summary>Outer edge, then the centre from its first to its last stop, then the other outer edge.</summary>
        private static float Stop(int index, int parts, float min, float max, float outset, float inset)
        {
            if (index == 0)
            {
                return min - outset;
            }

            if (index > parts + 1)
            {
                return max + outset;
            }

            return Mathf.LerpUnclamped(min + inset, max - inset, (index - 1) / (float)parts);
        }

        private void AddHighlight(VertexHelper vh, Rect rect, float radius)
        {
            float y = rect.yMax - (_border.a > Invisible ? UITheme.BorderWidth : 0f) - 0.5f;
            float left = rect.xMin + radius;
            float right = rect.xMax - radius;
            float fade = Mathf.Min(32f, (right - left) * 0.25f);
            var clear = new Color(_highlight.r, _highlight.g, _highlight.b, 0f);
            UIStroke.Begin(vh, new Vector2(left, y), Vector2.up, 1f, clear);
            UIStroke.Continue(vh, new Vector2(left + fade, y), Vector2.up, 1f, _highlight);
            UIStroke.Continue(vh, new Vector2(right - fade, y), Vector2.up, 1f, _highlight);
            UIStroke.Continue(vh, new Vector2(right, y), Vector2.up, 1f, clear);
        }

        private void AddHairline(VertexHelper vh, Rect rect)
        {
            Vector2 center = rect.center;
            if (rect.width >= rect.height)
            {
                UIStroke.Begin(vh, new Vector2(rect.xMin, center.y), Vector2.up, rect.height, color);
                UIStroke.Continue(vh, new Vector2(rect.xMax, center.y), Vector2.up, rect.height, color);
            }
            else
            {
                UIStroke.Begin(vh, new Vector2(center.x, rect.yMin), Vector2.right, rect.width, color);
                UIStroke.Continue(vh, new Vector2(center.x, rect.yMax), Vector2.right, rect.width, color);
            }
        }

        private static void AddQuad(VertexHelper vh, Rect rect, UIAssets.Cell solid, Color first, Color second, bool horizontal)
        {
            int start = vh.currentVertCount;
            var uv = new Vector4(solid.U0, solid.V0);
            vh.AddVert(new Vector3(rect.xMin, rect.yMin), horizontal ? first : second, uv);
            vh.AddVert(new Vector3(rect.xMin, rect.yMax), first, uv);
            vh.AddVert(new Vector3(rect.xMax, rect.yMax), horizontal ? second : first, uv);
            vh.AddVert(new Vector3(rect.xMax, rect.yMin), second, uv);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start + 2, start + 3, start);
        }
    }
    /// <summary>
    /// Lines, arcs and dashes of any thickness. They borrow the edge of the rounded shapes, so even a line of one pixel has soft edges
    /// and does not flicker in VR. <see cref="Begin"/> sets the first cross-section, every <see cref="Continue"/> adds a piece.
    /// </summary>
    internal static class UIStroke
    {
        // Below this the far edge would already lie inside the reach of a screen pixel, so both edges have to come from the texture.
        private const float HairlineLimit = 1.75f;

        /// <param name="side">Direction across the line, one unit long.</param>
        public static void Begin(VertexHelper vh, Vector2 center, Vector2 side, float thickness, Color tint)
        {
            bool isHairline = thickness < HairlineLimit;
            UIAssets.Cell cell = isHairline ? UIAssets.GetLine() : UIAssets.GetFill(thickness * 0.5f);
            float outer = thickness * 0.5f * (isHairline ? UIAssets.LineReach : 1f + UIAssets.EdgePadPx / cell.Radius);
            float middle = isHairline ? (cell.V0 + cell.V1) * 0.5f : cell.V1;
            vh.AddVert(center - side * outer, tint, new Vector4(cell.U1, cell.V0));
            vh.AddVert(center, tint, new Vector4(cell.U1, middle));
            vh.AddVert(center + side * outer, tint, new Vector4(cell.U1, isHairline ? cell.V1 : cell.V0));
        }

        public static void Continue(VertexHelper vh, Vector2 center, Vector2 side, float thickness, Color tint)
        {
            Begin(vh, center, side, thickness, tint);
            int v = vh.currentVertCount - 6;
            for (int i = 0; i < 2; i++)
            {
                vh.AddTriangle(v + i, v + i + 1, v + i + 4);
                vh.AddTriangle(v + i + 4, v + i + 3, v + i);
            }
        }
    }
}
