using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Remembers the last scan, so that the library appears at once on the next start. Purely an accelerator: anything
    /// unexpected in the file discards it as a whole, and the scan that always follows corrects stale content.
    /// </summary>
    internal static class MovieCatalogCache
    {
        private const int FormatVersion = 1;

        [Serializable]
        private sealed class CacheFile
        {
            public int version;
            public string root;
            public List<CachedFolder> folders = new List<CachedFolder>();
        }

        [Serializable]
        private sealed class CachedFolder
        {
            public string path;
            public List<string> names = new List<string>();
            public List<long> sizes = new List<long>();
            public List<long> ticks = new List<long>();
        }

        /// <summary>Returns null when there is no usable cache.</summary>
        public static List<MovieEntry> Load(string cachePath, string root)
        {
            try
            {
                if (!AtomicFile.TryReadAllText(cachePath, out string json) || string.IsNullOrEmpty(json))
                {
                    return null;
                }

                var file = JsonUtility.FromJson<CacheFile>(json);
                if (file == null || file.version != FormatVersion || file.root != root || file.folders == null)
                {
                    return null;
                }

                var entries = new List<MovieEntry>();
                var folderPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (CachedFolder folder in file.folders)
                {
                    if (!MovieFiles.IsValidFolder(folder.path) || !folderPaths.Add(folder.path) || !TryReadFolder(folder, root, entries))
                    {
                        Debug.LogWarning("[MovieCatalogCache] The cache is damaged and will be rebuilt: " + cachePath);
                        return null;
                    }
                }

                return entries;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[MovieCatalogCache] The cache is unreadable and will be rebuilt: " + exception.Message);
                return null;
            }
        }

        public static bool Save(string cachePath, string root, MovieCatalog catalog)
        {
            try
            {
                var file = new CacheFile { version = FormatVersion, root = root };
                var foldersByPath = new Dictionary<string, CachedFolder>(StringComparer.Ordinal);
                foreach (MovieEntry entry in catalog.Entries)
                {
                    if (!foldersByPath.TryGetValue(entry.RelativeFolder, out CachedFolder folder))
                    {
                        folder = new CachedFolder { path = entry.RelativeFolder };
                        foldersByPath.Add(folder.path, folder);
                        file.folders.Add(folder);
                    }

                    folder.names.Add(entry.FileName);
                    folder.sizes.Add(entry.FileSizeBytes);
                    folder.ticks.Add(entry.LastWriteUtcTicks);
                }

                return AtomicFile.WriteAllText(cachePath, JsonUtility.ToJson(file));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[MovieCatalogCache] The cache could not be written: " + exception.Message);
                return false;
            }
        }

        private static bool TryReadFolder(CachedFolder folder, string root, List<MovieEntry> entries)
        {
            List<string> names = folder.names;
            if (names == null || folder.sizes == null || folder.ticks == null ||
                folder.sizes.Count != names.Count || folder.ticks.Count != names.Count)
            {
                return false;
            }

            var uniqueNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                if (!MovieFiles.IsValidFileName(name) || !uniqueNames.Add(name))
                {
                    return false;
                }

                string extension = MovieFiles.GetSupportedExtension(name.AsSpan());
                entries.Add(MovieFiles.CreateEntry(root, folder.path, name, extension, folder.sizes[i], folder.ticks[i]));
            }

            return true;
        }
    }
}
