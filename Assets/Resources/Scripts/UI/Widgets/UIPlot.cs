using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// A line with round nodes. Points run from 0 to 1 over the rect, from its lower left corner; axes, scales and labels are the
    /// business of the chart around it.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UIPlot : MaskableGraphic
    {
        private const float ChosenGrowth = 4f;
        private const float ChosenGap = 3f;

        private readonly List<Point> _points = new List<Point>();
        private float _thickness = 2f;
        private float _nodeSize = 10f;
        private float _nodeGap = 3f;
        private int _chosen = -1;
        private Color? _chosenColor;

        public override Texture mainTexture => UIAssets.Atlas != null ? UIAssets.Atlas : Texture2D.whiteTexture;

        public float Thickness
        {
            get => _thickness;
            set
            {
                _thickness = value;
                SetVerticesDirty();
            }
        }

        /// <summary>0 draws the bare line, for points that stand too close for nodes.</summary>
        public float NodeSize
        {
            get => _nodeSize;
            set
            {
                _nodeSize = value;
                SetVerticesDirty();
            }
        }

        /// <summary>Dark room around a node. It keeps the nodes apart from a second line behind them.</summary>
        public float NodeGap
        {
            get => _nodeGap;
            set
            {
                _nodeGap = value;
                SetVerticesDirty();
            }
        }

        /// <summary>Index of the node that stands out, or -1.</summary>
        public int Chosen
        {
            get => _chosen;
            set
            {
                if (_chosen != value)
                {
                    _chosen = value;
                    SetVerticesDirty();
                }
            }
        }

        /// <summary>Null: only its size tells the chosen node from the others.</summary>
        public Color? ChosenColor
        {
            get => _chosenColor;
            set
            {
                _chosenColor = value;
                SetVerticesDirty();
            }
        }

        public void Clear()
        {
            _points.Clear();
            _chosen = -1;
            SetVerticesDirty();
        }

        /// <param name="isHollow">A value that is less certain than the others.</param>
        public void Add(float x01, float y01, bool isHollow = false)
        {
            _points.Add(new Point(new Vector2(x01, y01), isHollow));
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            if (_points.Count == 0 || rect.width <= 0f || UIAssets.Atlas == null)
            {
                return;
            }

            for (int i = 1; i < _points.Count; i++)
            {
                AddSegment(vh, GetPosition(rect, i - 1), GetPosition(rect, i));
            }

            // Round joints, so that a sharp turn neither opens nor sticks out.
            for (int i = 1; i < _points.Count - 1; i++)
            {
                AddDisc(vh, GetPosition(rect, i), _thickness, color);
            }

            for (int i = 0; i < _points.Count; i++)
            {
                if (_nodeSize > 0f || i == _chosen || _points.Count == 1)
                {
                    AddNode(vh, GetPosition(rect, i), i);
                }
            }
        }

        private static void AddDisc(VertexHelper vh, Vector2 center, float size, Color tint)
        {
            float radius = size * 0.5f;
            UISurface.AddShape(vh, new Rect(center.x - radius, center.y - radius, size, size), radius, UIAssets.GetFill(radius), tint, tint, false);
        }

        private void AddNode(VertexHelper vh, Vector2 center, int index)
        {
            bool isChosen = index == _chosen;
            float size = Mathf.Max(_nodeSize, _thickness * 3f) + (isChosen ? ChosenGrowth : 0f);
            float gap = isChosen ? ChosenGap : _nodeGap;
            if (gap > 0f)
            {
                AddDisc(vh, center, size + gap * 2f, UITheme.CanvasGlass);
            }

            AddDisc(vh, center, size, isChosen && _chosenColor.HasValue ? _chosenColor.Value : color);
            if (_points[index].IsHollow)
            {
                AddDisc(vh, center, size - _thickness * 2f, UITheme.CanvasGlass);
            }
        }

        private void AddSegment(VertexHelper vh, Vector2 from, Vector2 to)
        {
            Vector2 way = to - from;
            float length = way.magnitude;
            if (length < 0.01f)
            {
                return;
            }

            var side = new Vector2(-way.y / length, way.x / length);
            UIStroke.Begin(vh, from, side, _thickness, color);
            UIStroke.Continue(vh, to, side, _thickness, color);
        }

        private Vector2 GetPosition(Rect rect, int index)
        {
            Vector2 at = _points[index].At;
            return new Vector2(rect.xMin + at.x * rect.width, rect.yMin + at.y * rect.height);
        }

        private readonly struct Point
        {
            public readonly Vector2 At;
            public readonly bool IsHollow;

            public Point(Vector2 at, bool isHollow)
            {
                At = at;
                IsHollow = isHollow;
            }
        }
    }
}
