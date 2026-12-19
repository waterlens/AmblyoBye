namespace AmblyoBye.Media
{
    public enum PlaybackState
    {
        Idle = 0,
        Preparing = 1,
        Playing = 2,
        Paused = 3,
        Ended = 4,
        Error = 5,
    }

    public enum PlaybackNoticeKind
    {
        Resumed = 0,
        Failed = 1,
        Finished = 2,

        /// <summary>The picture plays, but the sound track cannot be decoded.</summary>
        AudioUnavailable = 3,
    }

    public readonly struct PlaybackNotice
    {
        public readonly PlaybackNoticeKind Kind;
        public readonly MovieEntry Movie;

        /// <summary>Resumed: where playback continues. Failed: last known position. Finished: where the movie ended.</summary>
        public readonly double PositionSec;

        /// <summary>
        /// Technical text in English for Failed and AudioUnavailable, and for a Finished movie whose file ended too early;
        /// otherwise null.
        /// </summary>
        public readonly string Detail;

        public PlaybackNotice(PlaybackNoticeKind kind, MovieEntry movie, double positionSec, string detail)
        {
            Kind = kind;
            Movie = movie;
            PositionSec = positionSec;
            Detail = detail;
        }
    }
}
