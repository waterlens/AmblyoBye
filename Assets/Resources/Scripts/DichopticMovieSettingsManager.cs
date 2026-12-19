using System;
using System.IO;
using System.Xml.Serialization;
using AmblyoBye.Core;

public class DichopticMovieSettingsManager
{
    public const int DefaultRenderTextureWidth = 1920;
    public const int DefaultRenderTextureHeight = 1080;
    public const float DefaultLuminance = 1f;

    [Serializable]
    public struct DichopticMovieSettingsStruct
    {
        public float EyeBiasValue;
        public float BlobScaleValue;
        public float BlobGreyColorValue;
        public float LuminanceValue;
        [XmlIgnore]
        public bool LuminanceValueSpecified;
        public float BlobTimerValue;
        public int RenderTextureWidth;
        public int RenderTextureHeight;
        public bool ShowFrameRate;
    }

    private const string SETTINGS_FILENAME = "DichopticMovieSettings.cfg";
    private const float SAVE_QUIET_SECONDS = 0.4f;

    private readonly DebouncedSaver _saver;

    private DichopticMovieSettingsStruct _dichopticMovieSettings;

    public DichopticMovieSettingsManager(float eyeBiasValue, float blobScaleValue, float blobGreyColorValue,
        float blobTimerValue, int renderTextureWidth = DefaultRenderTextureWidth,
        int renderTextureHeight = DefaultRenderTextureHeight, bool showFrameRate = false,
        float luminanceValue = DefaultLuminance)
    {
        _dichopticMovieSettings = new DichopticMovieSettingsStruct
        {
            EyeBiasValue = eyeBiasValue,
            BlobScaleValue = blobScaleValue,
            BlobGreyColorValue = blobGreyColorValue,
            LuminanceValue = luminanceValue,
            LuminanceValueSpecified = true,
            BlobTimerValue = blobTimerValue,
            RenderTextureWidth = renderTextureWidth,
            RenderTextureHeight = renderTextureHeight,
            ShowFrameRate = showFrameRate,
        };

        NormalizeRenderTextureResolution();

        _saver = new DebouncedSaver(SettingsHandler.GetSettingsPath(SETTINGS_FILENAME),
            () => SettingsHandler.Serialize(_dichopticMovieSettings), SAVE_QUIET_SECONDS);
    }

    public void TryRestore()
    {
        // Only a first start stores the defaults. A file that exists but cannot be read is left alone.
        if (!RestoreSettings() && !File.Exists(SettingsHandler.GetSettingsPath(SETTINGS_FILENAME)))
        {
            StoreSettings();
        }
    }

    // Writes immediately, changed or not.
    public void StoreSettings()
    {
        _saver.MarkDirty();
        _saver.FlushNow();
    }

    // Writes pending changes immediately. The setters save by themselves once the values have settled.
    public void FlushNow()
    {
        _saver.FlushNow();
    }

    public bool RestoreSettings()
    {
        // The file must not be read while a newer state is still waiting to be written.
        _saver.FlushNow();

        DichopticMovieSettingsStruct tempStruct = new();
        if (!SettingsHandler.RestoreSettings(SETTINGS_FILENAME, ref tempStruct))
        {
            return false;
        }

        _dichopticMovieSettings = tempStruct;
        bool settingsChanged = NormalizeRenderTextureResolution();
        settingsChanged |= NormalizeLuminanceSetting();
        if (settingsChanged)
        {
            _saver.MarkDirty();
        }

        return true;
    }

    // The parameters as they are on disk, without loading or saving anything; null when there is no usable file.
    // Returns false when that cannot be told, because the file is there but the system refuses to read it.
    internal static bool TryReadStoredParameters(out TherapyParameters? parameters)
    {
        parameters = null;
        if (AtomicFile.Read(SettingsHandler.GetSettingsPath(SETTINGS_FILENAME), out _) == AtomicFile.ReadResult.Failed)
        {
            return false;
        }

        DichopticMovieSettingsStruct stored = new();
        if (SettingsHandler.RestoreSettings(SETTINGS_FILENAME, ref stored))
        {
            parameters = new TherapyParameters(stored.EyeBiasValue, stored.BlobScaleValue, stored.BlobGreyColorValue,
                stored.LuminanceValueSpecified ? stored.LuminanceValue : DefaultLuminance, stored.BlobTimerValue);
        }

        return true;
    }

    public void SetEyeBiasValue(float value)
    {
        SetValue(ref _dichopticMovieSettings.EyeBiasValue, value);
    }

    public void SetBlobScaleValue(float value)
    {
        SetValue(ref _dichopticMovieSettings.BlobScaleValue, value);
    }

    public void SetBlobGreyColorValue(float value)
    {
        SetValue(ref _dichopticMovieSettings.BlobGreyColorValue, value);
    }

    public void SetLuminanceValue(float value)
    {
        SetValue(ref _dichopticMovieSettings.LuminanceValue, value);
    }

    public void SetBlobTimerValue(float value)
    {
        SetValue(ref _dichopticMovieSettings.BlobTimerValue, value);
    }

    public void SetRenderTextureResolution(int width, int height)
    {
        SetValue(ref _dichopticMovieSettings.RenderTextureWidth, width);
        SetValue(ref _dichopticMovieSettings.RenderTextureHeight, height);
    }

    public void SetShowFrameRate(bool value)
    {
        SetValue(ref _dichopticMovieSettings.ShowFrameRate, value);
    }

    public float GetEyeBiasValue()
    {
        return _dichopticMovieSettings.EyeBiasValue;
    }

    public float GetBlobScaleValue()
    {
        return _dichopticMovieSettings.BlobScaleValue;
    }

    public float GetBlobGreyColorValue()
    {
        return _dichopticMovieSettings.BlobGreyColorValue;
    }

    public float GetLuminanceValue()
    {
        return _dichopticMovieSettings.LuminanceValue;
    }

    public float GetBlobTimerValue()
    {
        return _dichopticMovieSettings.BlobTimerValue;
    }

    public int GetRenderTextureWidth()
    {
        return _dichopticMovieSettings.RenderTextureWidth;
    }

    public int GetRenderTextureHeight()
    {
        return _dichopticMovieSettings.RenderTextureHeight;
    }

    public bool GetShowFrameRate()
    {
        return _dichopticMovieSettings.ShowFrameRate;
    }

    // An unchanged value is not a change: showing the stored settings in the UI must never rewrite the file.
    private void SetValue<T>(ref T field, T value) where T : struct, IEquatable<T>
    {
        if (!field.Equals(value))
        {
            field = value;
            _saver.MarkDirty();
        }
    }

    private bool NormalizeRenderTextureResolution()
    {
        if (RenderResolutionPresets.FindIndex(_dichopticMovieSettings.RenderTextureWidth,
                _dichopticMovieSettings.RenderTextureHeight) >= 0)
        {
            return false;
        }

        _dichopticMovieSettings.RenderTextureWidth = DefaultRenderTextureWidth;
        _dichopticMovieSettings.RenderTextureHeight = DefaultRenderTextureHeight;
        return true;
    }

    private bool NormalizeLuminanceSetting()
    {
        if (_dichopticMovieSettings.LuminanceValueSpecified)
        {
            return false;
        }

        _dichopticMovieSettings.LuminanceValue = DefaultLuminance;
        _dichopticMovieSettings.LuminanceValueSpecified = true;
        return true;
    }
}
