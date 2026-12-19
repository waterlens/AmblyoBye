using System;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Durations, dates and sentences of the progress page in both languages.</summary>
    internal static class StatsText
    {
        private static readonly string[] MonthNames =
        {
            "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"
        };

        /// <summary>Whole minutes, never rounded up: a goal of 45 minutes must not look reached at 44:40.</summary>
        public static LocText GetDuration(int seconds)
        {
            int hours = Math.Max(seconds, 0) / 3600;
            int minutes = Math.Max(seconds, 0) / 60 % 60;
            if (hours == 0)
            {
                return minutes == 0 && seconds > 0
                    ? new LocText("不到 1 分钟", "under 1 min")
                    : new LocText($"{minutes} 分钟", $"{minutes} min");
            }

            return minutes == 0
                ? new LocText($"{hours} 小时", $"{hours} h")
                : new LocText($"{hours} 小时 {minutes} 分钟", $"{hours} h {minutes} min");
        }

        /// <summary>The same for a key number: the figures are large, their units are not.</summary>
        public static LocText GetLargeDuration(int seconds)
        {
            int hours = Math.Max(seconds, 0) / 3600;
            int minutes = Math.Max(seconds, 0) / 60 % 60;
            if (hours == 0)
            {
                return GetLargeNumber(minutes, new LocText("分钟", "min"));
            }

            // Beside three digits of hours the minutes say nothing, and the card has no room for them.
            return minutes == 0 || hours >= 100
                ? GetLargeNumber(hours, new LocText("小时", "h"))
                : new LocText($"{WithUnit(hours.ToString(), "小时")} {WithUnit(minutes.ToString(), "分钟")}", $"{WithUnit(hours.ToString(), "h")} {WithUnit(minutes.ToString(), "min")}");
        }

        public static LocText GetLargeNumber(int number, LocText unit)
        {
            return GetLargeText(number.ToString(), unit);
        }

        public static LocText GetLargeText(string value, LocText unit)
        {
            return new LocText(WithUnit(value, unit.Zh), WithUnit(value, unit.En));
        }

        public static LocText GetDate(int month, int day)
        {
            return new LocText($"{month} 月 {day} 日", $"{GetShortName(month)} {day}");
        }

        public static LocText GetMonthTitle(int year, int month)
        {
            return new LocText($"{year} 年 {month} 月", $"{MonthNames[month - 1]} {year}");
        }

        /// <param name="today">Day of the month, or 0 when the month is over.</param>
        public static LocText GetDayDetail(int month, int day, int today, int seconds, int goalMinutes)
        {
            bool isToday = day == today;
            LocText name = isToday ? new LocText("今天", "Today") : GetDate(month, day);
            if (today > 0 && day > today)
            {
                return name;
            }

            LocText duration = GetDuration(seconds);
            if (seconds <= 0)
            {
                return new LocText($"{name.Zh}，{duration.Zh}", $"{name.En}, {duration.En}");
            }

            LocText result;
            if (seconds >= goalMinutes * 60)
            {
                result = new LocText("达标", "goal reached");
            }
            else if (isToday)
            {
                // Today is not over, so it has not failed.
                int left = (goalMinutes * 60 - seconds + 59) / 60;
                result = new LocText($"还差 {left} 分钟", $"{left} min to go");
            }
            else
            {
                result = new LocText("未达标", "below the goal");
            }

            return new LocText($"{name.Zh}，{duration.Zh}，{result.Zh}", $"{name.En}, {duration.En}, {result.En}");
        }

        public static LocText GetMonthDetail(int month, int seconds, int activeDays)
        {
            string name = GetShortName(month);
            LocText duration = GetDuration(seconds);
            return activeDays == 0
                ? new LocText($"{month} 月，{duration.Zh}", $"{name}, {duration.En}")
                : new LocText($"{month} 月，{JoinZh("共", duration.Zh)}，练了 {activeDays} 天", $"{name}, {duration.En} on {GetDays(activeDays)}");
        }

        /// <summary>Chinese text takes a space before a number, but not before "不到 1 分钟".</summary>
        public static string JoinZh(string text, string duration)
        {
            return char.IsDigit(duration[0]) ? $"{text} {duration}" : text + duration;
        }

        /// <summary>"1 day", "2 days".</summary>
        public static string GetDays(int count)
        {
            return count == 1 ? "1 day" : $"{count} days";
        }

        private static string GetShortName(int month)
        {
            return MonthNames[month - 1].Substring(0, 3);
        }

        private static string WithUnit(string value, string unit)
        {
            return string.IsNullOrEmpty(unit) ? value : $"{value} <size=20><color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextSecondary)}>{unit}</color></size>";
        }
    }
}
