using System;
using System.Collections.Generic;

namespace AmblyoBye.Gabor
{
    // Same numbers as unity_StereoEyeIndex. Each value has its own baseline, curriculum and progress.
    public enum GaborEye
    {
        Left = 0,
        Right = 1,
        Both = 2,
    }

    public enum GaborSessionKind
    {
        Baseline = 0,
        Training = 1,
        Lab = 2,
    }

    // One block = one staircase with one kind of stimulus. Immutable: nobody writes into Orientations.
    public sealed class GaborBlock
    {
        private const float ContrastOfFlankers = 0.45f;

        public GaborBlock(
            float cpd,
            float flankerLambda,
            int[] orientations,
            float durationMs,
            float startContrast,
            int maxReversals,
            int maxTrials,
            bool isFast = false)
        {
            if (orientations == null || orientations.Length == 0)
            {
                throw new ArgumentException("A block needs an orientation.", nameof(orientations));
            }

            Cpd = cpd;
            FlankerLambda = flankerLambda;
            Orientations = orientations;
            DurationMs = durationMs;
            StartContrast = startContrast;
            MaxReversals = maxReversals;
            MaxTrials = maxTrials;
            IsFast = isFast;
        }

        public float Cpd { get; }

        // Distance of the flankers in wavelengths: 2, 3, 4 or 6. 0 = no flankers.
        public float FlankerLambda { get; }

        public float FlankerContrast => FlankerLambda > 0f ? ContrastOfFlankers : 0f;

        // Degrees: 0, 45, 90, 135. More than one: evenly shuffled over the trials.
        public int[] Orientations { get; }

        // The wish. The arena snaps it to whole frames.
        public float DurationMs { get; }

        public float StartContrast { get; }

        public int MaxReversals { get; }

        // Catch trials come on top.
        public int MaxTrials { get; }

        // Staircase of the baseline and the laboratory: until the second mistake the contrast falls after fewer right answers.
        public bool IsFast { get; }
    }

    // What the arena runs: the blocks from FirstBlock to the end. Immutable.
    public sealed class GaborSessionPlan
    {
        public GaborSessionPlan(
            GaborEye eye,
            GaborSessionKind kind,
            int sessionNumber,
            int stage,
            IReadOnlyList<GaborBlock> blocks,
            int firstBlock,
            int restSeconds)
        {
            if (blocks == null || blocks.Count == 0)
            {
                throw new ArgumentException("A plan needs a block.", nameof(blocks));
            }

            Eye = eye;
            Kind = kind;
            SessionNumber = sessionNumber;
            Stage = stage;
            Blocks = blocks;
            FirstBlock = firstBlock;
            RestSeconds = restSeconds;
        }

        public GaborEye Eye { get; }

        public GaborSessionKind Kind { get; }

        // From 1; it goes on after 36, so that every session keeps a number of its own. 0 = no training.
        public int SessionNumber { get; }

        // 1 to 3. 0 = no training.
        public int Stage { get; }

        public IReadOnlyList<GaborBlock> Blocks { get; }

        // Index in Blocks. Above 0 when an unfinished session of the same day goes on.
        public int FirstBlock { get; }

        public int RestSeconds { get; }
    }

    // The staircase fills everything except the last two, which only the arena knows.
    public struct GaborBlockResult
    {
        public float Threshold;
        public int Reversals;

        // Without catch trials.
        public int Trials;
        public int Correct;

        public int CatchTrials;
        public int CatchCorrect;

        // False: kept in the records, but no base for later blocks and never the best threshold.
        public bool IsReliable;

        // Real duration of one flash: whole frames.
        public float ShownMs;
        public float ActiveSeconds;
    }

    // One finished block as it is stored.
    public sealed class GaborBlockRecord
    {
        internal GaborBlockRecord(
            GaborEye eye,
            GaborSessionKind kind,
            int sessionNumber,
            long unixSec,
            float cpd,
            float flankerLambda,
            int orientation,
            in GaborBlockResult result)
        {
            Eye = eye;
            Kind = kind;
            SessionNumber = sessionNumber;
            UnixSec = unixSec;
            Cpd = cpd;
            FlankerLambda = flankerLambda;
            Orientation = orientation;
            Result = result;
        }

        public GaborEye Eye { get; }

        public GaborSessionKind Kind { get; }

        // 0 = no training.
        public int SessionNumber { get; }

        public long UnixSec { get; }

        // Local time of the end of the block.
        public DateTime Date => DateTimeOffset.FromUnixTimeSeconds(UnixSec).LocalDateTime;

        public float Cpd { get; }

        // 0 = no flankers.
        public float FlankerLambda { get; }

        // -1 = more than one.
        public int Orientation { get; }

        public GaborBlockResult Result { get; }

        public float Threshold => Result.Threshold;

        public float Sensitivity => 1f / Result.Threshold;

        public bool IsReliable => Result.IsReliable;
    }

