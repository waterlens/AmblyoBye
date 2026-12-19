using System;

namespace AmblyoBye.Core
{
    public readonly struct TherapyParameters : IEquatable<TherapyParameters>
    {
        public const float MaxBlobScale = 15f;
        public const float MaxGrey = 255f;
        public const float MinIntervalSec = 1f;
        public const float MaxIntervalSec = 30f;

        private const float DefaultEyeBias = 0.5f;
        private const float DefaultBlobScale = 1f;
        private const float DefaultBlobGrey = 70f;
        private const float DefaultLuminance = 1f;
        private const float DefaultMaskIntervalSec = 5f;

        public readonly float EyeBias;
        public readonly float BlobScale;
        public readonly float BlobGrey;
        public readonly float Luminance;
        public readonly float MaskIntervalSec;

        public TherapyParameters(float eyeBias, float blobScale, float blobGrey, float luminance, float maskIntervalSec)
        {
            EyeBias = Sanitize(eyeBias, 0f, 1f, DefaultEyeBias);
            BlobScale = Sanitize(blobScale, 0f, MaxBlobScale, DefaultBlobScale);
            BlobGrey = Sanitize(blobGrey, 0f, MaxGrey, DefaultBlobGrey);
            Luminance = Sanitize(luminance, 0f, 1f, DefaultLuminance);
            MaskIntervalSec = Sanitize(maskIntervalSec, MinIntervalSec, MaxIntervalSec, DefaultMaskIntervalSec);
        }

        public static TherapyParameters Default =>
            new TherapyParameters(DefaultEyeBias, DefaultBlobScale, DefaultBlobGrey, DefaultLuminance, DefaultMaskIntervalSec);

        public TherapyParameters WithEyeBias(float v)
        {
            return new TherapyParameters(v, BlobScale, BlobGrey, Luminance, MaskIntervalSec);
        }

        public TherapyParameters WithBlobScale(float v)
        {
            return new TherapyParameters(EyeBias, v, BlobGrey, Luminance, MaskIntervalSec);
        }

        public TherapyParameters WithBlobGrey(float v)
        {
            return new TherapyParameters(EyeBias, BlobScale, v, Luminance, MaskIntervalSec);
        }

        public TherapyParameters WithLuminance(float v)
        {
            return new TherapyParameters(EyeBias, BlobScale, BlobGrey, v, MaskIntervalSec);
        }

        public TherapyParameters WithMaskIntervalSec(float v)
        {
            return new TherapyParameters(EyeBias, BlobScale, BlobGrey, Luminance, v);
        }

        public bool Equals(TherapyParameters other)
        {
            return EyeBias == other.EyeBias
                && BlobScale == other.BlobScale
                && BlobGrey == other.BlobGrey
                && Luminance == other.Luminance
                && MaskIntervalSec == other.MaskIntervalSec;
        }

        public override bool Equals(object obj)
        {
            return obj is TherapyParameters other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(EyeBias, BlobScale, BlobGrey, Luminance, MaskIntervalSec);
        }

        public static bool operator ==(TherapyParameters left, TherapyParameters right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(TherapyParameters left, TherapyParameters right)
        {
            return !left.Equals(right);
        }

        // In-range values pass through bit-exactly. Adding 0 turns -0 into +0 so equal values hash alike.
        private static float Sanitize(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value))
            {
                return fallback;
            }

            return (value < min ? min : value > max ? max : value) + 0f;
        }
    }
}
