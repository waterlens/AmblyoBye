using System;
using System.Collections.Generic;
using System.Text;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Immutable snapshot of the library with everything a query needs precomputed. Built on a worker, read by the main thread.
    /// Entry arrays are in name order; the position of an entry in that order is its rank.
    /// </summary>
    internal sealed class MovieCatalog
    {
        public static readonly MovieCatalog Empty = Build(new List<MovieEntry>(), false);

        public readonly MovieEntry[] Entries;
        public readonly LibraryFolder[] Folders;

        /// <summary>Folder number per rank: 0 is the root, n is Folders[n - 1]. A subtree is a contiguous range.</summary>
        public readonly int[] FolderNumbers;
        public readonly InitialBucket[] Initials;

        /// <summary>
        /// Case-folded folder paths by folder number, for the search. Leading folders that hold nearly every movie are left out,
        /// because a hit in "Show, 12 seasons" would say nothing about a movie.
        /// </summary>
        public readonly string[] FoldedFolderPaths;

        /// <summary>Ranks, newest or largest first.</summary>
        public readonly int[] RanksByModified;
        public readonly int[] RanksBySize;

        /// <summary>
        /// Case-folded titles and initials keys, packed; the text of rank r spans Starts[r] to Starts[r + 1]. Line breaks
        /// separate the file title from names that the title parser spells differently.
        /// </summary>
        public readonly char[] TitleChars;
        public readonly int[] TitleStarts;
        public readonly char[] InitialsChars;
        public readonly int[] InitialsStarts;

        private readonly Dictionary<string, int> _ranksById;
        private readonly Dictionary<string, int> _folderNumbersByPath;
        private readonly int[] _subtreeEnds;

        // A folder with at least this share of all movies does not tell them apart.
        private const double CommonShare = 0.9;

        private sealed class FolderNode
        {
            public FolderNode Parent;
            public string Path;
            public string Name;
            public string SortKey;
            public int Depth;
            public int DirectCount;
            public int MovieCount;
            public int Number;

            /// <summary>Where the part of the path begins that the search looks at.</summary>
            public int SearchStart;
            public readonly List<FolderNode> Children = new List<FolderNode>();
        }

        private struct SortItem
        {
            public string Key;
            public int FolderNumber;
            public MovieEntry Entry;
        }

        private MovieCatalog(List<MovieEntry> source, bool isSorted)
        {
            int count = source.Count;
            var buffer = new StringBuilder(256);

            // Folders first: their order breaks ties between equal titles.
            var nodes = new Dictionary<string, FolderNode>(StringComparer.Ordinal);
            var root = new FolderNode { Path = string.Empty, Name = string.Empty, Depth = -1 };
            nodes.Add(root.Path, root);
            foreach (MovieEntry entry in source)
            {
                GetNode(nodes, entry.RelativeFolder, buffer).DirectCount++;
            }

            var ordered = new List<FolderNode>(nodes.Count);
            Flatten(root, ordered);
            Folders = new LibraryFolder[ordered.Count - 1];
            FoldedFolderPaths = new string[ordered.Count];
            _subtreeEnds = new int[ordered.Count];
            _folderNumbersByPath = new Dictionary<string, int>(ordered.Count, StringComparer.Ordinal);
            SumUp(root);
            _subtreeEnds[0] = 1;
            for (int number = 0; number < ordered.Count; number++)
            {
                FolderNode node = ordered[number];
                _folderNumbersByPath.Add(node.Path, number);
                if (number > 0)
                {
                    node.SearchStart = node.MovieCount >= count * CommonShare ? node.Path.Length + 1 : node.Parent.SearchStart;
                    Folders[number - 1] = new LibraryFolder(node.Path, node.Name, node.Depth, node.MovieCount, node.DirectCount);
                }

                FoldedFolderPaths[number] = node.SearchStart < node.Path.Length
                    ? TitleText.Fold(node.Path.Substring(node.SearchStart))
                    : string.Empty;
            }

            var items = new SortItem[count];
            for (int i = 0; i < count; i++)
            {
                MovieEntry entry = source[i];
                items[i] = new SortItem
                {
                    Key = isSorted ? null : GetSortKey(entry, buffer),
                    FolderNumber = nodes[entry.RelativeFolder].Number,
                    Entry = entry,
                };
            }

            if (!isSorted)
            {
                Array.Sort(items, CompareByName);
            }

            Entries = new MovieEntry[count];
            FolderNumbers = new int[count];
            Initials = new InitialBucket[count];
            TitleStarts = new int[count + 1];
            InitialsStarts = new int[count + 1];
            _ranksById = new Dictionary<string, int>(count, StringComparer.Ordinal);
            var titles = new CharBuffer(count * 32);
            var initials = new CharBuffer(count * 24);
            for (int rank = 0; rank < count; rank++)
            {
                MovieEntry entry = items[rank].Entry;
                Entries[rank] = entry;
                FolderNumbers[rank] = items[rank].FolderNumber;
                Initials[rank] = entry.Initial;
                _ranksById.Add(entry.Id, rank);

                string title = GetSearchText(entry);
                foreach (char c in title)
                {
                    titles.Append(TitleText.FoldCase(c));
                }

                TitleText.AppendInitials(title, initials);
                TitleStarts[rank + 1] = titles.Length;
                InitialsStarts[rank + 1] = initials.Length;
            }

            TitleChars = titles.ToArray();
            InitialsChars = initials.ToArray();
            RanksByModified = RankDescending(Entries, entry => entry.LastWriteUtcTicks);
            RanksBySize = RankDescending(Entries, entry => entry.FileSizeBytes);
        }

        public int Count => Entries.Length;

        /// <param name="isSorted">The entries are already in name order, for example a subset of another catalog.</param>
        public static MovieCatalog Build(List<MovieEntry> entries, bool isSorted)
        {
            return new MovieCatalog(entries, isSorted);
        }

        /// <summary>Folder numbers are smaller than this; includes the root.</summary>
        public int FolderCount => _subtreeEnds.Length;

        public bool TryGetRank(string id, out int rank)
        {
            return _ranksById.TryGetValue(id, out rank);
        }

        public bool TryGet(string id, out MovieEntry entry)
        {
            bool isKnown = _ranksById.TryGetValue(id, out int rank);
            entry = isKnown ? Entries[rank] : null;
            return isKnown;
        }

        /// <summary>
        /// Folder numbers from first (inclusive) to end (exclusive) belong to the folder. null is the whole library, the empty
        /// path stands for the files directly in the root.
        /// </summary>
        public bool TryGetFolderRange(string path, out int first, out int end)
        {
            first = 0;
            end = FolderCount;
            if (path != null)
            {
                if (!_folderNumbersByPath.TryGetValue(path, out first))
                {
                    return false;
                }

                end = _subtreeEnds[first];
            }

            return true;
        }

        /// <summary>The next (+1) or previous (-1) movie in the same folder, or null.</summary>
        public MovieEntry GetNeighbor(int rank, int step)
        {
            for (int other = rank + step; other >= 0 && other < Entries.Length; other += step)
            {
                if (FolderNumbers[other] == FolderNumbers[rank])
                {
                    return Entries[other];
                }
            }

            return null;
        }

        // "Show.Name.S01E02" is displayed as "Show Name": what the viewer reads must be found as well.
        private static string GetSearchText(MovieEntry entry)
        {
            string text = TitleText.Normalize(entry.Title);
            AddIfDifferent(ref text, entry.Parsed.DisplayTitle);
            AddIfDifferent(ref text, entry.Parsed.SeriesTitle);
            return text;
        }

        private static void AddIfDifferent(ref string text, string name)
        {
            if (!string.IsNullOrEmpty(name))
            {
                name = TitleText.Normalize(name);
                if (text.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    text += "\n" + name;
                }
            }
        }

        private static FolderNode GetNode(Dictionary<string, FolderNode> nodes, string path, StringBuilder buffer)
        {
            if (nodes.TryGetValue(path, out FolderNode node))
            {
                return node;
            }

            int slash = path.LastIndexOf('/');
            FolderNode parent = GetNode(nodes, slash < 0 ? string.Empty : path.Substring(0, slash), buffer);
            string name = path.Substring(slash + 1);
            node = new FolderNode
            {
                Parent = parent,
                Path = path,
                Name = name,
                SortKey = TitleText.BuildSortKey(name, buffer),
                Depth = parent.Depth + 1,
            };
            parent.Children.Add(node);
            nodes.Add(path, node);
            return node;
        }

        private static void Flatten(FolderNode node, List<FolderNode> ordered)
        {
            node.Number = ordered.Count;
            ordered.Add(node);
            node.Children.Sort((a, b) =>
            {
                int result = string.CompareOrdinal(a.SortKey, b.SortKey);
                return result != 0 ? result : string.CompareOrdinal(a.Name, b.Name);
            });
            foreach (FolderNode child in node.Children)
            {
                Flatten(child, ordered);
            }
        }

        private int SumUp(FolderNode node)
        {
            int end = node.Number + 1;
            node.MovieCount = node.DirectCount;
            foreach (FolderNode child in node.Children)
            {
                end = SumUp(child);
                node.MovieCount += child.MovieCount;
            }

            _subtreeEnds[node.Number] = end;
            return end;
        }

        // The order follows what the viewer reads instead of the file name: the series or film, then season and number of an
        // episode ("Show S10 Title E01" belongs before "Show S10 E02"), and the file title last.
        private static string GetSortKey(MovieEntry entry, StringBuilder buffer)
        {
            ParsedTitle parsed = entry.Parsed;
            string place = string.IsNullOrEmpty(parsed.EpisodeText)
                ? string.Empty
                : TitleText.BuildEpisodeKey(parsed.Season, parsed.Episode, parsed.EpisodeText, buffer);
            return TitleText.BuildSortKey(entry.ListName, buffer) + TitleText.EndUnit + place +
                   TitleText.BuildSortKey(entry.Title, buffer);
        }

        private static int CompareByName(SortItem a, SortItem b)
        {
            int result = string.CompareOrdinal(a.Key, b.Key);
            if (result == 0)
            {
                result = a.FolderNumber.CompareTo(b.FolderNumber);
            }

            // Ids are unique, so the order never depends on the order in which the file system lists files.
            return result != 0 ? result : string.CompareOrdinal(a.Entry.Id, b.Entry.Id);
        }

        private static int[] RankDescending(MovieEntry[] entries, Func<MovieEntry, long> getValue)
        {
            var keys = new long[entries.Length];
            var ranks = new int[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                keys[i] = getValue(entries[i]);
                ranks[i] = i;
            }

            Array.Sort(ranks, (a, b) => keys[a] != keys[b] ? keys[b].CompareTo(keys[a]) : a.CompareTo(b));
            return ranks;
        }
    }
}
