using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The ground of every chart of contrast: the better the eye, the higher the point. Both scales are logarithmic and tell the same,
    /// at the left as sensitivity and at the right as the contrast that was just seen. What runs from left to right is up to the owner.
    /// </summary>
    internal sealed class ContrastChart
    {
        /// <summary>From the top of the area to the plot, for the names of the two scales.</summary>
        public const float CaptionRoom = 36f;

        /// <summary>From the lower end of the plot to the middle of the labels below it.</summary>
        public const float LabelDrop = 26f;

        private const float LeftRoom = 48f;
        private const float RightRoom = 64f;
        private const float LabelHeight = 26f;
        private const float Lowest = 2f;
        private const float Highest = 500f;

        // How much closer another point has to be before a trembling ray lets go of the chosen one.
        private const float StickyPx = 7f;

        private static readonly int[] Lines = { 2, 10, 50, 200 };

        private readonly List<float> _stops = new List<float>();
        private readonly UISurface _mark;
        private int _chosen = -1;

        /// <param name="area">Names of the scales, plot and the labels of both sides. The labels below the plot lie outside.</param>
        public ContrastChart(Transform parent, string name, Rect area)
        {
            CreateText(parent, name + "Sensitivity", area.x, area.y, 160f, new LocText("敏感度", "Sensitivity"), TextAlignmentOptions.Left);
            CreateText(parent, name + "Contrast", area.xMax - 160f, area.y, 160f, new LocText("对比度", "Contrast"), TextAlignmentOptions.Right);

            Width = area.width - LeftRoom - RightRoom;
            Height = area.height - CaptionRoom;
            Plot = UIBuilder.CreateRect(parent, name, area.x + LeftRoom, area.y + CaptionRoom, Width, Height);
            foreach (int sensitivity in Lines)
            {
                float y = Height * (1f - GetHeight01(1f / sensitivity));
                string percent = GaborText.GetAxisPercent(1f / sensitivity);
                UIBuilder.CreateDivider(Plot, "Line" + sensitivity, 0f, y, Width);
                CreateText(Plot, "Sensitivity" + sensitivity, -LeftRoom, y - LabelHeight * 0.5f, LeftRoom - 8f, new LocText(sensitivity.ToString(),
                    sensitivity.ToString()), TextAlignmentOptions.Left);
                CreateText(Plot, "Contrast" + sensitivity, Width + 8f, y - LabelHeight * 0.5f, RightRoom - 8f, new LocText(percent, percent),
                    TextAlignmentOptions.Right);
            }

            _mark = UIBuilder.CreateSurface(Plot, "Mark", 0f, 0f, 1f, Height, UITheme.Veil(Color.white, 0.3f));
            _mark.enabled = false;

            // The whole plot with its labels, so that nobody has to hit a node.
            UIBuilder.CreateHitArea(Plot, name + "Points", 0f, 0f, Width, Height + LabelDrop + LabelHeight * 0.5f).gameObject
                .AddComponent<PointPointer>().Chart = this;
        }

        /// <summary>The user points at another point. Not raised by <see cref="Choose"/>.</summary>
        public event Action ChosenChanged;

        /// <summary>The ray has left the chart.</summary>
        public event Action PointerLeft;

        /// <summary>The area of the curves, for further labels and lines.</summary>
        public RectTransform Plot { get; }

        public float Width { get; }

        public float Height { get; }

        /// <summary>Index of the stop under the pointer, or -1.</summary>
        public int Chosen => _chosen;

        /// <summary>0 at the lower end of the plot, 1 at the upper one. Values beyond the scale stay on its edge.</summary>
        public static float GetHeight01(float threshold)
        {
            return threshold > 0f ? Mathf.Clamp01(Mathf.Log(1f / threshold / Lowest) / Mathf.Log(Highest / Lowest)) : 0f;
        }

        /// <summary>Lines made later lie above the earlier ones.</summary>
        public UIPlot AddLine(string name, Color color, float thickness, float nodeSize)
        {
            var line = UIBuilder.CreateRect(Plot, name, 0f, 0f, Width, Height).gameObject.AddComponent<UIPlot>();
            line.raycastTarget = false;
            line.color = color;
            line.Thickness = thickness;
            line.NodeSize = nodeSize;
            return line;
        }

        /// <summary>Where the pointer can stop, from left to right, 0 to 1 over the plot.</summary>
        public void SetStops(IReadOnlyList<float> stops)
        {
            _stops.Clear();
            _stops.AddRange(stops);
            Choose(-1);
        }

        public void Choose(int index)
        {
            _chosen = index >= 0 && index < _stops.Count ? index : -1;
            _mark.enabled = _chosen >= 0;
            if (_chosen >= 0)
            {
                UIBuilder.Place(_mark.rectTransform, Mathf.Round(_stops[_chosen] * Width), 0f, 1f, Height);
            }
        }

        internal static TextMeshProUGUI CreateText(Transform parent, string name, float x, float y, float width, LocText text,
            TextAlignmentOptions alignment)
        {
            return UIBuilder.CreateLabel(parent, name, x, y, width, LabelHeight, text, UITheme.SmallSize, UITheme.TextSecondary, alignment);
        }

        private void PointAt(PointerEventData eventData)
        {
            if (_stops.Count == 0 || !UIPointer.TryGetLocalPoint(Plot, eventData, out Vector2 point))
            {
                return;
            }

            int nearest = 0;
            for (int i = 1; i < _stops.Count; i++)
            {
                if (GetDistance(i, point.x) < GetDistance(nearest, point.x))
                {
                    nearest = i;
                }
            }

            if (nearest == _chosen || (_chosen >= 0 && GetDistance(_chosen, point.x) - GetDistance(nearest, point.x) < StickyPx))
            {
                return;
            }

            Choose(nearest);
            UIHaptics.Hover(eventData);
            ChosenChanged?.Invoke();
        }

        private float GetDistance(int stop, float x)
        {
            return Mathf.Abs(_stops[stop] * Width - x);
        }

        [AddComponentMenu("")]
        private sealed class PointPointer : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler
        {
            public ContrastChart Chart;

            public void OnPointerEnter(PointerEventData eventData)
            {
                Chart.PointAt(eventData);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                Chart.PointAt(eventData);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                Chart.PointerLeft?.Invoke();
            }
        }
    }
}
