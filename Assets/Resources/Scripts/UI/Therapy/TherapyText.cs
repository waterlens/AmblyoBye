using System;
using System.Globalization;
using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Words for the numbers of the treatment. The bias is the share of the left eye, from 0 to 1.</summary>
    internal static class TherapyText
    {
        public static readonly LocText Undo = new LocText("撤销", "Undo");

        private const float BalancedBias = 0.5f;
        private const float SameValue = 1e-5f;

        // The name the store gives to the treatment from before the upgrade. Not typed by the user, so it is translated.
        private const string UpgradeProfileName = "升级前参数";

        public static AmblyopicEye GetTrainedEye(float bias)
        {
            if (bias > BalancedBias)
            {
                return AmblyopicEye.Left;
            }

            return bias < BalancedBias ? AmblyopicEye.Right : AmblyopicEye.Balanced;
        }

        public static int GetLeftPercent(float bias)
        {
            return Mathf.RoundToInt(bias * 100f);
        }

        /// <summary>"28 : 72", left eye first.</summary>
        public static string GetRatio(float bias)
        {
            int left = GetLeftPercent(bias);
            return $"{left} : {100 - left}";
        }

        /// <summary>The two values besides the ratio that tell prescriptions apart.</summary>
        public static LocText GetSummary(in TherapyParameters parameters)
        {
            string seconds = parameters.MaskIntervalSec.ToString(parameters.MaskIntervalSec < 9.95f ? "0.0" : "0", CultureInfo.InvariantCulture);
            int percent = Mathf.RoundToInt(parameters.Luminance * 100f);
            return new LocText($"亮度 {percent}%，{seconds} 秒", $"Light {percent}%, {seconds} s");
        }

        /// <summary>Ratio and summary in one line, for dialogs.</summary>
        public static LocText GetLongSummary(in TherapyParameters parameters)
        {
            string ratio = GetRatio(parameters.EyeBias);
            LocText summary = GetSummary(parameters);
            return new LocText($"{ratio}，{summary.Zh}", $"{ratio}, {summary.En}");
        }

        /// <summary>All five values with their labels, for dialogs.</summary>
        public static LocText GetAllValues(TherapyParameters parameters)
        {
            LocText[] texts = Array.ConvertAll(TreatmentValue.All, value => value.Describe(parameters));
            return new LocText(string.Join("，", Array.ConvertAll(texts, text => text.Zh)), string.Join(", ", Array.ConvertAll(texts, text => text.En)));
        }

        public static LocText GetApplied(LocText name, float bias)
        {
            string ratio = GetRatio(bias);
            return new LocText($"已应用「{name.Zh}」，{ratio}", $"“{name.En}” applied, {ratio}");
        }

        /// <summary>Equal as far as anybody can see. Switching to the other eye and back costs the last bit of the bias.</summary>
        public static bool IsSame(in TherapyParameters a, in TherapyParameters b)
        {
            return Mathf.Abs(a.EyeBias - b.EyeBias) < SameValue
                && Mathf.Abs(a.Luminance - b.Luminance) < SameValue
                && Mathf.Abs(a.BlobScale - b.BlobScale) < SameValue * 10f
                && Mathf.Abs(a.BlobGrey - b.BlobGrey) < SameValue * 100f
                && Mathf.Abs(a.MaskIntervalSec - b.MaskIntervalSec) < SameValue * 10f;
        }

        /// <summary>The name on a prescription card. Names typed by the user are the same in both languages.</summary>
        public static LocText GetProfileName(TherapyProfile profile, int index)
        {
            if (profile == null || string.IsNullOrEmpty(profile.Name))
            {
                return new LocText($"处方 {index + 1}", $"Preset {index + 1}");
            }

            return IsFromUpgrade(profile)
                ? new LocText(UpgradeProfileName, "Old settings")
                : new LocText(profile.Name, profile.Name);
        }

        /// <summary>The name says where the values come from, so it must not stay when they are replaced.</summary>
        public static bool IsFromUpgrade(TherapyProfile profile)
        {
            return profile != null && profile.Name == UpgradeProfileName;
        }

        /// <summary>Countdown without a leading zero: "2:10". The last second reads 0:01.</summary>
        public static string GetCountdown(int seconds)
        {
            return $"{seconds / 60}:{seconds % 60:00}";
        }
    }
}
