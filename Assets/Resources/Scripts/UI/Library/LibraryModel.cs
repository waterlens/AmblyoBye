using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using AmblyoBye.Media;

namespace AmblyoBye.UI
{
    internal enum LibraryPlace
    {
        All = 0,
        Recent = 1,
        Favorites = 2,
        Folder = 3
    }

    /// <summary>What the browser shows: a collection, or one folder with everything below it. The default is the whole library.</summary>
    internal readonly struct LibraryScope : IEquatable<LibraryScope>
    {
        public readonly LibraryPlace Place;

        /// <summary>Null unless the place is a folder. Empty stands for the files that lie directly in the root.</summary>
        public readonly string Folder;

        public LibraryScope(LibraryPlace place)
        {
            Place = place;
            Folder = null;
        }

        public LibraryScope(string folder)
        {
            Place = LibraryPlace.Folder;
            Folder = folder ?? string.Empty;
        }

        public bool Equals(LibraryScope other)
        {
            return Place == other.Place && string.Equals(Folder, other.Folder, StringComparison.Ordinal);
        }
    }

    internal enum HeroKind
    {
        /// <summary>Nothing was played yet, so there is nothing to continue with.</summary>
        None = 0,

        /// <summary>The catalogue is still being read, but there is a history: the card keeps its place.</summary>
        Loading = 1,
        Playing = 2,
        Paused = 3,
        Resume = 4,

        /// <summary>The last movie is finished, this is the one after it.</summary>
        UpNext = 5,

        /// <summary>The last movie is finished and nothing follows.</summary>
        Finished = 6
    }

    internal struct HeroState
    {
        public HeroKind Kind;
        public MovieEntry Movie;

        /// <summary>Target of the second button, or null.</summary>
        public MovieEntry Next;
        public WatchStatus Status;
        public double PositionSec;
        public double DurationSec;
    }

    /// <summary>One line of the folder list.</summary>
    internal sealed class LibraryFolderItem
    {
        public string Path;
        public string Label;

        /// <summary>Row of the folder around this one, or -1.</summary>
        public int Parent = -1;

        /// <summary>0 at the left edge, 1 for the seasons of a series.</summary>
        public int Level;
        public int Total;
        public int Watched;
        public string CountText;
    }

    /// <summary>State and decisions of the library page, without any graphics.</summary>
    internal sealed class LibraryModel
    {
        private readonly MediaLibraryService _library;
        private readonly WatchHistoryStore _history;
        private readonly FavoritesStore _favorites;
        private readonly MoviePlaybackController _playback;
        private readonly List<MovieEntry> _results = new List<MovieEntry>();
        private readonly List<MovieEntry> _scratch = new List<MovieEntry>();
        private readonly List<string> _recentScratch = new List<string>();
        private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.Ordinal);
        private readonly Predicate<MovieEntry> _hasOtherInitial;
        private string _successorOf;
        private MovieEntry _successor;

        public LibraryModel(AppServices services)
        {
            _library = services.Library;
            _history = services.History;
            _favorites = services.Favorites;
            _playback = services.Playback;
            _hasOtherInitial = movie => movie.Initial != Initial;
        }

        public LibraryScope Scope { get; set; }

        public WatchFilter Watch { get; set; }

        public InitialBucket Initial { get; set; }

        public string Search { get; set; } = string.Empty;

        public MovieSort Sort { get; set; }

        public bool IsSelecting { get; private set; }

        public IReadOnlyList<MovieEntry> Results => _results;

        /// <summary>One bit per <see cref="InitialBucket"/> that has movies under the other filters.</summary>
        public int AvailableInitials { get; private set; }

        /// <summary>The movie to continue with in this scope, or null. It may be missing in the result.</summary>
        public string FocusId { get; private set; }

        /// <summary>-1 when the result does not contain it.</summary>
        public int FocusIndex { get; private set; } = -1;

        public int SelectedCount => _selected.Count;

        public bool IsLoaded => _library == null || _library.HasLoaded;

        public int TotalCount => _library != null ? _library.Count : 0;

        public int RecentCount => _library != null ? _library.RecentCount : 0;

        public int FavoriteCount => _library != null ? _library.FavoriteCount : 0;

        /// <summary>True when a change of the watch history can add, remove or move entries of the result.</summary>
        public bool DependsOnHistory => Watch != WatchFilter.All || Scope.Place == LibraryPlace.Recent || Sort == MovieSort.Recent;

        // ------------------------------------------------------------------ result

