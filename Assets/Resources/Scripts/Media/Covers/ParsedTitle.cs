namespace AmblyoBye.Media
{
    /// <summary>What <see cref="EpisodeTitleParser"/> could read from a file name. No string is ever null, except in default(ParsedTitle).</summary>
    public readonly struct ParsedTitle
    {
        /// <summary>Episode name when the file name has one, otherwise the series name. Never empty.</summary>
        public readonly string DisplayTitle;

        /// <summary>Series name, or DisplayTitle when there is no separate one.</summary>
        public readonly string SeriesTitle;

        /// <summary>0 = unknown.</summary>
        public readonly int Season;

        /// <summary>-1 = unknown.</summary>
        public readonly int Episode;

        /// <summary>Text of the episode badge, for example "1", "14.5", "SP2"; empty = no badge.</summary>
        public readonly string EpisodeText;

        /// <summary>"4K", "1080p", "896×672"; empty = unknown.</summary>
        public readonly string ResolutionTag;

        /// <summary>"HEVC", "AVC", "AV1", "VP9"; empty = unknown.</summary>
        public readonly string CodecTag;

        public ParsedTitle(string displayTitle, string seriesTitle, int season, int episode, string episodeText,
            string resolutionTag, string codecTag)
        {
            DisplayTitle = displayTitle;
            SeriesTitle = seriesTitle;
            Season = season;
            Episode = episode;
            EpisodeText = episodeText;
            ResolutionTag = resolutionTag;
            CodecTag = codecTag;
        }
    }
}
