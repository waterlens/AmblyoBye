using System;
using System.Collections.Generic;

namespace AmblyoBye.Gabor
{
    // Three correct answers in a row lower the contrast by one step, one wrong answer raises it. That settles where 79.4 %
    // of the answers are correct. A fast block (assessment, laboratory) first searches from its high start: until the first
    // wrong answer one correct answer is enough for a step down, until the second wrong one it takes two. The first may be a
    // slip, and after it the way down in threes would be longer than the block. No allocation after the constructor.
    public sealed class PsychophysicalStaircase
    {
        public const float MinContrast = 0.0015f;
        public const float MaxContrast = 0.90f;

        private const int CorrectForStepDown = 3;

        // The threshold is the mean of the last six reversals; the first one still depends on the start contrast. If the
        // trials run out while the level is already far from the last reversal, it is the mean of the last five trials.
        private const int ReversalsForThreshold = 6;
        private const int MinReversals = 2;
        private const double MaxDistanceFromReversal = 0.15;
        private const double LevelTolerance = 1e-6;

        private const int ErrorsThatEndSearch = 2;

        // Catch trials follow normal trial 6, 20, 34 ...: clearly visible, to see whether somebody is still paying attention.
        private const int FirstCatchAfter = 6;
        private const int CatchEvery = 14;
        private const float MinCatchContrast = 0.25f;
        private const float MaxCatchContrast = 0.65f;
        private const float CatchFactor = 4f;

        private const int RecentCount = 5;

        private static readonly double MinLevel = Math.Log10(MinContrast);
        private static readonly double MaxLevel = Math.Log10(MaxContrast);

        private readonly int _maxReversals;
        private readonly int _maxTrials;
        private readonly List<float> _reversalContrasts;
        private readonly double[] _recentLevels = new double[RecentCount];

        // Levels are log10 of a contrast.
        private double _level;
        private int _direction;
        private int _correctInRow;
        private int _searchErrorsLeft;

        private int _correct;
        private int _catchTrials;
        private int _catchCorrect;

        public PsychophysicalStaircase(GaborBlock block)
        {
            if (block == null)
            {
                throw new ArgumentNullException(nameof(block));
            }

            _maxReversals = Math.Max(1, block.MaxReversals);
            _maxTrials = Math.Max(1, block.MaxTrials);
            _reversalContrasts = new List<float>(_maxReversals);
            _searchErrorsLeft = block.IsFast ? ErrorsThatEndSearch : 0;
            SetLevel(block.StartContrast > 0f ? Math.Log10(block.StartContrast) : MinLevel);
        }

        // Level of the staircase.
        public float Contrast { get; private set; }

        // Of the trial that comes next. Asking again changes nothing, so a trial can be repeated after a blink.
        public bool IsCatch { get; private set; }

        public float TrialContrast => IsCatch ? GetCatchContrast(Contrast) : Contrast;

        public bool IsFinished { get; private set; }

        public int Reversals => _reversalContrasts.Count;

        // Contrast of every reversal, oldest first. The threshold is the mean of the last six without the very first, unless
        // the trials ran out far from the last one.
        public IReadOnlyList<float> ReversalContrasts => _reversalContrasts;

        // Without catch trials.
        public int Trials { get; private set; }

        public void Answer(bool isCorrect)
        {
            if (IsFinished)
            {
                return;
            }

            if (IsCatch)
            {
                _catchTrials++;
                _catchCorrect += isCorrect ? 1 : 0;
                IsCatch = false;
                return;
            }

            _recentLevels[Trials % RecentCount] = _level;
            Trials++;
            _correct += isCorrect ? 1 : 0;
            MoveLevel(isCorrect);

            IsFinished = Reversals >= _maxReversals || Trials >= _maxTrials;
            IsCatch = !IsFinished && Trials % CatchEvery == FirstCatchAfter;
        }

        public GaborBlockResult GetResult()
        {
            bool hasReversals = Reversals >= MinReversals;
            bool useReversals = hasReversals && !HasLeftLastReversal();
            bool isAttentive = _catchCorrect * 2 >= _catchTrials;
            return new GaborBlockResult
            {
                Threshold = (float)Math.Pow(10, useReversals ? GetReversalMean() : GetRecentMean()),
                Reversals = Reversals,
                Trials = Trials,
                Correct = _correct,
                CatchTrials = _catchTrials,
                CatchCorrect = _catchCorrect,
                IsReliable = hasReversals && isAttentive,
            };
        }

        private static float GetCatchContrast(float contrast)
        {
            return Math.Min(MaxCatchContrast, Math.Max(MinCatchContrast, CatchFactor * contrast));
        }

        private static double GetStep(int reversals)
        {
            return reversals < 2 ? 0.15 : reversals < 4 ? 0.08 : 0.05;
        }

        private void MoveLevel(bool isCorrect)
        {
            if (!isCorrect)
            {
                _searchErrorsLeft = Math.Max(0, _searchErrorsLeft - 1);
                _correctInRow = 0;
                Step(1);
                return;
            }

            _correctInRow++;
            if (_correctInRow >= CorrectForStepDown - _searchErrorsLeft)
            {
                _correctInRow = 0;
                Step(-1);
            }
        }

        // Turns within the search do not count, the one that ends it is the first. A change of direction counts at the limits
        // too. Otherwise somebody who sees nothing would have to sit through every last trial at full contrast.
        private void Step(int direction)
        {
            if (_searchErrorsLeft == 0 && _direction != 0 && direction != _direction && Reversals < _maxReversals)
            {
                _reversalContrasts.Add(Contrast);
            }

            _direction = direction;
            SetLevel(_level + direction * GetStep(Reversals));
        }

        private void SetLevel(double level)
        {
            _level = Math.Min(MaxLevel, Math.Max(MinLevel, level));
            Contrast = (float)Math.Pow(10, _level);
        }

        // Two early slips and then only correct answers: the reversals are old, the level has long moved on without turning.
        private bool HasLeftLastReversal()
        {
            if (!IsFinished || Reversals >= _maxReversals)
            {
                return false;
            }

            // In the current direction. Since the last reversal there was no other.
            double distance = _direction * (_level - Math.Log10(_reversalContrasts[Reversals - 1]));
            return distance > MaxDistanceFromReversal + LevelTolerance;
        }

        private double GetReversalMean()
        {
            int first = Math.Max(1, Reversals - ReversalsForThreshold);
            double sum = 0;
            for (int index = first; index < Reversals; index++)
            {
                sum += Math.Log10(_reversalContrasts[index]);
            }

            return sum / (Reversals - first);
        }

        private double GetRecentMean()
        {
            int count = Math.Min(Trials, RecentCount);
            double sum = 0;
            for (int index = 0; index < count; index++)
            {
                sum += _recentLevels[index];
            }

            return count > 0 ? sum / count : _level;
        }
    }
}
