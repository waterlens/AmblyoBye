using System;
using System.IO;
using UnityEngine;

namespace AmblyoBye.Core
{
    public enum UiLanguage
    {
        Chinese = 0,
        English = 1,
    }

    public enum AmblyopicEye
    {
        Balanced = 0,
        Left = 1,
        Right = 2,
    }

    public enum LibraryViewMode
    {
        Grid = 0,
        List = 1,
    }

    // App settings that the original DichopticMovieSettings.cfg has no room for. Setters clamp or snap to valid values,
    // raise Changed only on a real change and save by themselves. Main thread only.
    public sealed class AppSettingsStore
    {
        public static readonly int[] DailyGoalOptions = { 30, 45, 60, 90 };
        public static readonly int[] RestReminderOptions = { 0, 20, 30 };
        public static readonly float[] ScreenDistanceOptions = { 1.5f, 2f, 2.8f, 3.6f };
        public static readonly float[] ScreenScaleOptions = { 0.75f, 1f, 1.25f, 1.5f };
        public static readonly int[] ViewingPitchOptions = { 0, 30, 60, 85 };
        public static readonly int[] WarmUpOptions = { 0, 3, 5 };

        private const string FileName = "AmblyoByeAppSettings.json";
        private const float SaveQuietSeconds = 0.5f;
        private const float SaveMaxDelaySeconds = 5f;
        private const int MaxAmbientLevel = 2;
        private const int NotSet = -1;

        // Field names are the JSON keys. A key missing from the file keeps the default given here.
        [Serializable]
        private sealed class Document
        {
            public int UiLanguage = NotSet;
            public int AmblyopicEye = NotSet;
            public int LastTrainedEye;
            public int DailyGoalMinutes = 60;
            public int RestReminderMinutes = 20;
            public int WarmUpMinutes;
            public bool SmoothMorph = true;
            public float MasterVolume = 1f;
            public bool IsMuted;
            public bool AutoPlayNext = true;
            public bool AutoMatchSource = true;
            public float ScreenDistance = 2f;
            public float ScreenScale = 1f;
            public int ViewingPitch;
            public bool LockScreenFollow;
            public int AmbientLevel = 1;
            public int LibraryView;
            public bool BundledMoviesInstalled;
        }

        private static AppSettingsStore _shared;

        private readonly Document _document;
        private readonly DebouncedSaver _saver;

        internal AppSettingsStore(string fullPath, SystemLanguage systemLanguage)
        {
            _saver = new DebouncedSaver(fullPath, () => JsonUtility.ToJson(_document, true), SaveQuietSeconds, SaveMaxDelaySeconds);

            if (!JsonFile.TryLoad(fullPath, out _document))
            {
                _document = new Document();
            }

            Normalize(_document);
            if (_document.UiLanguage == NotSet)
            {
                _document.UiLanguage = (int)DetectLanguage(systemLanguage);
                _saver.MarkDirty();
            }
        }

        public static AppSettingsStore Shared =>
            _shared ??= new AppSettingsStore(Path.Combine(StorageHandler.SettingsRoot, FileName), Application.systemLanguage);

        public event Action Changed;

        // Detected from the system on the first start, then whatever the user picks.
        public UiLanguage Language
        {
            get => (UiLanguage)_document.UiLanguage;
            set => Set(ref _document.UiLanguage, value == UiLanguage.English ? (int)UiLanguage.English : (int)UiLanguage.Chinese);
        }

        // False until an eye was stored once; until then callers infer it from the stored bias.
        public bool HasAmblyopicEye => _document.AmblyopicEye != NotSet;

        public AmblyopicEye AmblyopicEye
        {
            get => HasAmblyopicEye ? (AmblyopicEye)_document.AmblyopicEye : AmblyopicEye.Balanced;
            set
            {
                int eye = IsEye((int)value) ? (int)value : (int)AmblyopicEye.Balanced;
                if (eye != (int)AmblyopicEye.Balanced)
                {
                    _document.LastTrainedEye = eye;
                }

                Set(ref _document.AmblyopicEye, eye);
            }
        }

        // The last Left or Right that was stored, so it survives a phase of balanced viewing. Balanced = never known.
        public AmblyopicEye LastTrainedEye => (AmblyopicEye)_document.LastTrainedEye;

        // Always one of DailyGoalOptions.
        public int DailyGoalMinutes
        {
            get => _document.DailyGoalMinutes;
            set => Set(ref _document.DailyGoalMinutes, Nearest(DailyGoalOptions, value));
        }

        // Always one of RestReminderOptions, 0 = off.
        public int RestReminderMinutes
        {
            get => _document.RestReminderMinutes;
            set => Set(ref _document.RestReminderMinutes, Nearest(RestReminderOptions, value));
        }

        // Always one of WarmUpOptions, 0 = off.
        public int WarmUpMinutes
        {
            get => _document.WarmUpMinutes;
            set => Set(ref _document.WarmUpMinutes, Nearest(WarmUpOptions, value));
        }

        public bool SmoothMorph
        {
            get => _document.SmoothMorph;
            set => Set(ref _document.SmoothMorph, value);
        }

        public float MasterVolume
        {
            get => _document.MasterVolume;
            set => Set(ref _document.MasterVolume, Clamp(value, 0f, 1f, _document.MasterVolume));
        }

