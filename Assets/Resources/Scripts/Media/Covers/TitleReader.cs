using System;
using System.Globalization;

namespace AmblyoBye.Media
{
    /// <summary>Implementation of <see cref="EpisodeTitleParser"/>. Not thread-safe.</summary>
    internal sealed class TitleReader
    {
        private const string SinglePartWords = "上中下前后後终終";

        private static readonly string[] SmallNumbers = new string[512];

        private readonly ReleaseName _name = new ReleaseName();
        private readonly ReleaseName _folderName = new ReleaseName();
        private readonly EpisodeFinder _finder = new EpisodeFinder();

        // What the folder of the previous file says: a library lists its files folder by folder.
        private string _folderPath = string.Empty;
        private string _folderSeries = string.Empty;
        private int _folderSeason;

        // Hundreds of episodes share one string.
        private string _previousSeries = string.Empty;

        public ParsedTitle Read(string title, string relativeFolder)
        {
            ReadFolder(relativeFolder);
            ReleaseName name = _name;
            if (!name.Scan(title))
            {
                string raw = title.Trim();
                raw = raw.Length > 0 ? raw : _folderSeries.Length > 0 ? _folderSeries : "?";
                return new ParsedTitle(raw, raw, _folderSeason, -1, string.Empty, string.Empty, string.Empty);
            }

            string resolution = ReadResolution(name);
            string codec = ReadCodec(name);
            DropTechnicalBrackets(name);
            EpisodeFinder.TryFindSeason(name, out SeasonMarker season);
            int group = FindGroup(name);

            string display;
            string series;
            if (_finder.TryFind(name, group, season, _folderSeason, _folderSeries, relativeFolder.Length > 0, resolution.Length > 0,
                    out EpisodeMarker marker))
            {
                string episodeName = ReadEpisodeName(name, marker);
                DropRepeatedNumber(name, marker);
                series = ReadSeries(name, marker.Start, marker.Bracket, group);
                series = series.Length > 0 ? series : _folderSeries;
                display = episodeName.Length > 0 ? episodeName : series.Length > 0 ? series : name.Source;
                int number = marker.Special == null ? marker.Number : -1;
                int seasonNumber = marker.Season > 0 ? marker.Season : season.Number > 0 ? season.Number : ReadPeriodSeason(name, marker);
                return Create(display, series, seasonNumber, number, FormatEpisode(marker), resolution, codec);
            }

            // Without a badge everything that tells two files apart stays in the title, also the season.
            display = ReadWholeTitle(name, group);
            series = season.Number > 0 ? ReadSeries(name, season.Start, GetBracketAt(name, season.Start), group) : string.Empty;
            series = series.Length == 0 && season.Number > 0 ? _folderSeries : series;
            return Create(display, series, season.Number, -1, string.Empty, resolution, codec);
        }

        /// <summary>Label of a folder; season is 0 unless the label consists of a season only.</summary>
        public string ReadFolderLabel(string path, string plainName, out int season)
        {
            season = 0;
            int parentLength = path.Length - plainName.Length - 1;
            ReadFolder(parentLength > 0 ? path.Substring(0, parentLength) : string.Empty);
            ReleaseName name = _folderName;
            if (!name.Scan(plainName))
            {
                return plainName;
            }

            int rest = FindEndOfSeries(name, _folderSeries);
            int first = 0;
            while (first < name.WordCount && name.Words[first].Start < rest)
            {
                first++;
            }

            if (first == name.WordCount)
            {
                return plainName;
            }

            if (EpisodeFinder.TryFindSeason(name, out SeasonMarker marker) && marker.Start == name.Words[first].Start &&
                marker.End == name.Words[name.WordCount - 1].End)
            {
                season = marker.Number;
                return "第 " + FormatNumber(season) + " 季";
            }

            // "Show 2" must not become "2".
            string label = rest > 0 && name.Words[first].Kind != WordKind.Number ? name.Compose(rest, name.Length) : string.Empty;
            return label.Length > 1 ? label : plainName;
        }

