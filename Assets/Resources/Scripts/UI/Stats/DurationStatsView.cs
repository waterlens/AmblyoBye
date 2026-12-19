using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Time spent training: four key numbers, one month of training days, the daily goal and the rest reminder.</summary>
    internal sealed class DurationStatsView : MonoBehaviour
    {
        private const float PollSeconds = 1f;

        // The lines of the page.
        private const float NumbersY = StatsLayout.NumbersY;
        private const float FirstLineY = StatsLayout.LineY;
        private const float MonthY = StatsLayout.PagerY;
        private const float ChartY = StatsLayout.ChartY;
        private const float LastLineY = 664f;

        private AppSettingsStore _settings;
        private DailyUsageTracker _usage;
        private KpiCardView _todayCard;
        private KpiCardView _streakCard;
        private KpiCardView _weekCard;
        private KpiCardView _monthCard;
        private MonthChartView _chart;
        private TextMeshProUGUI _monthTitle;
        private TextMeshProUGUI _detail;
        private UIButton _previous;
        private UIButton _next;
        private UIButton _thisMonth;
        private UISelector _goal;
        private UISelector _rest;

        private DateTime _today;
        private int _firstMonth;
        private int _shownMonth;
        private bool _isShown;
        private float _nextPoll;

        // What the cards say at the moment, so that the poll writes only when a number changes.
        private (int Minutes, bool HasStarted, int Goal, int Streak, int Week, int Month, int ActiveDays) _shownNumbers;
        private bool _hasNumbers;

        private int CurrentMonth => MonthMath.GetIndex(_today);

        private int GoalMinutes => _settings != null ? _settings.DailyGoalMinutes : AppSettingsStore.DailyGoalOptions[0];

        private int TodaySeconds => _usage != null ? _usage.GetTodaySeconds() : 0;

        public void Build(RectTransform root, AppServices services)
        {
            _settings = services.Settings;
            _usage = services.Usage;

            // Both change while a movie plays; the rest of the panel stays out of it.
            BuildNumbers(UIBuilder.CreateNestedCanvas(root, "StatsCardsCanvas", 0f, 0f, UITheme.TabSize.x, FirstLineY, interactive: false));
            UIBuilder.CreateDivider(root, "FirstLine", PageGrid.Left, FirstLineY, PageGrid.Width);
            BuildChart(UIBuilder.CreateNestedCanvas(root, "StatsChartCanvas", 0f, 0f, UITheme.TabSize.x, LastLineY));
            UIBuilder.CreateDivider(root, "LastLine", PageGrid.Left, LastLineY, PageGrid.Width);
            BuildSettings(root);
            _today = DateTime.Today;
            _firstMonth = CurrentMonth;
            ShowEverything();
        }

        public void OnShown()
        {
            if (_chart == null)
            {
                return;
            }

            if (!_isShown)
            {
                _isShown = true;
                if (_settings != null)
                {
                    _settings.Changed += OnSettingsChanged;
                }
            }

            // Opens on the present, wherever the user left it last time.
            _today = DateTime.Today;
            _firstMonth = FindFirstMonth();
            ShowEverything();
        }

        public void OnHidden()
        {
            _isShown = false;
            if (_settings != null)
            {
                _settings.Changed -= OnSettingsChanged;
            }
        }

        private void OnDestroy()
        {
            OnHidden();
        }

        private void Update()
        {
            if (!_isShown || Time.unscaledTime < _nextPoll)
            {
                return;
            }

            _nextPoll = Time.unscaledTime + PollSeconds;
            DateTime today = DateTime.Today;
            if (today != _today)
            {
                ChangeDate(today);
                return;
            }

            _chart.ShowTodaySeconds(TodaySeconds);
            if (ShowCards())
            {
                ShowDetail();
            }
        }

        // ---------------------------------------------------------------- Building

        private void BuildNumbers(RectTransform canvas)
        {
            _todayCard = CreateNumber(canvas, "TodayCard", 0, new LocText("今日训练", "Today")).AddProgress();
            _streakCard = CreateNumber(canvas, "StreakCard", 1, new LocText("连续打卡", "Streak")).AddIcon(UIIcon.Flame);
            _weekCard = CreateNumber(canvas, "WeekCard", 2, new LocText("近 7 天", "Last 7 days"));
            _monthCard = CreateNumber(canvas, "MonthCard", 3, new LocText("本月", "This month"));
        }

        private void BuildChart(RectTransform canvas)
        {
            const float arrow = UITheme.HitMin;
            const float glyph = 26f;
            const float titleWidth = 184f;

            // The arrow has empty margins of its own.
            const float previousX = PageGrid.Left - (arrow - glyph) * 0.5f - 6f;
            const float nextX = previousX + arrow + titleWidth;
            _previous = UIBuilder.CreateGlyphButton(canvas, "StatsPreviousMonth", previousX, MonthY, arrow, arrow, UIIcon.ChevronLeft, glyph,
                new LocText("上个月", "Previous month"), () => ShowMonth(_shownMonth - 1));
            _monthTitle = UIBuilder.CreateLabel(canvas, "MonthTitle", previousX + arrow, MonthY, titleWidth, arrow, string.Empty, UITheme.BodySize, null,
                TextAlignmentOptions.Center);
            _next = UIBuilder.CreateGlyphButton(canvas, "StatsNextMonth", nextX, MonthY, arrow, arrow, UIIcon.ChevronRight, glyph,
                new LocText("下个月", "Next month"), () => ShowMonth(_shownMonth + 1));
            _thisMonth = WordButton.Create(canvas, "StatsThisMonth", nextX + arrow + 4f, MonthY + arrow * 0.5f, 92f, new LocText("本月", "Today"),
                () => ShowMonth(CurrentMonth));
            _detail = UIBuilder.CreateLabel(canvas, "DayDetail", PageGrid.Right - 460f, MonthY, 460f, arrow, string.Empty, UITheme.SecondarySize, null,
                TextAlignmentOptions.Right);

            _chart = new MonthChartView(canvas, PageGrid.Left, ChartY);
            _chart.ChosenDayChanged += ShowDetail;
        }

        private void BuildSettings(RectTransform root)
        {
            const float height = WordButton.Height;
            const float y = PageGrid.LastRow - height * 0.5f;
            const float goalWidth = 400f;
            const float restWidth = 408f;
            UIBuilder.CreateLabel(root, "GoalTitle", PageGrid.Left, y, 112f, height, new LocText("每日目标", "Daily goal"), UITheme.SecondarySize);
            LocText[] goals = GetGoalNames();
            _goal = UIBuilder.CreateSegmented(root, "DailyGoalSelector", PageGrid.Left + PageGrid.HalfWidth - goalWidth, y, goalWidth, height, goals, -1,
                ChooseGoal, null, GetCellWidths(goalWidth, goals.Length, goals.Length - 1, 124f));
            UIBuilder.CreateLabel(root, "RestTitle", PageGrid.RightHalf, y, 104f, height, new LocText("休息提醒", "Breaks"), UITheme.SecondarySize);
            LocText[] rests = Array.ConvertAll(AppSettingsStore.RestReminderOptions, GetRestName);
            _rest = UIBuilder.CreateSegmented(root, "RestReminderSelector", PageGrid.Right - restWidth, y, restWidth, height, rests, -1, ChooseRest, null,
                GetCellWidths(restWidth, rests.Length, 0, 96f));
        }

        /// <summary>One word is much longer or shorter than the others. With a cell of its own the gaps between the words look alike.</summary>
        private static float[] GetCellWidths(float width, int count, int odd, float oddWidth)
        {
            var widths = new float[count];
            for (int i = 0; i < count; i++)
            {
                widths[i] = i == odd ? oddWidth : (width - oddWidth) / (count - 1);
            }

            return widths;
        }

        private static KpiCardView CreateNumber(RectTransform canvas, string name, int column, LocText title)
        {
            return new KpiCardView(canvas, name, PageGrid.Left + column * KpiCardView.Pitch, NumbersY, title);
        }

        // ---------------------------------------------------------------- Showing

        private void ShowEverything()
        {
            _hasNumbers = false;
            ShowCards();
            ShowMonth(CurrentMonth);
            ShowSettings();
        }

        /// <summary>Returns whether any number changed.</summary>
        private bool ShowCards()
        {
            int seconds = TodaySeconds;
            int goal = GoalMinutes;
            _todayCard.ShowProgress(seconds / (goal * 60f));

            int streak = _usage != null ? _usage.GetCurrentStreakDays() : 0;
            int week = _usage != null ? _usage.GetRecentTotalSeconds(7) : 0;
            int month = _usage != null ? _usage.GetMonthTotalSeconds(_today.Year, _today.Month) : 0;
            int activeDays = _usage != null ? _usage.GetMonthActiveDays(_today.Year, _today.Month) : 0;
            var numbers = (seconds / 60, seconds > 0, goal, streak, week / 60, month / 60, activeDays);
            if (_hasNumbers && numbers == _shownNumbers)
            {
                return false;
            }

            _hasNumbers = true;
            _shownNumbers = numbers;
            _todayCard.ShowValue(StatsText.GetLargeNumber(seconds / 60, new LocText($"/ {goal} 分钟", $"/ {goal} min")));
            _streakCard.ShowValue(StatsText.GetLargeNumber(streak, new LocText("天", streak == 1 ? "day" : "days")));
            _streakCard.ShowIcon(seconds >= 60 ? UITheme.Glyph : UITheme.Track);
            LocText average = StatsText.GetDuration(week / 7);
            _weekCard.ShowValue(StatsText.GetLargeDuration(week));
            _weekCard.ShowNote(week > 0, new LocText(StatsText.JoinZh("平均每天", average.Zh), $"Daily average {average.En}"));
            _monthCard.ShowValue(StatsText.GetLargeDuration(month));
            _monthCard.ShowNote(activeDays > 0, new LocText($"训练了 {activeDays} 天", $"Trained on {StatsText.GetDays(activeDays)}"));
            return true;
        }

        private void ShowMonth(int month)
        {
            ShowMonth(month, month == CurrentMonth ? _today.Day : 0);
        }

        private void ShowMonth(int month, int chosenDay)
        {
            // Paging ends at the first month with data and at the present one.
            _shownMonth = Math.Min(Math.Max(month, _firstMonth), CurrentMonth);
            int year = MonthMath.GetYear(_shownMonth);
            int number = MonthMath.GetMonth(_shownMonth);
            List<DailyUsageTracker.DailyUsage> days = _usage?.GetMonthlyUsage(year, number);
            _chart.ShowMonth(days, MonthMath.GetDayCount(_shownMonth), _shownMonth == CurrentMonth ? _today.Day : 0, GoalMinutes);
            _chart.Choose(chosenDay);
            I18n.Bind(_monthTitle, StatsText.GetMonthTitle(year, number));
            _previous.Interactable = _shownMonth > _firstMonth;
            _next.Interactable = _shownMonth < CurrentMonth;
            _thisMonth.gameObject.SetActive(_shownMonth < CurrentMonth);
            ShowDetail();
        }

        /// <summary>The chosen day in words, or the whole month when no day is chosen.</summary>
        private void ShowDetail()
        {
            int year = MonthMath.GetYear(_shownMonth);
            int month = MonthMath.GetMonth(_shownMonth);
            int day = _chart.ChosenDay;
            if (day > 0)
            {
                int today = _shownMonth == CurrentMonth ? _today.Day : 0;
                I18n.Bind(_detail, StatsText.GetDayDetail(month, day, today, _chart.GetSeconds(day), GoalMinutes));
                return;
            }

            int seconds = _usage != null ? _usage.GetMonthTotalSeconds(year, month) : 0;
            int activeDays = _usage != null ? _usage.GetMonthActiveDays(year, month) : 0;
            I18n.Bind(_detail, StatsText.GetMonthDetail(month, seconds, activeDays));
        }

        private void ShowSettings()
        {
            if (_settings == null)
            {
                _goal.SetInteractable(false);
                _rest.SetInteractable(false);
                return;
            }

            _goal.SetSelected(Array.IndexOf(AppSettingsStore.DailyGoalOptions, _settings.DailyGoalMinutes), _isShown);
            _rest.SetSelected(Array.IndexOf(AppSettingsStore.RestReminderOptions, _settings.RestReminderMinutes), _isShown);
        }

        // Midnight, or the clock was set. The page follows into a new month only when it showed the present one, and the chosen
        // day follows only when it was today.
        private void ChangeDate(DateTime today)
        {
            bool wasCurrent = _shownMonth == CurrentMonth;
            bool wasToday = wasCurrent && _chart.ChosenDay == _today.Day;
            int chosenDay = _chart.ChosenDay;
            int month = _shownMonth;
            _today = today;
            if (wasCurrent && month != CurrentMonth)
            {
                month = CurrentMonth;
                wasToday = true;
            }

            ShowCards();
            ShowMonth(month, wasToday ? _today.Day : chosenDay);
        }

        private void OnSettingsChanged()
        {
            ShowSettings();
            if (ShowCards())
            {
                _chart.ShowGoal(GoalMinutes);
                ShowDetail();
            }
        }

        private int FindFirstMonth()
        {
            if (_usage != null)
            {
                foreach (int year in _usage.GetYearsWithData())
                {
                    List<int> months = _usage.GetMonthsWithData(year);
                    if (months.Count > 0)
                    {
                        return Math.Min(MonthMath.GetIndex(year, months[0]), CurrentMonth);
                    }
                }
            }

            return CurrentMonth;
        }

        // ---------------------------------------------------------------- Changing

        private void ChooseGoal(int index)
        {
            _settings.DailyGoalMinutes = AppSettingsStore.DailyGoalOptions[index];
        }

        private void ChooseRest(int index)
        {
            _settings.RestReminderMinutes = AppSettingsStore.RestReminderOptions[index];
        }

        private static LocText[] GetGoalNames()
        {
            int[] options = AppSettingsStore.DailyGoalOptions;
            var names = new LocText[options.Length];
            for (int i = 0; i < names.Length; i++)
            {
                // The unit once, at the end of the row.
                bool isLast = i == names.Length - 1;
                names[i] = new LocText(isLast ? $"{options[i]} 分钟" : options[i].ToString(), isLast ? $"{options[i]} min" : options[i].ToString());
            }

            return names;
        }

        private static LocText GetRestName(int minutes)
        {
            return minutes == 0 ? new LocText("关闭", "Off") : new LocText($"每 {minutes} 分钟", $"Every {minutes} min");
        }
    }
}
