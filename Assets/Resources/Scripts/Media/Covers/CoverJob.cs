using System.Collections.Generic;

namespace AmblyoBye.Media
{
    internal enum CoverTask
    {
        /// <summary>Read what the folder contains. Always the first job.</summary>
        OpenFolder,

        /// <summary>Delete <see cref="CoverJob.Files"/>.</summary>
        Delete,

        /// <summary>Read a cover from the folder.</summary>
        Load,

        /// <summary>Take a frame out of the movie and store it in the folder.</summary>
        Create,
    }

    internal enum CoverOutcome
    {
        Done,

        /// <summary>Interrupted on request. Says nothing about the movie.</summary>
        Stopped,

        /// <summary>The movie file is gone.</summary>
        Missing,

        /// <summary>The picture cannot be made or read.</summary>
        Failed,

        /// <summary>This device cannot make covers at all.</summary>
        Unavailable,
    }

    /// <summary>
    /// One step of work. The service fills in the order and the worker the result; the flags are the only thing that the
    /// service changes while the job runs.
    /// </summary>
    internal sealed class CoverJob
    {
        public CoverTask Task;
        public MovieEntry Movie;
        public CoverKey Key;
        public List<CoverKey> Files;

        /// <summary>Earlier sessions that have failed.</summary>
        public int FailedSessions;

        /// <summary>Stop as soon as possible. A picture that is already there is kept.</summary>
        public volatile bool IsCancelled;

        /// <summary>The movie was deleted, so nothing may be stored any more.</summary>
        public volatile bool IsRemoved;

        /// <summary>A movie played at some time during the job, so a failure can have its cause in a busy decoder.</summary>
        public volatile bool IsMoviePlaying;

        public CoverOutcome Outcome;
        public string Error;

        /// <summary>Result of <see cref="CoverTask.OpenFolder"/>.</summary>
        public Dictionary<ulong, CachedCover> Content;

        /// <summary>The picture is in the folder now.</summary>
        public bool IsStored;

        /// <summary>Why the picture exists only in memory.</summary>
        public string StoreError;

        public double Seconds;
    }
}
