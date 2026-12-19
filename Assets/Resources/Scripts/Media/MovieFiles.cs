using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Security;

namespace AmblyoBye.Media
{
    /// <summary>All file system access of the library: scan, describe, delete. Runs on worker threads only.</summary>
    internal static class MovieFiles
    {
        private const int MaxDepth = 32;

        private static readonly string[] SupportedExtensions =
        {
            ".mp4", ".mkv", ".m4v", ".mov", ".webm", ".avi", ".wmv", ".asf", ".dv", ".mpg", ".mpeg", ".ogv", ".vp8",
        };

        // Errors are handled here instead of with IgnoreInaccessible, because an unreadable folder must not look empty.
        private static readonly EnumerationOptions WalkOptions = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        private static readonly char Separator = Path.DirectorySeparatorChar;

        private static StringComparison PathComparison =>
            Separator == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static string SupportedExtensionsText { get; } =
            string.Join(", ", SupportedExtensions).Replace(".", string.Empty).ToUpperInvariant();

        // ------------------------------------------------------------------ names

        /// <summary>Returns the shared lower-case extension, or null for anything the library does not list.</summary>
        public static string GetSupportedExtension(ReadOnlySpan<char> fileName)
        {
            // Covers hidden files, AppleDouble companions ("._name.mp4") and Android's ".trashed-" and ".pending-" files.
            if (fileName.Length == 0 || fileName[0] == '.')
            {
                return null;
            }

            int dot = fileName.LastIndexOf('.');
            if (dot < 0)
            {
                return null;
            }

            ReadOnlySpan<char> extension = fileName.Slice(dot);
            foreach (string supported in SupportedExtensions)
            {
                if (extension.Equals(supported.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    return supported;
                }
            }

            return null;
        }

        public static string GetCanonicalRoot(string root)
        {
            string full = Path.GetFullPath(root);
            return full.Length > Path.GetPathRoot(full).Length ? full.TrimEnd(Separator, Path.AltDirectorySeparatorChar) : full;
        }

        /// <summary>Every segment is an ordinary, visible name; rules out "..", ".", empty segments and rooted paths.</summary>
        public static bool IsValidFolder(string folder)
        {
            if (folder == null)
            {
                return false;
            }

            if (folder.Length == 0)
            {
                return true;
            }

            foreach (string segment in folder.Split('/'))
            {
                if (!IsPlainName(segment))
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsValidFileName(string fileName)
        {
            return IsPlainName(fileName) && GetSupportedExtension(fileName.AsSpan()) != null;
        }

        private static bool IsPlainName(string name)
        {
            return !string.IsNullOrEmpty(name) && name[0] != '.' && name.IndexOf('/') < 0 && name.IndexOf('\0') < 0 &&
                   (Separator == '/' || (name.IndexOf(Separator) < 0 && name.IndexOf(':') < 0));
        }

        /// <summary>Maps an id to its canonical path. Fails for everything that is not a supported file name below the root.</summary>
        public static bool TryGetPath(string root, string id, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            int slash = id.LastIndexOf('/');
            if (id[0] == '/' || !IsValidFolder(slash < 0 ? string.Empty : id.Substring(0, slash)) ||
                !IsValidFileName(id.Substring(slash + 1)))
            {
                return false;
            }

            string expected = JoinRoot(root, Separator == '/' ? id : id.Replace('/', Separator));
            string canonical;
            try
            {
                canonical = Path.GetFullPath(expected);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                return false;
            }

            if (!string.Equals(canonical, expected, StringComparison.Ordinal))
            {
                return false;
            }

            fullPath = canonical;
            return true;
        }

        private static string JoinRoot(string root, string relative)
        {
            return root[root.Length - 1] == Separator ? root + relative : root + Separator + relative;
        }

        private static bool TryGetId(string root, string fullPath, out string id)
        {
            id = null;
            string canonical = Path.GetFullPath(fullPath);
            string prefix = JoinRoot(root, string.Empty);
            if (canonical.Length <= prefix.Length || !canonical.StartsWith(prefix, PathComparison))
            {
                return false;
            }

            id = canonical.Substring(prefix.Length).Replace(Separator, '/');
            return TryGetPath(root, id, out _);
        }

        // ------------------------------------------------------------------ entries

        public static MovieEntry CreateEntry(string root, string folder, string fileName, string extension, long size, long ticks)
        {
            string id = folder.Length == 0 ? fileName : folder + "/" + fileName;
            string fullPath = JoinRoot(root, Separator == '/' ? id : id.Replace('/', Separator));
            string title = fileName.Substring(0, fileName.Length - extension.Length);
            ParsedTitle parsed = EpisodeTitleParser.Parse(title, folder);
            return new MovieEntry(id, fullPath, fileName, title, folder, extension, size, ticks, parsed);
        }

        /// <summary>Stats one file. Returns false with a reason when it does not belong into the library.</summary>
        public static bool TryDescribe(string root, string fullPath, out MovieEntry entry, out string error)
        {
            entry = null;
            error = null;
            try
            {
                if (!TryGetId(root, fullPath, out string id) || !TryGetPath(root, id, out string canonical))
                {
                    error = "not a supported movie file inside " + root;
                    return false;
                }

                var info = new FileInfo(canonical);
                if (!info.Exists || (info.Attributes & (FileAttributes.Directory | FileAttributes.Hidden)) != 0)
                {
                    error = "file not found";
                    return false;
                }

                int slash = id.LastIndexOf('/');
                string folder = slash < 0 ? string.Empty : id.Substring(0, slash);
                string fileName = id.Substring(slash + 1);
                entry = CreateEntry(root, folder, fileName, GetSupportedExtension(fileName.AsSpan()), info.Length,
                    info.LastWriteTimeUtc.Ticks);
                return true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                error = exception.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------ scan

        public sealed class ScanResult
        {
            public readonly List<MovieEntry> Entries = new List<MovieEntry>();

            /// <summary>At least one entry is new or has another size or date than in the previous catalog.</summary>
            public bool HasNewEntries;

            /// <summary>The movies folder itself could not be read, so nothing is known about its content.</summary>
            public bool IsUnreadable;

            public bool WasInterrupted;
            public string Error;
        }

        private struct WalkItem
        {
            public string Name;
            public string Extension;
            public bool IsDirectory;
            public bool IsLink;
            public long Size;
            public long Ticks;
        }

        private struct PendingFolder
        {
            public string Id;
            public string FullPath;
            public int Depth;
            public bool IsInsideLink;
        }

        /// <summary>
        /// Walks the whole tree. Unchanged files keep their MovieEntry instance from the previous catalog, and so do files in
        /// a folder that cannot be read at the moment.
        /// </summary>
        public static ScanResult Scan(string root, MovieCatalog previous, Func<bool> shouldStop)
        {
            var result = new ScanResult();
            var pending = new List<PendingFolder> { new PendingFolder { Id = string.Empty, FullPath = root } };
            var movies = new List<WalkItem>();
            while (pending.Count > 0)
            {
                PendingFolder folder = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                int siblingCount = pending.Count;
                movies.Clear();
                try
                {
                    var items = new FileSystemEnumerable<WalkItem>(folder.FullPath, ReadItem, WalkOptions)
                    {
                        ShouldIncludePredicate = IsFolderOrMovie,
                    };
                    foreach (WalkItem item in items)
                    {
                        if (shouldStop())
                        {
                            result.WasInterrupted = true;
                            return result;
                        }

                        if (item.IsDirectory)
                        {
                            // One link per path at most: links may point back into the library.
                            if (folder.Depth < MaxDepth && !(item.IsLink && folder.IsInsideLink))
                            {
                                pending.Add(new PendingFolder
                                {
                                    Id = folder.Id.Length == 0 ? item.Name : folder.Id + "/" + item.Name,
                                    FullPath = JoinRoot(folder.FullPath, item.Name),
                                    Depth = folder.Depth + 1,
                                    IsInsideLink = folder.IsInsideLink || item.IsLink,
                                });
                            }
                        }
                        else if (item.Extension != null)
                        {
                            movies.Add(item);
                        }
                    }

                    foreach (WalkItem movie in movies)
                    {
                        AddMovie(root, folder.Id, movie, previous, result);
                    }
                }
                catch (DirectoryNotFoundException) when (folder.Id.Length > 0)
                {
                    // Removed while the scan was running.
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                    if (folder.Id.Length == 0)
                    {
                        bool isMissing = exception is DirectoryNotFoundException;
                        result.Entries.Clear();
                        result.IsUnreadable = !isMissing;
                        result.Error = isMissing
                            ? "The movies folder does not exist: " + root
                            : "The movies folder cannot be read: " + exception.Message;
                        return result;
                    }

                    result.Error ??= "Cannot read the folder '" + folder.Id + "': " + exception.Message;
                    pending.RemoveRange(siblingCount, pending.Count - siblingCount);
                    string subfolderPrefix = folder.Id + "/";
                    foreach (MovieEntry known in previous.Entries)
                    {
                        if (known.RelativeFolder == folder.Id || known.RelativeFolder.StartsWith(subfolderPrefix, StringComparison.Ordinal))
                        {
                            result.Entries.Add(known);
                        }
                    }
                }
            }

            return result;
        }

        private static void AddMovie(string root, string folder, in WalkItem item, MovieCatalog previous, ScanResult result)
        {
            string id = folder.Length == 0 ? item.Name : folder + "/" + item.Name;
            if (previous.TryGet(id, out MovieEntry known) && known.FileSizeBytes == item.Size && known.LastWriteUtcTicks == item.Ticks)
            {
                result.Entries.Add(known);
                return;
            }

            result.Entries.Add(CreateEntry(root, folder, item.Name, item.Extension, item.Size, item.Ticks));
            result.HasNewEntries = true;
        }

        private static bool IsFolderOrMovie(ref FileSystemEntry entry)
        {
            return entry.IsDirectory ? entry.FileName[0] != '.' : GetSupportedExtension(entry.FileName) != null;
        }

        private static WalkItem ReadItem(ref FileSystemEntry entry)
        {
            var item = new WalkItem { IsDirectory = entry.IsDirectory };
            try
            {
                item.IsLink = item.IsDirectory && (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                if (!item.IsDirectory)
                {
                    item.Size = entry.Length;
                    item.Ticks = entry.LastWriteTimeUtc.UtcTicks;
                    item.Extension = GetSupportedExtension(entry.FileName);
                }
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                // Vanished between listing and stat: without an extension the item is ignored.
                item.IsLink = true;
            }

            item.Name = entry.FileName.ToString();
            return item;
        }

        // ------------------------------------------------------------------ delete

        /// <summary>
        /// Deletes exactly this one file. True when the file is gone afterwards, also if it already was. The path is derived from
        /// the id again and must be a regular file with a supported extension that really lies below the root.
        /// </summary>
        public static bool TryDelete(string root, MovieEntry entry, out string error)
        {
            error = null;
            if (!TryGetPath(root, entry.Id, out string path) || !string.Equals(path, entry.FullPath, StringComparison.Ordinal))
            {
                error = entry.Id + ": the path is not a movie inside the movies folder";
                return false;
            }

            try
            {
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(path);
                }
                catch (Exception exception) when (exception is FileNotFoundException || exception is DirectoryNotFoundException)
                {
                    return true;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    error = entry.Id + ": this is a folder, not a movie file";
                    return false;
                }

                if (IsBehindLink(root, path))
                {
                    error = entry.Id + ": the file is stored in a linked folder outside the movies folder";
                    return false;
                }

                DeleteFile(path);
                if (File.Exists(path))
                {
                    error = entry.Id + ": the file could not be deleted";
                    return false;
                }

                return true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                error = entry.Id + ": " + exception.Message;
                return false;
            }
        }

        private static bool IsBehindLink(string root, string path)
        {
            for (string parent = Path.GetDirectoryName(path); parent != null && parent.Length > root.Length; parent = Path.GetDirectoryName(parent))
            {
                if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void DeleteFile(string path)
        {
            const int SharingViolation = unchecked((int)0x80070020);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Delete(path);
                    return;
                }
                catch (IOException exception) when (exception.HResult == SharingViolation && attempt < 20)
                {
                    // Windows only: the video player closes a file shortly after Stop().
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        private static bool IsFileError(Exception exception)
        {
            return exception is IOException || exception is UnauthorizedAccessException || exception is SecurityException ||
                   exception is ArgumentException || exception is NotSupportedException;
        }
    }
}
