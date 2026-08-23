using System;
using System.Xml.Serialization;

public class DichopticMovieSettingsManager
{
    public const float DefaultBlobOpacity = 1f;
    public const float DefaultLuminance = 1f;

    [Serializable]
    public struct DichopticMovieSettingsStruct
    {
        public float EyeBiasValue;
        public float BlobScaleValue;
        public float BlobGreyColorValue;
        public float BlobOpacityValue;
        [XmlIgnore]
        public bool BlobOpacityValueSpecified;
        public float LuminanceValue;
        [XmlIgnore]
        public bool LuminanceValueSpecified;
        public float BlobTimerValue;
    }

    private const string SETTINGS_FILENAME = "DichopticMovieSettings.cfg";

    private DichopticMovieSettingsStruct _dichopticMovieSettings;

    public DichopticMovieSettingsManager(float eyeBiasValue, float blobScaleValue, float blobGreyColorValue,
        float blobTimerValue, float blobOpacityValue = DefaultBlobOpacity, float luminanceValue = DefaultLuminance)
    {
        _dichopticMovieSettings = new DichopticMovieSettingsStruct
        {
            EyeBiasValue = eyeBiasValue,
            BlobScaleValue = blobScaleValue,
            BlobGreyColorValue = blobGreyColorValue,
            BlobOpacityValue = blobOpacityValue,
            BlobOpacityValueSpecified = true,
            LuminanceValue = luminanceValue,
            LuminanceValueSpecified = true,
            BlobTimerValue = blobTimerValue,
        };
    }

    public void TryRestore()
    {
        if (!RestoreSettings())
        {
            StoreSettings();
        }
    }

    public void StoreSettings()
    {
        SettingsHandler.StoreSettings(SETTINGS_FILENAME, _dichopticMovieSettings);
    }

    public bool RestoreSettings()
    {
        DichopticMovieSettingsStruct tempStruct = new();
        if (!SettingsHandler.RestoreSettings(SETTINGS_FILENAME, ref tempStruct))
        {
            return false;
        }

        _dichopticMovieSettings = tempStruct;
        if (NormalizeBlobVisualSettings())
        {
            StoreSettings();
        }

        return true;
    }


    public void SetEyeBiasValue(float value)
    {
        _dichopticMovieSettings.EyeBiasValue = value;
        StoreSettings();
    }

    public void SetBlobScaleValue(float value)
    {
        _dichopticMovieSettings.BlobScaleValue = value;
        StoreSettings();
    }

    public void SetBlobGreyColorValue(float value)
    {
        _dichopticMovieSettings.BlobGreyColorValue = value;
        StoreSettings();
    }

    public void SetBlobOpacityValue(float value)
    {
        _dichopticMovieSettings.BlobOpacityValue = value;
        _dichopticMovieSettings.BlobOpacityValueSpecified = true;
        StoreSettings();
    }

    public void SetLuminanceValue(float value)
    {
        _dichopticMovieSettings.LuminanceValue = value;
        _dichopticMovieSettings.LuminanceValueSpecified = true;
        StoreSettings();
    }

    public void SetBlobTimerValue(float value)
    {
        _dichopticMovieSettings.BlobTimerValue = value;
        StoreSettings();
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

    public float GetBlobOpacityValue()
    {
        return _dichopticMovieSettings.BlobOpacityValue;
    }

    public float GetLuminanceValue()
    {
        return _dichopticMovieSettings.LuminanceValue;
    }

    public float GetBlobTimerValue()
    {
        return _dichopticMovieSettings.BlobTimerValue;
    }

    private bool NormalizeBlobVisualSettings()
    {
        bool settingsChanged = false;
        if (!_dichopticMovieSettings.BlobOpacityValueSpecified)
        {
            _dichopticMovieSettings.BlobOpacityValue = DefaultBlobOpacity;
            _dichopticMovieSettings.BlobOpacityValueSpecified = true;
            settingsChanged = true;
        }

        if (!_dichopticMovieSettings.LuminanceValueSpecified)
        {
            _dichopticMovieSettings.LuminanceValue = DefaultLuminance;
            _dichopticMovieSettings.LuminanceValueSpecified = true;
            settingsChanged = true;
        }

        return settingsChanged;
    }
}