        public void RunQuery()
        {
            _results.Clear();
            if (_library != null)
            {
                var query = new MovieQuery
                {
                    Folder = Scope.Folder,
                    Collection = Scope.Place == LibraryPlace.Recent ? LibraryCollection.Recent
                        : Scope.Place == LibraryPlace.Favorites ? LibraryCollection.Favorites
                        : LibraryCollection.All,
                    Watch = Watch,
                    Search = Search,
                    Sort = Sort
                };
                _library.Query(query, _results);
            }

            // The letters are applied here: one pass tells which of them exist, instead of eight queries.
            int available = 1 << (int)InitialBucket.All;
            for (int i = 0; i < _results.Count; i++)
            {
                available |= 1 << (int)_results[i].Initial;
            }

            AvailableInitials = available;
            if ((available & (1 << (int)Initial)) == 0)
            {
                Initial = InitialBucket.All;
            }

            if (Initial != InitialBucket.All)
            {
                _results.RemoveAll(_hasOtherInitial);
            }

            DropHiddenSelection();
            UpdateFocus();
        }

        /// <summary>Returns true when another movie became the one to continue with.</summary>
        public bool UpdateFocus()
        {
            string before = FocusId;
            MovieEntry movie = FindLastPlayed();
            if (movie != null && _history.GetStatus(movie.Id) == WatchStatus.Completed)
            {
                // The same rule as for the card on top: after the last episode of a season comes the next season.
                MovieEntry next = FindSuccessor(movie);
                movie = next != null && IsInScope(next) ? next : movie;
            }

            FocusId = movie?.Id;
            FocusIndex = IndexOf(FocusId);
            return before != FocusId;
        }

