using System.Collections.Generic;
using System.Globalization;
using AmblyoBye.Gabor;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Sensitivity over frequency: the first assessment dim, the latest one bright. Without one there is only the grid.</summary>
    internal sealed class CsfCurveChartView
    {
        private const float SidePad = 22f;
        private const float LabelWidth = 48f;
        private const float EntryPitch = 208f;
        private const float EntryHeight = 32f;
        private const float SameCpd = 0.05f;

        private static readonly float[] Frequencies = { 1.5f, 3f, 4.5f, 6f, 8f };
        private static readonly LocText BaselineName = new LocText("基线", "Baseline");
        private static readonly LocText LatestName = new LocText("最新", "Latest");
        private static readonly Color Dim = UITheme.Rgb(0x5B687D);

        private readonly ContrastChart _chart;
        private readonly UIPlot _baselineLine;
        private readonly UIPlot _latestLine;
        private readonly Entry _first;
        private readonly Entry _second;
        private readonly TextMeshProUGUI _frequency;
        private readonly List<float> _stops = new List<float>();
        private GaborCsf _baseline;
        private GaborCsf _latest;

        /// <param name="legendY">Middle of the line with the names of the curves.</param>
        /// <param name="area">Chart without the frequencies below it.</param>
        public CsfCurveChartView(Transform parent, float legendY, Rect area)
        {
            _first = new Entry(parent, "CsfFirst", area.x, legendY);
            _second = new Entry(parent, "CsfSecond", area.x + EntryPitch, legendY);
            _frequency = UIBuilder.CreateLabel(parent, "CsfFrequency", area.xMax - 112f, legendY - EntryHeight * 0.5f, 112f, EntryHeight, string.Empty,
                UITheme.SecondarySize, null, TextAlignmentOptions.Right);

            _chart = new ContrastChart(parent, "CsfChart", area);
            float labelY = _chart.Height + ContrastChart.LabelDrop - 13f;
            foreach (float cpd in Frequencies)
            {
                float x = GetX01(cpd) * _chart.Width;
                string text = cpd.ToString("0.#", CultureInfo.InvariantCulture);
                UIBuilder.CreateDivider(_chart.Plot, "Frequency" + text, Mathf.Round(x), 0f, 1f, _chart.Height);
                ContrastChart.CreateText(_chart.Plot, "FrequencyLabel" + text, x - LabelWidth * 0.5f, labelY, LabelWidth, new LocText(text, text),
                    TextAlignmentOptions.Center);
            }

            ContrastChart.CreateText(_chart.Plot, "FrequencyUnit", _chart.Width + 8f, labelY, 56f, new LocText("cpd", "cpd"), TextAlignmentOptions.Right);
            _baselineLine = _chart.AddLine("CsfBaseline", Dim, 2f, 8f);
            _latestLine = _chart.AddLine("CsfLatest", UITheme.Accent, 2.5f, 11f);
            _chart.ChosenChanged += ShowLegend;
            _chart.PointerLeft += Release;
        }

        /// <param name="baseline">Null before the first assessment.</param>
        /// <param name="latest">The same as the baseline until there is a second one.</param>
        public void Show(GaborCsf baseline, GaborCsf latest)
        {
            _latest = latest ?? baseline;
            _baseline = baseline != null && baseline.Date != _latest.Date ? baseline : null;
            Draw(_baselineLine, _baseline);
            Draw(_latestLine, _latest);
            _stops.Clear();
            if (_latest != null)
            {
                foreach (GaborCsfPoint point in _latest.Points)
                {
                    _stops.Add(GetX01(point.Cpd));
                }
            }

            _chart.SetStops(_stops);
            ShowLegend();
        }

        private void Draw(UIPlot line, GaborCsf csf)
        {
            line.Clear();
            if (csf == null)
            {
                return;
            }

            foreach (GaborCsfPoint point in csf.Points)
            {
                line.Add(GetX01(point.Cpd), ContrastChart.GetHeight01(point.Threshold), !point.IsReliable);
            }
        }

        private void Release()
        {
            _chart.Choose(-1);
            ShowLegend();
        }

        /// <summary>The curves with their dates, or with their values at the frequency under the pointer.</summary>
        private void ShowLegend()
        {
            int chosen = _chart.Chosen;
            float cpd = chosen >= 0 ? _latest.Points[chosen].Cpd : 0f;
            _latestLine.Chosen = chosen;
            _baselineLine.Chosen = FindPoint(_baseline, cpd);
            UIBuilder.SetPlainText(_frequency, chosen >= 0 ? GaborText.GetCpd(cpd) : string.Empty);
            if (_baseline != null)
            {
                _first.Show(BaselineName, Dim, _baseline, cpd);
                _second.Show(LatestName, UITheme.Accent, _latest, cpd);
                return;
            }

            _first.Show(BaselineName, UITheme.Accent, _latest, cpd);
            _second.Show(LatestName, UITheme.Accent, null, cpd);
        }

        private float GetX01(float cpd)
        {
            float pad = SidePad / _chart.Width;
            float lowest = Frequencies[0];
            float highest = Frequencies[Frequencies.Length - 1];
            return pad + Mathf.Clamp01(Mathf.Log(cpd / lowest) / Mathf.Log(highest / lowest)) * (1f - pad * 2f);
        }

        private static int FindPoint(GaborCsf csf, float cpd)
        {
            for (int i = 0; csf != null && i < csf.Points.Count; i++)
            {
                if (Mathf.Abs(csf.Points[i].Cpd - cpd) < SameCpd)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>A short piece of the curve and its name.</summary>
        private sealed class Entry
        {
            private const float LineWidth = 18f;

            private readonly UISurface _line;
            private readonly TextMeshProUGUI _text;

            public Entry(Transform parent, string name, float x, float centerY)
            {
                _line = UIBuilder.CreateSurface(parent, name + "Line", x, centerY - 1.5f, LineWidth, 3f, Color.clear, 1.5f);
                _text = UIBuilder.CreateLabel(parent, name, x + LineWidth + 10f, centerY - EntryHeight * 0.5f, EntryPitch - LineWidth - 18f, EntryHeight,
                    string.Empty, UITheme.SecondarySize, UITheme.TextSecondary);
            }

            /// <param name="csf">Null hides the entry.</param>
            /// <param name="cpd">0 shows the date, a frequency the threshold there.</param>
            public void Show(LocText name, Color color, GaborCsf csf, float cpd)
            {
                _line.enabled = csf != null;
                _text.enabled = csf != null;
                if (csf == null)
                {
                    return;
                }

                _line.SetFill(color);
                LocText value = GaborText.GetDate(csf.Date);
                if (cpd > 0f)
                {
                    int point = FindPoint(csf, cpd);
                    string threshold = point >= 0 ? GaborText.GetPercent(csf.Points[point].Threshold) : GaborText.None;
                    value = new LocText(threshold, threshold);
                }

                I18n.Bind(_text, new LocText($"{name.Zh} {value.Zh}", $"{name.En} {value.En}"));
            }
        }
    }
}
