using System.Globalization;
using AmblyoBye.Media;

namespace AmblyoBye.UI
{
    /// <summary>The words of the library page. Composed texts are written in the current language when they are asked for.</summary>
    internal static class LibraryText
    {
        public static readonly LocText Recent = new LocText("最近观看", "Recent");
        public static readonly LocText Favorites = new LocText("收藏追番", "Favorites");
        public static readonly LocText AllVideos = new LocText("全部视频", "All videos");
        public static readonly LocText NoFolder = new LocText("未分组", "No folder");
        public static readonly LocText Refresh = new LocText("刷新", "Refresh");

        public static readonly LocText All = new LocText("全部", "All");
        public static readonly LocText Watching = new LocText("观看中", "Watching");
        public static readonly LocText Unwatched = new LocText("未看", "Unwatched");
        public static readonly LocText Watched = new LocText("已看完", "Watched");

        public static readonly LocText Play = new LocText("播放", "Play");
        public static readonly LocText Resume = new LocText("继续播放", "Resume");
        public static readonly LocText ResumeShort = new LocText("续播", "Resume");
        public static readonly LocText BackToMovie = new LocText("返回观看", "Back to movie");
        public static readonly LocText Next = new LocText("下一集", "Next");
        public static readonly LocText PlayNext = new LocText("播放下一个", "Play next");
        public static readonly LocText WatchAgain = new LocText("再看一遍", "Watch again");
        public static readonly LocText Delete = new LocText("删除", "Delete");
        public static readonly LocText AddFavorite = new LocText("收藏", "Add to favorites");
        public static readonly LocText RemoveFavorite = new LocText("取消收藏", "Remove from favorites");
        public static readonly LocText Undo = new LocText("撤销", "Undo");

        private const double Megabyte = 1024.0 * 1024.0;

        public static string Join(string first, string second)
        {
            if (string.IsNullOrEmpty(first))
            {
                return second ?? string.Empty;
            }

            return string.IsNullOrEmpty(second) ? first : first + I18n.T("，", ", ") + second;
        }

        /// <summary>Joins a description after something else, where English goes on with a small letter.</summary>
        public static string JoinDescription(string first, string description)
        {
            bool isContinued = !I18n.IsChinese && !string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(description);
            return Join(first, isContinued ? char.ToLowerInvariant(description[0]) + description.Substring(1) : description);
        }

        public static string Count(int count)
        {
            return count.ToString("N0", CultureInfo.InvariantCulture);
        }

        public static string Videos(int count)
        {
            return I18n.IsChinese ? Count(count) + " 个视频" : Count(count) + (count == 1 ? " video" : " videos");
        }

        /// <summary>Empty when the season is unknown.</summary>
        public static string Season(int season)
        {
            return season <= 0 ? string.Empty : I18n.IsChinese ? "第 " + season + " 季" : "Season " + season;
        }

        /// <summary>"第 14 集" for numbers; "SP2" or "OP1" stay as they are.</summary>
        public static string Episode(string episodeText)
        {
            if (string.IsNullOrEmpty(episodeText) || !char.IsDigit(episodeText[0]))
            {
                return episodeText ?? string.Empty;
            }

            return I18n.IsChinese ? "第 " + episodeText + " 集" : "EP " + episodeText;
        }

        public static string FolderLabel(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return NoFolder.Value;
            }

            if (EpisodeTitleParser.TryGetSeason(path, out int season))
            {
                return Season(season);
            }

            string label = EpisodeTitleParser.GetFolderLabel(path);
            return string.IsNullOrWhiteSpace(label) ? path : label;
        }

        /// <summary>
        /// True when the label of a folder leaves out what the folder above it says. "第 1 季" alone looks like a category of the
        /// app, so its series has to be listed as well.
        /// </summary>
        public static bool NeedsParent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash >= 0 && (EpisodeTitleParser.TryGetSeason(path, out _)
                || EpisodeTitleParser.GetFolderLabel(path) != EpisodeTitleParser.GetFolderLabel(path.Substring(slash + 1)));
        }

        /// <summary>Whole minutes, at least one; 0 while the length of the movie is unknown.</summary>
        public static int MinutesLeft(double remainingSec)
        {
            return remainingSec > 0.0 && remainingSec < 1e7 ? (int)System.Math.Ceiling(remainingSec / 60.0) : 0;
        }

        public static string MinutesLeftText(int minutes)
        {
            return minutes <= 0 ? string.Empty : I18n.IsChinese ? "还剩 " + minutes + " 分钟" : minutes + " min left";
        }

        /// <summary>"18:20", or "1:02:20" from one hour on.</summary>
        public static string Clock(double seconds)
        {
            int total = seconds > 0.0 && seconds < 1e7 ? (int)seconds : 0;
            string tail = (total / 60 % 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
            return total >= 3600 ? (total / 3600) + ":" + tail : tail;
        }

        /// <summary>The same unit that download tools write into file names: 1 MB = 1024 x 1024 bytes.</summary>
        public static string Size(long bytes)
        {
            double megabytes = bytes / Megabyte;
            return megabytes >= 1000.0
                ? (megabytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
                : System.Math.Max(1.0, megabytes).ToString("0", CultureInfo.InvariantCulture) + " MB";
        }

        /// <summary>
        /// Width in em, right to a few percent. Chooses between a long and a short text without laying out a label; the label
        /// itself still has an ellipsis.
        /// </summary>
        public static float EstimateEm(string text)
        {
            float em = 0f;
            for (int i = 0; text != null && i < text.Length; i++)
            {
                em += EstimateEm(text[i]);
            }

            return em;
        }

        private static float EstimateEm(char c)
        {
            if (c >= '\u2E80' || c == '×')
            {
                return 1f;
            }

            if (c == ' ')
            {
                return 0.23f;
            }

            if (c == 'M' || c == 'W' || c == 'm' || c == 'w' || c == '—' || c == '…')
            {
                return 0.9f;
            }

            return "iljItfr.,:;|!'\"()[]/-".IndexOf(c) >= 0 ? 0.33f : c >= 'A' && c <= 'Z' ? 0.64f : 0.56f;
        }

        /// <summary>Cuts out the middle: in file names the episode number often stands at the end.</summary>
        public static string ShortenMiddle(string text, float maxEm)
        {
            if (string.IsNullOrEmpty(text) || EstimateEm(text) <= maxEm)
            {
                return text ?? string.Empty;
            }

            float room = maxEm - 1f;
            int head = 0;
            float used = EstimateEm(text[0]);
            while (head < text.Length - 1 && used <= room * 0.6f)
            {
                head++;
                used += EstimateEm(text[head]);
            }

            // The tail gets what the head has left over.
            int tail = text.Length;
            used = EstimateEm(text.Substring(0, head)) + EstimateEm(text[tail - 1]);
            while (tail > head + 1 && used <= room)
            {
                tail--;
                used += EstimateEm(text[tail - 1]);
            }

            // Never half of a character outside the basic plane.
            head -= head > 0 && char.IsHighSurrogate(text[head - 1]) ? 1 : 0;
            tail += tail < text.Length && char.IsLowSurrogate(text[tail]) ? 1 : 0;
            return text.Substring(0, head) + "…" + text.Substring(tail);
        }
    }
}
