using System;
using System.Collections.Generic;

namespace AmblyoBye.Gabor
{
    // Which blocks an assessment and each of the 36 sessions consist of. Depends on nothing but the arguments, so an
    // unfinished session can be planned again and goes on where it was left.
    internal static class GaborCurriculum
    {
        public const int SessionCount = 36;
        public const int RecheckEvery = 10;
        public const float MinCpd = 1.5f;

        // Severe deficits start here even if nothing but the lowest frequency was seen.
        private const float MinPivotCpd = 3f;
        private const float MaxPivotThreshold = 0.35f;

        private const float LowestLimitCpd = 4f;
        private const float HighestLimitCpd = 12f;
        private const float CpdStep = 0.5f;

        private const int LastSessionOfStage1 = 10;
        private const int LastSessionOfStage2 = 24;

        private const float BaselineMs = 1000f / 6f;
        private const float Stage1Ms = 1000f / 6f;
        private const float Stage2Ms = 125f;

        // Seven frames (97 ms) at 72 Hz. 90 ms would become six.
        private const float Stage3Ms = 100f;

        private const float BaselineStartContrast = 0.30f;
        private const int BaselineMaxReversals = 6;
        private const int BaselineMaxTrials = 32;
        private const int MaxReversals = 8;
        private const int MaxTrials = 45;

        private static readonly float[] BaselineCpds = { 1.5f, 3f, 4.5f, 6f, 8f };
        private static readonly int[] BaselineOrientations = { 0, 90 };
        private static readonly int[] AllOrientations = { 0, 45, 90, 135 };

        // Where a block of a session starts: frequency and flanker distance to contrast.
        public delegate float GetStartContrast(float cpd, float flankerLambda);

        // Whole steps, never above what the headset can show.
        public static float GetLimit(float maxCpd)
        {
            if (!(maxCpd >= MinCpd))
            {
                return LowestLimitCpd;
            }

            return Math.Min(HighestLimitCpd, (float)Math.Floor(maxCpd / CpdStep + 0.001f) * CpdStep);
        }

        // The highest frequency that was seen well in the assessment.
        public static float GetPivot(GaborCsf csf, float limit)
        {
            float pivot = MinPivotCpd;
            for (int index = 0; csf != null && index < csf.Points.Count; index++)
            {
                GaborCsfPoint point = csf.Points[index];
                if (point.IsReliable && point.Threshold <= MaxPivotThreshold)
                {
                    pivot = Math.Max(pivot, point.Cpd);
                }
            }

            return Snap(pivot, limit);
        }

        // sessionNumber counts from 1. After 36 the sessions of stage 3 come again.
        public static int GetStage(int sessionNumber)
        {
            return sessionNumber <= LastSessionOfStage1 ? 1 : sessionNumber <= LastSessionOfStage2 ? 2 : 3;
        }

        public static GaborBlock[] CreateAssessment(float limit)
        {
            var blocks = new List<GaborBlock>();
            float previousCpd = 0f;
            foreach (float wantedCpd in BaselineCpds)
            {
                float cpd = Math.Min(wantedCpd, limit);
                if (cpd > previousCpd)
                {
                    blocks.Add(new GaborBlock(
                        cpd, 0f, BaselineOrientations, BaselineMs, BaselineStartContrast, BaselineMaxReversals, BaselineMaxTrials, true));
                    previousCpd = cpd;
                }
            }

            return blocks.ToArray();
        }

        public static GaborBlock[] CreateSession(int sessionNumber, float pivot, float limit, GetStartContrast getStart)
        {
            switch (GetStage(sessionNumber))
            {
                case 1: return CreateStage1(sessionNumber - 1, pivot, limit, getStart);
                case 2: return CreateStage2(sessionNumber - LastSessionOfStage1 - 1, pivot, limit, getStart);
                default: return CreateStage3((sessionNumber - LastSessionOfStage2 - 1) % (SessionCount - LastSessionOfStage2), pivot, limit, getStart);
            }
        }

