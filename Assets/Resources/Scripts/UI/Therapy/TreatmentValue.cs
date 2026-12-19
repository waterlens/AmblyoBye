using System;
using System.Globalization;
using AmblyoBye.Core;
using AmblyoBye.Therapy;

namespace AmblyoBye.UI
{
    /// <summary>One adjustable number of the treatment: how it is read, changed and written down.</summary>
    internal sealed class TreatmentValue
    {
        private const int MaxDecimals = 4;
        private const double OnGrid = 0.001;

        public static readonly TreatmentValue Bias =
            new TreatmentValue("Bias", new LocText("优势眼遮挡强度", "Strong-eye cover"), p => p.EyeBias, (t, v) => t.SetEyeBias(v))
            {
                Max = 1f, Step = 0.01f, Decimals = 2, CenterTick = 0.5f
            };

        public static readonly TreatmentValue Luminance =
            new TreatmentValue("Luminance", new LocText("优势眼底画面亮度", "Strong-eye light"), p => p.Luminance, (t, v) => t.SetLuminance(v))
            {
                Max = 1f, Step = 0.01f, DisplayScale = 100f, Unit = new LocText("%", "%")
            };

        public static readonly TreatmentValue BlobScale =
            new TreatmentValue("BlobScale", new LocText("斑块细腻度", "Blob detail"), p => p.BlobScale, (t, v) => t.SetBlobScale(v))
            {
                Max = TherapyParameters.MaxBlobScale, Step = 0.1f, Curve = 2f, Decimals = 1
            };

        public static readonly TreatmentValue BlobGrey =
            new TreatmentValue("BlobGrey", new LocText("遮罩底色深浅", "Blob shade"), p => p.BlobGrey, (t, v) => t.SetBlobGrey(v))
            {
                Max = TherapyParameters.MaxGrey, Step = 5f, IsGrey = true
            };

        public static readonly TreatmentValue MaskInterval =
            new TreatmentValue("MaskInterval", new LocText("斑块流动周期", "Blob cycle"), p => p.MaskIntervalSec, (t, v) => t.SetMaskInterval(v))
            {
                Min = TherapyParameters.MinIntervalSec, Max = TherapyParameters.MaxIntervalSec, Step = 0.5f, Decimals = 1,
                Unit = new LocText(" 秒", " s")
            };

        /// <summary>In the order of the page.</summary>
        public static readonly TreatmentValue[] All = { Bias, Luminance, BlobScale, BlobGrey, MaskInterval };

        private TreatmentValue(string name, LocText label, Func<TherapyParameters, float> read, Action<DichopticController, float> write)
        {
            Name = name;
            Label = label;
            Read = read;
            Write = write;
        }

        /// <summary>Object name of the row; its parts are called BiasMinus, BiasSlider and BiasPlus.</summary>
        public string Name { get; }

        public LocText Label { get; }

        public Func<TherapyParameters, float> Read { get; }

        public Action<DichopticController, float> Write { get; }

        public float Min { get; private set; }

        public float Max { get; private set; }

        public float Step { get; private set; }

        public float Curve { get; private set; } = 1f;

        public float? CenterTick { get; private set; }

        public int Decimals { get; private set; }

        public float DisplayScale { get; private set; } = 1f;

        public LocText Unit { get; private set; }

        /// <summary>Shows a strip from black to white instead of a filled track.</summary>
        public bool IsGrey { get; private set; }

        /// <summary>
        /// As many decimals as it takes not to look like a step of the slider when the stored value lies between two steps: 0.2827
        /// reads 0.283, so that going to 0.28 is a visible change.
        /// </summary>
        public int GetDecimals(float value)
        {
            if (IsOnGrid(value))
            {
                return Decimals;
            }

            for (int decimals = Decimals; decimals < MaxDecimals; decimals++)
            {
                if (!IsOnGrid(Math.Round((double)value * DisplayScale, decimals, MidpointRounding.AwayFromZero) / DisplayScale))
                {
                    return decimals;
                }
            }

            return MaxDecimals;
        }

        /// <summary>Label and number, as the row shows them.</summary>
        public LocText Describe(in TherapyParameters parameters)
        {
            float value = Read(parameters);
            return new LocText($"{Label.Zh} {Format(value, Unit.Zh)}", $"{Label.En} {Format(value, Unit.En)}");
        }

        public LocText DescribeChange(float from, float to)
        {
            return new LocText($"{Label.Zh}从 {Format(from, Unit.Zh)} 改为 {Format(to, Unit.Zh)}",
                $"{Label.En} changed from {Format(from, Unit.En)} to {Format(to, Unit.En)}");
        }

        private bool IsOnGrid(double value)
        {
            double units = (value - Min) / Step;
            return Math.Abs(units - Math.Round(units)) < OnGrid;
        }

        private string Format(float value, string unit)
        {
            int decimals = GetDecimals(value);
            double shown = Math.Round((double)value * DisplayScale, decimals, MidpointRounding.AwayFromZero);
            return shown.ToString("F" + decimals, CultureInfo.InvariantCulture) + unit;
        }
    }
}
