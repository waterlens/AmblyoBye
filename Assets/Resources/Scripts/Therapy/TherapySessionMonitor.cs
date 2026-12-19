using System;
using System.Collections.Generic;
using AmblyoBye.Core;

namespace AmblyoBye.Therapy
{
    /// <summary>Counts therapy time and reports the daily goal and due rest breaks.</summary>
    public sealed class TherapySessionMonitor
    {
        private const double PauseThatRestartsSec = 60.0;

        private readonly DailyUsageTracker _usage;
        private readonly AppSettingsStore _settings;
        private readonly Func<DateTime> _getUtcNow;
        private readonly HashSet<(DateTime Day, int GoalMinutes)> _reachedGoals = new HashSet<(DateTime, int)>();

        private double _continuousSec;
        private double _pausedSec;
        private DateTime _lastActiveUtc;

        public TherapySessionMonitor(DailyUsageTracker usage, AppSettingsStore settings)
            : this(usage, settings, () => DateTime.UtcNow)
        {
        }

        internal TherapySessionMonitor(DailyUsageTracker usage, AppSettingsStore settings, Func<DateTime> getUtcNow)
        {
            _usage = usage;
            _settings = settings;
            _getUtcNow = getUtcNow;
            _lastActiveUtc = getUtcNow();

            // A goal met before the app started was announced then.
            TryReachGoal(_lastActiveUtc, out _);
        }

        public event Action<int> GoalReached;

        public event Action<int> RestReminder;

        /// <summary>
        /// Call every frame with Time.deltaTime. The unscaled delta contains the whole time the headset was asleep and
        /// would count it as therapy.
        /// </summary>
        public void Tick(float deltaTime, bool therapyActive)
        {
            if (!(deltaTime > 0f))
            {
                return;
            }

            if (!therapyActive)
            {
                _pausedSec += deltaTime;
                return;
            }

            _usage.Tick(deltaTime);

            DateTime utcNow = _getUtcNow();
            if (TryReachGoal(utcNow, out int goalMinutes))
            {
                GoalReached?.Invoke(goalMinutes);
            }

            if (TryReachRestBreak(deltaTime, utcNow, out int continuousMinutes))
            {
                RestReminder?.Invoke(continuousMinutes);
            }
        }

        private bool TryReachGoal(DateTime utcNow, out int goalMinutes)
        {
            goalMinutes = _settings.DailyGoalMinutes;

            // The day is read before the total. If midnight falls in between, the total is that of the new day and too
            // small, instead of yesterday's total counting for today.
            DateTime day = utcNow.ToLocalTime().Date;
            return goalMinutes > 0
                && _usage.GetTodaySeconds() >= goalMinutes * 60
                && _reachedGoals.Add((day, goalMinutes));
        }

        private bool TryReachRestBreak(float deltaTime, DateTime utcNow, out int continuousMinutes)
        {
            // No frames run while the headset sleeps, so a break may only show as a gap before this frame.
            double gapSec = (utcNow - _lastActiveUtc).TotalSeconds - deltaTime;
            if (_pausedSec >= PauseThatRestartsSec || gapSec >= PauseThatRestartsSec)
            {
                _continuousSec = 0.0;
            }

            _pausedSec = 0.0;
            _lastActiveUtc = utcNow;

            double previousSec = _continuousSec;
            _continuousSec += deltaTime;

            int restMinutes = _settings.RestReminderMinutes;
            continuousMinutes = 0;
            if (restMinutes <= 0)
            {
                return false;
            }

            double restSec = restMinutes * 60.0;
            int completed = (int)(_continuousSec / restSec);
            continuousMinutes = completed * restMinutes;
            return completed > (int)(previousSec / restSec);
        }
    }
}