        public int IndexOf(string movieId)
        {
            for (int i = 0; movieId != null && i < _results.Count; i++)
            {
                if (_results[i].Id == movieId)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Hits of the current search in the whole library, whatever folder and filter are chosen.</summary>
        public int CountHitsEverywhere()
        {
            return _library == null || Search.Length == 0 ? 0 : _library.Query(new MovieQuery { Search = Search }, _scratch);
        }

        public MovieState GetState(MovieEntry movie)
        {
            var state = new MovieState
            {
                IsFavorite = _favorites != null && _favorites.Contains(movie.Id),
                IsFocus = FocusIndex >= 0 && movie.Id == FocusId,
                IsSelecting = IsSelecting,
                IsSelected = _selected.Contains(movie.Id),
                IsLoaded = IsInPlayer(movie),
                IsPaused = _playback != null && _playback.State == PlaybackState.Paused
            };
            if (_history != null && _history.TryGet(movie.Id, out WatchRecord record))
            {
                state.Status = _history.GetStatus(movie.Id);
                if (state.Status == WatchStatus.InProgress)
                {
                    state.Progress = record.Progress01;
                    state.MinutesLeft = LibraryText.MinutesLeft(record.DurationSec - record.LastPositionSec);
                }
            }

            return state;
        }

        // ------------------------------------------------------------------ scope

        /// <summary>The folder of the movie to continue with, so that the page opens where the user stopped.</summary>
        public void ChooseFirstScope()
        {
            MovieEntry movie = GetHero().Movie;
            bool hasFolder = movie != null && (movie.RelativeFolder.Length > 0 || _library.Folders.Count > 0);
            Scope = hasFolder ? new LibraryScope(movie.RelativeFolder) : default;
        }

        /// <summary>Returns to the whole library when the chosen folder is gone.</summary>
        public bool LeaveVanishedScope()
        {
            if (Scope.Place != LibraryPlace.Folder || FolderExists(Scope.Folder))
            {
                return false;
            }

            Scope = default;
            return true;
        }

        public void CollectFolders(List<LibraryFolderItem> items)
        {
            items.Clear();
            IReadOnlyList<LibraryFolder> folders = _library != null ? _library.Folders : Array.Empty<LibraryFolder>();
            int count = folders.Count;
            if (count == 0)
            {
                return;
            }

            var labels = new string[count];
            var parents = new int[count];
            var isListed = new bool[count];
            var isSeries = new bool[count];
            var path = new List<int>();
            for (int i = 0; i < count; i++)
            {
                // Pre-order: the last folder of the level above is the parent.
                path.RemoveRange(Math.Min(folders[i].Depth, path.Count), path.Count - Math.Min(folders[i].Depth, path.Count));
                parents[i] = path.Count > 0 ? path[path.Count - 1] : -1;
                path.Add(i);
                labels[i] = LibraryText.FolderLabel(folders[i].Path);
                isListed[i] = folders[i].DirectCount > 0;
                if (parents[i] >= 0 && LibraryText.NeedsParent(folders[i].Path))
                {
                    isListed[parents[i]] = true;
                    isSeries[parents[i]] = true;
                }
            }

            NameSeries(folders, labels, parents, isSeries);
            ListParentsOfEqualLabels(labels, parents, isListed);
            var rows = new int[count];
            for (int i = 0; i < count; i++)
            {
                // A folder that is not listed passes the row around it on to its children.
                int parent = parents[i] >= 0 ? rows[parents[i]] : -1;
                rows[i] = isListed[i] ? items.Count : parent;
                if (isListed[i])
                {
                    items.Add(new LibraryFolderItem
                    {
                        Path = folders[i].Path,
                        Label = labels[i],
                        Parent = parent,
                        Level = parent >= 0 ? items[parent].Level + 1 : 0,
                        Total = folders[i].MovieCount,
                        CountText = LibraryText.Count(folders[i].MovieCount)
                    });
                }
            }

            int rootFiles = CountRootFiles();
            if (rootFiles > 0)
            {
                items.Add(new LibraryFolderItem
                {
                    Path = string.Empty,
                    Label = LibraryText.NoFolder.Value,
                    Total = rootFiles,
                    CountText = LibraryText.Count(rootFiles)
                });
            }
        }

        /// <summary>Returns true when a number has changed.</summary>
        public bool UpdateWatched(List<LibraryFolderItem> items)
        {
            bool isChanged = false;
            foreach (LibraryFolderItem item in items)
            {
                int watched = _library.GetWatchedCount(item.Path);
                if (watched != item.Watched)
                {
                    item.Watched = watched;
                    isChanged = true;
                }
            }

            return isChanged;
        }

        // ------------------------------------------------------------------ hero

        public HeroState GetHero()
        {
            var hero = new HeroState();
            if (_library == null || !_library.HasLoaded)
            {
                bool hasHistory = _history != null && _history.GetRecent(1, _recentScratch) > 0;
                hero.Kind = _library != null && hasHistory ? HeroKind.Loading : HeroKind.None;
                return hero;
            }

            MovieEntry current = _playback != null ? _playback.Current : null;
            if (IsInPlayer(current))
            {
                hero.Kind = _playback.State == PlaybackState.Paused ? HeroKind.Paused : HeroKind.Playing;
                hero.Movie = current;
                hero.Next = FindSuccessor(current);
                hero.PositionSec = _playback.PositionSec;
                hero.DurationSec = _playback.DurationSec;
                hero.Status = WatchStatus.InProgress;
                return hero;
            }

            if (_history == null || !_library.TryGetContinueWatching(out ContinueWatchingInfo info))
            {
                return hero;
            }

            MovieEntry successor = FindSuccessor(info.Movie);
            bool isFinished = info.Record.Completed;
            hero.Kind = !isFinished ? HeroKind.Resume : successor != null ? HeroKind.UpNext : HeroKind.Finished;
            hero.Movie = hero.Kind == HeroKind.UpNext ? successor : info.Movie;
            hero.Next = isFinished ? null : successor;
            hero.Status = _history.GetStatus(hero.Movie.Id);
            if (_history.TryGet(hero.Movie.Id, out WatchRecord record) && hero.Status == WatchStatus.InProgress)
            {
                hero.PositionSec = record.LastPositionSec;
                hero.DurationSec = record.DurationSec;
            }

            return hero;
        }

        /// <summary>Call when the catalogue changed.</summary>
        public void ForgetSuccessor()
        {
            _successorOf = null;
            _successor = null;
        }

        // ------------------------------------------------------------------ selection

        public void SetSelecting(bool isSelecting)
        {
            IsSelecting = isSelecting;
            _selected.Clear();
        }

        public void ToggleSelected(string movieId)
        {
            if (!_selected.Remove(movieId))
            {
                _selected.Add(movieId);
            }
        }

        public void SelectAll()
        {
            foreach (MovieEntry movie in _results)
            {
                _selected.Add(movie.Id);
            }
        }

        public void ClearSelection()
        {
            _selected.Clear();
        }

        /// <summary>The selected movies in the order of the list.</summary>
        public List<MovieEntry> GetSelected()
        {
            var movies = new List<MovieEntry>(_selected.Count);
            foreach (MovieEntry movie in _results)
            {
                if (_selected.Contains(movie.Id))
                {
                    movies.Add(movie);
                }
            }

            return movies;
        }

        // ------------------------------------------------------------------ internals

        private bool IsInPlayer(MovieEntry movie)
        {
            return movie != null && _playback != null && _playback.Current != null && _playback.Current.Id == movie.Id
                && (_playback.State == PlaybackState.Preparing || _playback.State == PlaybackState.Playing
                    || _playback.State == PlaybackState.Paused);
        }

        /// <summary>The movie of this scope that was played last, or null. Collections count as the whole library.</summary>
        private MovieEntry FindLastPlayed()
        {
            if (_library == null || _history == null)
            {
                return null;
            }

            _library.Query(new MovieQuery { Folder = Scope.Folder, Collection = LibraryCollection.Recent }, _scratch);
            return _scratch.Count > 0 ? _scratch[0] : null;
        }

        private bool IsInScope(MovieEntry movie)
        {
            string folder = Scope.Folder;
            return folder == null || movie.RelativeFolder == folder
                || (folder.Length > 0 && movie.RelativeFolder.StartsWith(folder + "/", StringComparison.Ordinal));
        }

        private int CountRootFiles()
        {
            int count = _library.Count;
            foreach (LibraryFolder folder in _library.Folders)
            {
                count -= folder.DirectCount;
            }

            return count;
        }

        private bool FolderExists(string path)
        {
            if (_library == null || path.Length == 0)
            {
                return _library != null && _library.Folders.Count > 0 && CountRootFiles() > 0;
            }

            foreach (LibraryFolder folder in _library.Folders)
            {
                if (folder.Path == path)
                {
                    return true;
                }
            }

            return false;
        }

        // "Show, dubbed, 12 seasons" is just "Show" when its episodes say so. Two such folders side by side keep their full names.
        private void NameSeries(IReadOnlyList<LibraryFolder> folders, string[] labels, int[] parents, bool[] isSeries)
        {
            if (Array.IndexOf(isSeries, true) < 0)
            {
                return;
            }

            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < folders.Count; i++)
            {
                numbers.Add(folders[i].Path, i);
            }

            // What all episodes below a series call it. Empty when they do not agree.
            var titles = new string[folders.Count];
            _library.Query(default, _scratch);
            foreach (MovieEntry movie in _scratch)
            {
                int series = numbers.TryGetValue(movie.RelativeFolder, out int folder) ? parents[folder] : -1;
                if (series >= 0 && isSeries[series])
                {
                    string title = movie.Parsed.SeriesTitle ?? string.Empty;
                    titles[series] = titles[series] == null || titles[series] == title ? title : string.Empty;
                }
            }

            var uses = new Dictionary<(int, string), int>();
            for (int i = 0; i < titles.Length; i++)
            {
                string name = folders[i].Name.Replace('.', ' ').Replace('_', ' ');
                if (!string.IsNullOrEmpty(titles[i]) && name.StartsWith(titles[i], StringComparison.OrdinalIgnoreCase))
                {
                    uses.TryGetValue((parents[i], titles[i]), out int count);
                    uses[(parents[i], titles[i])] = count + 1;
                }
                else
                {
                    titles[i] = null;
                }
            }

            for (int i = 0; i < titles.Length; i++)
            {
                if (titles[i] != null && uses[(parents[i], titles[i])] == 1)
                {
                    labels[i] = titles[i];
                }
            }
        }

        // "Extras" of two shows cannot be told apart, so the folder above is listed as well, although it holds no files itself.
        private static void ListParentsOfEqualLabels(string[] labels, int[] parents, bool[] isListed)
        {
            var uses = new Dictionary<string, int>(StringComparer.Ordinal);
            bool isChanged = true;
            while (isChanged)
            {
                isChanged = false;
                uses.Clear();
                for (int i = 0; i < labels.Length; i++)
                {
                    if (isListed[i])
                    {
                        uses.TryGetValue(labels[i], out int count);
                        uses[labels[i]] = count + 1;
                    }
                }

                for (int i = 0; i < labels.Length; i++)
                {
                    if (isListed[i] && uses[labels[i]] > 1 && parents[i] >= 0 && !isListed[parents[i]])
                    {
                        isListed[parents[i]] = true;
                        isChanged = true;
                    }
                }
            }
        }

        private MovieEntry FindSuccessor(MovieEntry movie)
        {
            if (_successorOf != movie.Id)
            {
                _successorOf = movie.Id;
                _successor = _library.TryGetNeighbor(movie.Id, 1, out MovieEntry next) ? next : FindFirstOfNextSeason(movie.RelativeFolder);
            }

            return _successor;
        }

        private MovieEntry FindFirstOfNextSeason(string folder)
        {
            if (folder.Length == 0 || !EpisodeTitleParser.TryGetSeason(folder, out int season))
            {
                return null;
            }

            string parent = GetParent(folder);
            foreach (LibraryFolder other in _library.Folders)
            {
                if (other.DirectCount > 0 && GetParent(other.Path) == parent && EpisodeTitleParser.TryGetSeason(other.Path, out int number)
                    && number == season + 1)
                {
                    _library.Query(new MovieQuery { Folder = other.Path }, _scratch);
                    return _scratch.Find(movie => movie.RelativeFolder == other.Path);
                }
            }

            return null;
        }

        private static string GetParent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? string.Empty : path.Substring(0, slash);
        }

        // Nothing that the user cannot see may stay selected, because the selection can be deleted.
        private void DropHiddenSelection()
        {
            if (_selected.Count == 0)
            {
                return;
            }

            List<MovieEntry> visible = GetSelected();
            _selected.Clear();
            foreach (MovieEntry movie in visible)
            {
                _selected.Add(movie.Id);
            }
        }
    }
}
