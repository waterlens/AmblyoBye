using System;
using System.Collections.Generic;

namespace AmblyoBye.Gabor
{
    // What comes next for an eye: the assessment, one of the 36 sessions, or a block of the laboratory. Main thread only.
    public sealed class GaborProgram
    {
        private const int AssessmentRestSeconds = 10;
        private const int SessionRestSeconds = 15;

        // A block begins clearly visible, but not so far above the threshold that its first trials are wasted.
        private const float StartAboveThreshold = 2.2f;
        private const float MinStartContrast = 0.03f;
        private const float MaxStartContrast = 0.60f;
        private const float UnknownStartContrast = 0.30f;

        private readonly GaborTrainingStore _store;
        private readonly Func<float> _getMaxCpd;

        // getMaxCpd: the highest frequency the headset shows cleanly, GaborDisplay.MaxSafeCpd.
        public GaborProgram(GaborTrainingStore store, Func<float> getMaxCpd)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _getMaxCpd = getMaxCpd ?? throw new ArgumentNullException(nameof(getMaxCpd));
        }

        public GaborProgramStatus GetStatus(GaborEye eye)
        {
            GaborSessionPlan assessment = CreateBaseline(eye);
            bool hasCsf = _store.TryGetLatest(eye, out GaborCsf csf);
            GaborSessionPlan plan = hasCsf ? CreateTraining(eye) : assessment;

            var status = new GaborProgramStatus
            {
                State = GetState(eye, hasCsf, plan),
                Stage = plan.Stage,
                SessionNumber = Math.Min(plan.SessionNumber, GaborCurriculum.SessionCount),
                SessionCount = GaborCurriculum.SessionCount,
                BlockCount = plan.Blocks.Count,
                NextBlock = plan.FirstBlock,
                DurationMs = plan.Blocks[0].DurationMs,
                PeakSensitivity = hasCsf ? csf.PeakSensitivity : 0f,
                LatestThreshold = _store.GetLatestProgramThreshold(eye),
                RetestBlockCount = assessment.Blocks.Count,
                RetestNextBlock = assessment.FirstBlock,
            };
            DescribeBlocks(plan.Blocks, status);
            return status;
        }

        // Also the re-check. Goes on with an assessment of the same day.
        public GaborSessionPlan CreateBaseline(GaborEye eye)
        {
            GaborBlock[] blocks = GaborCurriculum.CreateAssessment(GetLimit());
            return new GaborSessionPlan(
                eye, GaborSessionKind.Baseline, 0, 0, blocks, _store.GetNextAssessmentBlock(eye, blocks), AssessmentRestSeconds);
        }

        // The next session, or the rest of the one that was begun today.
        public GaborSessionPlan CreateTraining(GaborEye eye)
        {
            float limit = GetLimit();
            _store.TryGetLatest(eye, out GaborCsf csf);
            int sessionNumber = _store.GetCompletedSessions(eye) + 1;
            GaborBlock[] blocks = GaborCurriculum.CreateSession(
                sessionNumber,
                GaborCurriculum.GetPivot(csf, limit),
                limit,
                (cpd, flankerLambda) => GetStartContrast(eye, csf, cpd, flankerLambda));

            return new GaborSessionPlan(
                eye,
                GaborSessionKind.Training,
                sessionNumber,
                GaborCurriculum.GetStage(sessionNumber),
                blocks,
                _store.GetNextSessionBlock(eye, sessionNumber, blocks.Length),
                SessionRestSeconds);
        }

