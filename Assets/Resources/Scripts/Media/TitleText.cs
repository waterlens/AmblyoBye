using System;
using System.Globalization;
using System.Text;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Derives initial letters, natural sort keys and search text from file titles. Runs on worker threads during the
    /// scan, so that filtering and sorting on the main thread only compare precomputed values.
    /// </summary>
    internal static class TitleText
    {
        private enum Kind
        {
            Ignorable,
            Separator,
            Digit,
            Number,
            Latin,
            Han,
            Kana,
            Hangul,
            Other,
            Mark,
        }

        /// <summary>Between two joined sort keys. Smaller than every other unit, so that "Show" comes before "Show 2".</summary>
        public const char EndUnit = (char)0x00;

        // Sort key units. A key is compared ordinally; the first unit of a token defines its class.
        private const char SeparatorUnit = (char)0x01;
        private const char NumberUnit = (char)0x02;
        private const char OtherUnit = (char)0x03;
        private const int FirstLetterUnit = 0x10;
        private const int ScriptsPerLetter = 4;

        private const string HanDigits = "零一二三四五六七八九";
        private const char OrdinalPrefix = '第';

        // U+3041-U+3096, modified Hepburn. Katakana is folded to hiragana first.
        private const string KanaInitials =
            "AAIIUUEEOO" + "KGKGKGKGKG" + "SZSJSZSZSZ" + "TDCJTTZTDTD" + "NNNNN" +
            "HBPHBPFBPHBPHBP" + "MMMMM" + "YYYYYY" + "RRRRR" + "WWWWWN" + "VKK";

        // Revised Romanization. '-' marks the silent initial consonant, where the vowel decides.
        private const string HangulConsonantInitials = "GKNDTRMBPSS-JJCKTPH";
        private const string HangulVowelInitials = "AAYYEEYYOWWOYUWWWYEUI";

        public static InitialBucket GetInitialBucket(string title)
        {
            string text = Normalize(title);
            for (int i = 0; i < text.Length; i++)
            {
                switch (Classify(text, i, out int letter, out _))
                {
                    case Kind.Latin:
                    case Kind.Han:
                    case Kind.Kana:
                    case Kind.Hangul:
                        return GetBucket(letter);
                    case Kind.Digit:
                    case Kind.Number:
                    case Kind.Other:
                        return InitialBucket.Symbol;
                }
            }

            return InitialBucket.Symbol;
        }

        private static InitialBucket GetBucket(int letter)
        {
            return letter >= 20 ? InitialBucket.UZ : InitialBucket.AD + letter / 4;
        }

        /// <summary>
        /// Comparing two keys with string.CompareOrdinal gives the library's name order: symbols and digits first, then A to Z
        /// with Han characters in pinyin order next to the Latin letters; digit runs compare by value; case is ignored.
        /// </summary>
        public static string BuildSortKey(string name, StringBuilder buffer)
        {
            buffer.Clear();
            string text = Normalize(name);
            Kind previous = Kind.Ignorable;
            bool separatorPending = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                Kind kind = Classify(text, i, out int letter, out char weight);
                switch (kind)
                {
                    case Kind.Ignorable:
                        continue;
                    case Kind.Separator:
                        separatorPending = true;
                        continue;
                    case Kind.Mark:
                        if (previous == Kind.Other)
                        {
                            buffer.Append(OtherUnit).Append(c);
                        }

                        continue;
                }

                // Spaces separate words in alphabetic scripts only: "宝宝 第8季" and "宝宝第8季" belong together.
                if (separatorPending && previous != Kind.Ignorable && !IsHanOrKana(previous) && !IsHanOrKana(kind))
                {
                    buffer.Append(SeparatorUnit);
                }

                separatorPending = false;
                previous = kind;

                switch (kind)
                {
                    case Kind.Digit:
                        i = AppendDigitRun(text, i, buffer);
                        break;
                    case Kind.Number:
                        AppendNumber((int)char.GetNumericValue(c), buffer);
                        break;
                    case Kind.Other:
                        buffer.Append(OtherUnit).Append(c);
                        break;
                    case Kind.Latin:
                        buffer.Append(LetterUnit(letter, 0));
                        break;
                    case Kind.Kana:
                        buffer.Append(LetterUnit(letter, 2)).Append(weight);
                        break;
                    case Kind.Hangul:
                        buffer.Append(LetterUnit(letter, 3)).Append(weight);
                        break;
                    case Kind.Han:
                        buffer.Append(LetterUnit(letter, 1)).Append(weight);
                        if (c == OrdinalPrefix && TryReadHanNumber(text, i + 1, out int end, out int value))
                        {
                            AppendNumber(value, buffer);
                            i = end - 1;
                        }

                        break;
                }
            }

            return buffer.ToString();
        }

        /// <summary>
        /// Sort key for the place of an episode in its series: season, number, and for "14.5" the digits behind the point.
        /// Specials ("SP2", "OP1") follow the numbered episodes of their season.
        /// </summary>
        public static string BuildEpisodeKey(int season, int episode, string episodeText, StringBuilder buffer)
        {
            buffer.Clear();
            AppendNumber(Math.Max(0, season), buffer);
            if (episode < 0 || !IsDigit(episodeText[0]))
            {
                return buffer.Append(OtherUnit).ToString();
            }

            AppendNumber(episode, buffer);
            int point = episodeText.IndexOf('.');
            if (point > 0 && point + 1 < episodeText.Length && IsDigit(episodeText[point + 1]))
            {
                AppendDigitRun(episodeText, point + 1, buffer);
            }
            else
            {
                AppendNumber(0, buffer);
            }

            return buffer.ToString();
        }

        /// <summary>Comparing folded strings ordinally ignores case like StringComparison.OrdinalIgnoreCase.</summary>
        public static string Fold(string text)
        {
            char[] chars = Normalize(text).ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = FoldCase(chars[i]);
            }

            return new string(chars);
        }

        /// <summary>Composes decomposed characters and replaces full-width forms. Returns the same instance for ordinary text.</summary>
        public static string Normalize(string text)
        {
            foreach (char c in text)
            {
                if (c >= 0x0300 && NeedsNormalization(c))
                {
                    return NormalizeSlow(text);
                }
            }

            return text;
        }

        public static char FoldCase(char c)
        {
            if (c < 0x80)
            {
                return c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
            }

            return char.ToUpperInvariant(c);
        }

        /// <summary>
        /// Appends one unit per letter or digit of the title and skips everything else. The low byte is the initial (A-Z, 0-9),
        /// the high byte the initial of a second common reading, or the same again. Line breaks are kept.
        /// </summary>
        public static void AppendInitials(string normalizedTitle, CharBuffer target)
        {
            for (int i = 0; i < normalizedTitle.Length; i++)
            {
                char c = normalizedTitle[i];
                Kind kind = Classify(normalizedTitle, i, out int letter, out _);
                char initial;
                char alternate;
                if (c == '\n')
                {
                    target.Append(c);
                    continue;
                }

                switch (kind)
                {
                    case Kind.Digit:
                        initial = (char)('0' + DigitValue(c));
                        alternate = initial;
                        break;
                    case Kind.Latin:
                    case Kind.Kana:
                    case Kind.Hangul:
                        initial = (char)('A' + letter);
                        alternate = initial;
                        break;
                    case Kind.Han:
                        initial = (char)('A' + letter);
                        alternate = PinyinOrder.GetAlternateInitial(c, initial);
                        break;
                    default:
                        continue;
                }

                target.Append((char)(initial | (alternate << 8)));
            }
        }

        // ------------------------------------------------------------------ classification

        private static Kind Classify(string text, int index, out int letter, out char weight)
        {
            char c = text[index];
            letter = 0;
            weight = '\0';

            if (c < 0x80)
            {
                int folded = c | 0x20;
                if (folded >= 'a' && folded <= 'z')
                {
                    letter = folded - 'a';
                    return Kind.Latin;
                }

                return c >= '0' && c <= '9' ? Kind.Digit : c < ' ' ? Kind.Ignorable : Kind.Separator;
            }

            if (PinyinOrder.TryGet(c, out letter, out weight))
            {
                return Kind.Han;
            }

            if (TryGetAccentedLatin(c, out letter))
            {
                return Kind.Latin;
            }

            char hiragana = c >= 0x30A1 && c <= 0x30F6 ? (char)(c - 0x60) : c;
            if (hiragana >= 0x3041 && hiragana <= 0x3096)
            {
                letter = KanaInitials[hiragana - 0x3041] - 'A';
                weight = hiragana;
                return Kind.Kana;
            }

            if (c >= 0xAC00 && c <= 0xD7A3)
            {
                int syllable = c - 0xAC00;
                char initial = HangulConsonantInitials[syllable / 588];
                letter = (initial == '-' ? HangulVowelInitials[syllable % 588 / 28] : initial) - 'A';
                weight = c;
                return Kind.Hangul;
            }

            // The overload with an index understands surrogate pairs; their second half adds nothing.
            if (char.IsLowSurrogate(c) && index > 0 && char.IsHighSurrogate(text[index - 1]))
            {
                return Kind.Ignorable;
            }

            switch (CharUnicodeInfo.GetUnicodeCategory(text, index))
            {
                case UnicodeCategory.DecimalDigitNumber:
                    return DigitValue(c) >= 0 ? Kind.Digit : Kind.Other;
                case UnicodeCategory.LetterNumber:
                case UnicodeCategory.OtherNumber:
                    double value = char.GetNumericValue(c);
                    return value >= 0 && value <= 1000000 && value == Math.Floor(value) ? Kind.Number : Kind.Separator;
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                    return Kind.Other;
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.SpacingCombiningMark:
                case UnicodeCategory.EnclosingMark:
                    return Kind.Mark;
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                    return Kind.Ignorable;
                default:
                    return Kind.Separator;
            }
        }

        private static bool TryGetAccentedLatin(char c, out int letter)
        {
            char initial = '#';
            if (c >= 0x00C0 && c <= 0x024F)
            {
                initial = PinyinOrderData.LatinBase00C0[c - 0x00C0];
            }
            else if (c >= 0x1E00 && c <= 0x1EFF)
            {
                initial = PinyinOrderData.LatinBase1E00[c - 0x1E00];
            }

            letter = initial - 'A';
            return initial != '#';
        }

        private static bool IsHanOrKana(Kind kind)
        {
            return kind == Kind.Han || kind == Kind.Kana;
        }

        private static char LetterUnit(int letter, int script)
        {
            return (char)(FirstLetterUnit + letter * ScriptsPerLetter + script);
        }

        // ------------------------------------------------------------------ numbers

        private static int DigitValue(char c)
        {
            return c < 0x80 ? c - '0' : (int)char.GetNumericValue(c);
        }

        private static bool IsDigit(char c)
        {
            return c < 0x80 ? c >= '0' && c <= '9' : char.IsDigit(c);
        }

        // Emits length + digits without leading zeros, so that longer numbers sort after shorter ones. Returns the last index.
        private static int AppendDigitRun(string text, int start, StringBuilder buffer)
        {
            int end = start;
            while (end < text.Length && IsDigit(text[end]))
            {
                end++;
            }

            int first = start;
            while (first < end && DigitValue(text[first]) == 0)
            {
                first++;
            }

            buffer.Append(NumberUnit).Append((char)(1 + end - first));
            for (int i = first; i < end; i++)
            {
                buffer.Append((char)('0' + DigitValue(text[i])));
            }

            return end - 1;
        }

        private static void AppendNumber(int value, StringBuilder buffer)
        {
            string digits = value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
            buffer.Append(NumberUnit).Append((char)(1 + digits.Length)).Append(digits);
        }

        // Reads numerals such as 三, 十二, 二十三 or 一百零五 after 第, so that 第二季 sorts before 第十季.
        private static bool TryReadHanNumber(string text, int start, out int end, out int value)
        {
            int total = 0;
            int current = 0;
            bool previousWasDigit = false;
            end = start;
            while (end < text.Length && end - start < 9)
            {
                char c = text[end] == '〇' ? '零' : text[end] == '两' ? '二' : text[end];
                int digit = HanDigits.IndexOf(c);
                int unit = c == '十' ? 10 : c == '百' ? 100 : c == '千' ? 1000 : 0;
                if (digit >= 0)
                {
                    current = previousWasDigit ? current * 10 + digit : digit;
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

                previousWasDigit = digit >= 0;
                end++;
            }

            value = total + current;
            return end > start;
        }

        // ------------------------------------------------------------------ normalization

        // Names written by macOS often hold decomposed accents, kana or Hangul; downloads hold full-width forms.
        private static bool NeedsNormalization(char c)
        {
            return c <= 0x036F ||
                   (c >= 0x1100 && c <= 0x11FF) ||
                   c == 0x3099 || c == 0x309A ||
                   (c >= 0xF900 && c <= 0xFAFF) ||
                   (c >= 0xFF00 && c <= 0xFFEF);
        }

        private static string NormalizeSlow(string text)
        {
            try
            {
                return text.Normalize(NormalizationForm.FormKC);
            }
            catch (Exception)
            {
                // Invalid surrogates, or a platform without normalization data: the raw text still works.
                return text;
            }
        }
    }
}
