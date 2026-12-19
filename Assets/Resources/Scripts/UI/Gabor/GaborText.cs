using System;
using System.Globalization;
using AmblyoBye.Gabor;

namespace AmblyoBye.UI
{
    /// <summary>Values and short lines of the Gabor pages in both languages.</summary>
    internal static class GaborText
    {
        /// <summary>No value yet.</summary>
        public const string None = "–";

        public static readonly LocText Start = new LocText("开始训练", "Start session");

        /// <summary>"3.2%". Below one percent the second decimal is the one that improves.</summary>
        public static string GetPercent(float contrast)
        {
            float percent = contrast * 100f;
            return percent.ToString(percent < 0.995f ? "0.00" : "0.0", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>The shortest way to write a round value.</summary>
        public static string GetAxisPercent(float contrast)
        {
            return (contrast * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>"3.0 cpd".</summary>
        public static string GetCpd(float cpd)
        {
            return cpd.ToString("0.0", CultureInfo.InvariantCulture) + " cpd";
        }

        public static LocText GetAssessment(int minutes)
        {
            return new LocText($"约 {minutes} 分钟", $"~{minutes} min");
        }

        public static LocText GetSessionTitle(int stage, int session, int count)
        {
            return new LocText($"阶段 {stage}，第 {session} / {count} 节", $"Stage {stage}, Session {session} / {count}");
        }

        public static LocText GetCompletedTitle(int sessions)
        {
            return new LocText($"疗程完成，{sessions} 节", $"Program complete, {sessions} sessions");
        }

        /// <summary>What the next session takes: "7 blocks, ~17 min".</summary>
        public static LocText GetPrescription(GaborProgramStatus status)
        {
            // Two and a half minutes for a block, with the rest after it.
            int blocks = status.BlockCount;
            int minutes = blocks * 5 / 2;
            return new LocText($"{blocks} 组，约 {minutes} 分钟", $"{blocks} blocks, ~{minutes} min");
        }

        /// <param name="nextBlock">From 0.</param>
        public static LocText GetResume(int nextBlock, int count)
        {
            return new LocText($"继续第 {nextBlock + 1} / {count} 组", $"Resume block {nextBlock + 1} / {count}");
        }

        /// <summary>The assessment when there is one already.</summary>
        public static LocText GetRetest(GaborProgramStatus status)
        {
            if (status.RetestNextBlock > 0)
            {
                string at = $"{status.RetestNextBlock + 1} / {status.RetestBlockCount}";
                return new LocText($"继续复测 {at}", $"Resume retest {at}");
            }

            return status.State == GaborProgramState.RecheckDue ? new LocText("复测", "Retest") : new LocText("重测基线", "Retest CSF");
        }

        /// <summary>"12 月 19 日" or "Dec 19".</summary>
        public static LocText GetDate(DateTime date)
        {
            return StatsText.GetDate(date.Month, date.Day);
        }
    }
}
