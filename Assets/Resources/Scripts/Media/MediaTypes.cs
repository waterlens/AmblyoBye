using AmblyoBye.Core;

namespace AmblyoBye.Media
{
    /// <summary>Ranges of the initial-letter strip. Symbol holds digits, punctuation-only names and unsupported scripts.</summary>
    public enum InitialBucket
    {
        All = 0,
        Symbol = 1,
        AD = 2,
        EH = 3,
        IL = 4,
        MP = 5,
        QT = 6,
        UZ = 7,
    }

    public enum WatchFilter
    {
        All = 0,
        InProgress = 1,
        Unwatched = 2,
        Completed = 3,
    }

    public enum LibraryCollection
    {
        All = 0,
        Favorites = 1,

        /// <summary>Played at least once, newest first whatever MovieQuery.Sort says.</summary>
        Recent = 2,
    }

    public enum MovieSort
    {
        NameAsc = 0,
        NameDesc = 1,
        Recent = 2,
        ModifiedDesc = 3,
        SizeDesc = 4,
    }

    /// <summary>default(MovieQuery) selects the whole library by name.</summary>
    public struct MovieQuery
    {
        /// <summary>null = whole library, "" = files directly in the root, otherwise a LibraryFolder.Path (recursive).</summary>
        public string Folder;
        public LibraryCollection Collection;
        public WatchFilter Watch;
        public InitialBucket Initial;

        /// <summary>
        /// Part of a title, a series or a folder name, or pinyin initials. A number alone finds the episodes with that number
        /// first, then the season, then titles that contain it.
        /// </summary>
        public string Search;
        public MovieSort Sort;
    }

    /// <summary>One node of the pre-order folder tree.</summary>
    public readonly struct LibraryFolder
    {
        public readonly string Path;
        public readonly string Name;
        public readonly int Depth;

        /// <summary>Movies in this folder and below it.</summary>
        public readonly int MovieCount;

        /// <summary>Movies in this folder itself; 0 for a folder that only holds other folders.</summary>
        public readonly int DirectCount;

        public LibraryFolder(string path, string name, int depth, int movieCount, int directCount)
        {
            Path = path;
            Name = name;
            Depth = depth;
            MovieCount = movieCount;
            DirectCount = directCount;
        }
    }

    public readonly struct ContinueWatchingInfo
    {
        /// <summary>The movie that was played last.</summary>
        public readonly MovieEntry Movie;
        public readonly WatchRecord Record;

        /// <summary>The movie after it in the same folder, or null.</summary>
        public readonly MovieEntry Next;

        public ContinueWatchingInfo(MovieEntry movie, WatchRecord record, MovieEntry next)
        {
            Movie = movie;
            Record = record;
            Next = next;
        }
    }

    public readonly struct DeleteResult
    {
        public readonly int DeletedCount;
        public readonly int FailedCount;

        /// <summary>null when nothing failed.</summary>
        public readonly string FirstError;

        public DeleteResult(int deletedCount, int failedCount, string firstError)
        {
            DeletedCount = deletedCount;
            FailedCount = failedCount;
            FirstError = firstError;
        }
    }
}
