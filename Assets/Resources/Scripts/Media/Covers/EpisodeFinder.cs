namespace AmblyoBye.Media
{
    /// <summary>The part of a name that says which episode it is.</summary>
    internal struct EpisodeMarker
    {
        /// <summary>Range in ReleaseName.Text.</summary>
        public int Start;
        public int End;

        /// <summary>The bracket around the marker; -1 = none.</summary>
        public int Bracket;

        /// <summary>-1 = none.</summary>
        public int Number;

        /// <summary>The digit in 14.5; -1 = none.</summary>
        public int Fraction;

        /// <summary>Last episode of a file with several of them; 0 = a single one.</summary>
        public int RangeEnd;

        /// <summary>"OP", "SP", "OVA"...; null for a regular episode.</summary>
        public string Special;

        /// <summary>0 = the marker does not name one.</summary>
        public int Season;
    }

    internal struct SeasonMarker
    {
        public int Number;
        public int Start;
        public int End;
    }

    /// <summary>
    /// Finds the episode in a scanned name. Explicit markers always count. A bare number counts only with supporting evidence
    /// (leading zero, dash, own bracket, release group, the name of the folder), because a wrong badge is worse than none.
    /// </summary>
    internal sealed class EpisodeFinder
    {
        private const int NotFound = int.MaxValue;
        private const string OtherUnits =
            " PART PT VOL VOLUME CHAPTER DISC DISK CD MOVIE FILM BOOK ACT STAGE TOP NO LEVEL LV ROUND DAY MARK MK TYPE AREA " +
            "LESSON UNIT SECTION STEP SCENE CLIP TRACK VIDEO VID IMG DSC MVI ";

        private ReleaseName _name;
        private SeasonMarker _season;
        private string _folderSeries;
        private bool _hasFolder;
        private bool _hasSeason;
        private bool _hasResolution;
        private bool _hasGroup;
        private int _firstTitleWord;

        private enum Follow
        {
            End,
            Tag,
            Bracket,
            Year,
            Break,
            Text,
        }

        private struct Number
        {
            public int Value;
            public int Digits;
            public bool IsPadded;
            public int Fraction;
            public int RangeEnd;
            public bool IsRangePadded;
            public int LastWord;
            public int End;
        }

        // ------------------------------------------------------------------ season

        /// <summary>"第2季", "S2", "Season 02", "2nd Season". Quantities such as "12季" are not a season.</summary>
        public static bool TryFindSeason(ReleaseName name, out SeasonMarker season)
        {
            season = default;
            for (int i = 0; i < name.WordCount; i++)
            {
                NameWord word = name.Words[i];
                switch (word.Kind)
                {
                    case WordKind.Mark when name.Marks[word.Mark].Kind == MarkKind.Season:
                        season.Number = name.Marks[word.Mark].Number;
                        season.Start = word.Start;
                        season.End = word.End;
                        break;
                    case WordKind.Mixed when IsSeasonWord(name, word, out int digitsStart):
                        season.Number = name.ReadDigits(digitsStart, word.End);
                        season.Start = word.Start;
                        season.End = word.End;
                        break;
                    case WordKind.Letters when name.IsWord(i, "SEASON"):
                        ReadSeasonPhrase(name, i, ref season);
                        break;
                    case WordKind.Cjk when i + 1 < name.WordCount && IsSmallNumber(name, i + 1) && name.IsPair(i) && EndsWithSeason(name, word):
                        season.Number = name.ReadDigits(name.Words[i + 1].Start, name.Words[i + 1].End);
                        season.Start = word.End - (name.Text[word.End - 1] == '즌' ? 2 : 4);
                        season.End = name.Words[i + 1].End;
                        break;
                }

                if (season.Number > 0 && season.Number < 100)
                {
                    return true;
                }

                season = default;
            }

            return false;
        }

        // "S2" or "Season2", and nothing else in the word.
        private static bool IsSeasonWord(ReleaseName name, NameWord word, out int digitsStart)
        {
            digitsStart = word.End;
            while (ReleaseName.IsDigit(name.Text[digitsStart - 1]))
            {
                digitsStart--;
            }

            int digits = word.End - digitsStart;
            return digits >= 1 && digits <= 2 &&
                   (ReleaseVocabulary.Is(name.Text, word.Start, digitsStart, "S") ||
                    ReleaseVocabulary.Is(name.Text, word.Start, digitsStart, "SEASON"));
        }

        private static void ReadSeasonPhrase(ReleaseName name, int word, ref SeasonMarker season)
        {
            if (word + 1 < name.WordCount && IsSmallNumber(name, word + 1) && name.IsPair(word))
            {
                season.Number = name.ReadDigits(name.Words[word + 1].Start, name.Words[word + 1].End);
                season.Start = name.Words[word].Start;
                season.End = name.Words[word + 1].End;
            }
            else if (word > 0 && name.IsPair(word - 1) && ReadOrdinal(name, word - 1, out season.Number))
            {
                season.Start = name.Words[word - 1].Start;
                season.End = name.Words[word].End;
            }
        }

        private static bool ReadOrdinal(ReleaseName name, int word, out int value)
        {
            NameWord w = name.Words[word];
            value = 0;
            if (w.Kind == WordKind.Mixed)
            {
                int digitsEnd = w.Start;
                while (ReleaseName.IsDigit(name.Text[digitsEnd]))
                {
                    digitsEnd++;
                }

                bool isOrdinal = ReleaseVocabulary.Is(name.Text, digitsEnd, w.End, "ST") || ReleaseVocabulary.Is(name.Text, digitsEnd, w.End, "ND") ||
                                 ReleaseVocabulary.Is(name.Text, digitsEnd, w.End, "RD") || ReleaseVocabulary.Is(name.Text, digitsEnd, w.End, "TH");
                value = isOrdinal ? name.ReadDigits(w.Start, digitsEnd) : 0;
            }
            else
            {
                value = name.IsWord(word, "FIRST") ? 1 : name.IsWord(word, "SECOND") ? 2 : name.IsWord(word, "THIRD") ? 3 :
                        name.IsWord(word, "FOURTH") ? 4 : name.IsWord(word, "FIFTH") ? 5 : name.IsWord(word, "SIXTH") ? 6 : 0;
            }

            return value > 0;
        }

        private static bool EndsWithSeason(ReleaseName name, NameWord word)
        {
            int length = word.End - word.Start;
            return (length >= 4 && ReleaseVocabulary.Is(name.Text, word.End - 4, word.End, "シーズン")) ||
                   (length >= 2 && ReleaseVocabulary.Is(name.Text, word.End - 2, word.End, "시즌"));
        }

        private static bool IsSmallNumber(ReleaseName name, int word)
        {
            return name.Words[word].Kind == WordKind.Number && name.Words[word].End - name.Words[word].Start <= 2;
        }

        // ------------------------------------------------------------------ episode

        public bool TryFind(ReleaseName name, int groupBracket, SeasonMarker season, int folderSeason, string folderSeries,
            bool hasFolder, bool hasResolution, out EpisodeMarker marker)
        {
            _name = name;
            _season = season;
            _folderSeries = folderSeries;
            _hasFolder = hasFolder;
            _hasSeason = season.Number > 0 || folderSeason > 0;
            _hasResolution = hasResolution;
            _hasGroup = groupBracket >= 0;
            _firstTitleWord = FindFirstTitleWord(groupBracket);
            return TryFindExplicit(out marker) || TryFindBracketed(out marker) || TryFindInText(true, out marker) ||
                   TryFindInText(false, out marker) || TryFindLeading(out marker);
        }

        private int FindFirstTitleWord(int groupBracket)
        {
            for (int i = 0; i < _name.WordCount; i++)
            {
                NameWord word = _name.Words[i];
                bool isSkipped = word.Class == WordClass.Technical || (word.Bracket >= 0 &&
                    (word.Bracket == groupBracket || _name.Brackets[word.Bracket].IsTechnical || _name.Brackets[word.Bracket].IsJargon));
                if (!isSkipped)
                {
                    return i;
                }
            }

            return _name.WordCount;
        }

        // ------------------------------------------------------------------ explicit markers

        private bool TryFindExplicit(out EpisodeMarker best)
        {
            best = default;
            int bestRank = NotFound;
            for (int i = 0; i < _name.WordCount && bestRank > 0; i++)
            {
                int rank = ReadExplicit(i, out EpisodeMarker marker);
                if (rank < bestRank)
                {
                    best = marker;
                    bestRank = rank;
                }
            }

            return bestRank != NotFound;
        }

        // Returns how reliable the marker is, 0 = best.
        private int ReadExplicit(int word, out EpisodeMarker marker)
        {
            NameWord w = _name.Words[word];
            marker = default;
            if (w.Class == WordClass.Technical)
            {
                return NotFound;
            }

            switch (w.Kind)
            {
                case WordKind.Mark:
                    return ReadMark(word, out marker);
                case WordKind.Mixed:
                    return TryReadSeasonEpisode(word, out marker) ? 0 :
                           TryReadNumberedSpecial(word, out marker) ? 1 :
                           TryReadPrefixed(word, out marker, out bool isReliable) ? (isReliable ? 3 : 4) :
                           TryReadCross(word, out marker) ? 3 : NotFound;
                case WordKind.Letters when w.Class == WordClass.Special:
                    return ReadSpecialWord(word, out marker);
                case WordKind.Letters when IsEpisodeWord(word) && IsNear(word) && TryReadNumber(word + 1, out Number number):
                    marker = Create(w.Start, word, number);
                    return 3;
                case WordKind.Number when w.Start > 0 && _name.Text[w.Start - 1] == '#' && TryReadNumber(word, out Number number):
                    marker = Create(w.Start - 1, word, number);
                    return number.Digits <= 3 && (number.IsPadded || GetFollow(number.LastWord) != Follow.Text || MatchesFolder(w.Start)) ? 6 : NotFound;
                default:
                    return NotFound;
            }
        }

        private int ReadMark(int word, out EpisodeMarker marker)
        {
            NameMark mark = _name.Marks[_name.Words[word].Mark];
            marker = new EpisodeMarker
            {
                Start = mark.Start,
                End = mark.End,
                Bracket = _name.Words[word].Bracket,
                Number = mark.Number,
                Fraction = mark.Fraction,
                RangeEnd = mark.RangeEnd,
            };

            switch (mark.Kind)
            {
                case MarkKind.Episode:
                    return mark.IsOrdinal ? 2 : 5;
                case MarkKind.Period:
                    // Shows count their episodes in 期, animation counts its seasons in 期.
                    return mark.IsOrdinal && (mark.Number > 10 || _hasSeason) ? 7 : NotFound;
                default:
                    return NotFound;
            }
        }

        // S02E14, S01E01E02, S01E01-E02, S00E03.
        private bool TryReadSeasonEpisode(int word, out EpisodeMarker marker)
        {
            marker = default;
            NameWord w = _name.Words[word];
            if (ReleaseVocabulary.ToUpper(_name.Text[w.Start]) != 'S')
            {
                return false;
            }

            int position = w.Start + 1;
            while (position < w.End && ReleaseName.IsDigit(_name.Text[position]))
            {
                position++;
            }

            int seasonDigits = position - w.Start - 1;
            if (seasonDigits == 0 || seasonDigits > 4 || position >= w.End || ReleaseVocabulary.ToUpper(_name.Text[position]) != 'E')
            {
                return false;
            }

            int season = _name.ReadDigits(w.Start + 1, position);
            position++;
            if (position < w.End && ReleaseVocabulary.ToUpper(_name.Text[position]) == 'P')
            {
                position++;
            }

            if (!TryReadNumber(word, position, out Number number))
            {
                return false;
            }

            marker = Create(w.Start, word, number);
            marker.Season = season < 100 ? season : 0;
            marker.Special = season == 0 ? "SP" : null;
            return true;
        }

        // 2x14. Pictures (896x672) and products (10x10) are excluded by the number of digits.
        private bool TryReadCross(int word, out EpisodeMarker marker)
        {
            marker = default;
            NameWord w = _name.Words[word];
            int cross = w.Start;
            while (cross < w.End && ReleaseName.IsDigit(_name.Text[cross]))
            {
                cross++;
            }

            int seasonDigits = cross - w.Start;
            if (seasonDigits == 0 || seasonDigits > 2 || cross >= w.End || ReleaseVocabulary.ToUpper(_name.Text[cross]) != 'X' ||
                !TryReadNumber(word, cross + 1, out Number number) || number.Digits < 2 || (number.Digits > 2 && !number.IsPadded))
            {
                return false;
            }

            marker = Create(w.Start, word, number);
            marker.Season = _name.ReadDigits(w.Start, cross);
            return marker.Season > 0 && (seasonDigits == 1 || _name.Text[w.Start] == '0' || number.IsPadded);
        }

        // EP14, E14.
        private bool TryReadPrefixed(int word, out EpisodeMarker marker, out bool isReliable)
        {
            marker = default;
            isReliable = false;
            NameWord w = _name.Words[word];
            int digits = w.Start;
            while (digits < w.End && !ReleaseName.IsDigit(_name.Text[digits]))
            {
                digits++;
            }

            isReliable = ReleaseVocabulary.Is(_name.Text, w.Start, digits, "EP") || ReleaseVocabulary.Is(_name.Text, w.Start, digits, "EPS") ||
                         ReleaseVocabulary.Is(_name.Text, w.Start, digits, "EPISODE");
            if ((!isReliable && !ReleaseVocabulary.Is(_name.Text, w.Start, digits, "E")) || !TryReadNumber(word, digits, out Number number))
            {
                return false;
            }

            marker = Create(w.Start, word, number);
            if (isReliable)
            {
                return true;
            }

            // A lone E is also a car, a trade fair or a food additive.
            if (number.Digits == 4 && ReleaseName.IsYearNumber(number.Value))
            {
                return false;
            }

            Follow follow = GetFollow(number.LastWord);
            bool isClosed = follow != Follow.Text && follow != Follow.Year;
            bool hasSupport = _hasSeason || _hasGroup || (_name.IsDotted && word > _firstTitleWord) || IsAfterCjk(word) || MatchesFolder(w.Start);
            return number.IsPadded || (number.Digits == 1 ? isClosed : isClosed || hasSupport);
        }

        // OP1, NCED2, SP03, OVA2.
        private bool TryReadNumberedSpecial(int word, out EpisodeMarker marker)
        {
            marker = default;
            NameWord w = _name.Words[word];
            int digits = w.Start;
            while (digits < w.End && !ReleaseName.IsDigit(_name.Text[digits]))
            {
                digits++;
            }

            if (ReleaseVocabulary.Find(_name.Text, w.Start, digits) != WordClass.Special || !TryReadNumber(word, digits, out Number number) ||
                number.Digits > 2)
            {
                return false;
            }

            bool isBonusEpisode = IsBonusEpisode(w.Start, digits);
            bool isFirst = word == _firstTitleWord && w.Bracket < 0;
            Follow follow = GetFollow(number.LastWord);
            if ((!isBonusEpisode && !IsUpperCase(w.Start, digits)) || (isFirst && follow == Follow.Text))
            {
                return false;
            }

            marker = Create(w.Start, word, number);
            marker.Special = GetBadge(w.Start, digits);
            return true;
        }

        // "OVA", "SP 02", "OVA - 02", "[OVA][02]", "SP 第1集".
        private int ReadSpecialWord(int word, out EpisodeMarker marker)
        {
            NameWord w = _name.Words[word];
            marker = default;
            bool isFirst = word == _firstTitleWord && w.Bracket < 0;
            bool isBonusEpisode = IsBonusEpisode(w.Start, w.End);
            if ((!isBonusEpisode && !_name.IsUpperCase(word)) || (_name.IsWord(word, "SP") && !_name.IsUpperCase(word)))
            {
                return NotFound;
            }

            // "Title Special 2" is a bonus episode, "Special 26" is a film.
            bool isSpecialWord = _name.IsWord(word, "SPECIAL");
            bool canHaveNumber = !isSpecialWord || (!isFirst && word > 0 && _name.Words[word - 1].Bracket == w.Bracket);
            if (word + 1 < _name.WordCount && canHaveNumber && TryReadSpecialNumber(word, out Number number))
            {
                marker = Create(w.Start, word, number);
                marker.Special = GetBadge(w.Start, w.End);
                return isFirst && GetFollow(number.LastWord) == Follow.Text ? NotFound : 1;
            }

            if (isSpecialWord)
            {
                return NotFound;
            }

            bool isAlone = w.Bracket >= 0 && (word == 0 || _name.Words[word - 1].Bracket != w.Bracket) && GetFollow(word) == Follow.End;
            bool isOnlyWord = isFirst && GetFollow(word) == Follow.End;
            bool isLast = !isFirst && GetFollow(word) <= Follow.Bracket;
            bool isOva = !isFirst && isBonusEpisode && !_name.IsWord(word, "SP") && _name.IsUpperCase(word);
            if (!isAlone && !isOnlyWord && !isLast && !isOva)
            {
                return NotFound;
            }

            marker = new EpisodeMarker
            {
                Start = w.Start, End = w.End, Bracket = w.Bracket, Number = -1, Fraction = -1, Special = GetBadge(w.Start, w.End),
            };
            return isAlone ? 1 : 8;
        }

        private bool TryReadSpecialNumber(int word, out Number number)
        {
            int next = word + 1;
            NameWord w = _name.Words[next];
            if (w.Kind == WordKind.Mark)
            {
                NameMark mark = _name.Marks[w.Mark];
                number = new Number { Value = mark.Number, Fraction = -1, RangeEnd = mark.RangeEnd, LastWord = next, End = mark.End };
                return mark.Kind == MarkKind.Episode;
            }

            int digits = w.Start;
            if (w.Kind == WordKind.Mixed && (StartsWithPrefix(w, "EP") || StartsWithPrefix(w, "E")))
            {
                digits += StartsWithPrefix(w, "EP") ? 2 : 1;
            }

            if (w.Kind == WordKind.Cjk || w.Kind == WordKind.Letters || w.Class == WordClass.Technical || !TryReadNumber(next, digits, out number))
            {
                number = default;
                return false;
            }

            bool isOwnBracket = w.Bracket != _name.Words[word].Bracket;
            Follow follow = GetFollow(number.LastWord);
            return number.Digits <= 2 && (isOwnBracket ? follow == Follow.End : number.IsPadded || follow <= Follow.Bracket || follow == Follow.Break);
        }

        // ------------------------------------------------------------------ bare numbers

        // [14], [14v2], [01-12], (05).
        private bool TryFindBracketed(out EpisodeMarker marker)
        {
            marker = default;
            for (int word = _name.WordCount - 1; word >= 0; word--)
            {
                NameWord w = _name.Words[word];
                if (w.Bracket < 0 || (word > 0 && _name.Words[word - 1].Bracket == w.Bracket) || !TryReadNumber(word, out Number number) ||
                    GetFollow(number.LastWord) != Follow.End || !IsEpisodeNumber(number, w.Start))
                {
                    continue;
                }

                // "(1)" marks a second download and "(500) Days" is a title.
                bool isRound = _name.Brackets[w.Bracket].IsRound;
                bool isFirst = word == _firstTitleWord && HasTitleWordAfter(number.LastWord);
                if (number.IsPadded || (!isRound && (!isFirst || _hasFolder)) || (isRound && !isFirst && _hasGroup && number.Digits > 1))
                {
                    marker = Create(w.Start, word, number);
                    return true;
                }
            }

            return false;
        }

        // "Title - 14" or, with more evidence, "Title 14". The last number of the title counts.
        private bool TryFindInText(bool afterBreak, out EpisodeMarker marker)
        {
            marker = default;
            for (int word = _name.WordCount - 1; word >= _firstTitleWord; word--)
            {
                NameWord w = _name.Words[word];
                bool isFirst = word == _firstTitleWord;
                if (w.Class == WordClass.Technical || (w.Kind != WordKind.Number && w.Kind != WordKind.Mixed) ||
                    (w.Bracket >= 0 && (_name.Brackets[w.Bracket].IsTechnical || (!isFirst && w.Bracket != _name.Words[word - 1].Bracket))))
                {
                    continue;
                }

                int start = w.Start;
                if ((isFirst || !TryReadNumber(word, out Number number)) && (afterBreak || !TryReadAttached(word, out start, out number)))
                {
                    continue;
                }

                bool isEpisode = IsEpisodeNumber(number, start) &&
                                 (afterBreak ? IsEpisodeAfterBreak(word, number) : IsTrailingEpisode(word, start, number));
                if (isEpisode)
                {
                    marker = Create(start, word, number);
                    return true;
                }
            }

            return false;
        }

        private bool IsEpisodeAfterBreak(int word, Number number)
        {
            if (!_name.HasBreak(_name.Words[word - 1].End, _name.Words[word].Start) || IsPartOfDate(word))
            {
                return false;
            }

            bool hasSupport = _hasSeason || MatchesFolder(_name.Words[word].Start);
            return (GetFollow(number.LastWord) != Follow.Text || number.IsPadded || hasSupport) &&
                   (number.Digits > 1 || _hasGroup || hasSupport);
        }

        private bool IsTrailingEpisode(int word, int start, Number number)
        {
            Follow follow = GetFollow(number.LastWord);
            if (follow > Follow.Bracket && follow != Follow.Break)
            {
                return false;
            }

            bool isAttached = start > _name.Words[word].Start;
            if (isAttached)
            {
                return MatchesFolder(start);
            }

            if (IsOtherUnit(word - 1) || IsPartOfDate(word))
            {
                return false;
            }

            if (MatchesFolder(start) || (_season.Number > 0 && _name.Words[word - 1].End == _season.End))
            {
                return true;
            }

            // 007 is an agent and IMG_0707 a photo.
            bool isAgent = number.Value == 7 && number.Digits == 3;
            if (number.IsPadded)
            {
                return number.Digits <= 3 && !isAgent;
            }

            // "[Group] Title 14 [1080p]", but neither "Apollo 13" nor "U-571".
            bool isRelease = _hasGroup && (follow == Follow.Tag || follow == Follow.Bracket) && !_name.IsJoinedBy(word - 1, '-');
            return number.Digits > 1 && follow != Follow.Break && (isRelease || _hasSeason);
        }

        // "2019-04-05", "2019.05"
        private bool IsPartOfDate(int word)
        {
            return _name.Words[word - 1].Kind == WordKind.Number && (_name.IsJoinedBy(word - 1, '-') || _name.IsJoinedBy(word - 1, '.'));
        }

        // "01 Title", "1. Title", or a name that is nothing but a number.
        private bool TryFindLeading(out EpisodeMarker marker)
        {
            marker = default;
            int word = _firstTitleWord;
            if (word >= _name.WordCount || _name.Words[word].Bracket >= 0 || !TryReadNumber(word, out Number number) ||
                !IsEpisodeNumber(number, _name.Words[word].Start))
            {
                return false;
            }

            marker = Create(_name.Words[word].Start, word, number);
            if (!HasTitleWordAfter(number.LastWord))
            {
                return GetFollow(number.LastWord) <= Follow.Bracket;
            }

            // "12 Angry Men", "07-Ghost" and everything in a folder that begins with the same number.
            if ((number.Value == 7 && number.Digits == 3) || _name.Words[word].Kind == WordKind.Mixed && !number.IsPadded || FolderBeginsWith(number.Value))
            {
                return false;
            }

            int end = number.End;
            char next = end < _name.Length ? _name.Text[end] : ' ';
            bool isCjkNext = number.LastWord + 1 < _name.WordCount && _name.Words[number.LastWord + 1].Kind == WordKind.Cjk;
            bool isSpaced = end + 1 < _name.Length && _name.Text[end + 1] == ' ';
            bool isList = next == '、' || _name.HasBreak(end, _name.Words[number.LastWord + 1].Start) ||
                          ((next == '.' || next == '-' || next == ',') && (isSpaced || isCjkNext));
            if (number.IsPadded)
            {
                return isList || isCjkNext || next == ' ' || next == '_' || next == '.' || _hasFolder;
            }

            return number.Digits <= 3 && _hasFolder && (isList || (_hasSeason && (next == ' ' || next == '_')));
        }

        private bool IsEpisodeNumber(Number number, int start)
        {
            if (number.Digits == 4 && ReleaseName.IsYearNumber(number.Value))
            {
                return false;
            }

            // Without leading zeros "1-12" is as likely a season with an episode.
            if (number.RangeEnd > 0 && !number.IsRangePadded && _name.Words[number.LastWord].Bracket < 0)
            {
                return false;
            }

            return !ReleaseName.IsPictureSize(number.Value) || _hasResolution || MatchesFolder(start);
        }

        // ------------------------------------------------------------------ reading numbers

        private bool TryReadNumber(int word, out Number number)
        {
            NameWord w = _name.Words[word];
            number = default;
            return (w.Kind == WordKind.Number || w.Kind == WordKind.Mixed) && w.Class != WordClass.Technical && TryReadNumber(word, w.Start, out number);
        }

        /// <summary>Reads 14, 14v2, 14END, 14.5, 01-12 and, behind a prefix, 01E02 or 01-E02.</summary>
        private bool TryReadNumber(int word, int start, out Number number)
        {
            NameWord w = _name.Words[word];
            char[] text = _name.Text;
            int end = start;
            while (end < w.End && ReleaseName.IsDigit(text[end]))
            {
                end++;
            }

            number = new Number
            {
                Value = _name.ReadDigits(start, end),
                Digits = end - start,
                IsPadded = end - start > 1 && text[start] == '0',
                Fraction = -1,
                LastWord = word,
                End = w.End,
            };
            if (number.Digits == 0 || number.Digits > 4)
            {
                return false;
            }

            if (end < w.End)
            {
                if (ReleaseVocabulary.ToUpper(text[end]) == 'E' && start > w.Start && TryReadPlainDigits(end + 1, w.End, out int last) && last > number.Value)
                {
                    number.RangeEnd = last;
                    number.IsRangePadded = true;
                    return true;
                }

                return IsRemark(end, w.End);
            }

            if (_name.IsJoinedBy(word, '.') && IsRecapFraction(word + 1))
            {
                number.Fraction = text[_name.Words[word + 1].Start] - '0';
                number.LastWord = word + 1;
                number.End = _name.Words[word + 1].End;
                return true;
            }

            if ((_name.IsJoinedBy(word, '-') || _name.IsJoinedBy(word, '~')) && _name.Words[word + 1].Class != WordClass.Technical)
            {
                NameWord next = _name.Words[word + 1];
                int digits = next.Start + (StartsWithPrefix(next, "EP") ? 2 : StartsWithPrefix(next, "E") ? 1 : 0);
                if (TryReadPlainDigits(digits, next.End, out int last) && last > number.Value && !ReleaseName.IsYearNumber(last))
                {
                    number.RangeEnd = last;
                    number.IsRangePadded = digits > next.Start || (number.IsPadded && next.End - digits > 1) || start > w.Start;
                    number.LastWord = word + 1;
                    number.End = next.End;
                }
            }

            return true;
        }

        private bool TryReadPlainDigits(int start, int end, out int value)
        {
            value = 0;
            if (end <= start || end - start > 4)
            {
                return false;
            }

            for (int i = start; i < end; i++)
            {
                if (!ReleaseName.IsDigit(_name.Text[i]))
                {
                    return false;
                }
            }

            value = _name.ReadDigits(start, end);
            return true;
        }

        // Recaps are numbered 14.5; other fractions are audio channels or versions.
        private bool IsRecapFraction(int word)
        {
            NameWord w = _name.Words[word];
            return w.Kind == WordKind.Number && w.End - w.Start == 1 && _name.Text[w.Start] == '5' &&
                   !(_name.IsJoinedBy(word, '.') && _name.Words[word + 1].Kind == WordKind.Number && _name.Words[word + 1].End - _name.Words[word + 1].Start == 1);
        }

        // The number at the end of "Show14" counts only in a folder of that name.
        private bool TryReadAttached(int word, out int start, out Number number)
        {
            NameWord w = _name.Words[word];
            start = w.End;
            number = default;
            while (start > w.Start && ReleaseName.IsDigit(_name.Text[start - 1]))
            {
                start--;
            }

            return w.Kind == WordKind.Mixed && start < w.End && !ReleaseName.IsDigit(_name.Text[w.Start]) && TryReadNumber(word, start, out number);
        }

        // ------------------------------------------------------------------ surroundings

        private Follow GetFollow(int word)
        {
            int bracket = _name.Words[word].Bracket;
            int next = word + 1;
            while (next < _name.WordCount && _name.Words[next].Bracket == bracket && IsRemark(_name.Words[next].Start, _name.Words[next].End))
            {
                next++;
            }

            if (next >= _name.WordCount || (bracket >= 0 && _name.Words[next].Bracket != bracket))
            {
                return Follow.End;
            }

            NameWord w = _name.Words[next];
            if (w.Bracket != bracket)
            {
                NameBracket b = _name.Brackets[w.Bracket];
                return b.IsYear ? Follow.Year : b.IsTechnical || b.IsJargon ? Follow.Tag : Follow.Bracket;
            }

            bool isCount = w.Kind == WordKind.Mark && _name.Marks[w.Mark].Kind == MarkKind.Count;
            if (w.Class == WordClass.Technical || isCount || IsTagTail(next))
            {
                return Follow.Tag;
            }

            return _name.IsYear(next) ? Follow.Year : _name.HasBreak(_name.Words[word].End, w.Start) ? Follow.Break : Follow.Text;
        }

        // Nothing but jargon until a technical word, a bracket or the end.
        private bool IsTagTail(int word)
        {
            int bracket = _name.Words[word].Bracket;
            for (int i = word; i < _name.WordCount && _name.Words[i].Bracket == bracket; i++)
            {
                WordClass wordClass = _name.Words[i].Class;
                if (wordClass == WordClass.Technical)
                {
                    return true;
                }

                if (wordClass != WordClass.Jargon && wordClass != WordClass.Filler)
                {
                    return false;
                }
            }

            return true;
        }

        // "v2", "END", "完": belongs to the number in front of it.
        private bool IsRemark(int start, int end)
        {
            char[] text = _name.Text;
            return (end - start == 2 && ReleaseVocabulary.ToUpper(text[start]) == 'V' && ReleaseName.IsDigit(text[start + 1])) ||
                   ReleaseVocabulary.Is(text, start, end, "END") || ReleaseVocabulary.Is(text, start, end, "FIN") ||
                   ReleaseVocabulary.Is(text, start, end, "FINAL") || ReleaseVocabulary.Is(text, start, end, "完") ||
                   ReleaseVocabulary.Is(text, start, end, "终") || ReleaseVocabulary.Is(text, start, end, "終") ||
                   ReleaseVocabulary.Is(text, start, end, "完结") || ReleaseVocabulary.Is(text, start, end, "完結");
        }

        private bool HasTitleWordAfter(int word)
        {
            for (int i = word + 1; i < _name.WordCount; i++)
            {
                NameWord w = _name.Words[i];
                if (w.Class == WordClass.Technical && w.Bracket < 0)
                {
                    return false;
                }

                if (w.Class == WordClass.Text && w.Kind != WordKind.Number && w.Kind != WordKind.Mark && w.Bracket < 0)
                {
                    return true;
                }
            }

            return false;
        }

        // "Part 2", "Vol. 3" and "Movie 14" are not episodes.
        private bool IsOtherUnit(int word)
        {
            NameWord w = _name.Words[word];
            if (w.Kind == WordKind.Cjk)
            {
                return w.End - w.Start >= 3 && (ReleaseVocabulary.Is(_name.Text, w.End - 3, w.End, "剧场版") || ReleaseVocabulary.Is(_name.Text, w.End - 3, w.End, "劇場版"));
            }

            int length = w.End - w.Start;
            for (int i = 0; w.Kind == WordKind.Letters && i + length + 1 < OtherUnits.Length; i++)
            {
                if (OtherUnits[i] == ' ' && OtherUnits[i + length + 1] == ' ' && MatchesUnit(w.Start, length, i + 1))
                {
                    return true;
                }
            }

            return false;
        }

        private bool MatchesUnit(int start, int length, int unit)
        {
            for (int i = 0; i < length; i++)
            {
                if (ReleaseVocabulary.ToUpper(_name.Text[start + i]) != OtherUnits[unit + i])
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsEpisodeWord(int word)
        {
            return _name.IsWord(word, "EP") || _name.IsWord(word, "EPS") || _name.IsWord(word, "EPISODE");
        }

        // "Ep 14", "Ep. 14", "Episode #14".
        private bool IsNear(int word)
        {
            if (word + 1 >= _name.WordCount || _name.Words[word].Bracket != _name.Words[word + 1].Bracket)
            {
                return false;
            }

            int gap = _name.Words[word + 1].Start - _name.Words[word].End;
            for (int i = _name.Words[word].End; i < _name.Words[word + 1].Start; i++)
            {
                if (" ._-#:".IndexOf(_name.Text[i]) < 0)
                {
                    return false;
                }
            }

            return gap <= 3;
        }

        private bool IsAfterCjk(int word)
        {
            return word > 0 && (_name.Words[word - 1].Kind == WordKind.Cjk || _name.Words[word - 1].Kind == WordKind.Mark);
        }

        private bool StartsWithPrefix(NameWord word, string prefix)
        {
            return word.End - word.Start > prefix.Length && ReleaseVocabulary.Is(_name.Text, word.Start, word.Start + prefix.Length, prefix) &&
                   ReleaseName.IsDigit(_name.Text[word.Start + prefix.Length]);
        }

        private bool IsUpperCase(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (char.IsLower(_name.Text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsBonusEpisode(int start, int end)
        {
            return ReleaseVocabulary.Is(_name.Text, start, end, "SP") || ReleaseVocabulary.Is(_name.Text, start, end, "SPECIAL") ||
                   ReleaseVocabulary.Is(_name.Text, start, end, "OVA") || ReleaseVocabulary.Is(_name.Text, start, end, "OAD");
        }

        // A creditless opening is still opening 1.
        private string GetBadge(int start, int end)
        {
            char[] text = _name.Text;
            return ReleaseVocabulary.Is(text, start, end, "OP") || ReleaseVocabulary.Is(text, start, end, "NCOP") ? "OP" :
                   ReleaseVocabulary.Is(text, start, end, "ED") || ReleaseVocabulary.Is(text, start, end, "NCED") ? "ED" :
                   ReleaseVocabulary.Is(text, start, end, "OVA") ? "OVA" :
                   ReleaseVocabulary.Is(text, start, end, "OAD") ? "OAD" :
                   ReleaseVocabulary.Is(text, start, end, "PV") ? "PV" :
                   ReleaseVocabulary.Is(text, start, end, "CM") ? "CM" : "SP";
        }

        /// <summary>
        /// True when the title in front of <paramref name="end"/> is the series the folder is named after. The folder may say
        /// more, for example a year, but not continue the same word.
        /// </summary>
        private bool MatchesFolder(int end)
        {
            int folder = 0;
            int matched = 0;
            int start = _firstTitleWord < _name.WordCount ? _name.Words[_firstTitleWord].Start : end;
            for (int i = start; i < end; i++)
            {
                char c = _name.Text[i];
                if (_name.Dropped[i] || !char.IsLetterOrDigit(c))
                {
                    continue;
                }

                while (folder < _folderSeries.Length && !char.IsLetterOrDigit(_folderSeries[folder]))
                {
                    folder++;
                }

                if (folder == _folderSeries.Length || char.ToUpperInvariant(_folderSeries[folder]) != char.ToUpperInvariant(c))
                {
                    return false;
                }

                folder++;
                matched++;
            }

            bool isWholeWord = folder == _folderSeries.Length || !char.IsLetterOrDigit(_folderSeries[folder]);
            return matched > 0 && (isWholeWord || (matched > 1 && _folderSeries[folder] >= 0x2E80));
        }

        private bool FolderBeginsWith(int number)
        {
            int value = 0;
            int digits = 0;
            while (digits < _folderSeries.Length && digits < 5 && ReleaseName.IsDigit(_folderSeries[digits]))
            {
                value = value * 10 + (_folderSeries[digits++] - '0');
            }

            return digits > 0 && value == number;
        }

        private EpisodeMarker Create(int start, int firstWord, Number number)
        {
            return new EpisodeMarker
            {
                Start = start,
                End = number.End,
                Bracket = _name.Words[firstWord].Bracket,
                Number = number.Value,
                Fraction = number.Fraction,
                RangeEnd = number.RangeEnd,
            };
        }
    }
}
