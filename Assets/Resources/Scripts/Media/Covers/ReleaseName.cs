using System;
using System.Text;

namespace AmblyoBye.Media
{
    internal enum WordKind : byte
    {
        Number,
        Letters,

        /// <summary>Digits and letters: "S02E14", "x265", "14v2".</summary>
        Mixed,

        /// <summary>A run of Han, kana or Hangul.</summary>
        Cjk,

        /// <summary>A numbered unit such as "第2季" or "第14話"; see <see cref="NameMark"/>.</summary>
        Mark,
    }

    internal struct NameWord
    {
        public int Start;
        public int End;
        public WordKind Kind;
        public WordClass Class;

        /// <summary>Index of the outermost bracket around the word; -1 = none.</summary>
        public int Bracket;

        /// <summary>Index into ReleaseName.Marks for WordKind.Mark.</summary>
        public int Mark;
    }

    internal struct NameBracket
    {
        /// <summary>Positions of the two delimiters.</summary>
        public int Open;
        public int Close;
        public bool IsRound;

        /// <summary>Holds tags, a checksum or a date.</summary>
        public bool IsTechnical;

        /// <summary>Holds nothing but jargon and filler words.</summary>
        public bool IsJargon;
        public bool IsYear;
    }

    internal enum MarkKind : byte
    {
        Season,

        /// <summary>第2期: the season of a series or the episode of a show.</summary>
        Period,
        Episode,

        /// <summary>全26集, 12季: how many there are, not which one this is.</summary>
        Count,
    }

    internal struct NameMark
    {
        public int Start;
        public int End;
        public MarkKind Kind;
        public int Number;

        /// <summary>0 = not a range.</summary>
        public int RangeEnd;

        /// <summary>Digits after the point; -1 = none.</summary>
        public int Fraction;

        /// <summary>Written with 第, so it cannot be a quantity.</summary>
        public bool IsOrdinal;
    }

    /// <summary>
    /// A file or folder name, split into words, brackets and numbered units. Full-width forms and bracket styles are folded
    /// one by one, so that every position is valid in both the folded text and the original. The buffers are reused.
    /// </summary>
    internal sealed class ReleaseName
    {
        public const int MaxLength = 400;
        private const int MaxWords = 160;
        private const int MaxBrackets = 32;
        private const int MaxMarks = 16;
        private const int MaxNumberDigits = 4;

        private const string HanDigits = "零一二三四五六七八九";
        private const string QuantityPrefixes = "全共总總至到前后後近每更新已";
        private const string OpeningQuotes = "「『《〈“‘";
        private const string ClosingQuotes = "」』》〉”’";

        private enum CharType : byte
        {
            Separator,
            Digit,
            Letter,
            Cjk,
        }

        public readonly char[] Text = new char[MaxLength];
        public readonly NameWord[] Words = new NameWord[MaxWords];
        public readonly NameBracket[] Brackets = new NameBracket[MaxBrackets];
        public readonly NameMark[] Marks = new NameMark[MaxMarks];

        /// <summary>Positions that do not belong to a title; filled by the parser and respected by <see cref="Compose"/>.</summary>
        public readonly bool[] Dropped = new bool[MaxLength];

        private readonly char[] _output = new char[MaxLength * 2];

        public string Source { get; private set; }

        public int Length { get; private set; }

        public int WordCount { get; private set; }

        public int BracketCount { get; private set; }

        public int MarkCount { get; private set; }

        /// <summary>Dots stand for spaces: "Some.Show.S01E02.1080p".</summary>
        public bool IsDotted { get; private set; }

        /// <summary>False for an empty or absurdly long name.</summary>
        public bool Scan(string source)
        {
            Source = Prepare(source);
            Length = 0;
            WordCount = 0;
            BracketCount = 0;
            MarkCount = 0;
            if (Source.Length == 0 || Source.Length > MaxLength)
            {
                return false;
            }

            Length = Source.Length;
            for (int i = 0; i < Length; i++)
            {
                Text[i] = Fold(Source[i]);
            }

            Array.Clear(Dropped, 0, Length);
            FindBrackets();
            FindMarks();
            SplitWords();
            ClassifyWords();
            ClassifyBrackets();
            IsDotted = FindDottedStyle();
            return true;
        }

