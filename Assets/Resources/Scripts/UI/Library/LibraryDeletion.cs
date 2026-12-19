using System;
using System.Collections.Generic;
using System.Text;
using AmblyoBye.Media;

namespace AmblyoBye.UI
{
    /// <summary>The words around deleting files for good: what exactly goes, and what became of it.</summary>
    internal static class LibraryDeletion
    {
        private const int NamesShown = 3;

        // One line of the dialog: 616 px at 22 px.
        private const float LineEm = 27f;

        public static ConfirmRequest CreateRequest(List<MovieEntry> movies, MovieEntry playing, MovieTextCache texts, Action onConfirm)
        {
            int count = movies.Count;
            string number = LibraryText.Count(count);
            return new ConfirmRequest
            {
                Title = count == 1
                    ? new LocText("删除这个视频？", "Delete this video?")
                    : new LocText("删除 " + number + " 个视频？", "Delete " + number + " videos?"),
                Message = Describe(movies, playing, texts),
                ConfirmLabel = count == 1 ? LibraryText.Delete : new LocText("删除 " + number + " 个", "Delete " + number),
                IsDanger = true,
                OnConfirm = onConfirm
            };
        }

        public static string Describe(DeleteResult result)
        {
            string deleted = LibraryText.Videos(result.DeletedCount);
            string failed = LibraryText.Count(result.FailedCount);
            if (result.FailedCount == 0)
            {
                return I18n.IsChinese ? "已删除 " + deleted : "Deleted " + deleted;
            }

            if (result.DeletedCount == 0)
            {
                return I18n.T("没有删掉，文件还在。请稍后再试", "Nothing was deleted, the files are still there. Try again later");
            }

            return I18n.IsChinese ? "已删除 " + deleted + "，还有 " + failed + " 个没有删掉" : "Deleted " + deleted + ", " + failed + " could not be deleted";
        }

        private static string Describe(List<MovieEntry> movies, MovieEntry playing, MovieTextCache texts)
        {
            var message = new StringBuilder();
            int shown = Math.Min(movies.Count, NamesShown);
            bool isAmbiguous = HasEqualNames(movies, shown, texts);
            for (int i = 0; i < shown; i++)
            {
                message.Append(LibraryText.ShortenMiddle(isAmbiguous ? movies[i].Title : GetName(movies[i], texts), LineEm)).Append('\n');
            }

            if (movies.Count == 1)
            {
                message.Append(LibraryText.ShortenMiddle(movies[0].FileName, LineEm * 2f)).Append('\n');
            }

            long bytes = 0;
            bool isPlaying = false;
            foreach (MovieEntry movie in movies)
            {
                bytes += movie.FileSizeBytes;
                isPlaying |= playing != null && playing.Id == movie.Id;
            }

            string size = LibraryText.Size(bytes);
            int more = movies.Count - shown;
            if (more > 0)
            {
                string count = LibraryText.Count(more);
                message.Append(I18n.IsChinese ? "还有 " + count + " 个，一共 " + size : "and " + count + " more, " + size + " in all").Append('\n');
            }

            message.Append('\n').Append(I18n.T("文件会从头显中永久删除，无法恢复。", "The files are removed from the headset for good."));
            if (isPlaying)
            {
                message.Append(I18n.T("正在播放的视频也在其中，播放会停止。", " One of them is playing now, it will stop."));
            }

            return message.ToString();
        }

        /// <summary>Series, season, episode and episode name: most episodes of a series share one display title.</summary>
        private static string GetName(MovieEntry movie, MovieTextCache texts)
        {
            MovieTexts text = texts.Get(movie);
            string name = LibraryText.Join(text.SeriesAndSeason, text.Badge);
            return text.HasEpisodeName ? LibraryText.Join(name, text.Title) : name;
        }

        private static bool HasEqualNames(List<MovieEntry> movies, int count, MovieTextCache texts)
        {
            for (int i = 1; i < count; i++)
            {
                for (int k = 0; k < i; k++)
                {
                    if (GetName(movies[i], texts) == GetName(movies[k], texts))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
