using System;
using System.Globalization;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Identifies the cover of one version of one file. A file that was replaced gets another version, so an old cover is
    /// never shown for new content; the first half alone finds the covers of a movie by its id.
    /// </summary>
    internal readonly struct CoverKey : IEquatable<CoverKey>
    {
        /// <summary>Length of <see cref="FileName"/>.</summary>
        public const int FileNameLength = 32;

        private const ulong Prime = 1099511628211;

        public readonly ulong Movie;
        public readonly ulong Version;

        public CoverKey(ulong movie, ulong version)
        {
            Movie = movie;
            Version = version;
        }

        /// <summary>Hash over id, size and write time, without an extension.</summary>
        public string FileName => MovieName + Version.ToString("x16", CultureInfo.InvariantCulture);

        /// <summary>Stands for the movie in the log, where its real name does not belong.</summary>
        public string MovieName => Movie.ToString("x16", CultureInfo.InvariantCulture);

        public static CoverKey Create(string movieId, long fileSizeBytes, long lastWriteUtcTicks)
        {
            ulong movie = HashId(movieId);
            return new CoverKey(movie, Mix(Mix(movie ^ ((ulong)fileSizeBytes * Prime)) ^ (ulong)lastWriteUtcTicks));
        }

        public static ulong HashId(string movieId)
        {
            ulong hash = 14695981039346656037;
            foreach (char c in movieId)
            {
                hash = (hash ^ (byte)c) * Prime;
                hash = (hash ^ (byte)(c >> 8)) * Prime;
            }

            return Mix(hash);
        }

        public static bool TryParse(string fileName, out CoverKey key)
        {
            key = default;
            if (fileName.Length != FileNameLength ||
                !ulong.TryParse(fileName.Substring(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong movie) ||
                !ulong.TryParse(fileName.Substring(16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong version))
            {
                return false;
            }

            key = new CoverKey(movie, version);
            return true;
        }

        public bool Equals(CoverKey other)
        {
            return Movie == other.Movie && Version == other.Version;
        }

        public override bool Equals(object obj)
        {
            return obj is CoverKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Version.GetHashCode();
        }

        // FNV leaves the high bits of short texts poorly distributed.
        private static ulong Mix(ulong value)
        {
            value = (value ^ (value >> 33)) * 0xff51afd7ed558ccd;
            value = (value ^ (value >> 33)) * 0xc4ceb9fe1a85ec53;
            return value ^ (value >> 33);
        }
    }
}
