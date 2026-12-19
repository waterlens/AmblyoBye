using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// The movie library. Public members belong to the main thread; every file access runs on one worker at a time and its
    /// result is published by <see cref="Update"/>.
    /// </summary>
    /// <remarks>
    /// The worker owns the authoritative catalog and processes deletes and added files strictly in order. They interrupt a
    /// running scan, which starts over afterwards. A scan can therefore never publish what it saw before a file was deleted
    /// or added, and needs no reconciliation.
    /// </remarks>
    public sealed class MediaLibraryService : IDisposable
    {
        private static readonly char[] PathSeparators = { '/', System.IO.Path.DirectorySeparatorChar };

        private readonly string _cacheFilePath;
        private readonly WatchHistoryStore _history;
        private readonly FavoritesStore _favorites;
        private readonly LibraryQuery _query = new LibraryQuery();
        private readonly WatchIndex _watch;

        // Main thread.
        private MovieCatalog _catalog = MovieCatalog.Empty;
        private int _favoriteCount;
        private bool _isFavoriteCountOutdated;
        private bool _isInitialized;
        private int _requestedScans;
        private int _finishedScans;
        private int _pendingDeletes;

        // Shared, guarded by _gate. The volatile flags are also read without it.
        private readonly object _gate = new object();
        private readonly Queue<Action> _work = new Queue<Action>();
        private readonly Queue<Publication> _publications = new Queue<Publication>();
        private int _wantedScan;
        private bool _isWorkerRunning;
        private volatile bool _hasPublications;
        private volatile bool _interruptScan;
        private volatile bool _isDisposed;

        // Worker. Only one worker runs at a time and _gate hands the state over.
        private MovieCatalog _model = MovieCatalog.Empty;
        private bool _isModelLoaded;
        private int _completedScan;
        private bool _isCacheDamaged;
        private bool _isCacheOutdated;

        private sealed class Publication
        {
            public MovieCatalog Catalog;
            public bool IsScan;
            public int FinishedScans;
            public string Error;
            public bool IsDelete;
            public List<string> DeletedIds;
            public DeleteResult DeleteResult;
            public Action<DeleteResult> OnDeleted;
        }

        public MediaLibraryService(string moviesRoot, string cacheFilePath, WatchHistoryStore history, FavoritesStore favorites)
        {
            MoviesRoot = MovieFiles.GetCanonicalRoot(moviesRoot);
            _cacheFilePath = cacheFilePath;
            _history = history;
            _favorites = favorites;
            _watch = new WatchIndex(history);
            if (history != null)
            {
                history.Changed += _watch.OnHistoryChanged;
            }

            if (favorites != null)
            {
                favorites.Changed += OnFavoritesChanged;
            }
        }

        public string MoviesRoot { get; }

        public int Count => _catalog.Count;

        /// <summary>False until the cache or the first scan has been published; shows "loading" instead of "empty".</summary>
        public bool HasLoaded { get; private set; }

        public bool IsScanning => _finishedScans < _requestedScans;

        public bool IsDeleting => _pendingDeletes > 0;

        /// <summary>Why the last scan failed or was incomplete, in English; null when it succeeded.</summary>
        public string LastError { get; private set; }

        /// <summary>
        /// Every folder that holds movies, directly or below it, in pre-order and natural order. Depth 0 is directly below the
        /// root; the root itself is not listed.
        /// </summary>
        public IReadOnlyList<LibraryFolder> Folders => _catalog.Folders;

        public static string SupportedExtensionsText => MovieFiles.SupportedExtensionsText;

        public event Action Changed;
        public event Action StateChanged;
        public event Action<MovieEntry> Deleting;

        /// <summary>Loads the cache of the last session, then scans. Returns at once.</summary>
        public void Initialize()
        {
            if (_isInitialized || _isDisposed)
            {
                return;
            }

            _isInitialized = true;
            Enqueue(LoadCache);
            Refresh();
        }

        /// <summary>Scans the movies folder. Files added after a running scan has started are found as well.</summary>
        public void Refresh()
        {
            if (_isDisposed)
            {
                return;
            }

            bool wasScanning = IsScanning;
            _requestedScans++;
            lock (_gate)
            {
                _wantedScan = _requestedScans;
                StartWorker();
            }

            if (!wasScanning)
            {
                Raise(StateChanged);
            }
        }

        /// <summary>Publishes finished work. Costs one field read when there is none.</summary>
        public void Update()
        {
            while (_hasPublications && !_isDisposed)
            {
                Publication publication;
                lock (_gate)
                {
                    publication = _publications.Dequeue();
                    _hasPublications = _publications.Count > 0;
                }

                Publish(publication);
            }
        }

        public bool TryGet(string id, out MovieEntry entry)
        {
            entry = null;
            return id != null && _catalog.TryGet(id, out entry);
        }

        /// <summary>
        /// Replaces the content of <paramref name="results"/> with the matching movies and returns their number. The order is
        /// total: equal names are ordered by folder, equal dates and sizes by name. An unknown folder matches nothing.
        /// </summary>
        public int Query(in MovieQuery query, List<MovieEntry> results)
        {
            return _query.Run(_catalog, query, _watch, _favorites, results);
        }

        /// <summary>Favourites that exist in the library.</summary>
        public int FavoriteCount
        {
            get
            {
                if (_isFavoriteCountOutdated)
                {
                    _isFavoriteCountOutdated = false;
                    _favoriteCount = 0;
                    if (_favorites != null && _favorites.Count > 0)
                    {
                        foreach (MovieEntry entry in _catalog.Entries)
                        {
                            _favoriteCount += _favorites.Contains(entry.Id) ? 1 : 0;
                        }
                    }
                }

                return _favoriteCount;
            }
        }

        /// <summary>Movies of the library that were played at least once.</summary>
        public int RecentCount => _watch.RecentCount;

        /// <summary>Completed movies, selected like <see cref="MovieQuery.Folder"/>: null is the whole library.</summary>
        public int GetWatchedCount(string folder)
        {
            return _catalog.TryGetFolderRange(folder, out int first, out int end) ? _watch.GetCompletedCount(first, end) : 0;
        }

        /// <summary>The movie after (+1) or before (-1) this one in the same folder, in natural order.</summary>
        public bool TryGetNeighbor(string id, int direction, out MovieEntry entry)
        {
            entry = null;
            if (id != null && direction != 0 && _catalog.TryGetRank(id, out int rank))
            {
                entry = _catalog.GetNeighbor(rank, Math.Sign(direction));
            }

            return entry != null;
        }

        /// <summary>The most recently played movie that still exists.</summary>
        public bool TryGetContinueWatching(out ContinueWatchingInfo info)
        {
            info = default;
            int rank = _watch.FindLastPlayed(0, _catalog.FolderCount);
            if (rank < 0)
            {
                return false;
            }

            MovieEntry movie = _catalog.Entries[rank];
            _history.TryGet(movie.Id, out WatchRecord record);
            info = new ContinueWatchingInfo(movie, record, _catalog.GetNeighbor(rank, 1));
            return true;
        }

        /// <summary>
        /// The movie to focus in a folder: the one played last, or its successor when it is completed. False when nothing in the
        /// folder was played yet.
        /// </summary>
        public bool TryGetUpNext(string folder, out MovieEntry entry)
        {
            entry = null;
            int rank = _catalog.TryGetFolderRange(folder, out int first, out int end) ? _watch.FindLastPlayed(first, end) : -1;
            if (rank < 0)
            {
                return false;
            }

            entry = _catalog.Entries[rank];
            if (_watch.Statuses[rank] == WatchStatus.Completed)
            {
                entry = _catalog.GetNeighbor(rank, 1) ?? entry;
            }

            return true;
        }

        /// <summary>True for a visible file with a supported extension. Looks at the name only.</summary>
        public static bool IsSupportedMovie(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            int nameStart = path.LastIndexOfAny(PathSeparators) + 1;
            return MovieFiles.GetSupportedExtension(path.AsSpan(nameStart)) != null;
        }

        /// <summary>
        /// Deletes exactly the movies with these ids. <see cref="Deleting"/> is raised for each of them before this method
        /// returns and before any file is touched; <paramref name="onCompleted"/> follows in a later <see cref="Update"/>.
        /// Their watch history and favourite marks are removed as well.
        /// </summary>
        public void DeleteMovies(IReadOnlyList<string> ids, Action<DeleteResult> onCompleted = null)
        {
            if (_isDisposed)
            {
                return;
            }

            var targets = new List<MovieEntry>();
            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            int unknownCount = 0;
            string firstError = null;
            for (int i = 0; ids != null && i < ids.Count; i++)
            {
                string id = ids[i];
                if (!uniqueIds.Add(id ?? string.Empty))
                {
                    continue;
                }

                if (TryGet(id, out MovieEntry entry))
                {
                    targets.Add(entry);
                }
                else
                {
                    unknownCount++;
                    firstError ??= id + ": not in the library";
                }
            }

            foreach (MovieEntry target in targets)
            {
                Raise(Deleting, target);
            }

            bool wasDeleting = IsDeleting;
            _pendingDeletes++;
            Enqueue(() => Delete(targets, unknownCount, firstError, onCompleted));
            if (!wasDeleting)
            {
                Raise(StateChanged);
            }
        }

        /// <summary>Adds or updates a single file without a scan, for example after a bundled movie was installed.</summary>
        public void NotifyFileAdded(string fullPath)
        {
            if (!_isDisposed && !string.IsNullOrEmpty(fullPath))
            {
                Enqueue(() => AddFile(fullPath));
            }
        }

        /// <summary>
        /// Stops all work without waiting for it. A delete finishes the file it is working on and skips the rest; no event or
        /// callback is raised any more.
        /// </summary>
        public void Dispose()
        {
            _isDisposed = true;
            _interruptScan = true;
            if (_history != null)
            {
                _history.Changed -= _watch.OnHistoryChanged;
            }

            if (_favorites != null)
            {
                _favorites.Changed -= OnFavoritesChanged;
            }

            lock (_gate)
            {
                _work.Clear();
                _publications.Clear();
                _hasPublications = false;
            }
        }

        // ------------------------------------------------------------------ main thread

        private void Publish(Publication publication)
        {
            bool wasScanning = IsScanning;
            bool wasDeleting = IsDeleting;
            bool hadLoaded = HasLoaded;
            string previousError = LastError;

            if (publication.Catalog != null)
            {
                _catalog = publication.Catalog;
                _watch.SetCatalog(_catalog);
                _isFavoriteCountOutdated = true;
                HasLoaded = true;
            }

            if (publication.IsScan)
            {
                HasLoaded = true;
                _finishedScans = publication.FinishedScans;
                LastError = publication.Error;
            }

            if (publication.IsDelete)
            {
                _pendingDeletes--;
                if (publication.DeletedIds.Count > 0)
                {
                    _history?.Remove(publication.DeletedIds);
                    _favorites?.Remove(publication.DeletedIds);
                }
            }

            if (publication.Catalog != null)
            {
                Raise(Changed);
            }

            if (wasScanning != IsScanning || wasDeleting != IsDeleting || hadLoaded != HasLoaded || previousError != LastError)
            {
                Raise(StateChanged);
            }

            if (publication.IsDelete)
            {
                Raise(publication.OnDeleted, publication.DeleteResult);
            }
        }

        private void OnFavoritesChanged(string movieId)
        {
            _isFavoriteCountOutdated = true;
        }

        private void Raise(Action handlers)
        {
            if (!_isDisposed)
            {
                SafeEvent.Raise(handlers);
            }
        }

        private void Raise<T>(Action<T> handlers, T argument)
        {
            if (!_isDisposed)
            {
                SafeEvent.Raise(handlers, argument);
            }
        }

        // ------------------------------------------------------------------ worker

        private void Enqueue(Action work)
        {
            lock (_gate)
            {
                if (_isDisposed)
                {
                    return;
                }

                _work.Enqueue(work);
                _interruptScan = true;
                StartWorker();
            }
        }

        private void StartWorker()
        {
            if (!_isWorkerRunning && !_isDisposed)
            {
                _isWorkerRunning = true;
                Task.Run(RunWorker);
            }
        }

        // Order: deletes and added files, then the cache file, then a scan.
        private void RunWorker()
        {
            while (true)
            {
                Action work;
                lock (_gate)
                {
                    if (_isDisposed)
                    {
                        _isWorkerRunning = false;
                        return;
                    }

                    if (_work.Count > 0)
                    {
                        work = _work.Dequeue();
                    }
                    else if (_isCacheOutdated)
                    {
                        work = SaveCache;
                    }
                    else if (_completedScan < _wantedScan)
                    {
                        int version = _wantedScan;
                        _interruptScan = false;
                        work = () => Scan(version);
                    }
                    else
                    {
                        _isWorkerRunning = false;
                        return;
                    }
                }

                try
                {
                    work();
                }
                catch (Exception exception)
                {
                    // Every job handles its expected errors itself; this keeps the library alive after a bug.
                    Debug.LogException(exception);
                }
            }
        }

        private void Post(Publication publication)
        {
            lock (_gate)
            {
                if (!_isDisposed)
                {
                    _publications.Enqueue(publication);
                    _hasPublications = true;
                }
            }
        }

        private void LoadCache()
        {
            List<MovieEntry> entries = MovieCatalogCache.Load(_cacheFilePath, MoviesRoot);
            _isCacheDamaged = entries == null;

            // An empty list is not published: the scan decides whether the library really is empty.
            if (entries != null && entries.Count > 0)
            {
                _model = MovieCatalog.Build(entries, false);
                _isModelLoaded = true;
                Post(new Publication { Catalog = _model });
            }
        }

        private void SaveCache()
        {
            // Not retried: the next change or the next session writes it again.
            _isCacheOutdated = false;
            MovieCatalogCache.Save(_cacheFilePath, MoviesRoot, _model);
        }

        private void Scan(int version)
        {
            var publication = new Publication { IsScan = true, FinishedScans = version };
            try
            {
                MovieFiles.ScanResult result = MovieFiles.Scan(MoviesRoot, _model, () => _interruptScan);
                if (result.WasInterrupted)
                {
                    return;
                }

                publication.Error = result.Error;

                // An unreadable folder says nothing about its content: keep showing what is known.
                if (!result.IsUnreadable)
                {
                    _isModelLoaded = true;
                    _isCacheOutdated = _isCacheDamaged;
                    _isCacheDamaged = false;
                    if (result.HasNewEntries || result.Entries.Count != _model.Count)
                    {
                        _model = MovieCatalog.Build(result.Entries, false);
                        _isCacheOutdated = true;
                        publication.Catalog = _model;
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                publication.Error = exception.Message;
            }

            _completedScan = version;
            Post(publication);
        }

        private void Delete(List<MovieEntry> targets, int failedCount, string firstError, Action<DeleteResult> onCompleted)
        {
            var publication = new Publication { IsDelete = true, DeletedIds = new List<string>(), OnDeleted = onCompleted };
            var deletedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (MovieEntry target in targets)
            {
                if (_isDisposed)
                {
                    return;
                }

                string error;
                try
                {
                    if (MovieFiles.TryDelete(MoviesRoot, target, out error))
                    {
                        deletedIds.Add(target.Id);
                        publication.DeletedIds.Add(target.Id);
                        continue;
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    error = exception.Message;
                }

                failedCount++;
                firstError ??= error;
            }

            publication.DeleteResult = new DeleteResult(deletedIds.Count, failedCount, firstError);
            try
            {
                var remaining = new List<MovieEntry>(_model.Count);
                foreach (MovieEntry entry in _model.Entries)
                {
                    if (!deletedIds.Contains(entry.Id))
                    {
                        remaining.Add(entry);
                    }
                }

                if (remaining.Count != _model.Count)
                {
                    _model = MovieCatalog.Build(remaining, true);
                    _isCacheOutdated = true;
                    publication.Catalog = _model;
                }
            }
            finally
            {
                // Must always arrive: IsDeleting and the caller wait for it.
                Post(publication);
            }
        }

        private void AddFile(string fullPath)
        {
            if (!_isModelLoaded)
            {
                // The first scan is still to come and will find the file.
                return;
            }

            if (!MovieFiles.TryDescribe(MoviesRoot, fullPath, out MovieEntry added, out string error))
            {
                Debug.LogWarning("[MediaLibraryService] Not added to the library: " + fullPath + " (" + error + ")");
                return;
            }

            var entries = new List<MovieEntry>(_model.Count + 1);
            foreach (MovieEntry entry in _model.Entries)
            {
                if (entry.Id != added.Id)
                {
                    entries.Add(entry);
                }
            }

            entries.Add(added);
            _model = MovieCatalog.Build(entries, false);
            _isCacheOutdated = true;
            Post(new Publication { Catalog = _model });
        }
    }
}
