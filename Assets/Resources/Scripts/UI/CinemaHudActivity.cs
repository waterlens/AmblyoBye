using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Tells a deliberate movement of the ray from a hand that merely rests or trembles.</summary>
    internal sealed class CinemaHudActivity
    {
        // Pixels of the HUD between the ray and its place of rest, a little less than half a degree.
        private const float Distance = 10f;

        // The place of rest follows the ray this slowly. A drifting hand never gets away from it.
        private const float RestSeconds = 0.3f;

        // Evens out the trembling, which has eight to twelve beats per second.
        private const float SmoothSeconds = 0.05f;

        private readonly Track[] _tracks = new Track[6];

        private struct Track
        {
            public bool IsUsed;
            public int PointerId;
            public int Area;
            public Vector2 Ray;
            public Vector2 Rest;
            public float Time;
        }

        /// <param name="area">
        /// Each surface is measured on its own, because a ray at the edge between two of them jumps from one to the other.
        /// </param>
        public bool IsDeliberate(int pointerId, int area, Vector2 point, float now)
        {
            ref Track track = ref Find(pointerId, area);
            if (!track.IsUsed || track.PointerId != pointerId || track.Area != area)
            {
                track = new Track { IsUsed = true, PointerId = pointerId, Area = area, Ray = point, Rest = point, Time = now };
                return false;
            }

            // A ray that comes back after a while starts from where it is now.
            float elapsed = now - track.Time;
            track.Time = now;
            track.Ray = Vector2.LerpUnclamped(track.Ray, point, 1f - Mathf.Exp(-elapsed / SmoothSeconds));
            track.Rest = Vector2.LerpUnclamped(track.Rest, point, 1f - Mathf.Exp(-elapsed / RestSeconds));
            if ((track.Ray - track.Rest).sqrMagnitude < Distance * Distance)
            {
                return false;
            }

            track.Rest = track.Ray;
            return true;
        }

        // The track of this pointer, else the one that has not been needed for the longest time.
        private ref Track Find(int pointerId, int area)
        {
            int oldest = 0;
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (_tracks[i].IsUsed && _tracks[i].PointerId == pointerId && _tracks[i].Area == area)
                {
                    return ref _tracks[i];
                }

                if (_tracks[oldest].IsUsed && (!_tracks[i].IsUsed || _tracks[i].Time < _tracks[oldest].Time))
                {
                    oldest = i;
                }
            }

            return ref _tracks[oldest];
        }
    }
}