        // One block with the settings of the laboratory for the selected eye. As long as a training block, but with the fast
        // search: nobody knows how far the chosen start contrast is above the threshold.
        public GaborSessionPlan CreateLab()
        {
            GaborLabSettings lab = _store.Lab;
            GaborBlock training = GaborCurriculum.CreateBlock(
                Math.Min(lab.Cpd, GetLimit()),
                lab.FlankerLambda,
                GaborCurriculum.GetOrientations(lab.Orientation),
                lab.DurationMs,
                lab.StartContrast);
            var block = new GaborBlock(
                training.Cpd,
                training.FlankerLambda,
                training.Orientations,
                training.DurationMs,
                training.StartContrast,
                training.MaxReversals,
                training.MaxTrials,
                isFast: true);
            return new GaborSessionPlan(_store.SelectedEye, GaborSessionKind.Lab, 0, 0, new[] { block }, 0, SessionRestSeconds);
        }

        private static void DescribeBlocks(IReadOnlyList<GaborBlock> blocks, GaborProgramStatus status)
        {
            var flankers = new SortedSet<float>();
            var orientations = new HashSet<int>();
            status.LowestCpd = float.MaxValue;
            foreach (GaborBlock block in blocks)
            {
                status.LowestCpd = Math.Min(status.LowestCpd, block.Cpd);
                status.HighestCpd = Math.Max(status.HighestCpd, block.Cpd);
                orientations.UnionWith(block.Orientations);
                if (block.FlankerLambda > 0f)
                {
                    flankers.Add(block.FlankerLambda);
                }
            }

            status.OrientationCount = orientations.Count;
            status.FlankerLambdas = new List<float>(flankers);
        }

        // An unfinished session comes before a re-check that is due: the rest of it is worth something today only.
        private GaborProgramState GetState(GaborEye eye, bool hasCsf, GaborSessionPlan plan)
        {
            bool isUnfinished = plan.FirstBlock > 0;
            if (!hasCsf)
            {
                return isUnfinished ? GaborProgramState.BaselineUnfinished : GaborProgramState.NeedsBaseline;
            }

            if (isUnfinished)
            {
                return GaborProgramState.SessionUnfinished;
            }

            int completed = _store.GetCompletedSessions(eye);
            if (completed >= GaborCurriculum.SessionCount)
            {
                return GaborProgramState.Completed;
            }

            int lastRecheck = completed - completed % GaborCurriculum.RecheckEvery;
            return _store.GetSessionsBeforeLatestCsf(eye) < lastRecheck
                ? GaborProgramState.RecheckDue
                : GaborProgramState.SessionReady;
        }

        private float GetLimit()
        {
            return GaborCurriculum.GetLimit(_getMaxCpd());
        }

        private float GetStartContrast(GaborEye eye, GaborCsf csf, float cpd, float flankerLambda)
        {
            if (!_store.TryGetProgramThreshold(eye, cpd, flankerLambda, out float threshold)
                && !_store.TryGetProgramThreshold(eye, cpd, 0f, out threshold)
                && !TryInterpolate(csf, cpd, out threshold))
            {
                return UnknownStartContrast;
            }

            return Math.Min(MaxStartContrast, Math.Max(MinStartContrast, StartAboveThreshold * threshold));
        }

        // A straight line between the neighbours on logarithmic axes; beyond the ends the outermost value.
        private static bool TryInterpolate(GaborCsf csf, float cpd, out float threshold)
        {
            threshold = 0f;
            GaborCsfPoint below = default;
            for (int index = 0; csf != null && index < csf.Points.Count; index++)
            {
                GaborCsfPoint point = csf.Points[index];
                if (!point.IsReliable)
                {
                    continue;
                }

                if (point.Cpd >= cpd)
                {
                    threshold = below.Cpd > 0f ? Interpolate(below, point, cpd) : point.Threshold;
                    return true;
                }

                below = point;
                threshold = point.Threshold;
            }

            return threshold > 0f;
        }

        private static float Interpolate(in GaborCsfPoint below, in GaborCsfPoint above, float cpd)
        {
            double position = Math.Log(cpd / below.Cpd) / Math.Log(above.Cpd / below.Cpd);
            return (float)(below.Threshold * Math.Pow(above.Threshold / below.Threshold, position));
        }
    }
}
