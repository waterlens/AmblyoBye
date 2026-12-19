using System;
using System.Collections.Generic;
using AmblyoBye.Core;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Filters and sorts a catalog on the main thread. Works on precomputed arrays and reused buffers, so that a query over
    /// 10,000 movies neither allocates per entry nor compares strings for sorting.
    /// </summary>
    internal sealed class LibraryQuery
    {
        // Sort key for "recently watched": seconds since 1970 in the upper bits (inverted), name rank in the lower bits.
        private const int RankBits = 24;
        private const long MaxSeconds = (1L << 38) - 1;

        // Years and resolutions have four digits and are looked for in file and folder names.
        private const int LongNumber = 4;

        private readonly List<MovieEntry> _ordered = new List<MovieEntry>();
        private char[] _needle = new char[64];
        private int _needleLength;
        private bool _needleMatchesInitials;

        // The wanted number when the search is nothing but digits, otherwise -1.
        private int _number = -1;
        private bool[] _folderMatches = Array.Empty<bool>();
        private long[] _recentKeys = Array.Empty<long>();

        public int Run(MovieCatalog catalog, in MovieQuery query, WatchIndex watch, FavoritesStore favorites, List<MovieEntry> results)
        {
            results.Clear();
            int count = catalog.Count;
            if (count == 0 || !catalog.TryGetFolderRange(query.Folder, out int firstFolder, out int endFolder))
            {
                return 0;
            }

            bool hasSearch = PrepareSearch(query.Search, catalog);
            bool onlyFavorites = query.Collection == LibraryCollection.Favorites;
            bool onlyPlayed = query.Collection == LibraryCollection.Recent;
            bool isRecent = onlyPlayed || query.Sort == MovieSort.Recent;
            WatchStatus[] statuses = watch.Statuses;
            long[] lastWatched = watch.LastWatched;
            if (isRecent && _recentKeys.Length < count)
            {
                _recentKeys = new long[count];
            }

            int[] order = query.Sort == MovieSort.ModifiedDesc ? catalog.RanksByModified
                : query.Sort == MovieSort.SizeDesc ? catalog.RanksBySize
                : null;
            bool isReversed = query.Sort == MovieSort.NameDesc;
            int[] folderNumbers = catalog.FolderNumbers;
            InitialBucket[] initials = catalog.Initials;
            MovieEntry[] entries = catalog.Entries;
            int recentCount = 0;

            for (int i = 0; i < count; i++)
            {
                int rank = order != null ? order[i] : isReversed ? count - 1 - i : i;
                int folder = folderNumbers[rank];
                if (folder < firstFolder || folder >= endFolder ||
                    (query.Initial != InitialBucket.All && initials[rank] != query.Initial) ||
                    (onlyPlayed && lastWatched[rank] == 0) ||
                    !MatchesWatchFilter(query.Watch, statuses[rank]) ||
                    (onlyFavorites && (favorites == null || !favorites.Contains(entries[rank].Id))) ||
                    (hasSearch && !Matches(catalog, rank, folder)))
                {
                    continue;
                }

                if (isRecent)
                {
                    long seconds = Math.Min(MaxSeconds, lastWatched[rank]);
                    _recentKeys[recentCount++] = ((MaxSeconds - seconds) << RankBits) | (long)rank;
                }
                else
                {
                    results.Add(entries[rank]);
                }
            }

            if (isRecent)
            {
                Array.Sort(_recentKeys, 0, recentCount);
                for (int i = 0; i < recentCount; i++)
                {
                    results.Add(entries[(int)(_recentKeys[i] & ((1 << RankBits) - 1))]);
                }
            }

            if (hasSearch && _number >= 0)
            {
                PutNumberedFirst(results);
            }

            return results.Count;
        }

        private static bool MatchesWatchFilter(WatchFilter filter, WatchStatus status)
        {
            switch (filter)
            {
                case WatchFilter.InProgress:
                    return status == WatchStatus.InProgress;
                case WatchFilter.Completed:
                    return status == WatchStatus.Completed;
                case WatchFilter.Unwatched:
                    return status == WatchStatus.Unwatched;
                default:
                    return true;
            }
        }

        // ------------------------------------------------------------------ search

        private bool PrepareSearch(string search, MovieCatalog catalog)
        {
            string text = TitleText.Normalize(search ?? string.Empty);
            int start = 0;
            int end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(text[end - 1]))
            {
                end--;
            }

            _number = -1;
            _needleLength = end - start;
            if (_needleLength == 0)
            {
                return false;
            }

            if (_needle.Length < _needleLength)
            {
                _needle = new char[_needleLength];
            }

            // Typing Chinese in VR is slow: "hmbb" finds titles by the pinyin initials of their characters.
            _needleMatchesInitials = _needleLength >= 2;
            for (int i = 0; i < _needleLength; i++)
            {
                char c = TitleText.FoldCase(text[start + i]);
                _needle[i] = c;
                _needleMatchesInitials &= (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            }

            _number = GetNumber();

            // The keys of initials have no punctuation: "20.12" would pass for 2012.
            _needleMatchesInitials &= _number < 0;
            string[] folders = catalog.FoldedFolderPaths;
            if (_folderMatches.Length < folders.Length)
            {
                _folderMatches = new bool[folders.Length];
            }

            for (int i = 0; i < folders.Length; i++)
            {
                _folderMatches[i] = Contains(folders[i].AsSpan());
            }

            return true;
        }

        // Download tools write sizes and lengths into file names, where a short number would be found nearly everywhere. It has
        // to be the number of an episode or season, or stand in the title that the viewer reads.
        private bool Matches(MovieCatalog catalog, int rank, int folder)
        {
            if (_number >= 0 && _needleLength < LongNumber)
            {
                ParsedTitle parsed = catalog.Entries[rank].Parsed;
                return GetNumberGroup(parsed) < 2 || Contains(parsed.DisplayTitle.AsSpan()) || Contains(parsed.SeriesTitle.AsSpan());
            }

            return _folderMatches[folder] || MatchesTitle(catalog, rank);
        }

        private int GetNumber()
        {
            int number = 0;
            for (int i = 0; i < _needleLength; i++)
            {
                if (!IsDigit(_needle[i]) || number > 99999)
                {
                    return -1;
                }

                number = number * 10 + _needle[i] - '0';
            }

            return number;
        }

        // Episode 12 of every season, then season 12, then the rest.
        private int GetNumberGroup(in ParsedTitle parsed)
        {
            // "SP2" is not episode 2, and season 0 means unknown.
            if (parsed.Episode == _number && !string.IsNullOrEmpty(parsed.EpisodeText) && IsDigit(parsed.EpisodeText[0]))
            {
                return 0;
            }

            return _number > 0 && parsed.Season == _number ? 1 : 2;
        }

        // The wanted order stays the same within each group.
        private void PutNumberedFirst(List<MovieEntry> results)
        {
            _ordered.Clear();
            for (int group = 0; group < 3; group++)
            {
                foreach (MovieEntry entry in results)
                {
                    if (GetNumberGroup(entry.Parsed) == group)
                    {
                        _ordered.Add(entry);
                    }
                }
            }

            results.Clear();
            results.AddRange(_ordered);
            _ordered.Clear();
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private bool MatchesTitle(MovieCatalog catalog, int rank)
        {
            return Contains(GetText(catalog.TitleChars, catalog.TitleStarts, rank)) ||
                   (_needleMatchesInitials && ContainsInitials(GetText(catalog.InitialsChars, catalog.InitialsStarts, rank)));
        }

        private static ReadOnlySpan<char> GetText(char[] chars, int[] starts, int rank)
        {
            return new ReadOnlySpan<char>(chars, starts[rank], starts[rank + 1] - starts[rank]);
        }

        private bool Contains(ReadOnlySpan<char> text)
        {
            char first = _needle[0];
            for (int i = 0; i <= text.Length - _needleLength; i++)
            {
                // "2" does not mean "12", but "20" may be on the way to "2001".
                if (text[i] == first && (_number < 0 || i == 0 || !IsDigit(text[i - 1])))
                {
                    int matched = 1;
                    while (matched < _needleLength && text[i + matched] == _needle[matched])
                    {
                        matched++;
                    }

                    if (matched == _needleLength)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // Each unit holds the usual initial in the low byte and an alternative reading in the high byte.
        private bool ContainsInitials(ReadOnlySpan<char> text)
        {
            for (int i = 0; i <= text.Length - _needleLength; i++)
            {
                int matched = 0;
                while (matched < _needleLength &&
                       ((text[i + matched] & 0xFF) == _needle[matched] || text[i + matched] >> 8 == _needle[matched]))
                {
                    matched++;
                }

                if (matched == _needleLength)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