        private ParsedTitle Create(string display, string series, int season, int episode, string episodeText, string resolution, string codec)
        {
            series = series.Length > 0 ? series : display;
            if (series == _previousSeries)
            {
                display = display == series ? _previousSeries : display;
                series = _previousSeries;
            }

            _previousSeries = series;
            return new ParsedTitle(display, series, season > 0 ? season : _folderSeason, episode, episodeText, resolution, codec);
        }

        // ------------------------------------------------------------------ folders

        private void ReadFolder(string path)
        {
            if (path == _folderPath)
            {
                return;
            }

            _folderPath = string.Empty;
            _folderSeries = string.Empty;
            _folderSeason = 0;
            int end = path.Length;
            while (end > 0)
            {
                int slash = path.LastIndexOf('/', end - 1);
                ReadFolderName(path.Substring(slash + 1, end - slash - 1), out string series, out int season);
                _folderSeries = _folderSeries.Length > 0 ? _folderSeries : series;
                _folderSeason = _folderSeason > 0 ? _folderSeason : season;
                end = slash;
            }

            _folderPath = path;
        }

        private void ReadFolderName(string folder, out string series, out int season)
        {
            ReleaseName name = _folderName;
            series = string.Empty;
            season = 0;
            if (!name.Scan(folder))
            {
                return;
            }

            DropTechnicalBrackets(name);
            int end = name.Length;
            int bracket = -1;
            if (EpisodeFinder.TryFindSeason(name, out SeasonMarker marker))
            {
                season = marker.Number;
                bracket = GetBracketAt(name, marker.Start);

                // "Season 2 - Show" has its name behind the season.
                end = HasText(name, 0, marker.Start, bracket) || HasText(name, 0, marker.Start, -1) ? marker.Start : end;
            }

            series = ReadSeries(name, end, end < name.Length ? bracket : -1, FindGroup(name));
        }

        // Where the name goes on after repeating the series; 0 when it does not.
        private static int FindEndOfSeries(ReleaseName name, string series)
        {
            int position = 0;
            int matched = 0;
            foreach (char c in series)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    continue;
                }

                while (position < name.Length && !char.IsLetterOrDigit(name.Source[position]))
                {
                    position++;
                }

                if (position == name.Length || char.ToUpperInvariant(name.Source[position]) != char.ToUpperInvariant(c))
                {
                    return 0;
                }

                position++;
                matched++;
            }

            bool isWholeWord = position == name.Length || !char.IsLetterOrDigit(name.Source[position]);
            for (int i = 0; i < name.MarkCount && !isWholeWord; i++)
            {
                isWholeWord = name.Marks[i].Start == position;
            }

