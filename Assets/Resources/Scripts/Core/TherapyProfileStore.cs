using System;
using System.IO;
using UnityEngine;

namespace AmblyoBye.Core
{
    public enum BuiltInPresetId
    {
        Balanced = 0,
        TrainLeftMild = 1,
        TrainLeftStrong = 2,
        TrainRightMild = 3,
        TrainRightStrong = 4,
    }

    // Built-in eye presets plus the user's own named prescriptions. Main thread only.
    public sealed class TherapyProfileStore
    {
        public const int CustomSlotCount = 3;

        private const string FileName = "TherapyProfiles.json";
        private const string LegacyProfileName = "升级前参数";
        private const float SaveQuietSeconds = 0.5f;

        // Field names are the JSON keys.
        [Serializable]
        private struct Slot
        {
            public bool IsSaved;
            public string Name;
            public float EyeBias;
            public float BlobScale;
            public float BlobGrey;
            public float Luminance;
            public float MaskIntervalSec;
            public bool SmoothMorph;
            public long SavedUnixSec;
        }

        [Serializable]
        private sealed class Document
        {
            public Slot[] CustomSlots = new Slot[CustomSlotCount];
        }

        private static TherapyProfileStore _shared;

        private readonly TherapyProfile[] _customSlots = new TherapyProfile[CustomSlotCount];
        private readonly Func<long> _unixNow;
        private readonly DebouncedSaver _saver;

        internal TherapyProfileStore(string fullPath, Func<long> unixNow)
        {
            _unixNow = unixNow;
            _saver = new DebouncedSaver(fullPath, Serialize, SaveQuietSeconds);

            if (JsonFile.TryLoad(fullPath, out Document document))
            {
                ReadSlots(document.CustomSlots);
            }
            else if (!File.Exists(fullPath))
            {
                KeepTreatmentFromBeforeUpgrade();
            }
        }

        public static TherapyProfileStore Shared =>
            _shared ??= new TherapyProfileStore(
                Path.Combine(StorageHandler.SettingsRoot, FileName),
                () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        public event Action Changed;

        public static float GetBuiltInBias(BuiltInPresetId id)
        {
            switch (id)
            {
                case BuiltInPresetId.TrainLeftMild: return 0.65f;
                case BuiltInPresetId.TrainLeftStrong: return 0.80f;
                case BuiltInPresetId.TrainRightMild: return 0.35f;
                case BuiltInPresetId.TrainRightStrong: return 0.20f;
                default: return 0.50f;
            }
        }

        public static AmblyopicEye GetBuiltInEye(BuiltInPresetId id)
        {
            switch (id)
            {
                case BuiltInPresetId.TrainLeftMild:
                case BuiltInPresetId.TrainLeftStrong:
                    return AmblyopicEye.Left;
                case BuiltInPresetId.TrainRightMild:
                case BuiltInPresetId.TrainRightStrong:
                    return AmblyopicEye.Right;
                default:
                    return AmblyopicEye.Balanced;
            }
        }

        // False for an empty slot; profile is null then.
        public bool TryGetCustomSlot(int index, out TherapyProfile profile)
        {
            profile = index >= 0 && index < CustomSlotCount ? _customSlots[index] : null;
            return profile != null;
        }

        public void SaveCustomSlot(int index, TherapyProfile profile)
        {
            if (profile == null)
            {
                Debug.LogError("[TherapyProfileStore] There is no profile to save.");
                return;
            }

            SetSlot(index, new TherapyProfile
            {
                Name = CleanName(profile.Name),
                Parameters = profile.Parameters,
                SmoothMorph = profile.SmoothMorph,
                SavedUnixSec = profile.SavedUnixSec > 0 ? profile.SavedUnixSec : _unixNow(),
            });
        }

        // Keeps the parameters and the date. An empty name is ignored.
        public void RenameCustomSlot(int index, string name)
        {
            string cleanName = CleanName(name);
            if (cleanName.Length == 0 || !TryGetCustomSlot(index, out TherapyProfile profile) || profile.Name == cleanName)
            {
                return;
            }

            SetSlot(index, new TherapyProfile
            {
                Name = cleanName,
                Parameters = profile.Parameters,
                SmoothMorph = profile.SmoothMorph,
                SavedUnixSec = profile.SavedUnixSec,
            });
        }

        public void ClearCustomSlot(int index)
        {
            if (TryGetCustomSlot(index, out _))
            {
                SetSlot(index, null);
            }
        }

        public void FlushNow()
        {
            _saver.FlushNow();
        }

        internal static void ResetShared()
        {
            _shared = null;
        }

        // Before any scene code can change a parameter, see KeepTreatmentFromBeforeUpgrade.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadBeforeFirstScene()
        {
            _ = Shared;
        }

        // Runs exactly once, on the first start of a version that has this store: one tap on slot 0 brings back the
        // treatment as it was. The file is written even when there is nothing to keep, because from the second start
        // on a new installation has a settings file too and would look like an upgrade.
        private void KeepTreatmentFromBeforeUpgrade()
        {
            if (!DichopticMovieSettingsManager.TryReadStoredParameters(out TherapyParameters? parameters))
            {
                // Nothing is written, so the next start tries again.
                return;
            }

            if (parameters.HasValue)
            {
                _customSlots[0] = new TherapyProfile
                {
                    Name = LegacyProfileName,
                    Parameters = parameters.Value,
                    SmoothMorph = false, // app versions up to 1.4 moved the blobs in one jump
                    SavedUnixSec = _unixNow(),
                };
            }

            _saver.MarkDirty();
            _saver.FlushNow();
        }

        private void SetSlot(int index, TherapyProfile profile)
        {
            if (index < 0 || index >= CustomSlotCount)
            {
                Debug.LogError($"[TherapyProfileStore] There is no custom slot {index}.");
                return;
            }

            _customSlots[index] = profile;
            _saver.MarkDirty();
            Changed?.Invoke();
        }

        private void ReadSlots(Slot[] slots)
        {
            for (int index = 0; slots != null && index < Math.Min(slots.Length, CustomSlotCount); index++)
            {
                Slot slot = slots[index];
                if (slot.IsSaved)
                {
                    _customSlots[index] = new TherapyProfile
                    {
                        Name = CleanName(slot.Name),
                        Parameters = new TherapyParameters(slot.EyeBias, slot.BlobScale, slot.BlobGrey, slot.Luminance, slot.MaskIntervalSec),
                        SmoothMorph = slot.SmoothMorph,
                        SavedUnixSec = Math.Max(0, slot.SavedUnixSec),
                    };
                }
            }
        }

        private string Serialize()
        {
            var document = new Document();
            for (int index = 0; index < CustomSlotCount; index++)
            {
                TherapyProfile profile = _customSlots[index];
                if (profile != null)
                {
                    document.CustomSlots[index] = new Slot
                    {
                        IsSaved = true,
                        Name = profile.Name,
                        EyeBias = profile.Parameters.EyeBias,
                        BlobScale = profile.Parameters.BlobScale,
                        BlobGrey = profile.Parameters.BlobGrey,
                        Luminance = profile.Parameters.Luminance,
                        MaskIntervalSec = profile.Parameters.MaskIntervalSec,
                        SmoothMorph = profile.SmoothMorph,
                        SavedUnixSec = profile.SavedUnixSec,
                    };
                }
            }

            return JsonUtility.ToJson(document, true);
        }

        // Names come from a text field and are shown on one line.
        private static string CleanName(string name)
        {
            return string.IsNullOrWhiteSpace(name)
                ? string.Empty
                : name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
        }
    }
}