        // A single block with the numbers of a normal training block.
        public static GaborBlock CreateBlock(float cpd, float flankerLambda, int[] orientations, float durationMs, float startContrast)
        {
            return new GaborBlock(cpd, flankerLambda, orientations, durationMs, startContrast, MaxReversals, MaxTrials);
        }

        public static int[] GetOrientations(int orientation)
        {
            return orientation == GaborLabSettings.RandomOrientation ? AllOrientations : new[] { orientation };
        }

        // Waking up the signal: low and middle frequencies, alone and with helpful flankers at 3 and 4 wavelengths. The
        // ramp climbs to the pivot over the ten sessions. index counts from 0 in all three stages.
        private static GaborBlock[] CreateStage1(int index, float pivot, float limit, GetStartContrast getStart)
        {
            bool isEven = index % 2 == 0;
            float near = isEven ? 3f : 4f;
            float far = isEven ? 4f : 3f;
            float middle = Snap(0.75f * pivot, limit);
            float ramp = Snap(pivot * (0.75f + 0.25f * index / (LastSessionOfStage1 - 1)), limit);

            return new[]
            {
                Block(0, MinCpd, isEven ? 0f : 4f),
                Block(1, middle, 0f),
                Block(2, middle, near),
                Block(3, ramp, far),
                Block(4, pivot, 3f),
                Block(5, pivot, isEven ? 0f : 4f),
            };

            GaborBlock Block(int position, float cpd, float flankerLambda) =>
                CreateBlock(cpd, flankerLambda, GetRotated(index, position), Stage1Ms, getStart(cpd, flankerLambda));
        }

        // Higher frequencies and less crowding: the flankers move in from 4 over 3 to 2 wavelengths. One block without
        // flankers shows what the training does to a single patch.
        private static GaborBlock[] CreateStage2(int index, float pivot, float limit, GetStartContrast getStart)
        {
            float wide = index < 5 ? 4f : index < 10 ? 3f : 2f;
            float tight = index < 5 ? 3f : 2f;
            float high = Snap(pivot + 1.5f + 1.5f * index / (LastSessionOfStage2 - LastSessionOfStage1 - 1), limit);

            return new[]
            {
                Block(0, index % 2 == 0 ? pivot : high, 0f),
                Block(1, pivot, wide),
                Block(2, high, wide),
                Block(3, pivot, tight),
                Block(4, high, tight),
                Block(5, high, wide),
                Block(6, high, tight),
            };

            GaborBlock Block(int position, float cpd, float flankerLambda) =>
                CreateBlock(cpd, flankerLambda, GetRotated(index, position), Stage2Ms, getStart(cpd, flankerLambda));
        }

        // Short flashes, the orientation changes from trial to trial.
        private static GaborBlock[] CreateStage3(int index, float pivot, float limit, GetStartContrast getStart)
        {
            bool isEven = index % 2 == 0;
            float high = Snap(pivot + 2f + (float)index / (SessionCount - LastSessionOfStage2 - 1), limit);
            float middle = Snap(0.5f * (pivot + high), limit);

            return new[]
            {
                Block(isEven ? pivot : high, 0f),
                Block(pivot, 3f),
                Block(middle, 2f),
                Block(high, 3f),
                Block(high, 2f),
                Block(middle, 3f),
                Block(high, isEven ? 2f : 3f),
            };

            GaborBlock Block(float cpd, float flankerLambda) =>
                CreateBlock(cpd, flankerLambda, AllOrientations, Stage3Ms, getStart(cpd, flankerLambda));
        }

        // The orientation moves on from block to block and from session to session. The extra turn every other session is
        // there because the flankers alternate too: without it each condition would only ever meet two orientations.
        private static int[] GetRotated(int index, int position)
        {
            return new[] { AllOrientations[(position + index + index / 2) % AllOrientations.Length] };
        }

        private static float Snap(float cpd, float limit)
        {
            float snapped = (float)Math.Floor(cpd / CpdStep + 0.5f) * CpdStep;
            return Math.Min(limit, Math.Max(MinCpd, snapped));
        }
    }
}
