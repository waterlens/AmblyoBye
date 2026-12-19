using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AmblyoBye.Gabor
{
    // One answered trial.
    internal struct GaborTelemetryTrial
    {
        // As shown. A catch trial is far above the staircase.
        public float Contrast;
        public int Orientation;

        // 1 or 2.
        public int Target;
        public int Answer;

        public bool IsCatch;

        // This answer has turned the staircase around.
        public bool IsReversal;

        // How often the viewer has asked to see it again.
        public int Repeats;

        // From the end of the second flash to the press. Negative = during the flash.
        public float ReactionMs;

        public bool IsCorrect => Answer == Target;
    }

    // One block as it goes into the log. Nothing in it changes any more, so another thread can write it.
    internal sealed class GaborTelemetryBlock
    {
        public DateTimeOffset Time;
        public GaborSessionPlan Plan;
        public int BlockIndex;
        public GaborBlock Block;

        public int FlashFrames;

        // As measured, also of the trials that were repeated. A flash is late when it has lasted longer than planned.
        public int LongestFlashFrames;
        public int LateFlashes;
        public float RefreshHz;
        public float RenderScale;
        public float PixelsPerDegree;
        public float MaxSafeCpd;

        // False: the viewer has left in the middle.
        public bool IsCompleted;
        public GaborBlockResult Result;
        public float[] ReversalContrasts;
        public GaborTelemetryTrial[] Trials;
    }

    // Keeps the trials of the running block in memory and hands them to the log when it is over. Main thread only.
    internal sealed class GaborTelemetry
    {
        private readonly GaborTelemetryLog _log;

        private GaborTelemetryTrial[] _trials = Array.Empty<GaborTelemetryTrial>();
        private int _count;
        private int _longestFlashFrames;
        private int _lateFlashes;
        private GaborSessionPlan _plan;
        private int _blockIndex;

        public GaborTelemetry(GaborTelemetryLog log)
        {
            _log = log;
        }

        // Between two blocks, so this is the place to ask for memory.
        public void BeginBlock(GaborSessionPlan plan, int blockIndex)
        {
            _plan = plan;
            _blockIndex = blockIndex;
            _count = 0;
            _longestFlashFrames = 0;
            _lateFlashes = 0;

            // With room for the catch trials on top.
            int trials = Math.Max(1, plan.Blocks[blockIndex].MaxTrials);
            int most = trials + trials / 2 + 1;
            if (_trials.Length < most)
            {
                _trials = new GaborTelemetryTrial[most];
            }
        }

        public void Add(in GaborTelemetryTrial trial)
        {
            if (_count < _trials.Length)
            {
                _trials[_count++] = trial;
            }
        }

        // At the end of every flash.
        public void AddFlash(int shownFrames, int plannedFrames)
        {
            _longestFlashFrames = Math.Max(_longestFlashFrames, shownFrames);
            if (shownFrames > plannedFrames)
            {
                _lateFlashes++;
            }
        }

        // Finished or left in the middle, while the display still is what the block has seen. Without an answer there is
        // nothing to write, so a second call does nothing.
        public void EndBlock(GaborBlockRun run)
        {
            int count = _count;
            _count = 0;
            if (count == 0 || run == null)
            {
                return;
            }

            try
            {
                _log.Append(Capture(run, count));
            }
            catch (Exception exception)
            {
                _log.Report(exception);
            }
        }

        // The app may be gone in a moment.
        public void Flush()
        {
            _log.Flush();
        }

        private GaborTelemetryBlock Capture(GaborBlockRun run, int count)
        {
            PsychophysicalStaircase staircase = run.Staircase;
            var reversals = new float[staircase.ReversalContrasts.Count];
            for (int i = 0; i < reversals.Length; i++)
            {
                reversals[i] = staircase.ReversalContrasts[i];
            }

            var trials = new GaborTelemetryTrial[count];
            Array.Copy(_trials, trials, count);

            GaborBlockResult result = run.GetResult();
            result.ShownMs = GaborDisplay.GetMs(run.FlashFrames);
            return new GaborTelemetryBlock
            {
                Time = DateTimeOffset.Now,
                Plan = _plan,
                BlockIndex = _blockIndex,
                Block = run.Block,
                FlashFrames = run.FlashFrames,
                LongestFlashFrames = _longestFlashFrames,
                LateFlashes = _lateFlashes,
                RefreshHz = GaborDisplay.RefreshRate,
                RenderScale = GetRenderScale(),
                PixelsPerDegree = GaborDisplay.PixelsPerDegree,
                MaxSafeCpd = GaborDisplay.MaxSafeCpd,
                IsCompleted = run.IsDecided,
                Result = result,
                ReversalContrasts = reversals,
                Trials = trials,
            };
        }

        private static float GetRenderScale()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return pipeline != null ? pipeline.renderScale : float.NaN;
        }
    }
}
