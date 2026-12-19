using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Therapy
{
    // Eases the treatment in over the first minutes of viewing: it starts with both eyes alike at full brightness and
    // ends with exactly the stored parameters.
    internal sealed class WarmUpRamp
    {
        private const float BalancedBias = 0.5f;
        private const float FullLuminance = 1f;

        // Switching on, switching off and skipping reach their new strength in at most this time.
        private const float GlideSeconds = 2f;

        private int _minutes;

        // 1 when no warm-up is running.
        public float Progress01 { get; private set; } = 1f;

        public bool IsActive => Progress01 < 1f;

        public float RemainingSec => (1f - Progress01) * TotalSec;

        // Share of the stored treatment that is in effect.
        private float Strength { get; set; } = 1f;

        private float TotalSec => _minutes * 60f;

        // For the app start: nothing is on the screen yet, so the strength needs no transition.
        public void Begin(int minutes)
        {
            _minutes = minutes;
            Progress01 = minutes > 0 ? 0f : 1f;
            Strength = Progress01;
        }

        // Returns whether the option changed. Another length keeps the progress, so nothing changes on the screen.
        public bool SetMinutes(int minutes)
        {
            if (minutes == _minutes)
            {
                return false;
            }

            if (minutes == 0)
            {
                Progress01 = 1f;
            }
            else if (_minutes == 0)
            {
                Progress01 = 0f;
            }

            _minutes = minutes;
            return true;
        }

        public void Skip()
        {
            Progress01 = 1f;
        }

        // Returns whether the strength changed. Only viewing time brings the warm-up forward.
        public bool Advance(float deltaTime, bool isViewing)
        {
            if (IsActive && isViewing)
            {
                Progress01 = Mathf.Min(1f, Progress01 + deltaTime / TotalSec);
            }

            float target = Mathf.SmoothStep(0f, 1f, Progress01);
            if (Strength == target)
            {
                return false;
            }

            Strength = Mathf.MoveTowards(Strength, target, deltaTime / GlideSeconds);
            return true;
        }

        public TherapyParameters Ease(in TherapyParameters target)
        {
            // Not interpolated at the end: rounding must not change the stored treatment.
            return Strength >= 1f
                ? target
                : target.WithEyeBias(Mathf.Lerp(BalancedBias, target.EyeBias, Strength))
                    .WithLuminance(Mathf.Lerp(FullLuminance, target.Luminance, Strength));
        }
    }
}
