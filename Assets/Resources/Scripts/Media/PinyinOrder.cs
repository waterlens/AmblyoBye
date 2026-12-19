using System.Collections.Generic;

namespace AmblyoBye.Media
{
    /// <summary>Pinyin initial and dictionary position of Han characters. Decoded once, on first use (worker thread).</summary>
    internal static class PinyinOrder
    {
        public const int FirstChar = 0x4E00;
        public const int CharCount = 0x5200;

        // Index = character - FirstChar. A rank of 0 means that no reading is known.
        private static readonly ushort[] Ranks = new ushort[CharCount];
        private static readonly byte[] Letters = new byte[CharCount];
        private static readonly Dictionary<char, char> Alternates = new Dictionary<char, char>();

        static PinyinOrder()
        {
            ushort rank = 0;
            for (int letter = 0; letter < PinyinOrderData.HanByInitial.Length; letter++)
            {
                foreach (char character in PinyinOrderData.HanByInitial[letter])
                {
                    Ranks[character - FirstChar] = ++rank;
                    Letters[character - FirstChar] = (byte)letter;
                }
            }

            string alternates = PinyinOrderData.AlternateInitials;
            for (int i = 0; i + 1 < alternates.Length; i += 2)
            {
                Alternates[alternates[i]] = alternates[i + 1];
            }
        }

        /// <param name="letter">0 = A ... 25 = Z</param>
        /// <param name="rank">Position in pinyin order, unique per character, starting at 1.</param>
        public static bool TryGet(char character, out int letter, out char rank)
        {
            int index = character - FirstChar;
            if ((uint)index >= CharCount || Ranks[index] == 0)
            {
                letter = 0;
                rank = '\0';
                return false;
            }

            letter = Letters[index];
            rank = (char)Ranks[index];
            return true;
        }

        /// <summary>Initial of the second common reading (for example Z for a character usually read with C), or the given one.</summary>
        public static char GetAlternateInitial(char character, char primaryInitial)
        {
            return Alternates.TryGetValue(character, out char alternate) ? alternate : primaryInitial;
        }
    }
}
