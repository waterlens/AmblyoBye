using System;

namespace AmblyoBye.Gabor
{
    internal enum GaborCue
    {
        None = 0,
        FirstFlash = 1,
        SecondFlash = 2,
        Correct = 3,
        Wrong = 4,
    }

    // What the frame that is about to be drawn shows and lets hear.
    internal struct GaborFrame
    {
        public GaborPhase Phase;
        public GaborCue Cue;

        // The fixation of a trial begins: the stage needs the pattern now.
        public bool IsNewTrial;

        // The viewer has answered: LastTrial is complete.
        public bool IsAnswered;

        // The staircase has its last answer, and the result is final. The feedback still runs.
        public bool IsLastAnswer;

        // The feedback of the last trial is over.
        public bool IsBlockOver;
    }

    // One block: asks the staircase for the contrast of every trial, runs the trials and reports the answers. No scene access.
    internal sealed class GaborBlockRun
    {
        // Somebody who does not answer for so long is not training any more.
        private const float LongestThinkingSeconds = 20f;

        private readonly Func<float, int> _getFrames;
        private readonly GaborTrialSequence _sequence = new GaborTrialSequence();
        private readonly GaborIntervalDraw _intervals;
        private readonly GaborOrientationDraw _orientations;
        private float _thinkingSeconds;
        private int _repeats;
        private double _flashEndTime;
        private double _answerTime;

        public GaborBlockRun(GaborBlock block, Func<float, int> getFrames, Random random)
        {
            Block = block;
            Staircase = new PsychophysicalStaircase(block);
            _getFrames = getFrames;
            _intervals = new GaborIntervalDraw(random);
            _orientations = new GaborOrientationDraw(block.Orientations, random);
            Orientation = _orientations.Next();
        }

        public GaborBlock Block { get; }

        public PsychophysicalStaircase Staircase { get; }

        public GaborPhase Phase => _sequence.Phase;

        public int TargetInterval => _sequence.TargetInterval;

        public bool CanAnswer => _sequence.CanAnswer;

        public bool IsFlash => _sequence.IsFlash;

        public bool ShowsTarget => _sequence.ShowsTarget;

        // Of the trial that is running.
        public float Contrast { get; private set; }

        public int Orientation { get; private set; }

        public int FlashFrames { get; private set; }

        // The last one with an answer, for the log.
        public GaborTelemetryTrial LastTrial { get; private set; }

        public float ActiveSeconds { get; private set; }

        // The staircase is done. Only the feedback may still be running.
        public bool IsDecided { get; private set; }

        public bool IsActive => Phase != GaborPhase.Idle && _thinkingSeconds < LongestThinkingSeconds;

        // A pause in the middle of a trial: nothing of it counts, and the same contrast comes again.
        public void Interrupt()
        {
            if (_sequence.Phase == GaborPhase.Feedback)
            {
                // This one is answered already.
                Orientation = _orientations.Next();
            }

            _sequence.Stop();
            _thinkingSeconds = 0f;
        }

        // now: when this frame began, in seconds. Only used to measure how fast the answers come.
        public GaborFrame Advance(GaborPress press, float deltaTime, double now)
        {
            var frame = new GaborFrame();
            if ((press & GaborPress.Repeat) != 0 && _sequence.CanRepeat)
            {
                _sequence.Stop();
                _repeats++;
                press = GaborPress.None;
            }

            GaborTrialStep step = AdvanceSequence(press, now);
            if (step == GaborTrialStep.Over || step == GaborTrialStep.Answered)
            {
                step = Decide(step, ref frame);
            }

            if (_sequence.Phase == GaborPhase.Idle && !frame.IsBlockOver)
            {
                BeginTrial();
                step = _sequence.Advance(GaborPress.None);
                frame.IsNewTrial = true;
            }

            if (step == GaborTrialStep.FlashBegins)
            {
                frame.Cue = _sequence.Phase == GaborPhase.First ? GaborCue.FirstFlash : GaborCue.SecondFlash;
            }

            CountTime(deltaTime);
            frame.Phase = _sequence.Phase;
            return frame;
        }

        // ShownMs comes from the display, so the arena adds it.
        public GaborBlockResult GetResult()
        {
            GaborBlockResult result = Staircase.GetResult();
            result.ActiveSeconds = ActiveSeconds;
            return result;
        }

        private GaborTrialStep AdvanceSequence(GaborPress press, double now)
        {
            bool wasSecondFlash = _sequence.Phase == GaborPhase.Second;
            bool couldAnswer = _sequence.CanAnswer;
            GaborTrialStep step = _sequence.Advance(press);
            if (wasSecondFlash && _sequence.Phase != GaborPhase.Second)
            {
                _flashEndTime = now;
            }

            if (couldAnswer && _sequence.Answer != 0)
            {
                _answerTime = now;
            }

            return step;
        }

        private GaborTrialStep Decide(GaborTrialStep step, ref GaborFrame frame)
        {
            if (step == GaborTrialStep.Answered)
            {
                bool isCorrect = _sequence.IsCorrect;
                AnswerStaircase(isCorrect);
                IsDecided = Staircase.IsFinished;
                frame.IsAnswered = true;
                frame.Cue = isCorrect ? GaborCue.Correct : GaborCue.Wrong;
                frame.IsLastAnswer = IsDecided;
                return GaborTrialStep.None;
            }

            frame.IsBlockOver = IsDecided;

            // Only an answered trial moves on to the next orientation. A repeated one keeps it.
            Orientation = _orientations.Next();
            return GaborTrialStep.None;
        }

        private void AnswerStaircase(bool isCorrect)
        {
            bool isCatch = Staircase.IsCatch;
            int reversals = Staircase.Reversals;
            Staircase.Answer(isCorrect);
            LastTrial = new GaborTelemetryTrial
            {
                Contrast = Contrast,
                Orientation = Orientation,
                Target = _sequence.TargetInterval,
                Answer = _sequence.Answer,
                IsCatch = isCatch,
                IsReversal = Staircase.Reversals > reversals,
                Repeats = _repeats,
                ReactionMs = (float)((_answerTime - _flashEndTime) * 1000.0),
            };
            _repeats = 0;
        }

        private void BeginTrial()
        {
            GaborTrialTiming timing = GaborTrialTiming.Create(Block.DurationMs, _getFrames);
            FlashFrames = timing.Flash;
            Contrast = Staircase.TrialContrast;
            _sequence.Begin(timing, _intervals.Next());
        }

        private void CountTime(float deltaTime)
        {
            _thinkingSeconds = _sequence.Phase == GaborPhase.Answer ? _thinkingSeconds + deltaTime : 0f;
            if (IsActive)
            {
                ActiveSeconds += deltaTime;
            }
        }
    }
}
