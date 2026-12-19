using System;
using System.Collections.Generic;
using UnityEngine;

namespace AmblyoBye.Core
{
    // Drives every DebouncedSaver. The scene calls Tick() once per frame and FlushAll() when the app may be killed.
    public static class PersistenceHub
    {
        private static readonly Dictionary<string, SaveChannel> ChannelsByPath =
            new Dictionary<string, SaveChannel>(StringComparer.Ordinal);

        private static readonly List<SaveChannel> Channels = new List<SaveChannel>();

        public static void Tick(float unscaledDeltaTime)
        {
            float deltaTime = unscaledDeltaTime > 0f ? unscaledDeltaTime : 0f;
            for (int index = 0; index < Channels.Count; index++)
            {
                Channels[index].Tick(deltaTime);
            }
        }

        public static void FlushAll()
        {
            for (int index = 0; index < Channels.Count; index++)
            {
                Channels[index].FlushNow();
            }
        }

        internal static SaveChannel GetChannel(string fullPath)
        {
            if (!ChannelsByPath.TryGetValue(fullPath, out SaveChannel channel))
            {
                channel = new SaveChannel(fullPath);
                ChannelsByPath.Add(fullPath, channel);
                Channels.Add(channel);
            }

            return channel;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void BeginSession()
        {
#if UNITY_EDITOR
            ResetStatics();
#endif
            StorageHandler.ResolveRoots();

            // Safety net for exits that never reach the scene's own flush. Costs nothing when all is saved.
            Application.quitting -= FlushAll;
            Application.quitting += FlushAll;
            Application.focusChanged -= OnFocusChanged;
            Application.focusChanged += OnFocusChanged;
        }

#if UNITY_EDITOR
        // Statics survive entering play mode when the domain reload is switched off. One method for the whole
        // storage layer, because separate callbacks would run in an undefined order.
        private static void ResetStatics()
        {
            ChannelsByPath.Clear();
            Channels.Clear();
            AppSettingsStore.ResetShared();
            WatchHistoryStore.ResetShared();
            FavoritesStore.ResetShared();
            TherapyProfileStore.ResetShared();
            DailyUsageTracker.ResetShared();
            Gabor.GaborTrainingStore.ResetShared();
        }
#endif

        private static void OnFocusChanged(bool hasFocus)
        {
            if (!hasFocus)
            {
                FlushAll();
            }
        }
    }
}
