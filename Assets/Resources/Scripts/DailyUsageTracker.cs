// Storage layout (under the platform-appropriate data root resolved by
// StorageHandler -- next to the .exe on Windows Standalone, or
// Application.persistentDataPath/.. on other platforms -- see StorageHandler.cs):
//   Stats/
//     2025/                (directory per year)
//       01.csv             (file per month)
//       02.csv
//
// Month file CSV format (headers + rows):
//   day,seconds
//   1,120
//   2,0
//   14,3560
//
// Days are local calendar days. App versions up to 1.4 counted UTC days; their rows are read as they are.

using System;
using System.Collections.Generic;
using AmblyoBye.Core;

public sealed class DailyUsageTracker
{
    public struct DailyUsage
    {
        public DateTime Date;  // local date (00:00:00)
        public int Minutes;    // whole minutes watched that day
        public int Seconds;    // seconds watched that day
    }

    private static DailyUsageTracker _shared;
    private static UsageLog _sharedLog;

    private readonly UsageLog _log;

    // Every instance works on the same data, so two trackers can never overwrite each other's month file.
    public DailyUsageTracker()
        : this(_sharedLog ??= new UsageLog(StorageHandler.StatsRoot, () => DateTime.Now))
    {
    }

    internal DailyUsageTracker(UsageLog log)
    {
        _log = log;
    }

    public static DailyUsageTracker Shared => _shared ??= new DailyUsageTracker();

    // --------------------------------------------------
    // Runtime tracking
    // --------------------------------------------------

    // Only counts in memory. The month file is written in the background by PersistenceHub.
    public void Tick(float deltaTime)
    {
        _log.Add(deltaTime);
    }

    public void FlushNow()
    {
        _log.FlushNow();
    }

    // --------------------------------------------------
    // Queries
    // --------------------------------------------------

    // Includes seconds that are not on disk yet.
    public int GetTodaySeconds()
    {
        return _log.GetDaySeconds(_log.Today);
    }

    // Consecutive days with at least a minute of use, ending today, or yesterday if today has none yet.
    public int GetCurrentStreakDays()
    {
        return _log.GetCurrentStreakDays();
    }

    public int GetMonthTotalSeconds(int year, int month)
    {
        return _log.GetMonthTotalSeconds(year, month);
    }

    // Days with at least a minute of use.
    public int GetMonthActiveDays(int year, int month)
    {
        return _log.GetMonthActiveDays(year, month);
    }

    // Today and the days before it, "days" local calendar days in total.
    public int GetRecentTotalSeconds(int days)
    {
        return _log.GetRecentTotalSeconds(days);
    }

    public List<int> GetYearsWithData()
    {
        return _log.GetYears();
    }

    public List<int> GetMonthsWithData(int year)
    {
        return _log.GetMonths(year);
    }

    public List<DailyUsage> GetMonthlyUsage(int year, int month)
    {
        int daysInMonth = DateTime.DaysInMonth(year, month);
        var result = new List<DailyUsage>(daysInMonth);
        UsageMonth data = _log.GetMonthForDisplay(year, month);

        for (int day = 1; day <= daysInMonth; day++)
        {
            int seconds = data.GetSeconds(day);
            result.Add(new DailyUsage
            {
                Date = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Local),
                Minutes = seconds / 60,
                Seconds = seconds,
            });
        }

        return result;
    }

    internal static void ResetShared()
    {
        _shared = null;
        _sharedLog = null;
    }
}
