using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One bar per day with the goal line. Bars and labels are created once and reused for every month. The day under the pointer
    /// stays chosen until the pointer is clearly on another one.
    /// </summary>
    internal sealed class MonthChartView
    {
        private const float Height = MonthMath.Baseline + 42f;
        private const float LabelWidth = 68f;
        private const float LabelY = MonthMath.Baseline + 12f;
        private const float NumberWidth = 40f;

        // Below this distance the number of the goal would touch the zero.
        private const float ZeroRoom = 24f;

        // A day that reached the goal is as light as a glyph, any other one stands back. Only the chosen day lights up.
        private static readonly Color Chosen = UITheme.GlyphHover;
        private static readonly Color Reached = UITheme.Glyph;
        private static readonly Color Below = UITheme.Rgb(0x4B576B);
        private static readonly Color Empty = UITheme.Track;

        private readonly UISurface[] _bars = new UISurface[MonthMath.MaxDays];
        private readonly float[] _heights = new float[MonthMath.MaxDays];
        private readonly int[] _seconds = new int[MonthMath.MaxDays];
        private readonly List<TextMeshProUGUI> _labels = new List<TextMeshProUGUI>();
        private readonly RectTransform _plot;
        private readonly RectTransform _goalLine;
        private readonly TextMeshProUGUI _goalLabel;
        private readonly TextMeshProUGUI _zeroLabel;
        private int _dayCount;
        private int _today;
        private int _goalMinutes = 1;
        private float _topSeconds;

        public MonthChartView(Transform parent, float x, float y)
        {
            _plot = UIBuilder.CreateRect(parent, "MonthChart", x, y, PageGrid.Width, Height);
            _goalLine = UIBuilder.CreateDashedLine(_plot, "GoalLine", MonthMath.FirstSlotX, MonthMath.Baseline, PageGrid.Width - MonthMath.FirstSlotX,
                UITheme.Veil(Color.white, 0.3f)).rectTransform;
            _goalLabel = UIBuilder.CreateLabel(_plot, "GoalLabel", 0f, 0f, NumberWidth, 26f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
            _zeroLabel = UIBuilder.CreateLabel(_plot, "ZeroLabel", 0f, MonthMath.Baseline - 13f, NumberWidth, 26f, "0", UITheme.SmallSize, UITheme.TextHint);
            for (int i = 0; i < _bars.Length; i++)
            {
                _bars[i] = UIBuilder.CreateSurface(_plot, "Day" + (i + 1), MonthMath.GetBarX(i + 1), 0f, MonthMath.BarWidth, MonthMath.EmptyBarHeight,
                    Empty, MonthMath.BarWidth * 0.5f);
            }

            // Above the bars, one area for the whole plot: a low bar is as easy to point at as a high one.
            UIBuilder.CreateHitArea(_plot, "MonthChartDays", 0f, 0f, PageGrid.Width, Height).gameObject.AddComponent<DayPointer>().Chart = this;
        }

        /// <summary>The user points at another day.</summary>
        public event Action ChosenDayChanged;

        /// <summary>0 when no day is chosen.</summary>
        public int ChosenDay { get; private set; }

        public int GetSeconds(int day)
        {
            return day >= 1 && day <= _dayCount ? _seconds[day - 1] : 0;
        }

        /// <param name="days">Usage of every day of the month; null counts as nothing.</param>
        /// <param name="today">Day of the month, or 0 when the month is over.</param>
        public void ShowMonth(IReadOnlyList<DailyUsageTracker.DailyUsage> days, int dayCount, int today, int goalMinutes)
        {
            _dayCount = dayCount;
            _today = today;
            _goalMinutes = Math.Max(goalMinutes, 1);
            for (int i = 0; i < _seconds.Length; i++)
            {
                _seconds[i] = days != null && i < days.Count && i < dayCount ? days[i].Seconds : 0;
            }

            ShowLabels();
            Redraw();
        }

        public void ShowGoal(int goalMinutes)
        {
            _goalMinutes = Math.Max(goalMinutes, 1);
            Redraw();
        }

        /// <summary>Called while a movie plays, so it touches nothing that looks the same.</summary>
        public void ShowTodaySeconds(int seconds)
        {
            if (_today == 0 || _seconds[_today - 1] == seconds)
            {
                return;
            }

            _seconds[_today - 1] = seconds;
            if (GetTopSeconds() != _topSeconds)
            {
                Redraw();
            }
            else
            {
                DrawBar(_today);
            }
        }

        /// <summary>Lights up a day without raising an event. 0 lights up none.</summary>
        public void Choose(int day)
        {
            int previous = ChosenDay;
            ChosenDay = day >= 1 && day <= _dayCount ? day : 0;
            PaintBar(previous);
            PaintBar(ChosenDay);
        }

        private void Redraw()
        {
            _topSeconds = GetTopSeconds();
            for (int day = 1; day <= MonthMath.MaxDays; day++)
            {
                _bars[day - 1].gameObject.SetActive(day <= _dayCount);
                DrawBar(day);
            }

            float goalHeight = MonthMath.GetBarHeight(_goalMinutes * 60, _topSeconds);
            float goalY = MonthMath.Baseline - goalHeight;
            UIBuilder.Place(_goalLine, MonthMath.FirstSlotX, goalY - 1f, _goalLine.sizeDelta.x, 2f);
            UIBuilder.Place(_goalLabel.rectTransform, 0f, goalY - 13f, NumberWidth, 26f);
            UIFormat.SetNumber(_goalLabel, _goalMinutes);
            _zeroLabel.enabled = goalHeight >= ZeroRoom;
        }

        private void DrawBar(int day)
        {
            PaintBar(day);
            int index = day - 1;
            float height = MonthMath.GetBarHeight(_seconds[index], _topSeconds);
            if (Mathf.Abs(height - _heights[index]) >= 0.5f)
            {
                _heights[index] = height;
                UIBuilder.Place(_bars[index].rectTransform, MonthMath.GetBarX(day), MonthMath.Baseline - height, MonthMath.BarWidth, height);
            }
        }

        // Costs nothing while the colour stays the same.
        private void PaintBar(int day)
        {
            if (day > 0)
            {
                int seconds = _seconds[day - 1];
                _bars[day - 1].SetFill(day == ChosenDay ? Chosen : seconds <= 0 ? Empty : seconds >= _goalMinutes * 60 ? Reached : Below);
            }
        }

        private void ShowLabels()
        {
            int used = 0;
            for (int day = 1; day <= _dayCount; day++)
            {
                if (!MonthMath.HasLabel(day, _dayCount, _today))
                {
                    continue;
                }

                if (used == _labels.Count)
                {
                    _labels.Add(UIBuilder.CreateLabel(_plot, "DayLabel" + used, 0f, LabelY, LabelWidth, 26f, string.Empty, UITheme.SmallSize,
                        UITheme.TextSecondary, TextAlignmentOptions.Center));
                }

                TextMeshProUGUI label = _labels[used++];
                label.enabled = true;
                label.color = day == _today ? UITheme.TextPrimary : UITheme.TextSecondary;
                UIBuilder.Place(label.rectTransform, MonthMath.GetBarX(day) + (MonthMath.BarWidth - LabelWidth) * 0.5f, LabelY, LabelWidth, 26f);
                if (day == _today)
                {
                    I18n.Bind(label, new LocText("今天", "Today"));
                }
                else
                {
                    UIBuilder.SetPlainText(label, day.ToString());
                }
            }

            for (int i = used; i < _labels.Count; i++)
            {
                _labels[i].enabled = false;
            }
        }

        private float GetTopSeconds()
        {
            int best = 0;
            for (int i = 0; i < _dayCount; i++)
            {
                best = Math.Max(best, _seconds[i]);
            }

            return MonthMath.GetTopSeconds(_goalMinutes, best);
        }

        private void PointAt(PointerEventData eventData, bool isClick)
        {
            if (!UIPointer.TryGetLocalPoint(_plot, eventData, out Vector2 point))
            {
                return;
            }

            int day = isClick ? MonthMath.GetDayAt(point.x, _dayCount) : MonthMath.GetStickyDayAt(point.x, ChosenDay, _dayCount);
            if (day == 0 || day == ChosenDay)
            {
                return;
            }

            Choose(day);
            UIHaptics.Hover(eventData);
            ChosenDayChanged?.Invoke();
        }

        [AddComponentMenu("")]
        private sealed class DayPointer : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerClickHandler
        {
            public MonthChartView Chart;

            public void OnPointerEnter(PointerEventData eventData)
            {
                Chart.PointAt(eventData, false);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                Chart.PointAt(eventData, false);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                Chart.PointAt(eventData, true);
            }
        }
    }
}
