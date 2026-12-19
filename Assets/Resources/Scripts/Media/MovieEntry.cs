using System;

namespace AmblyoBye.Media
{
    /// <summary>One movie file of the library. Immutable; a changed file gets a new instance.</summary>
    public sealed class MovieEntry
    {
        internal MovieEntry(string id, string fullPath, string fileName, string title, string relativeFolder,
            string extension, long fileSizeBytes, long lastWriteUtcTicks, ParsedTitle parsed)
        {
            Id = id;
            FullPath = fullPath;
            FileName = fileName;
            Title = title;
            RelativeFolder = relativeFolder;
            Extension = extension;
            FileSizeBytes = fileSizeBytes;
            LastWriteUtcTicks = lastWriteUtcTicks;
            Parsed = parsed;
            ListName = string.IsNullOrEmpty(parsed.SeriesTitle) ? title : parsed.SeriesTitle;
            Initial = TitleText.GetInitialBucket(ListName);
        }

        /// <summary>'/'-separated path relative to the movies root, exactly as on disk. Unique within the library.</summary>
        public string Id { get; }

        public string FullPath { get; }

        public string FileName { get; }

        /// <summary>File name without extension.</summary>
        public string Title { get; }

        /// <summary>'/'-separated folder relative to the movies root; empty for files directly in the root.</summary>
        public string RelativeFolder { get; }

        /// <summary>Lower case, with the leading dot.</summary>
        public string Extension { get; }

        public long FileSizeBytes { get; }

        public long LastWriteUtcTicks { get; }

        /// <summary>First letter of the series, or of the clean title of a film: the same name that decides about the order.</summary>
        public InitialBucket Initial { get; }

        /// <summary>Clean title, season, episode and tags read from the file name.</summary>
        public ParsedTitle Parsed { get; }

        /// <summary>What the movie is listed under: the series of an episode, the clean title of a film.</summary>
        internal string ListName { get; }

        public override string ToString()
        {
            return Id;
        }
    }
}