        // ------------------------------------------------------------------ queries

        public static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        public bool IsWord(int word, string upperCaseWord)
        {
            return ReleaseVocabulary.Is(Text, Words[word].Start, Words[word].End, upperCaseWord);
        }

        /// <summary>True for a Latin word without lower-case letters.</summary>
        public bool IsUpperCase(int word)
        {
            for (int i = Words[word].Start; i < Words[word].End; i++)
            {
                if (char.IsLower(Text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A four-digit number that reads as the year of a production.</summary>
        public bool IsYear(int word)
        {
            NameWord w = Words[word];
            return w.Kind == WordKind.Number && w.End - w.Start == 4 && IsYearNumber(ReadDigits(w.Start, w.End));
        }

        public static bool IsYearNumber(int value)
        {
            return value >= 1900 && value <= 2099;
        }

        /// <summary>A bare number that is more likely the size of the picture than an episode.</summary>
        public static bool IsPictureSize(int value)
        {
            return value == 480 || value == 576 || value == 720 || value == 1080 || value == 1280 || value == 1440 || value == 2160;
        }

        public int ReadDigits(int start, int end)
        {
            int value = 0;
            for (int i = start; i < end && i < start + 9; i++)
            {
                value = value * 10 + (Text[i] - '0');
            }

            return value;
        }

        /// <summary>True when two neighbouring words are joined by exactly this character.</summary>
        public bool IsJoinedBy(int firstWord, char joint)
        {
            return firstWord + 1 < WordCount && Words[firstWord + 1].Start == Words[firstWord].End + 1 &&
                   Text[Words[firstWord].End] == joint;
        }

        /// <summary>True when at most one separator and no bracket lies between two neighbouring words.</summary>
        public bool IsPair(int firstWord)
        {
            if (firstWord + 1 >= WordCount || Words[firstWord].Bracket != Words[firstWord + 1].Bracket)
            {
                return false;
            }

            int gap = Words[firstWord + 1].Start - Words[firstWord].End;
            return gap == 0 || (gap == 1 && " ._-".IndexOf(Text[Words[firstWord].End]) >= 0);
        }

        /// <summary>A dash with a space on at least one side, a colon or an opening quote: what follows is something new.</summary>
        public bool HasBreak(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (Text[i] == ':' || OpeningQuotes.IndexOf(Text[i]) >= 0)
                {
                    return true;
                }

                if (Text[i] == '-' && ((i > 0 && IsBlank(Text[i - 1])) || (i + 1 < Length && IsBlank(Text[i + 1]))))
                {
                    return true;
                }
            }

            return false;
        }

        public void Drop(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                Dropped[i] = true;
            }
        }

        public void DropBracket(int bracket)
        {
            Drop(Brackets[bracket].Open, Brackets[bracket].Close + 1);
        }

        /// <summary>
        /// The original characters of a range without the dropped ones: spaces collapsed, underscores and separating dots
        /// turned into spaces, separators trimmed and enclosing quotes removed. Empty when nothing is left.
        /// </summary>
        public string Compose(int start, int end)
        {
            int length = 0;
            bool isChanged = false;
            bool isSpacePending = false;
            for (int i = start; i < end; i++)
            {
                if (Dropped[i] || IsBlank(Text[i]) || (Text[i] == '.' && IsSeparatingDot(i)))
                {
                    isSpacePending = length > 0;
                    continue;
                }

                // Left over on both sides of something that was dropped: "Title -  - Subtitle".
                if (Text[i] == '-' && isSpacePending && _output[length - 1] == '-')
                {
                    continue;
                }

                if (isSpacePending)
                {
                    isChanged |= Source[i - 1] != ' ';
                    _output[length++] = ' ';
                    isSpacePending = false;
                }

                _output[length++] = Source[i];
            }

            int first = 0;
            while (first < length && IsLeadingJunk(first, length, start))
            {
                first++;
            }

            while (length > first && IsTrailingJunk(first, length - 1))
            {
                length--;
            }

            int quote = length - first > 2 ? OpeningQuotes.IndexOf(_output[first]) : -1;
            if (quote >= 0 && _output[length - 1] == ClosingQuotes[quote] &&
                Array.IndexOf(_output, ClosingQuotes[quote], first, length - 1 - first) < 0)
            {
                first++;
                length--;
            }

            int count = length - first;
            if (count == Source.Length && !isChanged)
            {
                return Source;
            }

            return count <= 0 ? string.Empty : new string(_output, first, count);
        }

        // ------------------------------------------------------------------ folding

        // Names written by macOS hold decomposed kana and accents; names copied from web pages hold invisible characters.
        private static string Prepare(string source)
        {
            if (string.IsNullOrEmpty(source))
            {
                return string.Empty;
            }

            bool isDecomposed = false;
            bool hasInvisible = false;
            foreach (char c in source)
            {
                if (c < 0x0300)
                {
                    hasInvisible |= c < ' ';
                    continue;
                }

                isDecomposed |= c <= 0x036F || (c >= 0x1100 && c <= 0x11FF) || c == 0x3099 || c == 0x309A;
                hasInvisible |= IsInvisible(c);
            }

            if (hasInvisible)
            {
                var visible = new StringBuilder(source.Length);
                foreach (char c in source)
                {
                    if (c >= ' ' && !IsInvisible(c))
                    {
                        visible.Append(c);
                    }
                }

                source = visible.ToString();
            }

            if (isDecomposed)
            {
                try
                {
                    source = source.Normalize(NormalizationForm.FormC);
                }
                catch (Exception)
                {
                    // Invalid surrogates, or a platform without normalization data: the text is usable as it is.
                }
            }

            return source.Trim();
        }

        private static bool IsInvisible(char c)
        {
            return (c >= 0x200B && c <= 0x200F) || (c >= 0x202A && c <= 0x202E) || (c >= 0x2060 && c <= 0x2064) || c == 0xFEFF;
        }

        private static char Fold(char c)
        {
            if (c < 0x80)
            {
                return c;
            }

            if (c >= 0xFF01 && c <= 0xFF5E)
            {
                return (char)(c - 0xFEE0);
            }

            switch (c)
            {
                case '\u00A0':
                case '\u3000':
                    return ' ';
                case '【':
                case '〔':
                case '〖':
                    return '[';
                case '】':
                case '〕':
                case '〗':
                    return ']';
                case '\u2010':
                case '\u2011':
                case '\u2012':
                case '\u2013':
                case '\u2014':
                case '\u2015':
                case '\u2212':
                    return '-';
                case '\u301C':
                    return '~';
                case '×':
                    return 'x';
                case '〇':
                    return '零';
                default:
                    return c >= 0x2000 && c <= 0x200A ? ' ' : c;
            }
        }

        private static bool IsBlank(char c)
        {
            return c == ' ' || c == '_' || c == '\t';
        }

        private static CharType TypeOf(char c)
        {
            if (c < 0x80)
            {
                int lower = c | 0x20;
                return IsDigit(c) ? CharType.Digit : lower >= 'a' && lower <= 'z' ? CharType.Letter : CharType.Separator;
            }

            if (c < 0x2E80)
            {
                return char.IsLetter(c) ? CharType.Letter : CharType.Separator;
            }

            bool isCjk = (c >= 0x3041 && c <= 0x30FF && c != '・') || (c >= 0x3400 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7A3) ||
                         (c >= 0xD800 && c <= 0xDFFF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF66 && c <= 0xFF9F) ||
                         (c >= 0x3105 && c <= 0x31FF) || c == '々' || c <= 0x2FDF;
            return isCjk ? CharType.Cjk : char.IsLetter(c) ? CharType.Letter : CharType.Separator;
        }

        private bool FindDottedStyle()
        {
            int dots = 0;
            for (int i = 0; i < Length; i++)
            {
                if (Text[i] == ' ')
                {
                    return false;
                }

                dots += Text[i] == '.' ? 1 : 0;
            }

            return dots >= 2 || (dots == 1 && HasTechnicalWord());
        }

        private bool HasTechnicalWord()
        {
            for (int i = 0; i < WordCount; i++)
            {
                if (Words[i].Class == WordClass.Technical)
                {
                    return true;
                }
            }

            return false;
        }

        // "3.0", "1.11" and "2023.07.15" keep their dots; "Title.3.2010" does not.
        private bool IsSeparatingDot(int position)
        {
            if (!IsDotted)
            {
                return false;
            }

            int before = position;
            while (before > 0 && IsDigit(Text[before - 1]))
            {
                before--;
            }

            int after = position + 1;
            while (after < Length && IsDigit(Text[after]))
            {
                after++;
            }

            int digitsBefore = position - before;
            int digitsAfter = after - position - 1;
            bool isNumberBefore = digitsBefore == 1 || digitsBefore == 2 || (digitsBefore == 4 && IsYearNumber(ReadDigits(before, position)));
            return !isNumberBefore || digitsAfter == 0 || digitsAfter > 2;
        }

        private bool IsLeadingJunk(int index, int length, int start)
        {
            char c = Fold(_output[index]);

            // ".hack//SIGN" and similar names begin with their dot.
            if (c == '.' && start == 0 && index == 0 && Text[0] == '.' && length > 1 && TypeOf(_output[1]) == CharType.Letter)
            {
                return false;
            }

            return " -_.,|/\\:;&+~)]}!?".IndexOf(c) >= 0 && !(c == '~' && HasAnother('~', index, length)) || c == '、' || c == '。';
        }

        private bool IsTrailingJunk(int first, int index)
        {
            char c = Fold(_output[index]);
            return " -_.,|/\\:;&+~([{#@".IndexOf(c) >= 0 && !(c == '~' && HasAnother('~', first, index)) || c == '、' || c == '。' ||
                   OpeningQuotes.IndexOf(c) >= 0;
        }

        private bool HasAnother(char folded, int from, int to)
        {
            int count = 0;
            for (int i = from; i < to; i++)
            {
                count += Fold(_output[i]) == folded ? 1 : 0;
            }

            return count > 1 || (count == 1 && Fold(_output[from]) != folded);
        }

        // ------------------------------------------------------------------ brackets

        private void FindBrackets()
        {
            int position = 0;
            while (position < Length && BracketCount < MaxBrackets)
            {
                if ("[({".IndexOf(Text[position]) < 0)
                {
                    position++;
                    continue;
                }

                int close = FindClose(position);
                if (close > 0)
                {
                    Brackets[BracketCount++] = new NameBracket { Open = position, Close = close, IsRound = Text[position] == '(' };
                    position = close;
                }

                position++;
            }
        }

        private int FindClose(int open)
        {
            int depth = 0;
            for (int i = open; i < Length; i++)
            {
                if ("[({".IndexOf(Text[i]) >= 0)
                {
                    depth++;
                }
                else if ("])}".IndexOf(Text[i]) >= 0 && --depth == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private void ClassifyBrackets()
        {
            for (int bracket = 0; bracket < BracketCount; bracket++)
            {
                int words = 0;
                int numbers = 0;
                int jargon = 0;
                int last = -1;
                bool isTechnical = false;
                for (int i = 0; i < WordCount; i++)
                {
                    if (Words[i].Bracket != bracket)
                    {
                        continue;
                    }

                    last = i;
                    words++;
                    numbers += Words[i].Kind == WordKind.Number ? 1 : 0;
                    jargon += Words[i].Class == WordClass.Jargon || Words[i].Class == WordClass.Filler ? 1 : 0;
                    isTechnical |= Words[i].Class == WordClass.Technical;
                }

                Brackets[bracket].IsTechnical = isTechnical || words == 0 || (words == 1 && IsChecksum(last)) ||
                                                (words == 3 && numbers == 3 && IsYear(last - 2));
                Brackets[bracket].IsJargon = jargon > 0 && jargon + numbers == words;
                Brackets[bracket].IsYear = words == 1 && IsYear(last);
            }
        }

        // CRC32 of the file, or a date without separators.
        private bool IsChecksum(int word)
        {
            NameWord w = Words[word];
            if (w.End - w.Start != 8 || w.Kind == WordKind.Cjk || w.Kind == WordKind.Mark)
            {
                return false;
            }

            for (int i = w.Start; i < w.End; i++)
            {
                char c = ReleaseVocabulary.ToUpper(Text[i]);
                if (!IsDigit(c) && (c < 'A' || c > 'F'))
                {
                    return false;
                }
            }

            return true;
        }

        // ------------------------------------------------------------------ words

        private void SplitWords()
        {
            int position = 0;
            int mark = 0;
            int bracket = 0;
            while (position < Length && WordCount < MaxWords)
            {
                while (bracket < BracketCount && Brackets[bracket].Close < position)
                {
                    bracket++;
                }

                int start = position;
                var word = new NameWord { Start = start, Bracket = bracket < BracketCount && Brackets[bracket].Open < start ? bracket : -1 };
                int limit = mark < MarkCount ? Marks[mark].Start : Length;
                if (start == limit)
                {
                    word.Kind = WordKind.Mark;
                    word.Mark = mark;
                    position = Marks[mark].End;
                    mark++;
                }
                else
                {
                    CharType type = TypeOf(Text[start]);
                    if (type == CharType.Separator)
                    {
                        position++;
                        continue;
                    }

                    if (type == CharType.Cjk)
                    {
                        while (position < limit && TypeOf(Text[position]) == CharType.Cjk)
                        {
                            position++;
                        }

                        word.Kind = WordKind.Cjk;
                    }
                    else
                    {
                        int digits = 0;
                        while (position < limit && (TypeOf(Text[position]) == CharType.Digit || TypeOf(Text[position]) == CharType.Letter))
                        {
                            digits += IsDigit(Text[position]) ? 1 : 0;
                            position++;
                        }

                        word.Kind = digits == 0 ? WordKind.Letters : digits == position - start ? WordKind.Number : WordKind.Mixed;
                    }
                }

                word.End = position;
                Words[WordCount++] = word;
            }
        }

        private void ClassifyWords()
        {
            for (int i = 0; i < WordCount; i++)
            {
                NameWord w = Words[i];
                switch (w.Kind)
                {
                    case WordKind.Cjk:
                        Words[i].Class = ReleaseVocabulary.IsFillerRun(Text, w.Start, w.End) ? WordClass.Filler : WordClass.Text;
                        break;
                    case WordKind.Letters:
                        Words[i].Class = ReleaseVocabulary.Find(Text, w.Start, w.End);
                        break;
                    case WordKind.Mixed:
                        WordClass found = ReleaseVocabulary.Find(Text, w.Start, w.End);
                        Words[i].Class = found != WordClass.Text ? found :
                            IsTechnicalPattern(w.Start, w.End) ? WordClass.Technical :
                            IsNumberedSpecial(w.Start, w.End) ? WordClass.Special : WordClass.Text;
                        break;
                }
            }

            for (int i = 0; i + 1 < WordCount; i++)
            {
                // "10月新番", "1280高清"
                if (Words[i].Kind == WordKind.Number && Words[i + 1].Class == WordClass.Filler && Words[i].End == Words[i + 1].Start)
                {
                    Words[i].Class = Text[Words[i + 1].Start] == '月' ? WordClass.Filler :
                        IsPictureSize(ReadDigits(Words[i].Start, Words[i].End)) ? WordClass.Technical : WordClass.Text;
                }

                if ((IsPair(i) && IsTechnicalPair(i)) || (IsJoinedBy(i, '*') && IsPictureSide(i) && IsPictureSide(i + 1)))
                {
                    Words[i].Class = WordClass.Technical;
                    Words[i + 1].Class = WordClass.Technical;
                }
            }
        }

        // 1080p, 1080p60, 4K60, 896x672, 60fps, 583MB, AAC2, FLACx2.
        private bool IsTechnicalPattern(int start, int end)
        {
            int digitsEnd = start;
            while (digitsEnd < end && IsDigit(Text[digitsEnd]))
            {
                digitsEnd++;
            }

            int digits = digitsEnd - start;
            if (digits > 0)
            {
                char unit = ReleaseVocabulary.ToUpper(Text[digitsEnd]);
                if ((digits >= 3 && digits <= 4 && (unit == 'P' || unit == 'I')) || (digits == 1 && unit == 'K'))
                {
                    return digitsEnd + 1 == end || IsDigit(Text[digitsEnd + 1]);
                }

                return IsUnit(digitsEnd, end) || TryReadSize(start, end, out _, out _);
            }

            // "BD1080p", "HD720P", "WEB1080"
            if (TryReadPrefixedHeight(start, end, out _))
            {
                return true;
            }

            // Letters first: an audio format with its channels or number of tracks.
            int letters = end;
            while (letters > start && IsDigit(Text[letters - 1]))
            {
                letters--;
            }

            int count = end - letters;
            if (count == 1 && ReleaseVocabulary.ToUpper(Text[letters - 1]) == 'X' && letters - 1 > start)
            {
                letters--;
            }

            return count > 0 && count <= 2 &&
                   (ReleaseVocabulary.Find(Text, start, letters) == WordClass.Technical || ReleaseVocabulary.Is(Text, start, letters, "DD"));
        }

        /// <summary>Reads the picture height of "BD1080p"; 0 when the number is a width, as in "HD1280".</summary>
        public bool TryReadPrefixedHeight(int start, int end, out int height)
        {
            int digits = start;
            while (digits < end && !IsDigit(Text[digits]))
            {
                digits++;
            }

            int last = ReleaseVocabulary.ToUpper(Text[end - 1]) == 'P' ? end - 1 : end;
            height = 0;
            for (int i = digits; i < last; i++)
            {
                if (!IsDigit(Text[i]))
                {
                    return false;
                }
            }

            WordClass prefix = ReleaseVocabulary.Find(Text, start, digits);
            int value = last - digits >= 3 && last - digits <= 4 ? ReadDigits(digits, last) : 0;
            height = IsPictureSize(value) && value != 1280 ? value : 0;
            return (prefix == WordClass.Jargon || prefix == WordClass.Filler) && (height > 0 || value == 1280 || value == 1920);
        }

        // OP1, NCED02.
        private bool IsNumberedSpecial(int start, int end)
        {
            int digits = end;
            while (digits > start && IsDigit(Text[digits - 1]))
            {
                digits--;
            }

            return digits < end && ReleaseVocabulary.Find(Text, start, digits) == WordClass.Special;
        }

        private bool IsUnit(int start, int end)
        {
            return IsFractionalUnit(start, end) || ReleaseVocabulary.Is(Text, start, end, "BIT") ||
                   ReleaseVocabulary.Is(Text, start, end, "CH");
        }

        private bool IsFractionalUnit(int start, int end)
        {
            return ReleaseVocabulary.Is(Text, start, end, "MB") || ReleaseVocabulary.Is(Text, start, end, "GB") ||
                   ReleaseVocabulary.Is(Text, start, end, "KB") || ReleaseVocabulary.Is(Text, start, end, "MIB") ||
                   ReleaseVocabulary.Is(Text, start, end, "GIB") || ReleaseVocabulary.Is(Text, start, end, "FPS") ||
                   ReleaseVocabulary.Is(Text, start, end, "KBPS");
        }

        // One side of "1920*1080" or "1920 x 1080".
        private bool IsPictureSide(int word)
        {
            int digits = Words[word].End - Words[word].Start;
            return Words[word].Kind == WordKind.Number && digits >= 3 && digits <= 4;
        }

        // WEB-DL, Blu-ray, H.264, 10 bit, TV-Rip, 583.11MB, 1920 x 1080.
        private bool IsTechnicalPair(int first)
        {
            NameWord next = Words[first + 1];
            if (Words[first].Kind == WordKind.Number)
            {
                if (next.Kind == WordKind.Mixed && IsJoinedBy(first, '.'))
                {
                    int unit = next.Start;
                    while (IsDigit(Text[unit]))
                    {
                        unit++;
                    }

                    return IsFractionalUnit(unit, next.End);
                }

                return next.Kind == WordKind.Letters && (IsUnit(next.Start, next.End) ||
                       (IsWord(first + 1, "X") && IsPictureSide(first) && IsPair(first + 1) && IsPictureSide(first + 2)));
            }

            if (next.Kind == WordKind.Number && IsWord(first, "X") && Words[first].Class == WordClass.Technical)
            {
                return IsPictureSide(first + 1);
            }

            if (next.Kind == WordKind.Number)
            {
                int value = next.End - next.Start == 3 ? ReadDigits(next.Start, next.End) : 0;
                return (value == 264 || value == 265) && (IsWord(first, "H") || IsWord(first, "X"));
            }

            return (IsWord(first, "WEB") && (IsWord(first + 1, "DL") || IsWord(first + 1, "RIP"))) ||
                   (IsWord(first, "BLU") && IsWord(first + 1, "RAY")) ||
                   (IsWord(first + 1, "RIP") && (IsWord(first, "TV") || IsWord(first, "DVD") || IsWord(first, "BD") || IsWord(first, "HD")));
        }

        /// <summary>Reads "896x672" from one word.</summary>
        public bool TryReadSize(int start, int end, out int width, out int height)
        {
            width = 0;
            height = 0;
            int position = start;
            while (position < end && IsDigit(Text[position]))
            {
                position++;
            }

            int first = position - start;
            int second = end - position - 1;
            if (first < 3 || first > 4 || second < 3 || second > 4 || ReleaseVocabulary.ToUpper(Text[position]) != 'X')
            {
                return false;
            }

            for (int i = position + 1; i < end; i++)
            {
                if (!IsDigit(Text[i]))
                {
                    return false;
                }
            }

            width = ReadDigits(start, position);
            height = ReadDigits(position + 1, end);
            return true;
        }

        // ------------------------------------------------------------------ numbered units

        private void FindMarks()
        {
            int position = 0;
            while (position < Length && MarkCount < MaxMarks)
            {
                char c = Text[position];
                bool isOrdinal = c == '第' || c == '제';
                bool isNumber = IsDigit(c) && (position == 0 || TypeOf(Text[position - 1]) != CharType.Digit &&
                    TypeOf(Text[position - 1]) != CharType.Letter && Text[position - 1] != '.');
                if ((isOrdinal || isNumber) && TryReadMark(position, isOrdinal, out NameMark mark))
                {
                    Marks[MarkCount++] = mark;
                    position = mark.End;
                }
                else
                {
                    position++;
                }
            }
        }

        private bool TryReadMark(int start, bool isOrdinal, out NameMark mark)
        {
            mark = new NameMark { Start = start, IsOrdinal = isOrdinal };
            int position = isOrdinal ? SkipGap(start + 1) : start;
            if (!TryReadNumber(ref position, isOrdinal, out mark.Number, out mark.Fraction))
            {
                return false;
            }

            // "第1-2集". Without 第 only "1-26集" is a range; "2-14集" is more likely season 2, episode 14.
            int joint = isOrdinal ? SkipBlanks(position) : position;
            if (joint < Length && "-~至到&+".IndexOf(Text[joint]) >= 0 && (isOrdinal || mark.Number == 1))
            {
                int second = isOrdinal ? SkipBlanks(joint + 1) : joint + 1;
                if (isOrdinal && second < Length && Text[second] == '第')
                {
                    second++;
                }

                if (TryReadNumber(ref second, isOrdinal, out int rangeEnd, out _) && rangeEnd > mark.Number)
                {
                    mark.RangeEnd = rangeEnd;
                    position = second;
                }
            }

            position = isOrdinal ? SkipGap(position) : SkipBlanks(position);
            int unitLength = ReadUnit(position, isOrdinal, out mark.Kind);
            if (unitLength == 0)
            {
                return false;
            }

            mark.End = position + unitLength;
            if (mark.Kind == MarkKind.Season && (mark.RangeEnd > 0 || !isOrdinal))
            {
                mark.Kind = MarkKind.Count;
            }

            if (!isOrdinal && mark.Kind != MarkKind.Period)
            {
                ReadQuantity(ref mark);
            }

            return true;
        }

        // "全26集", "更新至14集" and "26集全" tell how many episodes there are.
        private void ReadQuantity(ref NameMark mark)
        {
            int first = mark.Start;
            while (first > 0 && (IsBlank(Text[first - 1]) || QuantityPrefixes.IndexOf(Text[first - 1]) >= 0))
            {
                first--;
            }

            while (first < mark.Start && IsBlank(Text[first]))
            {
                first++;
            }

            bool hasPrefix = first < mark.Start;
            bool hasSuffix = mark.End < Length && Text[mark.End] == '全';
            bool hasCollectionSuffix = mark.End + 1 < Length && Text[mark.End] == '合' && Text[mark.End + 1] == '集';
            if (hasPrefix || hasSuffix || hasCollectionSuffix)
            {
                mark.Kind = MarkKind.Count;
                mark.Start = first;
                mark.End += hasSuffix ? 1 : hasCollectionSuffix ? 2 : 0;
            }
        }

        // Returns the length of the unit, or 0. The exclusions are ordinary words that begin with the same character.
        private int ReadUnit(int position, bool isOrdinal, out MarkKind kind)
        {
            kind = MarkKind.Episode;
            if (position >= Length)
            {
                return 0;
            }

            char next = position + 1 < Length ? Text[position + 1] : ' ';
            switch (Text[position])
            {
                case '季':
                    kind = MarkKind.Season;
                    return "度节節".IndexOf(next) < 0 ? 1 : 0;
                case '期':
                    kind = MarkKind.Period;
                    return "间間待刊货貨末中限权權望".IndexOf(next) < 0 ? 1 : 0;
                case '集':
                    bool isCamp = next == '中' && position + 2 < Length && "字文英日韩韓国國配".IndexOf(Text[position + 2]) < 0;
                    return isCamp || "团團体體市邮郵资資锦錦训訓".IndexOf(next) >= 0 ? 0 : 1;
                case '话':
                case '話':
                    return "题題剧劇筒".IndexOf(next) < 0 ? 1 : 0;
                case '回':
                    return isOrdinal && "合忆憶归歸家头頭答来來り目".IndexOf(next) < 0 ? 1 : 0;
                case '화':
                case '회':
                    return 1;
                case '기':
                    kind = MarkKind.Season;
                    return isOrdinal ? 1 : 0;
                case 'シ':
                    kind = MarkKind.Season;
                    return isOrdinal && StartsWith(position, "シーズン") ? 4 : 0;
                default:
                    return 0;
            }
        }

        private bool TryReadNumber(ref int position, bool allowHan, out int value, out int fraction)
        {
            value = 0;
            fraction = -1;
            int start = position;
            int end = start;
            while (end < Length && IsDigit(Text[end]))
            {
                end++;
            }

            if (end == start)
            {
                return allowHan && TryReadHanNumber(ref position, out value);
            }

            if (end - start > MaxNumberDigits)
            {
                return false;
            }

            value = ReadDigits(start, end);
            position = end;
            if (end + 1 < Length && Text[end] == '.' && IsDigit(Text[end + 1]) && (end + 2 == Length || !IsDigit(Text[end + 2])))
            {
                fraction = Text[end + 1] - '0';
                position = end + 2;
            }

            return true;
        }

        // 三, 十二, 二十三, 一百零五 and the positional 一〇五.
        private bool TryReadHanNumber(ref int position, out int value)
        {
            int total = 0;
            int current = 0;
            bool isPreviousDigit = false;
            int end = position;
            while (end < Length && end - position < 9)
            {
                char c = Text[end] == '两' || Text[end] == '兩' ? '二' : Text[end];
                int digit = HanDigits.IndexOf(c);
                int unit = c == '十' ? 10 : c == '百' ? 100 : c == '千' ? 1000 : 0;
                if (digit >= 0)
                {
                    current = isPreviousDigit ? current * 10 + digit : digit;
                }
                else if (unit > 0)
                {
                    total += (current == 0 ? 1 : current) * unit;
                    current = 0;
                }
                else
                {
                    break;
                }

                isPreviousDigit = digit >= 0;
                end++;
            }

            value = total + current;
            bool isValid = end > position && value <= 9999;
            position = isValid ? end : position;
            return isValid;
        }

        // Inside "第 7 集" and "第.7.集".
        private int SkipGap(int position)
        {
            while (position < Length && (IsBlank(Text[position]) || Text[position] == '.'))
            {
                position++;
            }

            return position;
        }

        private int SkipBlanks(int position)
        {
            while (position < Length && IsBlank(Text[position]))
            {
                position++;
            }

            return position;
        }

        private bool StartsWith(int position, string value)
        {
            if (position + value.Length > Length)
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (Text[position + i] != value[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
