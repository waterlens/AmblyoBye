using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Frames of the movies as covers: made in the background, kept as small JPEG files, and only a few of them in memory.
    /// Main thread only. On other platforms than Android there are no covers, and the views draw their own.
    /// </summary>
    /// <remarks>
    /// The textures belong to the service. When it needs room, it destroys the one that nobody has asked for the longest. So a
    /// view calls <see cref="TryGet"/> or <see cref="Request"/> for everything that is visible whenever that changes.
    /// </remarks>
    public sealed class VideoThumbnailService : IDisposable
    {
        /// <summary>The picture is 16:9, cut from the centre of the frame and never stretched.</summary>
        public const int TextureWidth = 320;

        public const int TextureHeight = 180;

        private const int MaxTextures = 36;

        // A cover that was asked for this recently is on screen.
        private const double VisibleSeconds = 1.0;

        // Decoding a frame keeps several processor cores busy. The pause after it depends on how long it took, which leaves the
        // same share of time to the rest of the app for small and for large movies.
        private const double IdlePauseFactor = 0.5;
        private const double MinIdlePause = 0.05;
        private const double PlaybackPauseFactor = 10.0;
        private const double MinPlaybackPause = 3.0;
        private const double PlaybackStartPause = 8.0;

        // A folder that is full gets room for some more covers at once.
        private const int FreedFiles = 100;

        private const double ReportPause = 10.0;
        private const double LongestFrame = 0.1;

        // Seconds until a movie that failed is tried again. A decoder can be busy for a moment. After that, only the next
        // session tries again, and after CoverFolder.MaxFailedSessions nobody does until the file or the app changes.
        private static readonly double[] RetryPauses = { 3.0, 20.0 };

        private readonly Dictionary<string, Cover> _covers = new Dictionary<string, Cover>(MaxTextures);
        private readonly Dictionary<string, PendingRequest> _requests = new Dictionary<string, PendingRequest>();
        private readonly Dictionary<string, Failure> _failures = new Dictionary<string, Failure>();
        private readonly List<ulong> _removedMovies = new List<ulong>();
        private readonly List<CoverKey> _unwantedFiles = new List<CoverKey>();
        private readonly CoverFolder _folder;

        // Null when there is nothing to do: on other platforms, and after Dispose.
        private CoverWorker _worker;

        // The job that runs, or whose picture waits for room in memory.
        private CoverJob _job;
        private bool _isJobRecorded;

        // By CoverKey.Movie. Null until the folder has been read.
        private Dictionary<ulong, CachedCover> _files;

        // Seconds in frames that were shown. Stands still while the app is paused, so nothing on screen grows old meanwhile.
        private double _now;
        private double _nextCreation;
        private long _requestCount;
        private bool _isMoviePlaying;
        private bool _isStoreErrorLogged;

        // For the log, since the last report.
        private int _madeCovers;
        private int _loadedCovers;
        private double _makingSeconds;
        private double _firstOrder;
        private double _lastCover;
        private double _nextReport;

        public VideoThumbnailService(string cacheDirectory)
        {
            if (Application.platform == RuntimePlatform.Android)
            {
                // Android puts every installation into a folder with a new random name.
                _folder = new CoverFolder(cacheDirectory, Application.dataPath);
                _worker = new CoverWorker(_folder);
            }
        }

        /// <summary>A cover was loaded; the argument is the id of the movie.</summary>
        public event Action<string> Ready;

        /// <summary>While a movie plays, covers are made with long pauses, so that playback never stutters.</summary>
        public bool IsMoviePlaying
        {
            get => _isMoviePlaying;
            set
            {
                if (_isMoviePlaying == value)
                {
                    return;
                }

                _isMoviePlaying = value;
                if (value)
                {
                    // Nothing disturbs the start of a movie.
                    _nextCreation = _now + PlaybackStartPause;
                    if (_job != null)
                    {
                        _job.IsMoviePlaying = true;
                        _job.IsCancelled = true;
                    }

                    return;
                }

                _nextCreation = _now;
                foreach (Failure failure in _failures.Values)
                {
                    if (failure.IsFromPlayback)
                    {
                        failure.Attempts = 0;
                        failure.NextAttempt = _now;
                    }
                }
            }
        }

        /// <summary>Returns loaded covers only, and keeps them in memory for at least one more second.</summary>
        public bool TryGet(MovieEntry entry, out Texture2D texture)
        {
            texture = null;
            if (entry == null)
            {
                return false;
            }

            if (_covers.TryGetValue(entry.Id, out Cover cover) && IsSameFile(cover.Movie, entry))
            {
                cover.LastUsed = _now;
                texture = cover.Texture;
                return true;
            }

            if (_requests.TryGetValue(entry.Id, out PendingRequest request))
            {
                // Still on screen, so it stays ahead of everything that was scrolled away.
                request.LastWanted = _now;
                _requests[entry.Id] = request;
            }

            return false;
        }

        /// <summary>
        /// Orders a cover; <see cref="Ready"/> tells when it is there. Orders of the latest frame come first, and those of one
        /// frame in the order of the calls. Asking again is cheap and moves an order to the latest frame.
        /// </summary>
        public void Request(MovieEntry entry)
        {
            if (_worker == null || entry == null || TryGet(entry, out _))
            {
                return;
            }

            if (_requests.TryGetValue(entry.Id, out PendingRequest pending) && IsSameFile(pending.Movie, entry))
            {
                return;
            }

            CoverKey key = CoverKey.Create(entry.Id, entry.FileSizeBytes, entry.LastWriteUtcTicks);
            _requests[entry.Id] = new PendingRequest { Movie = entry, Key = key, LastWanted = _now, Number = _requestCount++ };
            if (_job != null && _job.Key.Equals(key))
            {
                // Cleared a moment ago and wanted again.
                _job.IsCancelled = false;
            }
        }

        /// <summary>Forgets all orders. For a view that moved to another place.</summary>
        public void ClearRequests()
        {
            _requests.Clear();
            if (_job != null)
            {
                _job.IsCancelled = true;
            }
        }

        /// <summary>Forgets deleted movies and deletes their covers.</summary>
        public void Remove(IReadOnlyList<string> movieIds)
        {
            if (_worker == null || movieIds == null)
            {
                return;
            }

            foreach (string movieId in movieIds)
            {
                if (_covers.TryGetValue(movieId, out Cover cover))
                {
                    Unload(cover);
                }

                if (_failures.TryGetValue(movieId, out Failure failure))
                {
                    _unwantedFiles.Add(failure.Key);
                    _failures.Remove(movieId);
                }

                _requests.Remove(movieId);
                _removedMovies.Add(CoverKey.HashId(movieId));
                if (_job?.Movie != null && _job.Movie.Id == movieId)
                {
                    _job.IsRemoved = true;
                    _job.IsCancelled = true;
                }
            }
        }

        /// <summary>Once per frame. Loads at most one texture.</summary>
        public void Update()
        {
            if (_worker == null)
            {
                return;
            }

            _now += Math.Min(Time.unscaledDeltaTime, LongestFrame);
            if (_job == null || TryFinishJob())
            {
                StartNextJob();
            }
        }

        public void Dispose()
        {
            if (_worker == null)
            {
                return;
            }

            // Covers of deleted movies do not wait for the next session.
            if (_files != null)
            {
                CollectFilesOfRemovedMovies();
                _unwantedFiles.ForEach(_folder.Delete);
            }

            _worker.Dispose();
            _worker = null;
            _job = null;
            _requests.Clear();
            foreach (Cover cover in _covers.Values)
            {
                UnityEngine.Object.Destroy(cover.Texture);
            }

            _covers.Clear();
            Ready = null;
        }

        // ------------------------------------------------------------------------------------------------ jobs

        private void StartNextJob()
        {
            // A listener of Ready can have disposed the service.
            if (_worker == null)
            {
                return;
            }

            if (_files == null)
            {
                Start(new CoverJob { Task = CoverTask.OpenFolder });
                return;
            }

            CollectFilesOfRemovedMovies();
            if (_unwantedFiles.Count > 0)
            {
                Start(new CoverJob { Task = CoverTask.Delete, Files = new List<CoverKey>(_unwantedFiles) });
                _unwantedFiles.Clear();
                return;
            }

            if (TryPickRequest(out PendingRequest request, out CachedCover file))
            {
                if (_madeCovers + _loadedCovers == 0)
                {
                    _firstOrder = _now;
                }

                Start(new CoverJob
                {
                    Task = file.HasPicture ? CoverTask.Load : CoverTask.Create,
                    Movie = request.Movie,
                    Key = request.Key,
                    FailedSessions = file.FailedSessions,
                    IsMoviePlaying = _isMoviePlaying,
                });
            }
            else if (_madeCovers + _loadedCovers > 0 && _now >= _nextCreation && _now >= _nextReport)
            {
                Report();
            }
        }

        private void Start(CoverJob job)
        {
            _job = job;
            _isJobRecorded = false;
            _worker.Start(job);
        }

        // Covers from the folder take a few milliseconds and go first. New ones wait until the pause is over.
        private bool TryPickRequest(out PendingRequest best, out CachedCover bestFile)
        {
            best = default;
            bestFile = default;
            foreach (PendingRequest request in _requests.Values)
            {
                if (!_files.TryGetValue(request.Key.Movie, out CachedCover file) || !file.Key.Equals(request.Key))
                {
                    file = default;
                }

                if ((file.HasPicture || CanCreate(request, file)) &&
                    (best.Movie == null || IsMoreUrgent(request, file, best, bestFile)))
                {
                    best = request;
                    bestFile = file;
                }
            }

            return best.Movie != null;
        }

        private bool CanCreate(PendingRequest request, CachedCover file)
        {
            return _now >= _nextCreation && file.FailedSessions < CoverFolder.MaxFailedSessions &&
                (!_failures.TryGetValue(request.Movie.Id, out Failure failure) || !failure.Key.Equals(request.Key) || _now >= failure.NextAttempt);
        }

        private static bool IsMoreUrgent(PendingRequest a, CachedCover fileOfA, PendingRequest b, CachedCover fileOfB)
        {
            if (fileOfA.HasPicture != fileOfB.HasPicture)
            {
                return fileOfA.HasPicture;
            }

            return a.LastWanted != b.LastWanted ? a.LastWanted > b.LastWanted : a.Number < b.Number;
        }

        // False while the job runs, and while its cover waits for room.
        private bool TryFinishJob()
        {
            CoverJob job = _job;
            if (!_isJobRecorded)
            {
                if (!_worker.IsFinished(job))
                {
                    return false;
                }

                _isJobRecorded = true;
                Record(job);
            }

            bool isWanted = job.Movie != null && job.Outcome == CoverOutcome.Done &&
                _requests.TryGetValue(job.Movie.Id, out PendingRequest request) && request.Key.Equals(job.Key);
            bool isOutdated = false;
            if (isWanted && !TryMakeRoom(_requests[job.Movie.Id], out isOutdated))
            {
                return false;
            }

            _job = null;
            if (isWanted)
            {
                _requests.Remove(job.Movie.Id);
                if (!isOutdated)
                {
                    Show(job.Movie);
                }
            }

            return true;
        }

        private void Record(CoverJob job)
        {
            if (job.Outcome == CoverOutcome.Unavailable)
            {
                Debug.LogWarning("[VideoThumbnailService] There are no covers in this session: " + job.Error);
                Dispose();
            }
            else if (job.Task == CoverTask.OpenFolder)
            {
                _files = job.Content ?? new Dictionary<ulong, CachedCover>();
                Debug.Log("[VideoThumbnailService] " + _files.Count + " movies in the cover folder, read in " + ToMilliseconds(job.Seconds));
                LogStoreError(_folder.Error);
            }
            else if (job.Task == CoverTask.Load)
            {
                if (job.Outcome == CoverOutcome.Done)
                {
                    _loadedCovers++;
                    return;
                }

                // The order is still there and leads to a new cover.
                _files.Remove(job.Key.Movie);
                Debug.LogWarning("[VideoThumbnailService] The stored cover of movie " + job.Key.MovieName + " is made again: " + job.Error);
            }
            else if (job.Task == CoverTask.Create)
            {
                RecordCreation(job);
            }
        }

        private void RecordCreation(CoverJob job)
        {
            double pause = _isMoviePlaying
                ? Math.Max(MinPlaybackPause, PlaybackPauseFactor * job.Seconds)
                : Math.Max(MinIdlePause, IdlePauseFactor * job.Seconds);
            _nextCreation = Math.Max(_nextCreation, _now + pause);

            if (job.IsRemoved)
            {
                _unwantedFiles.Add(job.Key);
            }
            else if (job.Outcome == CoverOutcome.Done)
            {
                _madeCovers++;
                _makingSeconds += job.Seconds;
                _failures.Remove(job.Movie.Id);
                LogStoreError(job.StoreError);
                if (job.IsStored)
                {
                    Register(new CachedCover { Key = job.Key, HasPicture = true, WrittenUtcTicks = DateTime.UtcNow.Ticks });
                }
            }
            else if (job.Outcome != CoverOutcome.Stopped)
            {
                RecordFailure(job);
            }
        }

        // The order stays: this class tries again by itself, a view asks only once.
        private void RecordFailure(CoverJob job)
        {
            string movieId = job.Movie.Id;
            if (!_failures.TryGetValue(movieId, out Failure failure) || !failure.Key.Equals(job.Key))
            {
                failure = new Failure { Key = job.Key };
                _failures[movieId] = failure;
            }

            bool isLast = failure.Attempts >= RetryPauses.Length;
            failure.NextAttempt = isLast ? double.PositiveInfinity : _now + RetryPauses[failure.Attempts];
            failure.IsFromPlayback = job.IsMoviePlaying;
            failure.Attempts++;

            // The name of a movie is private and does not belong into a log; error texts of Android contain the path.
            string reason = job.Error?.Replace(job.Movie.FullPath, "the file");
            Debug.LogWarning("[VideoThumbnailService] No cover for movie " + job.Key.MovieName + ", attempt " + failure.Attempts + " of " +
                (RetryPauses.Length + 1) + " in this session: " + reason);
        }

        // ------------------------------------------------------------------------------------------------ files

        private void Register(CachedCover file)
        {
            if (_files.TryGetValue(file.Key.Movie, out CachedCover old) && !old.Key.Equals(file.Key))
            {
                // The movie was replaced.
                _unwantedFiles.Add(old.Key);
            }

            _files[file.Key.Movie] = file;
            if (_files.Count > CoverFolder.MaxFiles)
            {
                foreach (CachedCover oldest in CoverFolder.TakeOldest(_files, _files.Count - CoverFolder.MaxFiles + FreedFiles))
                {
                    _unwantedFiles.Add(oldest.Key);
                }
            }
        }

        private void CollectFilesOfRemovedMovies()
        {
            foreach (ulong movie in _removedMovies)
            {
                if (_files.TryGetValue(movie, out CachedCover file))
                {
                    _files.Remove(movie);
                    _unwantedFiles.Add(file.Key);
                }
            }

            _removedMovies.Clear();
        }

        // A new scan creates new entries, so only size and write time tell whether a file has changed.
        private static bool IsSameFile(MovieEntry a, MovieEntry b)
        {
            return ReferenceEquals(a, b) || (a.FileSizeBytes == b.FileSizeBytes && a.LastWriteUtcTicks == b.LastWriteUtcTicks);
        }

        // ------------------------------------------------------------------------------------------------ textures

        // False when every texture is on screen. An order that is older than everything in memory is outdated: its cover stays
        // in the folder and replaces nothing.
        private bool TryMakeRoom(PendingRequest request, out bool isOutdated)
        {
            isOutdated = false;
            if (_covers.Count < MaxTextures || _covers.ContainsKey(request.Movie.Id))
            {
                return true;
            }

            Cover oldest = null;
            foreach (Cover cover in _covers.Values)
            {
                if (oldest == null || cover.LastUsed < oldest.LastUsed)
                {
                    oldest = cover;
                }
            }

            if (request.LastWanted < oldest.LastUsed)
            {
                isOutdated = true;
                return true;
            }

            if (_now - oldest.LastUsed < VisibleSeconds)
            {
                return false;
            }

            Unload(oldest);
            return true;
        }

        private void Show(MovieEntry movie)
        {
            if (_covers.TryGetValue(movie.Id, out Cover old))
            {
                Unload(old);
            }

            var texture = new Texture2D(TextureWidth, TextureHeight, TextureFormat.RGBA32, CoverImage.MipCount, false, true)
            {
                name = "Cover",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            texture.LoadRawTextureData(_worker.Pixels);
            texture.Apply(false, true);
            _covers.Add(movie.Id, new Cover { Movie = movie, Texture = texture, LastUsed = _now });
            _lastCover = _now;
            SafeEvent.Raise(Ready, movie.Id);
        }

        private void Unload(Cover cover)
        {
            _covers.Remove(cover.Movie.Id);
            UnityEngine.Object.Destroy(cover.Texture);
        }

        // ------------------------------------------------------------------------------------------------ log

        private void LogStoreError(string error)
        {
            if (error != null && !_isStoreErrorLogged)
            {
                _isStoreErrorLogged = true;
                Debug.LogWarning("[VideoThumbnailService] Covers cannot be stored and are made again in every session: " + error);
            }
        }

        // When all orders are done.
        private void Report()
        {
            double seconds = Math.Max(0.0, _lastCover - _firstOrder);
            Debug.Log("[VideoThumbnailService] " + (_madeCovers + _loadedCovers) + " covers in " +
                seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s: " + _madeCovers + " new" +
                (_madeCovers > 0 ? " (" + ToMilliseconds(_makingSeconds / _madeCovers) + " each), " : ", ") + _loadedCovers +
                " from the folder. Movies that failed in this session: " + _failures.Count + ", in the folder: " + _files.Count);
            _madeCovers = 0;
            _loadedCovers = 0;
            _makingSeconds = 0.0;
            _nextReport = _now + ReportPause;
        }

        private static string ToMilliseconds(double seconds)
        {
            return Math.Round(seconds * 1000.0) + " ms";
        }

        private sealed class Cover
        {
            public MovieEntry Movie;
            public Texture2D Texture;
            public double LastUsed;
        }

        private sealed class Failure
        {
            public CoverKey Key;
            public int Attempts;
            public double NextAttempt;
            public bool IsFromPlayback;
        }

        private struct PendingRequest
        {
            public MovieEntry Movie;
            public CoverKey Key;
            public double LastWanted;
            public long Number;
        }
    }
}
