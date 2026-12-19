using System.Collections.Generic;
using AmblyoBye.Gabor;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>What an eye gained: sessions, peak of its curve, best threshold, and the thresholds of one frequency over time.</summary>
    internal sealed class GaborStatsView
    {
        // Up to this distance few values stand side by side from the left, instead of being stretched over the whole page.
        private const float WidestStep = 116f;
        private const float NodeSize = 11f;
        private const float NodeGap = 3f;

        // Closer than this the nodes would touch each other, and the line alone says more.
        private const float NarrowestNodeStep = 16f;
        private const float NarrowestGapStep = 40f;
        private const float SidePad = 48f;
        private const float DateWidth = 104f;

        private readonly AppServices _services;
        private readonly GaborTrainingStore _store;
        private readonly GameObject _root;
        private readonly KpiCardView _sessions;
        private readonly KpiCardView _peak;
        private readonly KpiCardView _best;
        private readonly UIButton _lower;
        private readonly UIButton _higher;
        private readonly TextMeshProUGUI _frequency;
        private readonly TextMeshProUGUI _detail;
        private readonly ContrastChart _chart;
        private readonly UIPlot _line;
        private readonly ThresholdTrend _trend = new ThresholdTrend();
        private readonly List<TrendValue> _values = new List<TrendValue>();
        private readonly List<float> _stops = new List<float>();
        private readonly List<TextMeshProUGUI> _dates = new List<TextMeshProUGUI>();
        private int _shownFrequency;
        private bool _isOpen;

        public GaborStatsView(RectTransform root, AppServices services)
        {
            _services = services;
            _store = services.GaborStore;
            _root = root.gameObject;
            _sessions = CreateNumber(root, "GaborSessions", 0, new LocText("已完成节数", "Sessions"));
            _peak = CreateNumber(root, "GaborPeakCsf", 1, new LocText("峰值对比敏感度", "Peak CSF"));
            _best = CreateNumber(root, "GaborBestThreshold", 2, new LocText("最佳对比度阈值", "Best threshold"));
            UIBuilder.CreateDivider(root, "GaborStatsLine", PageGrid.Left, StatsLayout.LineY, PageGrid.Width);

            const float arrow = UITheme.HitMin;
            const float glyph = 26f;
            const float titleWidth = 112f;

            // The arrow has empty margins of its own.
            const float lowerX = PageGrid.Left - (arrow - glyph) * 0.5f - 6f;
            RectTransform canvas = UIBuilder.CreateNestedCanvas(root, "GaborTrendCanvas", 0f, 0f, UITheme.TabSize.x, UITheme.TabSize.y);
            _lower = UIBuilder.CreateGlyphButton(canvas, "TrendLowerFrequency", lowerX, StatsLayout.PagerY, arrow, arrow, UIIcon.ChevronLeft, glyph,
                new LocText("更低频率", "Lower frequency"), () => ShowFrequency(_shownFrequency - 1));
            _frequency = UIBuilder.CreateLabel(canvas, "TrendFrequency", lowerX + arrow, StatsLayout.PagerY, titleWidth, arrow, string.Empty,
                UITheme.BodySize, null, TextAlignmentOptions.Center);
            _higher = UIBuilder.CreateGlyphButton(canvas, "TrendHigherFrequency", lowerX + arrow + titleWidth, StatsLayout.PagerY, arrow, arrow,
                UIIcon.ChevronRight, glyph, new LocText("更高频率", "Higher frequency"), () => ShowFrequency(_shownFrequency + 1));
            _detail = UIBuilder.CreateLabel(canvas, "TrendDetail", PageGrid.Right - 460f, StatsLayout.PagerY, 460f, arrow, string.Empty,
                UITheme.SecondarySize, null, TextAlignmentOptions.Right);

            const float bottom = PageGrid.LastRow - ContrastChart.LabelDrop;
            _chart = new ContrastChart(canvas, "TrendChart", new Rect(PageGrid.Left, StatsLayout.ChartY, PageGrid.Width, bottom - StatsLayout.ChartY));
            _line = _chart.AddLine("TrendLine", UITheme.Glyph, 2.5f, NodeSize);
            _line.ChosenColor = UITheme.GlyphHover;
            _chart.ChosenChanged += ShowDetail;
        }

        public GaborEye Eye { get; private set; }

        public bool IsVisible
        {
            set => _root.SetActive(value);
        }

        /// <summary>Begins with the eye that is in training.</summary>
        public void Open()
        {
            if (!_isOpen)
            {
                _isOpen = true;
                _store.Changed += Refresh;
            }

            ShowEye(_store.SelectedEye);
        }

        public void Close()
        {
            if (_isOpen)
            {
                _isOpen = false;
                _store.Changed -= Refresh;
            }
        }

        /// <summary>Only for this page. The eye in training stays as it is.</summary>
        public void ShowEye(GaborEye eye)
        {
            Eye = eye;
            Refresh();
        }

        private static KpiCardView CreateNumber(RectTransform root, string name, int column, LocText title)
        {
            return new KpiCardView(root, name, PageGrid.Left + column * KpiCardView.Pitch, StatsLayout.NumbersY, title);
        }

        private void Refresh()
        {
            ShowNumbers();
            _trend.Load(_store, Eye);
            ShowFrequency(_trend.Richest);
        }

        private void ShowNumbers()
        {
            int sessions = _store.GetCompletedSessions(Eye);
            int planned = _services.GaborProgram != null ? _services.GaborProgram.GetStatus(Eye).SessionCount : 0;
            _sessions.ShowValue(StatsText.GetLargeNumber(sessions, sessions <= planned
                ? new LocText($"/ {planned}", $"/ {planned}")
                : default));

            bool hasPeak = _store.TryGetLatest(Eye, out GaborCsf csf);
            _peak.ShowValue(StatsText.GetLargeText(hasPeak ? Mathf.RoundToInt(csf.PeakSensitivity).ToString() : GaborText.None, default));
            _best.ShowValue(StatsText.GetLargeText(_store.TryGetBestThreshold(Eye, out float best) ? GaborText.GetPercent(best) : GaborText.None, default));
        }

        /// <param name="index">-1 without data.</param>
        private void ShowFrequency(int index)
        {
            _shownFrequency = index;
            bool hasData = index >= 0;
            _lower.gameObject.SetActive(hasData);
            _higher.gameObject.SetActive(hasData);
            _values.Clear();
            if (hasData)
            {
                float cpd = _trend.Frequencies[index];
                _trend.GetValues(cpd, _values);
                _lower.Interactable = index > 0;
                _higher.Interactable = index < _trend.Frequencies.Count - 1;
                UIBuilder.SetPlainText(_frequency, GaborText.GetCpd(cpd));
            }
            else
            {
                UIBuilder.SetPlainText(_frequency, string.Empty);
            }

            DrawValues();
            _chart.Choose(_values.Count - 1);
            ShowDetail();
        }

        private void DrawValues()
        {
            float room = _chart.Width - SidePad * 2f;
            float step = _values.Count > 1 ? Mathf.Min(WidestStep, room / (_values.Count - 1)) : 0f;
            _line.Clear();
            _line.NodeSize = step > 0f && step < NarrowestNodeStep ? 0f : NodeSize;
            _line.NodeGap = step > 0f && step < NarrowestGapStep ? 0f : NodeGap;
            _stops.Clear();
            for (int i = 0; i < _values.Count; i++)
            {
                float x = (SidePad + i * step) / _chart.Width;
                _stops.Add(x);
                _line.Add(x, ContrastChart.GetHeight01(_values[i].Threshold), !_values[i].IsReliable);
            }

            _chart.SetStops(_stops);
            ShowDates(step);
        }

        /// <summary>Below the nodes, as many as there is room for, and never the same day twice.</summary>
        private void ShowDates(float step)
        {
            int used = 0;
            float freeFrom = float.NegativeInfinity;
            for (int i = 0; i < _values.Count; i++)
            {
                float x = SidePad + i * step;
                bool isSameDay = i > 0 && _values[i].Date.Date == _values[i - 1].Date.Date;
                if (isSameDay || x < freeFrom)
                {
                    continue;
                }

                if (used == _dates.Count)
                {
                    _dates.Add(ContrastChart.CreateText(_chart.Plot, "TrendDate" + used, 0f, 0f, DateWidth, default, TextAlignmentOptions.Center));
                }

                TextMeshProUGUI label = _dates[used++];
                label.enabled = true;
                I18n.Bind(label, GaborText.GetDate(_values[i].Date));
                UIBuilder.Place(label.rectTransform, x - DateWidth * 0.5f, _chart.Height + ContrastChart.LabelDrop - 13f, DateWidth, 26f);
                freeFrom = x + DateWidth + UITheme.Gap;
            }

            for (int i = used; i < _dates.Count; i++)
            {
                _dates[i].enabled = false;
            }
        }

        private void ShowDetail()
        {
            int chosen = _chart.Chosen;
            _line.Chosen = chosen;
            if (chosen < 0)
            {
                UIBuilder.SetPlainText(_detail, string.Empty);
                return;
            }

            TrendValue value = _values[chosen];
            LocText date = GaborText.GetDate(value.Date);
            LocText kind = GetKind(value);
            string threshold = GaborText.GetPercent(value.Threshold);
            I18n.Bind(_detail, new LocText($"{date.Zh}，{kind.Zh}，{threshold}", $"{date.En}, {kind.En}, {threshold}"));
        }

        private static LocText GetKind(TrendValue value)
        {
            switch (value.Kind)
            {
                case GaborSessionKind.Training:
                    return new LocText($"第 {value.SessionNumber} 节", $"session {value.SessionNumber}");
                case GaborSessionKind.Lab:
                    return new LocText("自由实验", "lab");
                default:
                    return new LocText("测评", "assessment");
            }
        }
    }
}
