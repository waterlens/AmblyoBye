using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AmblyoBye.Core
{
    public enum WatchStatus
    {
        Unwatched = 0,
        InProgress = 1,
        Completed = 2,
    }

    public readonly struct WatchRecord
    {
        public readonly double LastPositionSec;
        public readonly double DurationSec;
        public readonly long LastWatchedUnixSec;
        public readonly bool Completed;

        internal WatchRecord(double lastPositionSec, double durationSec, long lastWatchedUnixSec, bool completed)
        {
            LastPositionSec = lastPositionSec;
            DurationSec = durationSec;
            LastWatchedUnixSec = lastWatchedUnixSec;
            Completed = completed;
        }

        // 1 for a completed movie, wherever playback stopped. 0 while the duration is unknown.
        public float Progress01
        {
            get
            {
                if (Completed)
                {
                    return 1f;
                }

                return DurationSec > 0 ? Mathf.Clamp01((float)(LastPositionSec / DurationSec)) : 0f;
            }
        }
    }

    // Where the user stopped in each movie, keyed by MovieEntry.Id. Main thread only.
    public sealed class WatchHistoryStore
    {
        public const double ResumeMinSec = 5.0;
        public const double CompletedFraction = 0.92;

        private const string FileName = "WatchHistory.json";

        // Equal quiet time and maximum delay: exactly one save per 15 s, however often positions are reported.
        private const float SaveEverySeconds = 15f;

        // Position changes below this are stored but raise no event.
        private const double NotifyStepSec = 1.0;

        // Field names are the JSON keys. JsonUtility has no dictionaries, so the key is part of the entry.
        [Serializable]
        private struct Entry
        {
            public string id;
            public double lastPositionSec;
            public double durationSec;
            public long lastWatchedUnixSec;
            public bool completed;
        }

        [Serializable]
        private sealed class Document
        {
            public List<Entry> movies = new List<Entry>();
        }

        private static WatchHistoryStore _shared;

        private readonly Dictionary<string, WatchRecord> _records = new Dictionary<string, WatchRecord>(StringComparer.Ordinal);
        private readonly Document _saveBuffer = new Document();
        private readonly List<KeyValuePair<string, long>> _recentBuffer = new List<KeyValuePair<string, long>>();
        private readonly Func<long> _unixNow;
        private readonly DebouncedSaver _saver;

        private string _notifiedId;
        private double _notifiedPositionSec;

        internal WatchHistoryStore(string fullPath, Func<long> unixNow)
        {
            _unixNow = unixNow;
            _saver = new DebouncedSaver(fullPath, Serialize, SaveEverySeconds, SaveEverySeconds);
            Load(fullPath);
        }

        public static WatchHistoryStore Shared =>
            _shared ??= new WatchHistoryStore(
                Path.Combine(StorageHandler.SettingsRoot, FileName),
                () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        // Movie id, or null for a bulk change. While a movie plays this is raised at most once per second of movie time.
        public event Action<string> Changed;

        public bool TryGet(string movieId, out WatchRecord record)
        {
            if (string.IsNullOrEmpty(movieId))
            {
                record = default;
                return false;
            }

            return _records.TryGetValue(movieId, out record);
        }

        public WatchStatus GetStatus(string movieId)
        {
            return TryGet(movieId, out WatchRecord record) ? GetStatus(record) : WatchStatus.Unwatched;
        }

        public long GetLastWatchedUnixSec(string movieId)
        {
            return TryGet(movieId, out WatchRecord record) ? record.LastWatchedUnixSec : 0;
        }

        public double GetResumePositionSec(string movieId)
        {
            return TryGet(movieId, out WatchRecord record) && GetStatus(record) == WatchStatus.InProgress
                ? record.LastPositionSec
                : 0;
        }

        public void ReportPosition(string movieId, double positionSec, double durationSec)
        {
            if (string.IsNullOrEmpty(movieId) || !IsFinite(positionSec))
            {
                return;
            }

            _records.TryGetValue(movieId, out WatchRecord previous);
            double duration = KnownDuration(durationSec, previous);
            double position = Math.Max(0, duration > 0 ? Math.Min(positionSec, duration) : positionSec);

            // Opening a completed movie again must not lose its mark before the user has really started over.
            bool completed = IsNearEnd(position, duration) || (previous.Completed && position <= ResumeMinSec);

            Store(movieId, previous, new WatchRecord(position, duration, _unixNow(), completed));
        }

        public void MarkCompleted(string movieId, double durationSec)
        {
            if (string.IsNullOrEmpty(movieId))
            {
                return;
            }

            _records.TryGetValue(movieId, out WatchRecord previous);
            double duration = KnownDuration(durationSec, previous);
            Store(movieId, previous, new WatchRecord(duration, duration, _unixNow(), true));
        }

        // Marks by hand, saved at once. Watched movies keep the time they were last played, so marking a whole season
        // does not move it to the top of the recent list. Unwatched movies lose their record.
        public void SetWatched(IReadOnlyList<string> movieIds, bool watched)
        {
            if (movieIds == null)
            {
                return;
            }

            bool isChanged = false;
            for (int index = 0; index < movieIds.Count; index++)
            {
                string movieId = movieIds[index];
                if (string.IsNullOrEmpty(movieId))
                {
                    continue;
                }

                if (watched)
                {
                    _records.TryGetValue(movieId, out WatchRecord previous);
                    _records[movieId] = new WatchRecord(0, previous.DurationSec, previous.LastWatchedUnixSec, true);
                    isChanged = true;
                }
                else
                {
                    isChanged |= _records.Remove(movieId);
                }
            }

            if (isChanged)
            {
                _notifiedId = null;
                _saver.MarkDirty();
                _saver.FlushNow();
                Changed?.Invoke(null);
            }
        }

        // Ids of movies that were really played, newest first. Replaces the content of results, returns its length.
        public int GetRecent(int maxCount, List<string> results)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            _recentBuffer.Clear();
            foreach (KeyValuePair<string, WatchRecord> pair in _records)
            {
                if (pair.Value.LastWatchedUnixSec > 0)
                {
                    _recentBuffer.Add(new KeyValuePair<string, long>(pair.Key, pair.Value.LastWatchedUnixSec));
                }
            }

            _recentBuffer.Sort(CompareRecent);
            for (int index = 0; index < _recentBuffer.Count && index < maxCount; index++)
            {
                results.Add(_recentBuffer[index].Key);
            }

            return results.Count;
        }

        public void Remove(IReadOnlyList<string> movieIds)
        {
            if (movieIds == null)
            {
                return;
            }

            int removedCount = 0;
            string removedId = null;
            for (int index = 0; index < movieIds.Count; index++)
            {
                string movieId = movieIds[index];
                if (!string.IsNullOrEmpty(movieId) && _records.Remove(movieId))
                {
                    removedCount++;
                    removedId = movieId;
                }
            }

            if (removedCount > 0)
            {
                _notifiedId = null;
                _saver.MarkDirty();
                Changed?.Invoke(removedCount == 1 ? removedId : null);
            }
        }

        public void FlushNow()
        {
            _saver.FlushNow();
        }

        internal static void ResetShared()
        {
            _shared = null;
        }

        private static int CompareRecent(KeyValuePair<string, long> left, KeyValuePair<string, long> right)
        {
            int byTime = right.Value.CompareTo(left.Value);
            return byTime != 0 ? byTime : string.CompareOrdinal(left.Key, right.Key);
        }

        private static WatchStatus GetStatus(in WatchRecord record)
        {
            if (record.Completed)
            {
                return WatchStatus.Completed;
            }

            return record.LastPositionSec > ResumeMinSec ? WatchStatus.InProgress : WatchStatus.Unwatched;
        }

        private static double KnownDuration(double reportedSec, in WatchRecord previous)
        {
            return IsFinite(reportedSec) && reportedSec > 0 ? reportedSec : previous.DurationSec;
        }

        private static bool IsNearEnd(double positionSec, double durationSec)
        {
            return durationSec > 0 && positionSec >= durationSec * CompletedFraction;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private void Store(string movieId, in WatchRecord previous, in WatchRecord current)
        {
            _records[movieId] = current;
            _saver.MarkDirty();

            bool isNoticeable = movieId != _notifiedId
                || GetStatus(previous) != GetStatus(current)
                || previous.DurationSec != current.DurationSec
                || Math.Abs(current.LastPositionSec - _notifiedPositionSec) >= NotifyStepSec;
            if (isNoticeable)
            {
                _notifiedId = movieId;
                _notifiedPositionSec = current.LastPositionSec;
                Changed?.Invoke(movieId);
            }
        }

        private void Load(string fullPath)
        {
            if (!JsonFile.TryLoad(fullPath, out Document document) || document.movies == null)
            {
                return;
            }

            foreach (Entry entry in document.movies)
            {
                if (string.IsNullOrEmpty(entry.id))
                {
                    continue;
                }

                double position = IsFinite(entry.lastPositionSec) ? Math.Max(0, entry.lastPositionSec) : 0;
                double duration = IsFinite(entry.durationSec) ? Math.Max(0, entry.durationSec) : 0;
                bool completed = entry.completed || IsNearEnd(position, duration);
                _records[entry.id] = new WatchRecord(position, duration, Math.Max(0, entry.lastWatchedUnixSec), completed);
            }
        }

        private string Serialize()
        {
            _saveBuffer.movies.Clear();
            foreach (KeyValuePair<string, WatchRecord> pair in _records)
            {
                _saveBuffer.movies.Add(new Entry
                {
                    id = pair.Key,
                    lastPositionSec = pair.Value.LastPositionSec,
                    durationSec = pair.Value.DurationSec,
                    lastWatchedUnixSec = pair.Value.LastWatchedUnixSec,
                    completed = pair.Value.Completed,
                });
            }

            return JsonUtility.ToJson(_saveBuffer);
        }
    }
}
