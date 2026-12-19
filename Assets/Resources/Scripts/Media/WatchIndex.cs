using System;
using AmblyoBye.Core;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Watch state of every movie by rank, so that filters, counts and "last played" need no lookups. A change of one movie
    /// updates one element; after a bulk change or a new catalog everything is read again on the next use. Main thread only.
    /// </summary>
    internal sealed class WatchIndex
    {
        private readonly WatchHistoryStore _history;
        private MovieCatalog _catalog = MovieCatalog.Empty;
        private WatchStatus[] _statuses = Array.Empty<WatchStatus>();
        private long[] _lastWatched = Array.Empty<long>();
        private int _recentCount;
        private bool _isOutdated;

        // Completed movies in all folders with a smaller number; the difference of two elements is the sum of a subtree.
        private int[] _completedBefore = { 0, 0 };
        private bool _areSumsOutdated;

        public WatchIndex(WatchHistoryStore history)
        {
            _history = history;
        }

        public WatchStatus[] Statuses
        {
            get
            {
                Refresh();
                return _statuses;
            }
        }

        /// <summary>Seconds since 1970, 0 = never played.</summary>
        public long[] LastWatched
        {
            get
            {
                Refresh();
                return _lastWatched;
            }
        }

        public int RecentCount
        {
            get
            {
                Refresh();
                return _recentCount;
            }
        }

        public void SetCatalog(MovieCatalog catalog)
        {
            _catalog = catalog;
            _isOutdated = true;
        }

        public void OnHistoryChanged(string movieId)
        {
            if (movieId == null)
            {
                _isOutdated = true;
            }
            else if (!_isOutdated && _catalog.TryGetRank(movieId, out int rank))
            {
                Read(rank);
            }
        }

        /// <summary>Completed movies in the folders from first (inclusive) to end (exclusive).</summary>
        public int GetCompletedCount(int firstFolder, int endFolder)
        {
            Refresh();
            if (_areSumsOutdated)
            {
                SumUp();
            }

            return _completedBefore[endFolder] - _completedBefore[firstFolder];
        }

        /// <summary>Rank of the movie that was played last in the folders from first to end, or -1.</summary>
        public int FindLastPlayed(int firstFolder, int endFolder)
        {
            Refresh();
            int[] folders = _catalog.FolderNumbers;
            int found = -1;
            long latest = 0;
            for (int rank = 0; rank < _lastWatched.Length; rank++)
            {
                if (_lastWatched[rank] > latest && folders[rank] >= firstFolder && folders[rank] < endFolder)
                {
                    latest = _lastWatched[rank];
                    found = rank;
                }
            }

            return found;
        }

        private void Refresh()
        {
            if (!_isOutdated)
            {
                return;
            }

            _isOutdated = false;
            _areSumsOutdated = true;
            _recentCount = 0;
            _statuses = new WatchStatus[_catalog.Count];
            _lastWatched = new long[_catalog.Count];
            for (int rank = 0; rank < _catalog.Count; rank++)
            {
                Read(rank);
            }
        }

        private void Read(int rank)
        {
            if (_history == null)
            {
                return;
            }

            string id = _catalog.Entries[rank].Id;
            WatchStatus status = _history.GetStatus(id);
            long lastWatched = Math.Max(0, _history.GetLastWatchedUnixSec(id));
            _areSumsOutdated |= status != _statuses[rank];
            _recentCount += (lastWatched > 0 ? 1 : 0) - (_lastWatched[rank] > 0 ? 1 : 0);
            _statuses[rank] = status;
            _lastWatched[rank] = lastWatched;
        }

        private void SumUp()
        {
            _areSumsOutdated = false;
            int folderCount = _catalog.FolderCount;
            if (_completedBefore.Length != folderCount + 1)
            {
                _completedBefore = new int[folderCount + 1];
            }

            Array.Clear(_completedBefore, 0, _completedBefore.Length);
            for (int rank = 0; rank < _statuses.Length; rank++)
            {
                if (_statuses[rank] == WatchStatus.Completed)
                {
                    _completedBefore[_catalog.FolderNumbers[rank] + 1]++;
                }
            }

            for (int folder = 0; folder < folderCount; folder++)
            {
                _completedBefore[folder + 1] += _completedBefore[folder];
            }
        }
    }
}
