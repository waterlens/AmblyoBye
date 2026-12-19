using System;

namespace AmblyoBye.Gabor
{
    internal enum GaborPhase
    {
        // No trial.
        Idle = 0,
        Fixation = 1,
        First = 2,
        Gap = 3,
        Second = 4,
        Answer = 5,
        Feedback = 6,
    }

    internal enum GaborTrialStep
    {
        None = 0,

        // The frame is the first one of a flash.
        FlashBegins = 1,

        // The frame is the first one of the feedback.
        Answered = 2,

        // The feedback is over. The sequence is idle again, and the next trial can begin in this very frame.
        Over = 3,
    }

    // All lengths in frames.
    internal readonly struct GaborTrialTiming
    {
        public const float FixationMs = 400f;
        public const float GapMs = 500f;
        public const float FeedbackMs = 450f;

        public readonly int Fixation;
        public readonly int Flash;
        public readonly int Gap;
        public readonly int Feedback;

        public GaborTrialTiming(int fixation, int flash, int gap, int feedback)
        {
            Fixation = fixation;
            Flash = flash;
            Gap = gap;
            Feedback = feedback;
        }

        public static GaborTrialTiming Create(float flashMs, Func<float, int> getFrames)
        {
            return new GaborTrialTiming(getFrames(FixationMs), getFrames(flashMs), getFrames(GapMs), getFrames(FeedbackMs));
        }
    }

    // One trial with two flashes, counted in frames. Advance is called once per frame before that frame is drawn, and the phase
    // it leaves behind is what the frame shows. So a phase of N frames is on the display for exactly N frames.
    internal sealed class GaborTrialSequence
    {
        private GaborTrialTiming _timing;
        private int _frame;

        public GaborPhase Phase { get; private set; }

        // The flash that contains the target: 1 or 2.
        public int TargetInterval { get; private set; }

        // The flash the viewer has chosen. 0 = nothing yet.
        public int Answer { get; private set; }

        public bool IsCorrect => Answer == TargetInterval;

        public bool IsFlash => Phase == GaborPhase.First || Phase == GaborPhase.Second;

        public bool ShowsTarget => (Phase == GaborPhase.First && TargetInterval == 1) || (Phase == GaborPhase.Second && TargetInterval == 2);

        // From the onset of the second flash on. Its first frame has to be on the display already, because a press that arrives
        // together with it was made before.
        public bool CanAnswer => (Phase == GaborPhase.Second || Phase == GaborPhase.Answer) && Answer == 0;

        // Something has been seen and nothing is decided yet.
        public bool CanRepeat => Phase >= GaborPhase.First && Phase <= GaborPhase.Answer && Answer == 0;

        // The next Advance shows the first frame of the fixation.
        public void Begin(in GaborTrialTiming timing, int targetInterval)
        {
            _timing = timing;
            TargetInterval = targetInterval;
            Answer = 0;
            Enter(GaborPhase.Fixation);
        }

        public void Stop()
        {
            Enter(GaborPhase.Idle);
        }

        public GaborTrialStep Advance(GaborPress press)
        {
            if (Phase == GaborPhase.Idle)
            {
                return GaborTrialStep.None;
            }

            if (CanAnswer)
            {
                Answer = GetInterval(press);
            }

            _frame++;
            switch (Phase)
            {
                case GaborPhase.Fixation when _frame > _timing.Fixation:
                    return Show(GaborPhase.First, GaborTrialStep.FlashBegins);
                case GaborPhase.First when _frame > _timing.Flash:
                    return Show(GaborPhase.Gap, GaborTrialStep.None);
                case GaborPhase.Gap when _frame > _timing.Gap:
                    return Show(GaborPhase.Second, GaborTrialStep.FlashBegins);
                case GaborPhase.Second when _frame > _timing.Flash:
                    // An early answer does not cut the flash short.
                    return Answer != 0
                        ? Show(GaborPhase.Feedback, GaborTrialStep.Answered)
                        : Show(GaborPhase.Answer, GaborTrialStep.None);
                case GaborPhase.Answer when Answer != 0:
                    return Show(GaborPhase.Feedback, GaborTrialStep.Answered);
                case GaborPhase.Feedback when _frame > _timing.Feedback:
                    Enter(GaborPhase.Idle);
                    return GaborTrialStep.Over;
                default:
                    return GaborTrialStep.None;
            }
        }

        // Both at once say nothing.
        private static int GetInterval(GaborPress press)
        {
            bool isFirst = (press & GaborPress.First) != 0;
            bool isSecond = (press & GaborPress.Second) != 0;
            return isFirst == isSecond ? 0 : isFirst ? 1 : 2;
        }

        private void Enter(GaborPhase phase)
        {
            Phase = phase;
            _frame = 0;
        }

        private GaborTrialStep Show(GaborPhase phase, GaborTrialStep step)
        {
            Phase = phase;
            _frame = 1;
            return step;
        }
    }

    // Which flash contains the target: a fair coin, but never more than three times the same in a row.
    internal sealed class GaborIntervalDraw
    {
        private const int LongestRun = 3;

        private readonly Random _random;
        private int _last;
        private int _run;

        public GaborIntervalDraw(Random random)
        {
            _random = random;
        }

        public int Next()
        {
            int next = _random.Next(2) + 1;
            if (next == _last && _run >= LongestRun)
            {
                next = 3 - next;
            }

            _run = next == _last ? _run + 1 : 1;
            _last = next;
            return next;
        }
    }

    // The orientations of a block, evenly shuffled: each one comes once before any comes again.
    internal sealed class GaborOrientationDraw
    {
        private readonly int[] _orientations;
        private readonly Random _random;
        private int _used;

        public GaborOrientationDraw(int[] orientations, Random random)
        {
            // A copy, because the block is immutable.
            _orientations = (int[])orientations.Clone();
            _random = random;
            _used = _orientations.Length;
        }

        public int Next()
        {
            if (_used >= _orientations.Length)
            {
                _used = 0;
            }

            int chosen = _random.Next(_used, _orientations.Length);
            (_orientations[_used], _orientations[chosen]) = (_orientations[chosen], _orientations[_used]);
            return _orientations[_used++];
        }
    }
}
