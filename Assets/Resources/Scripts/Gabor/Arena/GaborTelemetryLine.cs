using System.Globalization;
using System.Text;

namespace AmblyoBye.Gabor
{
    // A block as one line of JSON. JsonUtility knows neither null nor short names, and it only works on the main thread.
    internal static class GaborTelemetryLine
    {
        private const int Version = 1;
        private const int TypicalLength = 8192;

        // Local time with its distance to UTC.
        private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

        // Without a line break. Any thread.
        public static string Create(GaborTelemetryBlock block)
        {
            GaborBlock stimulus = block.Block;
            GaborBlockResult result = block.Result;
            var json = new StringBuilder(TypicalLength);

            json.Append('{');
            Add(json, "v", Version);
            AddText(json, "time", block.Time.ToString(TimeFormat, CultureInfo.InvariantCulture));
            AddText(json, "eye", GetName(block.Plan.Eye));
            AddText(json, "kind", GetName(block.Plan.Kind));
            Add(json, "session", block.Plan.SessionNumber);
            Add(json, "blockIndex", block.BlockIndex);
            Add(json, "cpd", stimulus.Cpd);
            Add(json, "flankerLambda", stimulus.FlankerLambda);
            Add(json, "flankerContrast", stimulus.FlankerContrast);
            Add(json, "durationWishMs", stimulus.DurationMs);
            Add(json, "flashFrames", block.FlashFrames);
            Add(json, "shownMs", result.ShownMs);
            Add(json, "longestFlashFrames", block.LongestFlashFrames);
            Add(json, "lateFlashes", block.LateFlashes);
            Add(json, "refreshHz", block.RefreshHz);
            Add(json, "renderScale", block.RenderScale);
            Add(json, "effectivePpd", block.PixelsPerDegree);
            Add(json, "maxSafeCpd", block.MaxSafeCpd);

            Add(json, "completed", block.IsCompleted);
            Add(json, "threshold", result.Threshold);
            Add(json, "sensitivity", 1f / result.Threshold);
            Add(json, "reliable", result.IsReliable);
            Add(json, "reversals", result.Reversals);
            AddReversals(json, block.ReversalContrasts);
            Add(json, "trials", result.Trials);
            Add(json, "correct", result.Correct);
            Add(json, "catchTrials", result.CatchTrials);
            Add(json, "catchCorrect", result.CatchCorrect);
            Add(json, "totalRepeats", GetRepeats(block.Trials));
            Add(json, "activeSeconds", result.ActiveSeconds);
            AddTrials(json, block.Trials);
            json.Append('}');
            return json.ToString();
        }

        private static int GetRepeats(GaborTelemetryTrial[] trials)
        {
            int repeats = 0;
            foreach (GaborTelemetryTrial trial in trials)
            {
                repeats += trial.Repeats;
            }

            return repeats;
        }

        private static void AddReversals(StringBuilder json, float[] contrasts)
        {
            AddName(json, "reversalContrasts");
            json.Append('[');
            for (int i = 0; i < contrasts.Length; i++)
            {
                json.Append(i > 0 ? "," : string.Empty).Append(GetNumber(contrasts[i]));
            }

            json.Append(']');
        }

        private static void AddTrials(StringBuilder json, GaborTelemetryTrial[] trials)
        {
            AddName(json, "trialsTrace");
            json.Append('[');
            for (int i = 0; i < trials.Length; i++)
            {
                GaborTelemetryTrial trial = trials[i];
                json.Append(i > 0 ? ",{" : "{");

                // Catch trials count here as well.
                Add(json, "n", i + 1);
                Add(json, "catch", trial.IsCatch);
                Add(json, "contrast", trial.Contrast);
                Add(json, "ori", trial.Orientation);
                Add(json, "target", trial.Target);
                Add(json, "answer", trial.Answer);
                Add(json, "ok", trial.IsCorrect);
                Add(json, "rtMs", trial.ReactionMs, "0.0");
                Add(json, "repeats", trial.Repeats);
                Add(json, "rev", trial.IsReversal);
                json.Append('}');
            }

            json.Append(']');
        }

        private static string GetName(GaborEye eye)
        {
            return eye == GaborEye.Left ? "left" : eye == GaborEye.Right ? "right" : "both";
        }

        private static string GetName(GaborSessionKind kind)
        {
            return kind == GaborSessionKind.Baseline ? "baseline" : kind == GaborSessionKind.Training ? "training" : "lab";
        }

        private static void Add(StringBuilder json, string name, int value)
        {
            AddName(json, name);
            json.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        // "R": reading it back gives the very same number.
        private static void Add(StringBuilder json, string name, float value, string format = "R")
        {
            AddName(json, name);
            json.Append(GetNumber(value, format));
        }

        private static void Add(StringBuilder json, string name, bool value)
        {
            AddName(json, name);
            json.Append(value ? "true" : "false");
        }

        // For texts without quotes or backslashes.
        private static void AddText(StringBuilder json, string name, string value)
        {
            AddName(json, name);
            json.Append('"').Append(value).Append('"');
        }

        private static void AddName(StringBuilder json, string name)
        {
            if (json[json.Length - 1] != '{')
            {
                json.Append(',');
            }

            json.Append('"').Append(name).Append("\":");
        }

        // JSON has no word for NaN and Infinity.
        private static string GetNumber(float value, string format = "R")
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? "null" : value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
