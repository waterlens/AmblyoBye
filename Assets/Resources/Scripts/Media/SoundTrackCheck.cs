using System;
using System.Threading.Tasks;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Asks Android whether a file contains sound. The VideoPlayer does not mention tracks that it cannot decode, and a movie
    /// that never had sound must not be reported as a problem.
    /// </summary>
    internal static class SoundTrackCheck
    {
        /// <summary>The result is true when the file has a sound track. Always false outside Android. Main thread only.</summary>
        public static Task<bool> HasSoundTrack(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                // Created on this thread on purpose: the first Java object of an app makes Unity look up one of the app's own
                // classes, which a worker thread may not find. After that failure no Java call would work any more.
                var retriever = new AndroidJavaObject("android.media.MediaMetadataRetriever");
                return Task.Run(() => Read(retriever, path));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SoundTrackCheck] " + exception.Message);
            }
#endif
            return Task.FromResult(false);
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // android.media.MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO
        private const int HasAudioKey = 16;

        private static bool Read(AndroidJavaObject retriever, string path)
        {
            AndroidJNI.AttachCurrentThread();
            try
            {
                using (retriever)
                {
                    try
                    {
                        retriever.Call("setDataSource", path);
                        return retriever.Call<string>("extractMetadata", HasAudioKey) == "yes";
                    }
                    finally
                    {
                        retriever.Call("release");
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SoundTrackCheck] " + exception.Message);
                return false;
            }
            finally
            {
                AndroidJNI.DetachCurrentThread();
            }
        }
#endif
    }
}
