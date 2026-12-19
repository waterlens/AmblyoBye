using System;
using System.Collections.Generic;
using AmblyoBye.Gabor;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The blocks of one eye, sorted by frequency: thresholds of different gratings cannot be compared. The blocks of one session
    /// with the same frequency make one value.
    /// </summary>
    internal sealed class ThresholdTrend
    {
        private readonly List<GaborBlockRecord> _blocks = new List<GaborBlockRecord>();
        private readonly SortedDictionary<int, int> _counts = new SortedDictionary<int, int>();
        private readonly List<float> _frequencies = new List<float>();

        /// <summary>Those with data, ascending.</summary>
        public IReadOnlyList<float> Frequencies => _frequencies;

        /// <summary>Index of the frequency with most blocks, or -1 without data.</summary>
        public int Richest { get; private set; }

        public void Load(GaborTrainingStore store, GaborEye eye)
        {
            store.GetBlocks(eye, _blocks);
            _counts.Clear();
            foreach (GaborBlockRecord block in _blocks)
            {
                int key = GetKey(block.Cpd);
                _counts.TryGetValue(key, out int count);
                _counts[key] = count + 1;
            }

            _frequencies.Clear();
            Richest = -1;
            int most = 0;
            foreach (KeyValuePair<int, int> pair in _counts)
            {
                if (pair.Value > most)
                {
                    most = pair.Value;
                    Richest = _frequencies.Count;
                }

                _frequencies.Add(pair.Key * 0.1f);
            }
        }

        /// <summary>Oldest first.</summary>
        public void GetValues(float cpd, List<TrendValue> result)
        {
            result.Clear();
            int key = GetKey(cpd);
            TrendValue current = null;
            foreach (GaborBlockRecord block in _blocks)
            {
                if (GetKey(block.Cpd) != key)
                {
                    continue;
                }

                if (current == null || !current.IsSameSession(block))
                {
                    current = new TrendValue(block);
                    result.Add(current);
                }

                current.Add(block);
            }
        }

        private static int GetKey(float cpd)
        {
            return Mathf.RoundToInt(cpd * 10f);
        }
    }

    /// <summary>One node of the trend: a session, an assessment or a block of the laboratory.</summary>
    internal sealed class TrendValue
    {
        private float _logSum;
        private int _count;

        public TrendValue(GaborBlockRecord first)
        {
            Kind = first.Kind;
            SessionNumber = first.SessionNumber;
            Date = first.Date;
        }

        public GaborSessionKind Kind { get; }

        public int SessionNumber { get; }

        public DateTime Date { get; }

        /// <summary>False when not one of the blocks found a certain threshold.</summary>
        public bool IsReliable { get; private set; }

        /// <summary>Geometric mean, as everywhere on a logarithmic scale.</summary>
        public float Threshold => Mathf.Exp(_logSum / _count);

        // A session that was left and begun again on another day keeps its number, but is another value.
        public bool IsSameSession(GaborBlockRecord block)
        {
            return Kind == GaborSessionKind.Training && block.Kind == Kind && block.SessionNumber == SessionNumber && block.Date.Date == Date.Date;
        }

        public void Add(GaborBlockRecord block)
        {
            if (block.IsReliable && !IsReliable)
            {
                // From now on only certain thresholds count.
                IsReliable = true;
                _logSum = 0f;
                _count = 0;
            }

            if (block.IsReliable == IsReliable)
            {
                _logSum += Mathf.Log(Mathf.Max(block.Threshold, 0.0001f));
                _count++;
            }
        }
    }
}
