using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace AmblyoBye.Core
{
    // Seconds watched per local calendar day, stored as Stats/<year>/<month>.csv. Months are read once and then live
    // in memory: ticking only adds to the cached month, and DebouncedSaver writes it in the background.
    internal sealed class UsageLog
    {
        // From this many seconds on a day counts for the streak and as an active day.
        private const int ActiveDaySeconds = 60;

        private const int MaxRecentDays = 3660;

        // While watching every second is a change, so the maximum delay decides; after a pause the quiet time does.
        private const float SaveQuietSeconds = 5f;
        private const float SaveMaxDelaySeconds = 30f;

        private const int MaxFailedLoads = 3;

        // App versions up to 1.4 wrote a byte order mark. Kept, so that a saved month stays byte-identical to theirs.
        private const string CsvHeader = "\uFEFFday,seconds\n";

        private readonly string _rootDirectory;
        private readonly Func<DateTime> _localNow;
        private readonly Dictionary<int, UsageMonth> _months = new Dictionary<int, UsageMonth>();

        private DateTime _activeDay;
        private double _unsavedFraction;

        private DateTime _streakDay;
        private int _streakBeforeToday;
        private bool _isStreakKnown;

        public UsageLog(string rootDirectory, Func<DateTime> localNow)
        {
            _rootDirectory = rootDirectory;
            _localNow = localNow;

            // Read the current month now rather than in the middle of a movie.
            DateTime today = Today;
            GetMonth(today.Year, today.Month);
        }

        public DateTime Today => _localNow().Date;

        public void Add(float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                return;
            }

            // The elapsed time lies behind us: just after midnight a part of it still belongs to yesterday.
            DateTime now = _localNow();
            double sinceMidnight = Math.Min(deltaTime, now.TimeOfDay.TotalSeconds);
            double beforeMidnight = deltaTime - sinceMidnight;
            if (beforeMidnight > 0)
            {
                AddToDay(now.Date.AddDays(-1), beforeMidnight);
            }

            AddToDay(now.Date, sinceMidnight);
        }

        public int GetDaySeconds(DateTime day)
        {
            return GetMonth(day.Year, day.Month).GetSeconds(day.Day);
        }

        // For views: also retries a month that could not be read before.
        public UsageMonth GetMonthForDisplay(int year, int month)
        {
            UsageMonth data = GetMonth(year, month);
            TryLoad(data);
            return data;
        }

        public int GetMonthTotalSeconds(int year, int month)
        {
            UsageMonth data = GetMonthForDisplay(year, month);
            long total = 0;
            for (int day = DateTime.DaysInMonth(year, month); day >= 1; day--)
            {
                total += data.GetSeconds(day);
            }

            return (int)Math.Min(total, int.MaxValue);
        }

        public int GetMonthActiveDays(int year, int month)
        {
            UsageMonth data = GetMonthForDisplay(year, month);
            int activeDays = 0;
            for (int day = DateTime.DaysInMonth(year, month); day >= 1; day--)
            {
                activeDays += data.GetSeconds(day) >= ActiveDaySeconds ? 1 : 0;
            }

            return activeDays;
        }

        public int GetRecentTotalSeconds(int days)
        {
            DateTime day = Today;
            long total = 0;
            for (int count = Math.Min(days, MaxRecentDays); count > 0; count--)
            {
                total += GetDaySeconds(day);
                day = day.AddDays(-1);
            }

            return (int)Math.Min(total, int.MaxValue);
        }

        public int GetCurrentStreakDays()
        {
            DateTime today = Today;
            if (!_isStreakKnown || _streakDay != today)
            {
                _streakBeforeToday = CountStreakEnding(today.AddDays(-1));
                _streakDay = today;
            }

            return _streakBeforeToday + (GetDaySeconds(today) >= ActiveDaySeconds ? 1 : 0);
        }

        public List<int> GetYears()
        {
            var years = new HashSet<int>();
            foreach (string directory in ListDirectory(_rootDirectory, Directory.GetDirectories))
            {
                if (int.TryParse(Path.GetFileName(directory), out int year)
                    && year >= DateTime.MinValue.Year && year <= DateTime.MaxValue.Year)
                {
                    years.Add(year);
                }
            }

            foreach (UsageMonth month in _months.Values)
            {
                if (month.HasRows)
                {
                    years.Add(month.Year);
                }
            }

            return ToSortedList(years);
        }

        public List<int> GetMonths(int year)
        {
            var months = new HashSet<int>();
            foreach (string file in ListDirectory(GetYearDirectory(year), directory => Directory.GetFiles(directory, "*.csv")))
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(file), out int month) && month >= 1 && month <= 12)
                {
                    months.Add(month);
                }
            }

            foreach (UsageMonth month in _months.Values)
            {
                if (month.Year == year && month.HasRows)
                {
                    months.Add(month.Month);
                }
            }

            return ToSortedList(months);
        }

        public void FlushNow()
        {
            foreach (UsageMonth month in _months.Values)
            {
                month.Saver?.FlushNow();
            }
        }

        private void AddToDay(DateTime day, double seconds)
        {
            if (day != _activeDay)
            {
                // The previous day is over: round its last fraction instead of carrying it into the new day.
                if (_unsavedFraction >= 0.5)
                {
                    AddWholeSeconds(_activeDay, 1);
                }

                _unsavedFraction = 0;
                _activeDay = day;
            }

            _unsavedFraction += seconds;
            int wholeSeconds = (int)_unsavedFraction;
            if (wholeSeconds > 0)
            {
                _unsavedFraction -= wholeSeconds;
                AddWholeSeconds(day, wholeSeconds);
            }
        }

        private void AddWholeSeconds(DateTime day, int seconds)
        {
            UsageMonth month = GetMonth(day.Year, day.Month);
            month.AddSeconds(day.Day, seconds);
            month.Saver ??= new DebouncedSaver(GetMonthPath(day.Year, day.Month), () => Serialize(month), SaveQuietSeconds, SaveMaxDelaySeconds);
            month.Saver.MarkDirty();

            if (day != _streakDay)
            {
                _isStreakKnown = false;
            }
        }

        private int CountStreakEnding(DateTime day)
        {
            _isStreakKnown = true;
            int days = 0;
            while (GetDaySeconds(day) >= ActiveDaySeconds)
            {
                days++;
                day = day.AddDays(-1);
            }

            // A month that could not be read yet may hide more days: count again next time.
            _isStreakKnown &= GetMonth(day.Year, day.Month).IsLoaded;
            return days;
        }

        private UsageMonth GetMonth(int year, int month)
        {
            int key = year * 12 + month;
            if (!_months.TryGetValue(key, out UsageMonth data))
            {
                data = new UsageMonth(year, month);
                _months.Add(key, data);
                TryLoad(data);
            }

            return data;
        }

        // A month whose file exists but cannot be read stays unloaded. It collects new seconds in memory and is not
        // saved before the stored ones have been added, so a passing read error can never wipe a month.
        private bool TryLoad(UsageMonth month)
        {
            if (month.IsLoaded)
            {
                return true;
            }

            switch (AtomicFile.Read(GetMonthPath(month.Year, month.Month), out string text))
            {
                case AtomicFile.ReadResult.Ok:
                    month.AddStoredRows(text);
                    return true;
                case AtomicFile.ReadResult.Missing:
                    month.AddStoredRows(string.Empty);
                    return true;
                default:
                    return false;
            }
        }

        private string Serialize(UsageMonth month)
        {
            if (!TryLoad(month))
            {
                month.FailedLoads++;
                if (month.FailedLoads < MaxFailedLoads)
                {
                    return null;
                }

                // The file stays unreadable. AtomicFile moves it aside on the next write, so old and new data survive.
                month.AddStoredRows(string.Empty);
            }

            return month.ToCsv(CsvHeader);
        }

        private string GetYearDirectory(int year)
        {
            return Path.Combine(_rootDirectory, year.ToString("D4", CultureInfo.InvariantCulture));
        }

        private string GetMonthPath(int year, int month)
        {
            return Path.Combine(GetYearDirectory(year), month.ToString("D2", CultureInfo.InvariantCulture) + ".csv");
        }

        private static string[] ListDirectory(string directory, Func<string, string[]> list)
        {
            try
            {
                return Directory.Exists(directory) ? list(directory) : Array.Empty<string>();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[DailyUsageTracker] Could not list '{directory}': {exception.Message}");
                return Array.Empty<string>();
            }
        }

        private static List<int> ToSortedList(HashSet<int> values)
        {
            var list = new List<int>(values);
            list.Sort();
            return list;
        }
    }
}
