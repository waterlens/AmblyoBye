using System;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Dates and geometry of the month chart. Days count from 1, and 0 stands for none. Months count from year 0, so that the
    /// month before January needs no special case. Lengths are design pixels from the top left corner of the plot.
    /// </summary>
    internal static class MonthMath
    {
        public const int MaxDays = 31;
        public const float PlotHeight = 358f;
        public const float Baseline = 372f;
        public const float BarWidth = 10f;
        public const float SlotWidth = 35f;
        public const float EmptyBarHeight = 4f;

        /// <summary>Left of it stand the numbers of the goal and of zero. The slots of 31 days end with the page.</summary>
        public const float FirstSlotX = PageGrid.Width - MaxDays * SlotWidth;

        // A started day is never as low as an empty one.
        private const float MinBarHeight = 8f;

        // How far the pointer may stray into the next slot before the day changes.
        private const float StickyPx = 7f;

        // Room above the goal line, as a multiple of the goal.
        private const float HeadRoom = 1.5f;

        public static int GetIndex(DateTime date)
        {
            return GetIndex(date.Year, date.Month);
        }

        public static int GetIndex(int year, int month)
        {
            return year * 12 + month - 1;
        }

        public static int GetYear(int index)
        {
            return index / 12;
        }

        public static int GetMonth(int index)
        {
            return index % 12 + 1;
        }

        public static int GetDayCount(int index)
        {
            return DateTime.DaysInMonth(GetYear(index), GetMonth(index));
        }

        /// <summary>Left edge of a bar. The same for every month, so that bars do not wander while paging.</summary>
        public static float GetBarX(int day)
        {
            return GetSlotX(day) + (SlotWidth - BarWidth) * 0.5f;
        }

        /// <summary>Seconds at the top of the plot: the goal plus head room, or the best day when that is more.</summary>
        public static float GetTopSeconds(int goalMinutes, int bestSeconds)
        {
            return Math.Max(goalMinutes * 60f * HeadRoom, bestSeconds);
        }

        public static float GetBarHeight(int seconds, float topSeconds)
        {
            if (seconds <= 0)
            {
                return EmptyBarHeight;
            }

            return Math.Max(MinBarHeight, Math.Min(1f, seconds / topSeconds) * PlotHeight);
        }

        /// <summary>The day under the pointer, or 0 beside the days of the month.</summary>
        public static int GetDayAt(float x, int dayCount)
        {
            int day = (int)Math.Floor((x - FirstSlotX) / SlotWidth) + 1;
            return day >= 1 && day <= dayCount ? day : 0;
        }

        /// <summary>
        /// Like <see cref="GetDayAt"/>, but holds on to the chosen day: it changes only when the pointer is clearly inside another
        /// slot. A ray that trembles on the border of two days would otherwise make the detail flicker.
        /// </summary>
        public static int GetStickyDayAt(float x, int chosenDay, int dayCount)
        {
            if (chosenDay >= 1 && chosenDay <= dayCount)
            {
                float left = GetSlotX(chosenDay);
                if (x >= left - StickyPx && x < left + SlotWidth + StickyPx)
                {
                    return chosenDay;
                }
            }

            int day = GetDayAt(x, dayCount);
            return day != 0 ? day : chosenDay;
        }

        /// <summary>
        /// Every fifth day, the first and the last one, and today. A number directly beside today gives way to the word.
        /// </summary>
        public static bool HasLabel(int day, int dayCount, int today)
        {
            if (day == today)
            {
                return true;
            }

            bool isTouchingToday = today > 0 && Math.Abs(day - today) == 1;
            bool isRound = day == 1 || day == dayCount || (day % 5 == 0 && day < dayCount - 1);
            return isRound && !isTouchingToday;
        }

        private static float GetSlotX(int day)
        {
            return FirstSlotX + (day - 1) * SlotWidth;
        }
    }
}