    public readonly struct GaborCsfPoint
    {
        public readonly float Cpd;
        public readonly float Threshold;
        public readonly bool IsReliable;

        public GaborCsfPoint(float cpd, float threshold, bool isReliable)
        {
            Cpd = cpd;
            Threshold = threshold;
            IsReliable = isReliable;
        }

        public float Sensitivity => 1f / Threshold;
    }

    // Contrast sensitivity over frequency: one complete assessment. Immutable.
    public sealed class GaborCsf
    {
        // points: ascending frequency, at least one.
        internal GaborCsf(DateTime date, IReadOnlyList<GaborCsfPoint> points)
        {
            Date = date;
            Points = points;

            // Guessed values only make the peak when there is nothing else.
            if (!FindPeak(true))
            {
                FindPeak(false);
            }
        }

        // Local time.
        public DateTime Date { get; }

        public IReadOnlyList<GaborCsfPoint> Points { get; }

        public float PeakSensitivity { get; private set; }

        public float PeakCpd { get; private set; }

        private bool FindPeak(bool onlyReliable)
        {
            for (int index = 0; index < Points.Count; index++)
            {
                GaborCsfPoint point = Points[index];
                if ((point.IsReliable || !onlyReliable) && point.Sensitivity > PeakSensitivity)
                {
                    PeakSensitivity = point.Sensitivity;
                    PeakCpd = point.Cpd;
                }
            }

            return PeakSensitivity > 0f;
        }
    }

    // The sliders and selectors of the laboratory.
    public struct GaborLabSettings : IEquatable<GaborLabSettings>
    {
        public const int RandomOrientation = -1;
        public const float MinCpd = 1.5f;
        public const float MaxCpd = 12f;
        public const float CpdStep = 0.5f;
        public const float MinDurationMs = 80f;
        public const float MaxDurationMs = 250f;
        public const float MinStartContrast = 0.10f;
        public const float MaxStartContrast = 0.60f;

        public static readonly float[] FlankerOptions = { 0f, 2f, 3f, 4f, 6f };
        public static readonly int[] OrientationOptions = { 0, 45, 90, 135, RandomOrientation };

        public static readonly GaborLabSettings Default = new GaborLabSettings
        {
            Cpd = 3f,
            FlankerLambda = 3f,
            Orientation = 0,
            DurationMs = 1000f / 6f,
            StartContrast = 0.30f,
        };

        // A frequency above the limit of the headset is kept here and lowered only in the plan.
        public float Cpd;

        // One of FlankerOptions.
        public float FlankerLambda;

        // One of OrientationOptions.
        public int Orientation;
        public float DurationMs;
        public float StartContrast;

        public bool Equals(GaborLabSettings other)
        {
            return Cpd == other.Cpd
                && FlankerLambda == other.FlankerLambda
                && Orientation == other.Orientation
                && DurationMs == other.DurationMs
                && StartContrast == other.StartContrast;
        }

        public override bool Equals(object other)
        {
            return other is GaborLabSettings settings && Equals(settings);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Cpd, FlankerLambda, Orientation, DurationMs, StartContrast);
        }
    }

    public enum GaborProgramState
    {
        NeedsBaseline = 0,
        BaselineUnfinished = 1,
        SessionReady = 2,
        SessionUnfinished = 3,

        // After sessions 10, 20 and 30. Training is possible all the same.
        RecheckDue = 4,

        // After session 36. Training goes on with sessions of stage 3.
        Completed = 5,
    }

    // What the page shows for one eye. Until there is a CSF, the plan described here is the assessment, then it is the
    // next (or unfinished) session. Immutable.
    public sealed class GaborProgramStatus
    {
        public GaborProgramState State { get; internal set; }

        // 1 to 3. 0 = before the first session can be planned.
        public int Stage { get; internal set; }

        // 1 to SessionCount, also for the sessions that follow after it. 0 = before the first session can be planned.
        public int SessionNumber { get; internal set; }

        public int SessionCount { get; internal set; }

        public int BlockCount { get; internal set; }

        // Index from 0, so a label shows NextBlock + 1. Above 0 in both unfinished states.
        public int NextBlock { get; internal set; }

        public float LowestCpd { get; internal set; }

        public float HighestCpd { get; internal set; }

        // Ascending, without the isolated blocks. Empty = isolated blocks only.
        public IReadOnlyList<float> FlankerLambdas { get; internal set; } = Array.Empty<float>();

        public int OrientationCount { get; internal set; }

        public float DurationMs { get; internal set; }

        // Of the latest CSF. 0 = none yet.
        public float PeakSensitivity { get; internal set; }

        // Of the last reliable block of the program. 0 = none yet.
        public float LatestThreshold { get; internal set; }

        // The assessment, whatever the state: a re-check that was left today goes on at RetestNextBlock.
        public int RetestBlockCount { get; internal set; }

        public int RetestNextBlock { get; internal set; }
    }
}
