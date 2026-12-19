using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AmblyoBye.Core;
using AmblyoBye.Media;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    // Everything the Gabor module remembers: choices of its page, every finished block, and for each eye the assessments
    // and the place in the curriculum. Main thread only.
    public sealed class GaborTrainingStore
    {
        // About 300 sessions. The numbers that matter in the long run do not depend on the old records.
        public const int MaxRecords = 2000;

        private const string FileName = "gabor_training.json";
        private const int FileVersion = 1;
        private const int EyeCount = 3;
        private const int NotSet = -1;
        private const int MaxAssessments = 100;
        private const float SameCpdTolerance = 0.01f;

        private const float SaveQuietSeconds = 0.5f;
        private const float SaveMaxDelaySeconds = 5f;

        // Field names are the JSON keys. A key missing from the file keeps the default given here.
        [Serializable]
        private sealed class Document
        {
            public int version = FileVersion;
            public int selectedEye = NotSet;
            public bool showsLab;
            public LabEntry lab = new LabEntry();
            public List<EyeEntry> eyes = new List<EyeEntry>();
            public List<BlockEntry> blocks = new List<BlockEntry>();
        }

        [Serializable]
        private sealed class LabEntry
        {
            public float cpd = GaborLabSettings.Default.Cpd;
            public float flankerLambda = GaborLabSettings.Default.FlankerLambda;
            public int orientation = GaborLabSettings.Default.Orientation;
            public float durationMs = GaborLabSettings.Default.DurationMs;
            public float startContrast = GaborLabSettings.Default.StartContrast;
        }

        [Serializable]
        private sealed class EyeEntry
        {
            public int eye;
            public int completedSessions;

            // Of training and laboratory. 0 = none yet.
            public float bestThreshold;

            // The session that was begun but not finished: next block (0 = there is none) and local day of the last one.
            public int nextBlock;
            public string sessionDay = string.Empty;

            // The same for an assessment.
            public List<PointEntry> openPoints = new List<PointEntry>();
            public string assessmentDay = string.Empty;

            // Complete assessments, the first one is the baseline.
            public List<CsfEntry> assessments = new List<CsfEntry>();
        }

        [Serializable]
        private sealed class CsfEntry
        {
            public long unixSec;

            // Decides whether a re-check is due. A count, because the clock of a headset may be set back.
            public int sessionsBefore;
            public List<PointEntry> points = new List<PointEntry>();
        }

        [Serializable]
        private struct PointEntry
        {
            public float cpd;
            public float threshold;
            public bool reliable;
        }

        [Serializable]
        private struct BlockEntry
        {
            public int eye;
            public int kind;
            public int session;
            public long unixSec;
            public float cpd;
            public float flankerLambda;
            public int orientation;
            public float threshold;
            public bool reliable;
            public int reversals;
            public int trials;
            public int correct;
            public int catchTrials;
            public int catchCorrect;
            public float shownMs;
            public float activeSeconds;
        }

        private static GaborTrainingStore _shared;

        private readonly EyeEntry[] _eyes = new EyeEntry[EyeCount];
        private readonly GaborCsf[] _baselines = new GaborCsf[EyeCount];
        private readonly GaborCsf[] _latest = new GaborCsf[EyeCount];
        private readonly List<GaborBlockRecord> _records = new List<GaborBlockRecord>();
        private readonly Document _saveBuffer = new Document();
        private readonly Func<DateTimeOffset> _now;

        // Two savers of one file: sliders wait for a pause, a finished block goes to disk in the next frame. In the
        // background, because the arena must not drop a frame.
        private readonly DebouncedSaver _choiceSaver;
        private readonly DebouncedSaver _blockSaver;

        private int _selectedEye = NotSet;
        private GaborEye _suggestedEye = GaborEye.Left;
        private bool _showsLab;
        private GaborLabSettings _lab = GaborLabSettings.Default;

        // now: local time.
        internal GaborTrainingStore(string fullPath, Func<DateTimeOffset> now)
        {
            _now = now;
            _choiceSaver = new DebouncedSaver(fullPath, Serialize, SaveQuietSeconds, SaveMaxDelaySeconds);
            _blockSaver = new DebouncedSaver(fullPath, Serialize, 0f);

            for (int eye = 0; eye < EyeCount; eye++)
            {
                _eyes[eye] = new EyeEntry { eye = eye };
            }

            Load(fullPath);
        }

        public static GaborTrainingStore Shared =>
            _shared ??= new GaborTrainingStore(Path.Combine(StorageHandler.SettingsRoot, FileName), () => DateTimeOffset.Now);

        public event Action Changed;

        public GaborEye SelectedEye
        {
            get => _selectedEye == NotSet ? _suggestedEye : (GaborEye)_selectedEye;
            set
            {
                if (IsEye((int)value) && _selectedEye != (int)value)
                {
                    _selectedEye = (int)value;
                    SaveChoice();
                }
            }
        }

        public bool ShowsLab
        {
            get => _showsLab;
            set
            {
                if (_showsLab != value)
                {
                    _showsLab = value;
                    SaveChoice();
                }
            }
        }

        // The setter brings every value into its range.
        public GaborLabSettings Lab
        {
            get => _lab;
            set
            {
                GaborLabSettings lab = Normalize(value);
                if (!_lab.Equals(lab))
                {
                    _lab = lab;
                    SaveChoice();
                }
            }
        }

        // The eye that is treated elsewhere in the app. Counts until an eye is chosen or trained here, and is not stored.
        public void SuggestEye(GaborEye eye)
        {
            if (IsEye((int)eye) && _suggestedEye != eye)
            {
                _suggestedEye = eye;
                if (_selectedEye == NotSet)
                {
                    SafeEvent.Raise(Changed);
                }
            }
        }

        // To be called for every finished block, in the order of the plan. The last block closes the session or assessment.
        public void AddBlock(GaborSessionPlan plan, int blockIndex, in GaborBlockResult result)
        {
            if (plan == null || !IsEye((int)plan.Eye) || blockIndex < 0 || blockIndex >= plan.Blocks.Count || !IsContrast(result.Threshold))
            {
                Debug.LogError($"[GaborTrainingStore] Block {blockIndex} cannot be stored.");
                return;
            }

            DateTimeOffset now = _now();
            GaborBlock block = plan.Blocks[blockIndex];
            AddRecord(new GaborBlockRecord(
                plan.Eye,
                plan.Kind,
                plan.SessionNumber,
                now.ToUnixTimeSeconds(),
                block.Cpd,
                block.FlankerLambda,
                block.Orientations.Length == 1 ? block.Orientations[0] : GaborLabSettings.RandomOrientation,
                CleanTimes(result)));

            if (_selectedEye == NotSet)
            {
                _selectedEye = (int)plan.Eye;
            }

            EyeEntry eye = _eyes[(int)plan.Eye];
            if (plan.Kind != GaborSessionKind.Baseline && result.IsReliable && (eye.bestThreshold <= 0f || result.Threshold < eye.bestThreshold))
            {
                eye.bestThreshold = result.Threshold;
            }

            bool isLast = blockIndex == plan.Blocks.Count - 1;
            if (plan.Kind == GaborSessionKind.Training)
            {
                AdvanceSession(eye, plan.SessionNumber, blockIndex, isLast, now);
            }
            else if (plan.Kind == GaborSessionKind.Baseline)
            {
                AdvanceAssessment(eye, block.Cpd, result, blockIndex, isLast, now);
            }

            _blockSaver.MarkDirty();
            SafeEvent.Raise(Changed);
        }

        // The last complete assessment before the first completed session; from then on it stays for good.
        public bool TryGetBaseline(GaborEye eye, out GaborCsf csf)
        {
            csf = IsEye((int)eye) ? _baselines[(int)eye] : null;
            return csf != null;
        }

        // The last complete assessment; the baseline itself until there is another.
        public bool TryGetLatest(GaborEye eye, out GaborCsf csf)
        {
            csf = IsEye((int)eye) ? _latest[(int)eye] : null;
            return csf != null;
        }

        public int GetCompletedSessions(GaborEye eye)
        {
            return IsEye((int)eye) ? _eyes[(int)eye].completedSessions : 0;
        }

        // Of all reliable blocks, whatever their frequency. The short blocks of an assessment scatter too much for a record:
        // they count only as long as there is nothing else.
        public bool TryGetBestThreshold(GaborEye eye, out float threshold)
        {
            threshold = IsEye((int)eye) ? _eyes[(int)eye].bestThreshold : 0f;
            if (threshold <= 0f && TryGetLatest(eye, out GaborCsf csf))
            {
                foreach (GaborCsfPoint point in csf.Points)
                {
                    if (point.IsReliable && (threshold <= 0f || point.Threshold < threshold))
                    {
                        threshold = point.Threshold;
                    }
                }
            }

            return threshold > 0f;
        }

        // Replaces the content of result. Oldest first. A session that was begun again has some blocks twice.
        public void GetBlocks(GaborEye eye, List<GaborBlockRecord> result)
        {
            if (result == null)
            {
                return;
            }

            result.Clear();
            foreach (GaborBlockRecord record in _records)
            {
                if (record.Eye == eye)
                {
                    result.Add(record);
                }
            }
        }

        // The last block of the laboratory, reliable or not.
        public bool TryGetLastLab(GaborEye eye, out GaborBlockRecord record)
        {
            for (int index = _records.Count - 1; index >= 0; index--)
            {
                record = _records[index];
                if (record.Eye == eye && record.Kind == GaborSessionKind.Lab)
                {
                    return true;
                }
            }

            record = null;
            return false;
        }

        public void FlushNow()
        {
            _blockSaver.FlushNow();
        }

        internal static void ResetShared()
        {
            _shared = null;
        }

        // Index of the block to go on with; 0 = begin. Only the rest of a session of today is worth finishing.
        internal int GetNextSessionBlock(GaborEye eye, int sessionNumber, int blockCount)
        {
            EyeEntry entry = _eyes[(int)eye];
            bool canContinue = sessionNumber == entry.completedSessions + 1
                && entry.nextBlock < blockCount
                && entry.sessionDay == GetDay(_now());
            return canContinue ? entry.nextBlock : 0;
        }

        // The same for an assessment. It begins again if the headset shows other frequencies than before.
        internal int GetNextAssessmentBlock(GaborEye eye, IReadOnlyList<GaborBlock> blocks)
        {
            EyeEntry entry = _eyes[(int)eye];
            int count = entry.openPoints.Count;
            if (count >= blocks.Count || entry.assessmentDay != GetDay(_now()))
            {
                return 0;
            }

            for (int index = 0; index < count; index++)
            {
                if (!IsSameCpd(entry.openPoints[index].cpd, blocks[index].Cpd))
                {
                    return 0;
                }
            }

            return count;
        }

        // Sessions that had been completed when the latest complete assessment was made; -1 = there is none.
        internal int GetSessionsBeforeLatestCsf(GaborEye eye)
        {
            List<CsfEntry> assessments = _eyes[(int)eye].assessments;
            return assessments.Count > 0 ? assessments[assessments.Count - 1].sessionsBefore : -1;
        }

        // Of the last reliable block of that kind. The laboratory does not count: its flashes may have any length.
        internal bool TryGetProgramThreshold(GaborEye eye, float cpd, float flankerLambda, out float threshold)
        {
            for (int index = _records.Count - 1; index >= 0; index--)
            {
                GaborBlockRecord record = _records[index];
                if (IsProgram(record, eye) && IsSameCpd(record.Cpd, cpd) && record.FlankerLambda == flankerLambda)
                {
                    threshold = record.Threshold;
                    return true;
                }
            }

            threshold = 0f;
            return false;
        }

        // Of the last reliable block of any frequency; 0 = none yet.
        internal float GetLatestProgramThreshold(GaborEye eye)
        {
            for (int index = _records.Count - 1; index >= 0; index--)
            {
                if (IsProgram(_records[index], eye))
                {
                    return _records[index].Threshold;
                }
            }

            return 0f;
        }

        private static bool IsProgram(GaborBlockRecord record, GaborEye eye)
        {
            return record.Eye == eye && record.Kind != GaborSessionKind.Lab && record.IsReliable;
        }

        private static bool IsEye(int value)
        {
            return value >= 0 && value < EyeCount;
        }

        private static bool IsSameCpd(float left, float right)
        {
            return Math.Abs(left - right) < SameCpdTolerance;
        }

        private static bool IsContrast(float value)
        {
            return value > 0f && value <= 1f;
        }

        private static bool IsCpd(float value)
        {
            return value > 0f && !float.IsInfinity(value);
        }

        private static float ToTime(float value)
        {
            return value > 0f && !float.IsInfinity(value) ? value : 0f;
        }

        private static GaborBlockResult CleanTimes(GaborBlockResult result)
        {
            result.ShownMs = ToTime(result.ShownMs);
            result.ActiveSeconds = ToTime(result.ActiveSeconds);
            return result;
        }

        private static string GetDay(DateTimeOffset now)
        {
            return now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static GaborLabSettings Normalize(GaborLabSettings lab)
        {
            GaborLabSettings fallback = GaborLabSettings.Default;
            float cpd = Clamp(lab.Cpd, GaborLabSettings.MinCpd, GaborLabSettings.MaxCpd, fallback.Cpd);
            return new GaborLabSettings
            {
                Cpd = Mathf.Round(cpd / GaborLabSettings.CpdStep) * GaborLabSettings.CpdStep,
                FlankerLambda = Array.IndexOf(GaborLabSettings.FlankerOptions, lab.FlankerLambda) >= 0 ? lab.FlankerLambda : fallback.FlankerLambda,
                Orientation = Array.IndexOf(GaborLabSettings.OrientationOptions, lab.Orientation) >= 0 ? lab.Orientation : fallback.Orientation,
                DurationMs = Clamp(lab.DurationMs, GaborLabSettings.MinDurationMs, GaborLabSettings.MaxDurationMs, fallback.DurationMs),
                StartContrast = Clamp(lab.StartContrast, GaborLabSettings.MinStartContrast, GaborLabSettings.MaxStartContrast, fallback.StartContrast),
            };
        }

        private static float Clamp(float value, float min, float max, float fallback)
        {
            return float.IsNaN(value) ? fallback : Mathf.Clamp(value, min, max);
        }

        private void AddRecord(GaborBlockRecord record)
        {
            _records.Add(record);
            if (_records.Count > MaxRecords)
            {
                _records.RemoveRange(0, _records.Count - MaxRecords);
            }
        }

        private void AdvanceSession(EyeEntry eye, int sessionNumber, int blockIndex, bool isLast, DateTimeOffset now)
        {
            if (sessionNumber != eye.completedSessions + 1)
            {
                Debug.LogError($"[GaborTrainingStore] Session {sessionNumber} does not follow on {eye.completedSessions}.");
                return;
            }

            eye.completedSessions += isLast ? 1 : 0;
            eye.nextBlock = isLast ? 0 : blockIndex + 1;
            eye.sessionDay = isLast ? string.Empty : GetDay(now);
        }

        private void AdvanceAssessment(
            EyeEntry eye, float cpd, in GaborBlockResult result, int blockIndex, bool isLast, DateTimeOffset now)
        {
            List<PointEntry> points = eye.openPoints;
            if (blockIndex > points.Count)
            {
                Debug.LogError($"[GaborTrainingStore] The assessment has {points.Count} blocks, block {blockIndex} does not follow.");
                return;
            }

            points.RemoveRange(blockIndex, points.Count - blockIndex);
            points.Add(new PointEntry { cpd = cpd, threshold = result.Threshold, reliable = result.IsReliable });
            eye.assessmentDay = GetDay(now);

            if (isLast)
            {
                // Nothing has been trained yet, so a repeated assessment is not progress. It replaces the one before.
                if (eye.completedSessions == 0)
                {
                    eye.assessments.Clear();
                }

                eye.assessments.Add(new CsfEntry
                {
                    unixSec = now.ToUnixTimeSeconds(),
                    sessionsBefore = eye.completedSessions,
                    points = new List<PointEntry>(points),
                });
                if (eye.assessments.Count > MaxAssessments)
                {
                    eye.assessments.RemoveAt(1);
                }

                points.Clear();
                eye.assessmentDay = string.Empty;
                UpdateCsfs(eye);
            }
        }

        private void UpdateCsfs(EyeEntry eye)
        {
            int count = eye.assessments.Count;
            _baselines[eye.eye] = count > 0 ? ToCsf(eye.assessments[0]) : null;
            _latest[eye.eye] = count > 1 ? ToCsf(eye.assessments[count - 1]) : _baselines[eye.eye];
        }

        private static GaborCsf ToCsf(CsfEntry entry)
        {
            var points = new GaborCsfPoint[entry.points.Count];
            for (int index = 0; index < points.Length; index++)
            {
                PointEntry point = entry.points[index];
                points[index] = new GaborCsfPoint(point.cpd, point.threshold, point.reliable);
            }

            return new GaborCsf(DateTimeOffset.FromUnixTimeSeconds(entry.unixSec).LocalDateTime, points);
        }

        private void SaveChoice()
        {
            _choiceSaver.MarkDirty();
            SafeEvent.Raise(Changed);
        }

        private void Load(string fullPath)
        {
            if (!JsonFile.TryLoad(fullPath, out Document document))
            {
                return;
            }

            if (document.version > FileVersion)
            {
                Debug.LogWarning($"[GaborTrainingStore] '{fullPath}' comes from a newer version of the app and is kept.");
                AtomicFile.KeepExistingFile(fullPath);
                return;
            }

            _selectedEye = IsEye(document.selectedEye) ? document.selectedEye : NotSet;
            _showsLab = document.showsLab;
            _lab = Normalize(new GaborLabSettings
            {
                Cpd = document.lab.cpd,
                FlankerLambda = document.lab.flankerLambda,
                Orientation = document.lab.orientation,
                DurationMs = document.lab.durationMs,
                StartContrast = document.lab.startContrast,
            });

            foreach (EyeEntry entry in document.eyes)
            {
                if (IsEye(entry.eye))
                {
                    Repair(entry);
                    _eyes[entry.eye] = entry;
                    UpdateCsfs(entry);
                }
            }

            foreach (BlockEntry entry in document.blocks)
            {
                if (IsEye(entry.eye) && entry.kind >= 0 && entry.kind <= (int)GaborSessionKind.Lab && IsCpd(entry.cpd) && IsContrast(entry.threshold))
                {
                    AddRecord(ToRecord(entry));
                }
            }
        }

        // Nothing of what the rest of the class relies on is taken on trust from the file.
        private static void Repair(EyeEntry entry)
        {
            entry.completedSessions = Math.Max(0, entry.completedSessions);
            entry.nextBlock = Math.Max(0, entry.nextBlock);
            entry.bestThreshold = IsContrast(entry.bestThreshold) ? entry.bestThreshold : 0f;
            if (entry.openPoints.RemoveAll(IsDamaged) > 0)
            {
                entry.openPoints.Clear();
            }

            entry.assessments.RemoveAll(csf => csf.points.Count == 0 || csf.points.Exists(IsDamaged) || !IsDate(csf.unixSec));
        }

        private static bool IsDamaged(PointEntry point)
        {
            return !IsCpd(point.cpd) || !IsContrast(point.threshold);
        }

        // The range DateTimeOffset can show.
        private static bool IsDate(long unixSec)
        {
            return unixSec >= 0 && unixSec <= DateTimeOffset.MaxValue.ToUnixTimeSeconds();
        }

        private static GaborBlockRecord ToRecord(in BlockEntry entry)
        {
            return new GaborBlockRecord(
                (GaborEye)entry.eye,
                (GaborSessionKind)entry.kind,
                Math.Max(0, entry.session),
                IsDate(entry.unixSec) ? entry.unixSec : 0,
                entry.cpd,
                entry.flankerLambda,
                entry.orientation,
                new GaborBlockResult
                {
                    Threshold = entry.threshold,
                    IsReliable = entry.reliable,
                    Reversals = entry.reversals,
                    Trials = entry.trials,
                    Correct = entry.correct,
                    CatchTrials = entry.catchTrials,
                    CatchCorrect = entry.catchCorrect,
                    ShownMs = ToTime(entry.shownMs),
                    ActiveSeconds = ToTime(entry.activeSeconds),
                });
        }

        private string Serialize()
        {
            _saveBuffer.selectedEye = _selectedEye;
            _saveBuffer.showsLab = _showsLab;
            _saveBuffer.lab.cpd = _lab.Cpd;
            _saveBuffer.lab.flankerLambda = _lab.FlankerLambda;
            _saveBuffer.lab.orientation = _lab.Orientation;
            _saveBuffer.lab.durationMs = _lab.DurationMs;
            _saveBuffer.lab.startContrast = _lab.StartContrast;

            _saveBuffer.eyes.Clear();
            _saveBuffer.eyes.AddRange(_eyes);

            _saveBuffer.blocks.Clear();
            foreach (GaborBlockRecord record in _records)
            {
                GaborBlockResult result = record.Result;
                _saveBuffer.blocks.Add(new BlockEntry
                {
                    eye = (int)record.Eye,
                    kind = (int)record.Kind,
                    session = record.SessionNumber,
                    unixSec = record.UnixSec,
                    cpd = record.Cpd,
                    flankerLambda = record.FlankerLambda,
                    orientation = record.Orientation,
                    threshold = result.Threshold,
                    reliable = result.IsReliable,
                    reversals = result.Reversals,
                    trials = result.Trials,
                    correct = result.Correct,
                    catchTrials = result.CatchTrials,
                    catchCorrect = result.CatchCorrect,
                    shownMs = result.ShownMs,
                    activeSeconds = result.ActiveSeconds,
                });
            }

            return JsonUtility.ToJson(_saveBuffer);
        }
    }
}
