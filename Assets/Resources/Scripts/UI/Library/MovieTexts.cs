using System.Collections.Generic;
using AmblyoBye.Core;
using AmblyoBye.Media;

namespace AmblyoBye.UI
{
    /// <summary>What is special about a movie at the moment, in the order of importance.</summary>
    internal enum MovieLine
    {
        /// <summary>Nothing: show what kind of file it is.</summary>
        File = 0,
        InProgress = 1,
        Continue = 2,
        UpNext = 3,
        LastPlayed = 4,
        Playing = 5,
        Paused = 6
    }

    /// <summary>Everything about a movie that changes while the page is open.</summary>
    internal struct MovieState
    {
        public WatchStatus Status;
        public float Progress;

        /// <summary>0 while the length is unknown.</summary>
        public int MinutesLeft;
        public bool IsFavorite;

        /// <summary>The movie to continue with in this folder.</summary>
        public bool IsFocus;
        public bool IsLoaded;
        public bool IsPaused;
        public bool IsSelecting;
        public bool IsSelected;

        public MovieLine Line
        {
            get
            {
                if (IsLoaded)
                {
                    return IsPaused ? MovieLine.Paused : MovieLine.Playing;
                }

                if (Status == WatchStatus.InProgress)
                {
                    return IsFocus ? MovieLine.Continue : MovieLine.InProgress;
                }

                return !IsFocus ? MovieLine.File : Status == WatchStatus.Completed ? MovieLine.LastPlayed : MovieLine.UpNext;
            }
        }
    }

    /// <summary>The texts of one movie in the current language. Composed once, so binding a cell only assigns strings.</summary>
    internal sealed class MovieTexts
    {
        private const float ListMetaEm = 283f / UITheme.SmallSize;

        private readonly string _series;
        private readonly string _season;
        private int _stateKey = -1;
        private string _stateText;

        public MovieTexts(MovieEntry movie)
        {
            ParsedTitle parsed = movie.Parsed;
            string name = string.IsNullOrWhiteSpace(parsed.DisplayTitle) ? movie.Title : parsed.DisplayTitle;
            _series = string.IsNullOrWhiteSpace(parsed.SeriesTitle) ? name : parsed.SeriesTitle;
            string size = LibraryText.Size(movie.FileSizeBytes);
            _season = LibraryText.Season(parsed.Season);
            Title = name;
            Badge = LibraryText.Episode(parsed.EpisodeText);
            SeriesAndSeason = _season.Length > 0 ? _series + " " + _season : _series;
            HasEpisodeName = name != _series;

            string picture = LibraryText.Join(_season, parsed.ResolutionTag);
            CardMeta = picture.Length > 0 ? picture : size;
            RowMeta = LibraryText.Join(LibraryText.Join(picture, parsed.CodecTag), size);
            if (LibraryText.EstimateEm(RowMeta) > ListMetaEm)
            {
                RowMeta = LibraryText.Join(picture, size);
            }

            // Equal for every start of the app, unlike string.GetHashCode.
            uint hash = 2166136261u;
            foreach (char c in movie.Id)
            {
                hash = unchecked((hash ^ c) * 16777619u);
            }

            CoverSeed = (int)(hash & 0x7FFFFFFF);
        }

        /// <summary>Empty when the file name has no episode number.</summary>
        public string Badge { get; }

        public string Title { get; }

        public string SeriesAndSeason { get; }

        public bool HasEpisodeName { get; }

        public string CardMeta { get; }

        public string RowMeta { get; }

        public int CoverSeed { get; }

        /// <summary>
        /// Episode and its name, or series, season and episode. A long name is shortened, the numbers always stay.
        /// </summary>
        public string GetHeadline(float maxEm)
        {
            if (HasEpisodeName || Badge.Length == 0)
            {
                string start = Badge.Length > 0 ? Badge + " " : string.Empty;
                return start + LibraryText.ShortenMiddle(Title, maxEm - LibraryText.EstimateEm(start));
            }

            string numbers = (_season.Length > 0 ? " " + _season : string.Empty) + " " + Badge;
            return LibraryText.ShortenMiddle(_series, maxEm - LibraryText.EstimateEm(numbers)) + numbers;
        }

        /// <summary>Second line of a card or row, for example "接着看，还剩 6 分钟". Composed again only when the minute changes.</summary>
        public string GetMeta(in MovieState state, bool isRow)
        {
            MovieLine line = state.Line;
            if (line == MovieLine.File)
            {
                return isRow ? RowMeta : CardMeta;
            }

            int key = ((int)line * 2 + (isRow ? 1 : 0)) * 1000000 + state.MinutesLeft;
            if (key != _stateKey)
            {
                _stateKey = key;
                string text = LibraryText.Join(Describe(line), LibraryText.MinutesLeftText(state.MinutesLeft));
                _stateText = isRow || line == MovieLine.InProgress ? LibraryText.JoinDescription(_season, text) : text;
                if (_stateText.Length == 0)
                {
                    _stateText = isRow ? RowMeta : CardMeta;
                }
            }

            return _stateText;
        }

        private static string Describe(MovieLine line)
        {
            switch (line)
            {
                case MovieLine.Continue:
                    return I18n.T("接着看", "Continue");
                case MovieLine.UpNext:
                    return I18n.T("接着看这一集", "Up next");
                case MovieLine.LastPlayed:
                    return I18n.T("上次看的是这一集", "Last played");
                case MovieLine.Playing:
                    return I18n.T("正在播放", "Playing");
                case MovieLine.Paused:
                    return I18n.T("已暂停", "Paused");
                default:
                    return string.Empty;
            }
        }
    }

    /// <summary>Texts of the movies that were shown so far. Empty it when the language or the catalogue changes.</summary>
    internal sealed class MovieTextCache
    {
        private readonly Dictionary<MovieEntry, MovieTexts> _texts = new Dictionary<MovieEntry, MovieTexts>();

        public MovieTexts Get(MovieEntry movie)
        {
            if (!_texts.TryGetValue(movie, out MovieTexts texts))
            {
                texts = new MovieTexts(movie);
                _texts.Add(movie, texts);
            }

            return texts;
        }

        public void Clear()
        {
            _texts.Clear();
        }
    }
}
