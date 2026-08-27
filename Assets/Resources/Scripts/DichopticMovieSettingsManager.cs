using System;
using System.Xml.Serialization;

public class DichopticMovieSettingsManager
{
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
    }

    private const string SETTINGS_FILENAME = "DichopticMovieSettings.cfg";

    private DichopticMovieSettingsStruct _dichopticMovieSettings;

    public DichopticMovieSettingsManager(float eyeBiasValue, float blobScaleValue, float blobGreyColorValue,
        float blobTimerValue, float luminanceValue = DefaultLuminance)
    {
        _dichopticMovieSettings = new DichopticMovieSettingsStruct
        {
            EyeBiasValue = eyeBiasValue,
            BlobScaleValue = blobScaleValue,
            BlobGreyColorValue = blobGreyColorValue,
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
        if (NormalizeLuminanceSetting())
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

    public float GetLuminanceValue()
    {
        return _dichopticMovieSettings.LuminanceValue;
    }

    public float GetBlobTimerValue()
    {
        return _dichopticMovieSettings.BlobTimerValue;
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
