using AmblyoBye.Core;

namespace AmblyoBye.Media
{
    /// <summary>Readable names for sound tracks, for example "音轨 2 · 日语 · 立体声".</summary>
    internal static class AudioTrackLabel
    {
        public static string Get(int index, string languageCode, int channelCount, UiLanguage uiLanguage)
        {
            bool isChinese = uiLanguage == UiLanguage.Chinese;
            string label = (isChinese ? "音轨 " : "Track ") + (index + 1);
            string language = GetLanguageName(languageCode, isChinese);
            string channels = GetChannelName(channelCount, isChinese);
            return label + (language == null ? string.Empty : " · " + language) + (channels == null ? string.Empty : " · " + channels);
        }

        private static string GetChannelName(int count, bool isChinese)
        {
            switch (count)
            {
                case 1:
                    return isChinese ? "单声道" : "Mono";
                case 2:
                    return isChinese ? "立体声" : "Stereo";
                case 6:
                    return "5.1";
                case 8:
                    return "7.1";
                default:
                    return count <= 0 ? null : count + (isChinese ? " 声道" : " channels");
            }
        }

        // Containers use ISO 639-1 or either variant of ISO 639-2, sometimes with a region.
        private static string GetLanguageName(string code, bool isChinese)
        {
            if (string.IsNullOrEmpty(code))
            {
                return null;
            }

            int end = code.IndexOfAny(new[] { '-', '_' });
            string language = (end > 0 ? code.Substring(0, end) : code).ToLowerInvariant();
            switch (language)
            {
                case "zh":
                case "zho":
                case "chi":
                case "cmn":
                    return isChinese ? "中文" : "Chinese";
                case "yue":
                    return isChinese ? "粤语" : "Cantonese";
                case "ja":
                case "jpn":
                    return isChinese ? "日语" : "Japanese";
                case "en":
                case "eng":
                    return isChinese ? "英语" : "English";
                case "ko":
                case "kor":
                    return isChinese ? "韩语" : "Korean";
                case "fr":
                case "fra":
                case "fre":
                    return isChinese ? "法语" : "French";
                case "de":
                case "deu":
                case "ger":
                    return isChinese ? "德语" : "German";
                case "es":
                case "spa":
                    return isChinese ? "西班牙语" : "Spanish";
                case "it":
                case "ita":
                    return isChinese ? "意大利语" : "Italian";
                case "pt":
                case "por":
                    return isChinese ? "葡萄牙语" : "Portuguese";
                case "ru":
                case "rus":
                    return isChinese ? "俄语" : "Russian";
                case "th":
                case "tha":
                    return isChinese ? "泰语" : "Thai";
                case "vi":
                case "vie":
                    return isChinese ? "越南语" : "Vietnamese";
                case "und":
                case "mis":
                case "mul":
                case "zxx":
                    return null;
                default:
                    return language.ToUpperInvariant();
            }
        }
    }
}
