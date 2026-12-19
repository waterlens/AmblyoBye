using System;
using System.Collections.Generic;
using System.IO;

namespace AmblyoBye.Media
{
    /// <summary>What is on disk for one movie: a picture, or the number of sessions that did not produce one.</summary>
    internal struct CachedCover
    {
        public CoverKey Key;
        public bool HasPicture;
        public int FailedSessions;
        public long WrittenUtcTicks;
    }

    /// <summary>
    /// The folder with the JPEG files. Runs on the worker. Nothing here throws: a missing, read-only or full folder only
    /// means that covers are made again in the next session.
    /// </summary>
    /// <remarks>
    /// Names: "key.jpg" the cover, "key.tmp" a cover being written, "key.fail" a marker with the number of sessions without
    /// success. The marker is written before the attempt, so a file that crashes the app is not tried forever. It counts only
    /// for the installation that wrote it: the next version of the app may be able to read the movie.
    /// </remarks>
    internal sealed class CoverFolder
    {
        public const int MaxFiles = 3000;
        public const int MaxFailedSessions = 3;

        private const string PictureExtension = ".jpg";
        private const string TempExtension = ".tmp";
        private const string MarkerExtension = ".fail";
        private const int MinPictureBytes = 128;
        private const int MarkerBytes = sizeof(ulong) + 1;

        private readonly string _directory;
        private readonly ulong _installation;

        /// <param name="directory">May be missing.</param>
        /// <param name="installation">A text that changes whenever the app is installed or updated.</param>
        public CoverFolder(string directory, string installation)
        {
            _directory = directory;
            _installation = CoverKey.HashId(installation);
        }

        /// <summary>Why the folder cannot be used; null when it can.</summary>
        public string Error { get; private set; }

        public string GetPicturePath(CoverKey key)
        {
            return Path.Combine(_directory, key.FileName + PictureExtension);
        }

        public string GetTempPath(CoverKey key)
        {
            return Path.Combine(_directory, key.FileName + TempExtension);
        }

        /// <summary>Creates the folder, removes leftovers and outdated versions, and returns its content by movie.</summary>
        public Dictionary<ulong, CachedCover> Open()
        {
            var covers = new Dictionary<ulong, CachedCover>();
            try
            {
                Directory.CreateDirectory(_directory);
                foreach (FileInfo file in new DirectoryInfo(_directory).EnumerateFiles())
                {
                    Register(covers, file);
                }
            }
            catch (Exception exception)
            {
                Error = exception.Message;
            }

            foreach (CachedCover cover in TakeOldest(covers, covers.Count - MaxFiles))
            {
                Delete(cover.Key);
            }

            return covers;
        }

        /// <summary>Removes the oldest entries from the index and returns them, so that their files can be deleted.</summary>
        public static List<CachedCover> TakeOldest(Dictionary<ulong, CachedCover> covers, int count)
        {
            var oldest = new List<CachedCover>();
            if (count <= 0)
            {
                return oldest;
            }

            oldest.AddRange(covers.Values);
            oldest.Sort((a, b) => a.WrittenUtcTicks.CompareTo(b.WrittenUtcTicks));
            oldest.RemoveRange(Math.Min(count, oldest.Count), Math.Max(0, oldest.Count - count));
            foreach (CachedCover cover in oldest)
            {
                covers.Remove(cover.Key.Movie);
            }

            return oldest;
        }

        /// <summary>Notes in how many sessions this movie was tried without success.</summary>
        public void SetFailedSessions(CoverKey key, int count)
        {
            if (count == 0)
            {
                TryDelete(GetMarkerPath(key));
                return;
            }

            try
            {
                var marker = new byte[MarkerBytes];
                BitConverter.TryWriteBytes(marker, _installation);
                marker[MarkerBytes - 1] = (byte)count;
                File.WriteAllBytes(GetMarkerPath(key), marker);
            }
            catch (Exception)
            {
                // Without a marker the next session simply tries again.
            }
        }

        /// <summary>Puts a completely written temporary file in place. Throws when that is impossible.</summary>
        public void Commit(CoverKey key)
        {
            string picturePath = GetPicturePath(key);
            if (!IsCompletePicture(GetTempPath(key)))
            {
                throw new IOException("The picture was not written completely.");
            }

            // Both names are in the same folder, so this is a single rename.
            File.Delete(picturePath);
            File.Move(GetTempPath(key), picturePath);
            TryDelete(GetMarkerPath(key));
        }

        /// <summary>A power cut can leave a file with the right name and half of its content.</summary>
        public static bool IsCompletePicture(string path)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1))
                {
                    if (file.Length < MinPictureBytes || file.ReadByte() != 0xFF || file.ReadByte() != 0xD8)
                    {
                        return false;
                    }

                    file.Seek(-2, SeekOrigin.End);
                    return file.ReadByte() == 0xFF && file.ReadByte() == 0xD9;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void DeleteTemp(CoverKey key)
        {
            TryDelete(GetTempPath(key));
        }

        public void Delete(CoverKey key)
        {
            TryDelete(GetPicturePath(key));
            TryDelete(GetMarkerPath(key));
        }

        private string GetMarkerPath(CoverKey key)
        {
            return Path.Combine(_directory, key.FileName + MarkerExtension);
        }

        // Files with other names are not ours and stay untouched.
        private void Register(Dictionary<ulong, CachedCover> covers, FileInfo file)
        {
            string extension = file.Extension;
            if (!CoverKey.TryParse(Path.GetFileNameWithoutExtension(file.Name), out CoverKey key))
            {
                return;
            }

            if (extension != PictureExtension && extension != MarkerExtension && extension != TempExtension)
            {
                return;
            }

            bool hasPicture = extension == PictureExtension && file.Length >= MinPictureBytes;
            int failedSessions = extension == MarkerExtension ? ReadFailedSessions(file.FullName) : 0;
            if (!hasPicture && failedSessions == 0)
            {
                TryDelete(file.FullName);
                return;
            }

            var found = new CachedCover
            {
                Key = key,
                HasPicture = hasPicture,
                FailedSessions = failedSessions,
                WrittenUtcTicks = file.LastWriteTimeUtc.Ticks,
            };

            if (!covers.TryGetValue(key.Movie, out CachedCover known))
            {
                covers.Add(key.Movie, found);
                return;
            }

            // Two versions of a file, or a picture whose marker could not be deleted.
            bool isBetter = key.Equals(known.Key) ? found.HasPicture : found.WrittenUtcTicks > known.WrittenUtcTicks;
            CachedCover loser = isBetter ? known : found;
            covers[key.Movie] = isBetter ? found : known;
            TryDelete(loser.HasPicture ? GetPicturePath(loser.Key) : GetMarkerPath(loser.Key));
        }

        // Zero when the marker is damaged or was written by another installation.
        private int ReadFailedSessions(string path)
        {
            byte[] marker = File.ReadAllBytes(path);
            return marker.Length == MarkerBytes && BitConverter.ToUInt64(marker, 0) == _installation ? marker[MarkerBytes - 1] : 0;
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
                // Found again by the next Open.
            }
        }
    }
}