            return matched > 0 && isWholeWord ? position : 0;
        }

        // ------------------------------------------------------------------ titles

        // The bracket with the name of the release group, at the very beginning; -1 = none.
        private static int FindGroup(ReleaseName name)
        {
            int first = 0;
            while (first < name.WordCount && (name.Words[first].Class == WordClass.Technical || (name.Words[first].Bracket >= 0 && IsTagBracket(name, name.Words[first].Bracket))))
            {
                first++;
            }

            if (first == name.WordCount || name.Words[first].Bracket < 0)
            {
                return -1;
            }

            int bracket = name.Words[first].Bracket;
            bool hasLetters = false;
            int word = first;
            for (; word < name.WordCount && name.Words[word].Bracket == bracket; word++)
            {
                hasLetters |= name.Words[word].Kind == WordKind.Letters || name.Words[word].Kind == WordKind.Cjk || name.Words[word].Kind == WordKind.Mixed;
                if (name.Words[word].Kind == WordKind.Mark)
                {
                    return -1;
                }
            }

            if (!hasLetters)
            {
                return -1;
            }

            // Something else in front of the episode must be the title; otherwise the bracket is: "[Title] 14".
            int numbers = 0;
            bool hasTitle = false;
            bool hasMarker = false;
            for (; word < name.WordCount && !hasTitle && !hasMarker; word++)
            {
                NameWord w = name.Words[word];
                if (w.Class == WordClass.Technical || (w.Bracket >= 0 && IsTagBracket(name, w.Bracket)))
                {
                    continue;
                }

                hasMarker = w.Kind == WordKind.Mark || (w.Kind == WordKind.Mixed && IsEpisodeLike(name, w));
                numbers += w.Kind == WordKind.Number && !name.IsYear(word) ? 1 : 0;
                hasTitle = !hasMarker && w.Class == WordClass.Text && w.Kind != WordKind.Number;
            }

            // A title can be a number: "[Group][24][E07]", "[Group] 86 - 07".
            bool hasNumberTitle = numbers > (hasMarker ? 0 : 1);
            return hasTitle || hasNumberTitle || IsGroupName(name, bracket) ? bracket : -1;
        }

        // S01E02, E14, EP14, 14v2, 2x14.
        private static bool IsEpisodeLike(ReleaseName name, NameWord word)
        {
            char first = ReleaseVocabulary.ToUpper(name.Text[word.Start]);
            char second = ReleaseVocabulary.ToUpper(name.Text[word.Start + 1]);
            return ReleaseName.IsDigit(first) || ((first == 'S' || first == 'E') && (ReleaseName.IsDigit(second) || second == 'P'));
        }

        private static bool IsGroupName(ReleaseName name, int bracket)
        {
            int start = name.Brackets[bracket].Open + 1;
            int end = name.Brackets[bracket].Close;
            return Contains(name, start, end, "SUB") || Contains(name, start, end, "RAWS") || Contains(name, start, end, "STUDIO") ||
                   Contains(name, start, end, "FANS") || Contains(name, start, end, "字幕") || Contains(name, start, end, "组") ||
                   Contains(name, start, end, "組") || Contains(name, start, end, "压制") || Contains(name, start, end, "工作室");
        }

        private static bool Contains(ReleaseName name, int start, int end, string upperCaseText)
        {
            for (int i = start; i + upperCaseText.Length <= end; i++)
            {
                if (ReleaseVocabulary.Is(name.Text, i, i + upperCaseText.Length, upperCaseText))
                {
                    return true;
                }
            }

            return false;
        }

        // The title in front of the episode or season that begins at `end`, which may itself be inside a bracket.
        private static string ReadSeries(ReleaseName name, int end, int endBracket, int group)
        {
            int start = 0;
            int bracket = -1;
            if (endBracket >= 0)
            {
                bool isInside = HasText(name, name.Brackets[endBracket].Open + 1, end, endBracket);
                bracket = isInside ? endBracket : -1;
                start = isInside ? name.Brackets[endBracket].Open + 1 : 0;
                end = isInside ? end : name.Brackets[endBracket].Open;
            }

            for (int i = 0; i < name.MarkCount; i++)
            {
                if (name.Marks[i].Start >= start && name.Marks[i].End <= end)
                {
                    name.Drop(name.Marks[i].Start, name.Marks[i].End);
                }
            }

            if (EpisodeFinder.TryFindSeason(name, out SeasonMarker season) && season.Start >= start && season.End <= end)
            {
                name.Drop(season.Start, season.End);
            }

            if (bracket < 0 && !HasText(name, start, end, -1))
            {
                // [Group][Title][Other title]: the first one.
                for (int i = 0; i < name.BracketCount && name.Brackets[i].Close < end; i++)
                {
                    if (i != group && !IsTagBracket(name, i) && HasText(name, name.Brackets[i].Open + 1, name.Brackets[i].Close, i))
                    {
                        return ComposeTitle(name, name.Brackets[i].Open + 1, name.Brackets[i].Close, i);
                    }
                }

                return string.Empty;
            }

            for (int i = 0; i < name.BracketCount && bracket < 0; i++)
            {
                if (name.Brackets[i].Close < end && (i == group || !name.Brackets[i].IsRound || name.Brackets[i].IsJargon))
                {
                    name.DropBracket(i);
                }
            }

            return ComposeTitle(name, start, end, bracket);
        }

        // Cuts at the first technical word behind the title and removes jargon around it.
        private static string ComposeTitle(ReleaseName name, int start, int end, int bracket)
        {
            bool hasTitle = false;
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Start < start || w.End > end || w.Bracket != bracket || name.Dropped[w.Start])
                {
                    continue;
                }

                if (w.Class == WordClass.Technical && hasTitle)
                {
                    end = w.Start;
                    break;
                }

                if (w.Class == WordClass.Technical || (w.Kind == WordKind.Cjk && w.Class == WordClass.Filler))
                {
                    name.Drop(w.Start, w.End);
                }

                hasTitle |= w.Class == WordClass.Text || w.Class == WordClass.Special;
            }

            DropTrailingJargon(name, start, end);
            return name.Compose(start, end);
        }

        // "Title - 07 (S02E07)"
        private static void DropRepeatedNumber(ReleaseName name, EpisodeMarker marker)
        {
            int last = -1;
            while (last + 1 < name.WordCount && name.Words[last + 1].Start < marker.Start)
            {
                last++;
            }

            if (last > 0 && name.Words[last].Kind == WordKind.Number && name.HasBreak(name.Words[last - 1].End, name.Words[last].Start) &&
                name.ReadDigits(name.Words[last].Start, name.Words[last].End) == marker.Number)
            {
                name.Drop(name.Words[last].Start, name.Words[last].End);
            }
        }

        // The text behind the episode, unless it is only release information.
        private static string ReadEpisodeName(ReleaseName name, EpisodeMarker marker)
        {
            int start = marker.End;
            int end = name.Length;
            int bracket = marker.Bracket;
            if (bracket >= 0)
            {
                bool isInside = HasText(name, start, name.Brackets[bracket].Close, bracket);
                start = isInside ? start : name.Brackets[bracket].Close + 1;
                end = isInside ? name.Brackets[bracket].Close : end;
                bracket = isInside ? bracket : -1;
            }

            int letters = 0;
            int words = 0;
            int lastWord = -1;
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Start < start || w.Start >= end)
                {
                    continue;
                }

                if (w.Bracket != bracket)
                {
                    // "Name (Part 1)" stays together; every other bracket ends the name.
                    if (letters > 0 && name.Brackets[w.Bracket].IsRound && !IsTagBracket(name, w.Bracket))
                    {
                        continue;
                    }

                    end = name.Brackets[w.Bracket].Open;
                    break;
                }

                if (w.Class == WordClass.Technical)
                {
                    end = w.Start;
                    break;
                }

                if (w.Kind == WordKind.Mark)
                {
                    name.Drop(w.Start, w.End);
                    continue;
                }

                words++;
                lastWord = i;
                if (w.Class == WordClass.Text && w.Kind != WordKind.Number)
                {
                    bool isPart = w.Kind == WordKind.Cjk && w.End - w.Start == 1 && SinglePartWords.IndexOf(name.Text[w.Start]) >= 0;
                    letters += isPart ? 0 : w.Kind == WordKind.Cjk ? 2 : w.End - w.Start;
                }
            }

            // "Show.S01E02-GROUP"
            bool isGroup = words == 1 && start + 1 == name.Words[lastWord].Start && name.Text[start] == '-' &&
                           (name.IsDotted || name.IsUpperCase(lastWord)) && name.Words[lastWord].Kind != WordKind.Cjk;
            if (letters < 2 || isGroup)
            {
                return string.Empty;
            }

            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Start >= start && w.End <= end && w.Kind == WordKind.Cjk && w.Class == WordClass.Filler)
                {
                    name.Drop(w.Start, w.End);
                }
            }

            DropTrailingJargon(name, start, end);
            return name.Compose(start, end);
        }

        // "Title BD", "Name CHS": capitals behind a title written in mixed case or in Han characters.
        private static void DropTrailingJargon(ReleaseName name, int start, int end)
        {
            int last = name.WordCount - 1;
            while (last >= 0 && name.Words[last].Start >= end)
            {
                last--;
            }

            int first = last;
            bool isMixedCase = false;
            while (first >= 0 && name.Words[first].Start >= start)
            {
                isMixedCase |= !name.IsUpperCase(first) || name.Words[first].Kind == WordKind.Cjk;
                first--;
            }

            for (int i = last; i > first + 1 && isMixedCase; i--)
            {
                if (name.Dropped[name.Words[i].Start])
                {
                    continue;
                }

                if (name.Words[i].Class != WordClass.Jargon || !name.IsUpperCase(i))
                {
                    break;
                }

                name.Drop(name.Words[i].Start, name.Words[i].End);
            }
        }

        // A name without an episode: only the release group and technical information go.
        private static string ReadWholeTitle(ReleaseName name, int group)
        {
            bool hasFreeText = HasText(name, 0, name.Length, -1);
            if (group >= 0 && (hasFreeText || IsGroupName(name, group)))
            {
                name.DropBracket(group);
            }

            for (int i = 0; i < name.BracketCount; i++)
            {
                if (name.Brackets[i].IsJargon && !name.Brackets[i].IsRound)
                {
                    name.DropBracket(i);
                }
                else if (!hasFreeText)
                {
                    name.Drop(name.Brackets[i].Open, name.Brackets[i].Open + 1);
                    name.Drop(name.Brackets[i].Close, name.Brackets[i].Close + 1);
                }
            }

            int end = name.Length;
            bool hasTitle = false;
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Bracket >= 0)
                {
                    continue;
                }

                if (w.Class == WordClass.Technical)
                {
                    if (hasTitle)
                    {
                        end = w.Start;
                        break;
                    }

                    name.Drop(w.Start, w.End);
                }

                hasTitle |= w.Class != WordClass.Technical;
            }

            if (end < name.Length)
            {
                DropTrailingJargon(name, 0, end);
            }

            string title = name.Compose(0, end);
            return title.Length > 0 ? title : name.Source;
        }

        private static bool HasText(ReleaseName name, int start, int end, int bracket)
        {
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Start >= start && w.End <= end && w.Bracket == bracket && w.Kind != WordKind.Mark && !name.Dropped[w.Start] &&
                    (w.Class == WordClass.Text || w.Class == WordClass.Special))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsTagBracket(ReleaseName name, int bracket)
        {
            return name.Brackets[bracket].IsTechnical || name.Brackets[bracket].IsJargon;
        }

        private static void DropTechnicalBrackets(ReleaseName name)
        {
            for (int i = 0; i < name.BracketCount; i++)
            {
                if (name.Brackets[i].IsTechnical)
                {
                    name.DropBracket(i);
                }
            }
        }

        private static int GetBracketAt(ReleaseName name, int position)
        {
            for (int i = 0; i < name.BracketCount; i++)
            {
                if (name.Brackets[i].Open < position && position < name.Brackets[i].Close)
                {
                    return i;
                }
            }

            return -1;
        }

        // 第2期 next to an episode is a season.
        private static int ReadPeriodSeason(ReleaseName name, EpisodeMarker marker)
        {
            for (int i = 0; i < name.MarkCount; i++)
            {
                NameMark mark = name.Marks[i];
                if (mark.Kind == MarkKind.Period && mark.Start != marker.Start && mark.Number > 0 && mark.Number <= 10 && mark.RangeEnd == 0)
                {
                    return mark.Number;
                }
            }

            return 0;
        }

        // ------------------------------------------------------------------ tags

        private static string ReadResolution(ReleaseName name)
        {
            string best = string.Empty;
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord w = name.Words[i];
                if (w.Class != WordClass.Technical)
                {
                    continue;
                }

                if (w.Kind == WordKind.Number && i + 1 < name.WordCount && name.Words[i + 1].Class == WordClass.Technical)
                {
                    // "1920 x 1080", "1920*1080"
                    int second = name.IsWord(i + 1, "X") ? i + 2 : i + 1;
                    if (second < name.WordCount && name.Words[second].Kind == WordKind.Number && w.End - w.Start >= 3 &&
                        name.Words[second].End - name.Words[second].Start >= 3)
                    {
                        return FormatSize(name.ReadDigits(w.Start, w.End), name.ReadDigits(name.Words[second].Start, name.Words[second].End));
                    }
                }
                else if (w.Kind == WordKind.Mixed && name.TryReadSize(w.Start, w.End, out int width, out int height))
                {
                    return FormatSize(width, height);
                }
                else if (best.Length == 0)
                {
                    best = ReadResolutionName(name, i);
                }
            }

            return best;
        }

        // 1080p, 1080i, 1080p60, 4K, UHD.
        private static string ReadResolutionName(ReleaseName name, int word)
        {
            NameWord w = name.Words[word];
            if (name.IsWord(word, "UHD"))
            {
                return "4K";
            }

            if (name.IsWord(word, "FHD"))
            {
                return "1080p";
            }

            int digits = w.Start;
            while (digits < w.End && ReleaseName.IsDigit(name.Text[digits]))
            {
                digits++;
            }

            if (digits == w.Start && name.TryReadPrefixedHeight(w.Start, w.End, out int height) && height > 0)
            {
                return FormatHeight(height);
            }

            if (digits == w.Start || digits == w.End)
            {
                return string.Empty;
            }

            char unit = ReleaseVocabulary.ToUpper(name.Text[digits]);
            int value = name.ReadDigits(w.Start, digits);
            if (unit == 'K')
            {
                return value == 4 ? "4K" : value == 8 ? "8K" : string.Empty;
            }

            return unit == 'P' || unit == 'I' ? FormatHeight(value) : string.Empty;
        }

        private static string FormatSize(int width, int height)
        {
            if (width >= 7680)
            {
                return "8K";
            }

            if (width >= 3840)
            {
                return "4K";
            }

            // Wide films are cropped in height and old ones in width; both are still named after the full picture.
            bool isStandard = (width == 2560 && height >= 1060) || (width == 1920 && height >= 780) || (width == 1280 && height >= 520) ||
                              (width == 1440 && height == 1080) || (width == 960 && height == 720);
            return isStandard ? FormatHeight(width == 2560 ? 1440 : width == 1920 || width == 1440 ? 1080 : 720) : FormatNumber(width) + "×" + FormatNumber(height);
        }

        private static string FormatHeight(int height)
        {
            switch (height)
            {
                case 4320:
                    return "8K";
                case 2160:
                    return "4K";
                case 1080:
                    return "1080p";
                case 720:
                    return "720p";
                default:
                    return FormatNumber(height) + "p";
            }
        }

        private static string ReadCodec(ReleaseName name)
        {
            for (int i = 0; i < name.WordCount; i++)
            {
                if (name.Words[i].Class != WordClass.Technical)
                {
                    continue;
                }

                if (name.IsWord(i, "HEVC") || name.IsWord(i, "H265") || name.IsWord(i, "X265") || name.IsWord(i, "MA10P") || IsSplitCodec(name, i, "265"))
                {
                    return "HEVC";
                }

                if (name.IsWord(i, "AVC") || name.IsWord(i, "H264") || name.IsWord(i, "X264") || name.IsWord(i, "HI10P") || name.IsWord(i, "HI10") ||
                    IsSplitCodec(name, i, "264"))
                {
                    return "AVC";
                }

                if (name.IsWord(i, "AV1"))
                {
                    return "AV1";
                }

                if (name.IsWord(i, "VP9"))
                {
                    return "VP9";
                }
            }

            return string.Empty;
        }

        private static bool IsSplitCodec(ReleaseName name, int word, string number)
        {
            return (name.IsWord(word, "H") || name.IsWord(word, "X")) && word + 1 < name.WordCount && name.IsWord(word + 1, number);
        }

        // ------------------------------------------------------------------ text

        private static string FormatEpisode(EpisodeMarker marker)
        {
            string text = marker.Number >= 0 ? FormatNumber(marker.Number) : string.Empty;
            if (marker.Fraction >= 0)
            {
                text += "." + FormatNumber(marker.Fraction);
            }

            if (marker.RangeEnd > 0)
            {
                text += "-" + FormatNumber(marker.RangeEnd);
            }

            return marker.Special == null ? text : marker.Special + text;
        }

        private static string FormatNumber(int value)
        {
            if (value < 0 || value >= SmallNumbers.Length)
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            return SmallNumbers[value] ??= value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
