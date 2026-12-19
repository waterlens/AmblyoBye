using System;
using System.Globalization;
using AmblyoBye.Media;

namespace AmblyoBye.UI
{
    /// <summary>Wording that the toasts and the picture share.</summary>
    internal static class CinemaHudText
    {
        /// <summary>"第 14 集" or "EP 14"; names such as "SP2" stay as they are; empty when the file name gives no number.</summary>
        public static string GetEpisode(MovieEntry movie)
        {
            string text = movie?.Parsed.EpisodeText;
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return char.IsDigit(text[0]) ? I18n.T("第 " + text + " 集", "EP " + text) : text;
        }

        /// <summary>Name of the episode, or of the series when the episode has none.</summary>
        public static string GetTitle(MovieEntry movie)
        {
            if (movie == null)
            {
                return string.Empty;
            }

            string title = movie.Parsed.DisplayTitle;
            return string.IsNullOrEmpty(title) ? movie.Title ?? string.Empty : title;
        }

        /// <summary>"18:20" or "1:02:03" without tags, for a sentence that is written once.</summary>
        public static string GetClock(double seconds)
        {
            long total = seconds > 0.0 && seconds < 360000000.0 ? (long)seconds : 0L;
            return total >= 3600L
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600L, total / 60L % 60L, total % 60L)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", total / 60L, total % 60L);
        }

        /// <summary>Length of a jump: "30 秒" or "30 s", from one minute on "1:20".</summary>
        public static string GetSpan(double seconds)
        {
            long total = (long)Math.Round(Math.Abs(seconds));
            return total < 60L
                ? total + I18n.T(" 秒", " s")
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", total / 60L, total % 60L);
        }
    }
}
