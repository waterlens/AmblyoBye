using System;

namespace AmblyoBye.Media
{
    internal enum WordClass : byte
    {
        /// <summary>May belong to a title.</summary>
        Text = 0,

        /// <summary>Never part of a title; everything after it is technical as well: 1080p, x265, BluRay, 583MB.</summary>
        Technical = 1,

        /// <summary>Release jargon that is also an ordinary word or name; only trusted in brackets, in capitals or among its kind: BD, CHS, WEB.</summary>
        Jargon = 2,

        /// <summary>Says nothing about the content of an episode when it stands alone: "End", "English", "国语".</summary>
        Filler = 3,

        /// <summary>Openings, endings and bonus episodes: OP, NCED, OVA, SP.</summary>
        Special = 4,
    }

    /// <summary>The words that release groups put into file names. Lookups neither allocate nor use regular expressions.</summary>
    internal static class ReleaseVocabulary
    {
        private const string TechnicalWords =
            "X264 H264 AVC X265 H265 HEVC AV1 VP8 VP9 XVID DIVX MPEG2 MPEG4 VC1 " +
            "HI10P HI10 HI444PP MA10P MAIN10 MAIN10P YUV420P8 YUV420P10 YUV444P10 10BIT 8BIT 12BIT 10BITS " +
            "BLURAY BDRIP BRRIP BDREMUX REMUX BDMV WEBDL WEBRIP HDTV HDTVRIP DVDRIP DVDSCR TVRIP HDRIP UHDRIP SATRIP " +
            "AAC AC3 EAC3 DTS DTSHD DTSX TRUEHD ATMOS FLAC DDP LPCM PCM " +
            "HDR10 HDR10PLUS DOVI UHD FHD 4K 8K";

        private const string JargonWords =
            "BD DVD DVD5 DVD9 WEB RAW RAWS HDR SDR DV HQ HFR OPUS MP3 OGG VORBIS BATCH CRF " +
            "CHS CHT GB BIG5 JPSC JPTC SC TC JP JPN CN CHI ENG EN KOR KR VOSTFR MULTI DUAL AUDIO SUBS " +
            "PROPER REPACK RERIP INTERNAL LIMITED UNRATED UNCUT UNCENSORED EXTENDED DL " +
            "NF AMZN CR DSNP HMAX HULU ATVP PCOK ABEMA BAHA BILI BILIBILI GLOBAL VRV FUNI HIDIVE ADN " +
            "SRT ASS SSA PGS SRTX2 ASSX2 MP4 MKV AVI MOV WMV M4V TS M2TS RMVB FLV WEBM MPG " +
            "V0 V1 V2 V3 V4 V5";

        private const string FillerWords =
            "TV HD SD END FIN FINAL COMPLETE FULL SUB SUBTITLE SUBTITLES SUBBED DUB DUBBED MULTIPLE VERSION VER ONLINE " +
            "ENGLISH JAPANESE CHINESE MANDARIN CANTONESE KOREAN FRENCH GERMAN ITALIAN SPANISH RUSSIAN PORTUGUESE " +
            "国语 國語 粤语 粵語 普通话 普通話 日语 日語 英语 英語 韩语 韓語 中文 日文 英文 韩文 双语 雙語 多语 " +
            "国粤 國粵 国英 国日 国韩 中英 中日 中韩 粤日 日英 国配 國配 台配 中配 日配 粤配 港配 配音 原声 原聲 原音 " +
            "字幕 中字 双字 雙字 简体 簡體 繁体 繁體 简中 簡中 繁中 简繁 簡繁 简日 簡日 繁日 简英 繁英 " +
            "内嵌 內嵌 内封 內封 外挂 外掛 无字幕 無字幕 无字 無字 生肉 熟肉 " +
            "高清 超清 超高清 全高清 标清 蓝光 藍光 原画 修复版 修復版 完整版 未删减 无删减 去广告 无水印 版 " +
            "全集 合集 全 完 完结 完結 终 終 连载 連載 连载中 新番 月新番 大结局 大結局 结局 最终回 最終回 最终话 最終話 最终集";

        private const string SpecialWords = "SP SPECIAL OVA OAD OP ED NCOP NCED PV CM";

        private const int TableSize = 1024;
        private const int MaxWordLength = 12;
        private const int MaxFillerLength = 4;

        private static readonly string[] Keys = new string[TableSize];
        private static readonly WordClass[] Classes = new WordClass[TableSize];

        static ReleaseVocabulary()
        {
            Add(TechnicalWords, WordClass.Technical);
            Add(JargonWords, WordClass.Jargon);
            Add(FillerWords, WordClass.Filler);
            Add(SpecialWords, WordClass.Special);
        }

        /// <summary>Case-insensitive for Latin letters. <paramref name="text"/> is folded, see <see cref="ReleaseName"/>.</summary>
        public static WordClass Find(char[] text, int start, int end)
        {
            int length = end - start;
            if (length <= 0 || length > MaxWordLength)
            {
                return WordClass.Text;
            }

            uint hash = 2166136261;
            for (int i = start; i < end; i++)
            {
                hash = (hash ^ ToUpper(text[i])) * 16777619;
            }

            for (int slot = Slot(hash); Keys[slot] != null; slot = (slot + 1) % TableSize)
            {
                if (Matches(Keys[slot], text, start, length))
                {
                    return Classes[slot];
                }
            }

            return WordClass.Text;
        }

        /// <summary>True when a run of Han characters consists of filler words only, such as "国日双语" or "粤语版".</summary>
        public static bool IsFillerRun(char[] text, int start, int end)
        {
            int position = start;
            while (position < end)
            {
                int length = Math.Min(MaxFillerLength, end - position);
                while (length > 0 && Find(text, position, position + length) != WordClass.Filler)
                {
                    length--;
                }

                // "版" only completes another word.
                if (length == 0 || (position == start && text[position] == '版'))
                {
                    return false;
                }

                position += length;
            }

            return end > start;
        }

        public static bool Is(char[] text, int start, int end, string upperCaseWord)
        {
            return end - start == upperCaseWord.Length && Matches(upperCaseWord, text, start, upperCaseWord.Length);
        }

        public static char ToUpper(char c)
        {
            return c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
        }

        private static bool Matches(string key, char[] text, int start, int length)
        {
            if (key.Length != length)
            {
                return false;
            }

            for (int i = 0; i < length; i++)
            {
                if (key[i] != ToUpper(text[start + i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static void Add(string words, WordClass wordClass)
        {
            foreach (string word in words.Split(' '))
            {
                uint hash = 2166136261;
                foreach (char c in word)
                {
                    hash = (hash ^ c) * 16777619;
                }

                int slot = Slot(hash);
                while (Keys[slot] != null)
                {
                    slot = (slot + 1) % TableSize;
                }

                Keys[slot] = word;
                Classes[slot] = wordClass;
            }
        }

        private static int Slot(uint hash)
        {
            return (int)((hash ^ (hash >> 15)) % TableSize);
        }
    }
}