        public bool IsMuted
        {
            get => _document.IsMuted;
            set => Set(ref _document.IsMuted, value);
        }

        public bool AutoPlayNext
        {
            get => _document.AutoPlayNext;
            set => Set(ref _document.AutoPlayNext, value);
        }

        public bool AutoMatchSource
        {
            get => _document.AutoMatchSource;
            set => Set(ref _document.AutoMatchSource, value);
        }

        // Metres. Any value between the first and the last option.
        public float ScreenDistance
        {
            get => _document.ScreenDistance;
            set => Set(ref _document.ScreenDistance, ClampToOptions(value, ScreenDistanceOptions, _document.ScreenDistance));
        }

        // Any value between the first and the last option.
        public float ScreenScale
        {
            get => _document.ScreenScale;
            set => Set(ref _document.ScreenScale, ClampToOptions(value, ScreenScaleOptions, _document.ScreenScale));
        }

        // Degrees, always one of ViewingPitchOptions.
        public int ViewingPitch
        {
            get => _document.ViewingPitch;
            set => Set(ref _document.ViewingPitch, Nearest(ViewingPitchOptions, value));
        }

        public bool LockScreenFollow
        {
            get => _document.LockScreenFollow;
            set => Set(ref _document.LockScreenFollow, value);
        }

        // 0 = black, 1 = dark cinema, 2 = soft grey.
        public int AmbientLevel
        {
            get => _document.AmbientLevel;
            set => Set(ref _document.AmbientLevel, Mathf.Clamp(value, 0, MaxAmbientLevel));
        }

        public LibraryViewMode LibraryView
        {
            get => (LibraryViewMode)_document.LibraryView;
            set => Set(ref _document.LibraryView, value == LibraryViewMode.List ? (int)LibraryViewMode.List : (int)LibraryViewMode.Grid);
        }

        public bool BundledMoviesInstalled
        {
            get => _document.BundledMoviesInstalled;
            set => Set(ref _document.BundledMoviesInstalled, value);
        }

        public void FlushNow()
        {
            _saver.FlushNow();
        }

        internal static void ResetShared()
        {
            _shared = null;
        }

        private void Set<T>(ref T field, T value) where T : struct, IEquatable<T>
        {
            if (field.Equals(value))
            {
                return;
            }

            field = value;
            _saver.MarkDirty();
            Changed?.Invoke();
        }

        // The file can be edited by hand or come from another version, so nothing in it is taken on trust.
        private static void Normalize(Document document)
        {
            var defaults = new Document();

            if (document.UiLanguage != (int)UiLanguage.Chinese && document.UiLanguage != (int)UiLanguage.English)
            {
                document.UiLanguage = NotSet;
            }

            if (!IsEye(document.AmblyopicEye))
            {
                document.AmblyopicEye = NotSet;
            }

            if (document.AmblyopicEye == (int)AmblyopicEye.Left || document.AmblyopicEye == (int)AmblyopicEye.Right)
            {
                document.LastTrainedEye = document.AmblyopicEye;
            }
            else if (!IsEye(document.LastTrainedEye))
            {
                document.LastTrainedEye = defaults.LastTrainedEye;
            }

            document.DailyGoalMinutes = Nearest(DailyGoalOptions, document.DailyGoalMinutes);
            document.RestReminderMinutes = Nearest(RestReminderOptions, document.RestReminderMinutes);
            document.WarmUpMinutes = Nearest(WarmUpOptions, document.WarmUpMinutes);
            document.ViewingPitch = Nearest(ViewingPitchOptions, document.ViewingPitch);
            document.MasterVolume = Clamp(document.MasterVolume, 0f, 1f, defaults.MasterVolume);
            document.ScreenDistance = ClampToOptions(document.ScreenDistance, ScreenDistanceOptions, defaults.ScreenDistance);
            document.ScreenScale = ClampToOptions(document.ScreenScale, ScreenScaleOptions, defaults.ScreenScale);
            document.AmbientLevel = Mathf.Clamp(document.AmbientLevel, 0, MaxAmbientLevel);
            document.LibraryView = document.LibraryView == (int)LibraryViewMode.List ? (int)LibraryViewMode.List : (int)LibraryViewMode.Grid;
        }

        private static UiLanguage DetectLanguage(SystemLanguage systemLanguage)
        {
            switch (systemLanguage)
            {
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.ChineseTraditional:
                    return UiLanguage.Chinese;
                default:
                    return UiLanguage.English;
            }
        }

        private static bool IsEye(int value)
        {
            return value >= (int)AmblyopicEye.Balanced && value <= (int)AmblyopicEye.Right;
        }

        private static float Clamp(float value, float min, float max, float fallback)
        {
            return float.IsNaN(value) ? fallback : Mathf.Clamp(value, min, max);
        }

        private static float ClampToOptions(float value, float[] options, float fallback)
        {
            return Clamp(value, options[0], options[options.Length - 1], fallback);
        }

        private static int Nearest(int[] options, int value)
        {
            int nearest = options[0];
            foreach (int option in options)
            {
                if (Math.Abs((long)option - value) < Math.Abs((long)nearest - value))
                {
                    nearest = option;
                }
            }

            return nearest;
        }
    }
}
