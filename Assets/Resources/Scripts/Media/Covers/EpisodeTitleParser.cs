using System;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Turns noisy file names into a clean title and an episode badge, and folder names into short labels. Any thread; never
    /// throws. When a name is ambiguous the result stays close to the raw name, because a wrong badge is worse than none.
    /// </summary>
    public static class EpisodeTitleParser
    {
        // Reading reuses its buffers; every thread has its own.
        [ThreadStatic]
        private static TitleReader _reader;

        private static TitleReader Reader => _reader ??= new TitleReader();

        /// <param name="title">File name without extension.</param>
        /// <param name="relativeFolder">'/'-separated; supplies the season and the series name when the file name lacks them.</param>
        public static ParsedTitle Parse(string title, string relativeFolder)
        {
            try
            {
                return Reader.Read(title ?? string.Empty, relativeFolder ?? string.Empty);
            }
            catch (Exception)
            {
                string raw = string.IsNullOrWhiteSpace(title) ? "?" : title;
                return new ParsedTitle(raw, raw, 0, -1, string.Empty, string.Empty, string.Empty);
            }
        }

        /// <summary>
        /// Short name of a folder. The series name is not repeated below a folder that already carries it, and a season alone
        /// is written "第 2 季". Anything unclear returns the plain folder name.
        /// </summary>
        public static string GetFolderLabel(string relativeFolder)
        {
            string plainName = GetLastSegment(relativeFolder);
            try
            {
                return Reader.ReadFolderLabel(relativeFolder ?? string.Empty, plainName, out _);
            }
            catch (Exception)
            {
                return plainName;
            }
        }

        /// <summary>
        /// True when the label of the folder is nothing but a season, so that the caller can write it in another language.
        /// False for "Other Show 第2季" directly in the library: there the name of the show must stay visible.
        /// </summary>
        public static bool TryGetSeason(string relativeFolder, out int season)
        {
            try
            {
                Reader.ReadFolderLabel(relativeFolder ?? string.Empty, GetLastSegment(relativeFolder), out season);
                return season > 0;
            }
            catch (Exception)
            {
                season = 0;
                return false;
            }
        }

        private static string GetLastSegment(string relativeFolder)
        {
            return string.IsNullOrEmpty(relativeFolder) ? string.Empty : relativeFolder.Substring(relativeFolder.LastIndexOf('/') + 1);
        }
    }
}
