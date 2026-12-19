using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AmblyoBye.Core
{
    // Favourite movies by MovieEntry.Id, in the order they were added. Main thread only.
    public sealed class FavoritesStore
    {
        private const string FileName = "Favorites.json";
        private const float SaveQuietSeconds = 0.5f;
        private const float SaveMaxDelaySeconds = 5f;

        // The field name is the JSON key.
        [Serializable]
        private sealed class Document
        {
            public List<string> movies = new List<string>();
        }

        private static FavoritesStore _shared;

        private readonly Document _document = new Document();
        private readonly HashSet<string> _ids = new HashSet<string>(StringComparer.Ordinal);
        private readonly DebouncedSaver _saver;

        internal FavoritesStore(string fullPath)
        {
            _saver = new DebouncedSaver(fullPath, () => JsonUtility.ToJson(_document, true), SaveQuietSeconds, SaveMaxDelaySeconds);

            if (JsonFile.TryLoad(fullPath, out Document stored) && stored.movies != null)
            {
                foreach (string movieId in stored.movies)
                {
                    if (!string.IsNullOrEmpty(movieId) && _ids.Add(movieId))
                    {
                        _document.movies.Add(movieId);
                    }
                }
            }
        }

        public static FavoritesStore Shared =>
            _shared ??= new FavoritesStore(Path.Combine(StorageHandler.SettingsRoot, FileName));

        // Movie id, or null for a bulk change.
        public event Action<string> Changed;

        public int Count => _ids.Count;

        public bool Contains(string movieId)
        {
            return !string.IsNullOrEmpty(movieId) && _ids.Contains(movieId);
        }

        public void Set(string movieId, bool isFavorite)
        {
            if (string.IsNullOrEmpty(movieId) || Contains(movieId) == isFavorite)
            {
                return;
            }

            if (isFavorite)
            {
                _ids.Add(movieId);
                _document.movies.Add(movieId);
            }
            else
            {
                _ids.Remove(movieId);
                _document.movies.Remove(movieId);
            }

            _saver.MarkDirty();
            Changed?.Invoke(movieId);
        }

        // Returns the new state.
        public bool Toggle(string movieId)
        {
            Set(movieId, !Contains(movieId));
            return Contains(movieId);
        }

        public void Remove(IReadOnlyList<string> movieIds)
        {
            if (movieIds == null)
            {
                return;
            }

            int removedCount = 0;
            string removedId = null;
            for (int index = 0; index < movieIds.Count; index++)
            {
                if (Contains(movieIds[index]))
                {
                    _ids.Remove(movieIds[index]);
                    removedId = movieIds[index];
                    removedCount++;
                }
            }

            if (removedCount > 0)
            {
                _document.movies.RemoveAll(movieId => !_ids.Contains(movieId));
                _saver.MarkDirty();
                Changed?.Invoke(removedCount == 1 ? removedId : null);
            }
        }

        public void FlushNow()
        {
            _saver.FlushNow();
        }

        internal static void ResetShared()
        {
            _shared = null;
        }
    }
}
