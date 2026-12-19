using System;
using AmblyoBye.Gabor;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The programme: what comes next with its one button at the left, the curve of the eye at the right.</summary>
    internal sealed class GaborProgramView
    {
        private const float TitleY = 148f;
        private const float LineY = 188f;
        private const float TrackY = 230f;
        private const float NumbersY = 376f;
        private const float StartWidth = 272f;
        private const float StartHeight = 56f;
        private const float QuietWidth = 224f;

        private readonly AppServices _services;
        private readonly Action<GaborSessionPlan> _onBegin;
        private readonly RectTransform _root;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _line;
        private readonly CourseTrack _track;
        private readonly KpiCardView _peak;
        private readonly KpiCardView _threshold;
        private readonly UIButton _main;
        private readonly UIButton _quiet;
        private readonly CsfCurveChartView _chart;
        private GaborEye _eye;
        private bool _isMainRetest;

        public GaborProgramView(Transform parent, AppServices services, Action<GaborSessionPlan> onBegin)
        {
            _services = services;
            _onBegin = onBegin;
            _root = UIBuilder.CreateNestedCanvas(parent, "GaborProgramCanvas", 0f, 0f, UITheme.TabSize.x, UITheme.TabSize.y);
            _title = UIBuilder.CreateLabel(_root, "GaborTitle", PageGrid.Left, TitleY - 20f, PageGrid.HalfWidth, 40f, string.Empty, UITheme.HeadingSize,
                bold: true);
            _line = UIBuilder.CreateLabel(_root, "GaborLine", PageGrid.Left, LineY - 16f, PageGrid.HalfWidth, 32f, string.Empty, UITheme.SecondarySize,
                UITheme.TextSecondary);
            _track = new CourseTrack(_root, PageGrid.Left, TrackY, PageGrid.HalfWidth - 48f);
            _peak = new KpiCardView(_root, "GaborPeak", PageGrid.Left, NumbersY, new LocText("峰值敏感度", "Peak CSF"));
            _threshold = new KpiCardView(_root, "GaborThreshold", PageGrid.Left + KpiCardView.Pitch, NumbersY, new LocText("最新阈值", "Latest threshold"));

            _main = UIBuilder.CreateButton(_root, "GaborStart", PageGrid.Left, PageGrid.LastRow - StartHeight * 0.5f, StartWidth, StartHeight,
                GaborText.Start, () => Begin(_isMainRetest), UIButtonStyle.Primary, UIIcon.Play);
            _quiet = WordButton.Create(_root, "GaborRetest", PageGrid.Left + StartWidth + UITheme.Pad, PageGrid.LastRow, QuietWidth, GaborText.Start,
                () => Begin(!_isMainRetest)).AlignLeft();
            _chart = new CsfCurveChartView(_root, TitleY, new Rect(PageGrid.RightHalf, 188f, PageGrid.HalfWidth, 502f));
        }

        public bool IsVisible
        {
            set => _root.gameObject.SetActive(value);
        }

        public void Show(GaborEye eye)
        {
            _eye = eye;
            GaborProgramStatus status = _services.GaborProgram.GetStatus(eye);
            ShowPlan(status);
            ShowNumbers(status);
            ShowButtons(status);
            _services.GaborStore.TryGetBaseline(eye, out GaborCsf baseline);
            _services.GaborStore.TryGetLatest(eye, out GaborCsf latest);
            _chart.Show(baseline, latest);
        }

        private void ShowPlan(GaborProgramStatus status)
        {
            bool isAssessment = IsAssessment(status);
            int sessions = _services.GaborStore.GetCompletedSessions(_eye);
            if (isAssessment)
            {
                I18n.Bind(_title, new LocText("基线测评", "Baseline CSF"));
                I18n.Bind(_line, GaborText.GetAssessment(GetMinutes(status.BlockCount - status.NextBlock)));
            }
            else
            {
                bool isCompleted = sessions >= status.SessionCount;
                I18n.Bind(_title, isCompleted
                    ? GaborText.GetCompletedTitle(sessions)
                    : GaborText.GetSessionTitle(status.Stage, status.SessionNumber, status.SessionCount));
                I18n.Bind(_line, GaborText.GetPrescription(status));
            }

            _track.Show(isAssessment ? -1 : sessions);
        }

        private void ShowNumbers(GaborProgramStatus status)
        {
            // A single block of an unfinished assessment says nothing yet.
            bool hasPeak = _services.GaborStore.TryGetLatest(_eye, out GaborCsf csf);
            bool hasThreshold = status.LatestThreshold > 0f;
            _peak.IsVisible = hasPeak;
            _threshold.IsVisible = hasPeak;
            if (!hasPeak)
            {
                return;
            }

            _peak.ShowValue(StatsText.GetLargeText(Mathf.RoundToInt(csf.PeakSensitivity).ToString(), default));
            _threshold.ShowValue(StatsText.GetLargeText(hasThreshold ? GaborText.GetPercent(status.LatestThreshold) : GaborText.None, default));
        }

        private void ShowButtons(GaborProgramStatus status)
        {
            bool isAssessment = IsAssessment(status);
            _isMainRetest = isAssessment || status.State == GaborProgramState.RecheckDue;
            LocText retest = GaborText.GetRetest(status);
            LocText training = GetTrainingWord(status);
            LocText assessment = status.NextBlock > 0
                ? GaborText.GetResume(status.NextBlock, status.BlockCount)
                : new LocText("开始测评", "Start assessment");
            _main.SetText(isAssessment ? assessment : _isMainRetest ? retest : training);
            _quiet.SetText(_isMainRetest ? training : retest);
            _quiet.gameObject.SetActive(!isAssessment);

            // Each name belongs to what the button does, whichever of the two it is.
            bool isRecheck = !isAssessment && _isMainRetest;
            _main.name = isRecheck ? "GaborRetest" : "GaborStart";
            _quiet.name = isRecheck ? "GaborStart" : "GaborRetest";
            _main.Interactable = _services.Gabor != null;
            _quiet.Interactable = _services.Gabor != null;
        }

        private static LocText GetTrainingWord(GaborProgramStatus status)
        {
            if (status.NextBlock > 0)
            {
                return GaborText.GetResume(status.NextBlock, status.BlockCount);
            }

            return status.State == GaborProgramState.Completed ? new LocText("巩固训练", "Keep training") : GaborText.Start;
        }

        // A person needs a little more than a minute for a block of the assessment, with the rest after it.
        private static int GetMinutes(int blocks)
        {
            return Mathf.Max((blocks * 6 + 4) / 5, 1);
        }

        private static bool IsAssessment(GaborProgramStatus status)
        {
            return status.State == GaborProgramState.NeedsBaseline || status.State == GaborProgramState.BaselineUnfinished;
        }

        private void Begin(bool isAssessment)
        {
            GaborProgram program = _services.GaborProgram;
            _onBegin(isAssessment ? program.CreateBaseline(_eye) : program.CreateTraining(_eye));
        }

        /// <summary>The 36 sessions as one slim track, with a gap where a new stage begins.</summary>
        private sealed class CourseTrack
        {
            private const float Gap = 6f;

            private static readonly int[] StageLengths = { 10, 14, 12 };

            private readonly GameObject _root;
            private readonly UIProgressBar[] _stages = new UIProgressBar[StageLengths.Length];

            public CourseTrack(Transform parent, float x, float y, float width)
            {
                RectTransform root = UIBuilder.CreateRect(parent, "GaborCourse", x, y, width, 4f);
                _root = root.gameObject;
                int total = 0;
                foreach (int length in StageLengths)
                {
                    total += length;
                }

                float perSession = (width - Gap * (StageLengths.Length - 1)) / total;
                float left = 0f;
                for (int i = 0; i < _stages.Length; i++)
                {
                    float stageWidth = perSession * StageLengths[i];
                    _stages[i] = UIBuilder.CreateProgressBar(root, "Stage" + (i + 1), left, 0f, stageWidth, 4f);
                    left += stageWidth + Gap;
                }
            }

            /// <param name="sessions">Completed ones. -1 hides the track.</param>
            public void Show(int sessions)
            {
                _root.SetActive(sessions >= 0);
                for (int i = 0; i < _stages.Length; i++)
                {
                    _stages[i].Value = Mathf.Clamp01(sessions / (float)StageLengths[i]);
                    sessions = Mathf.Max(sessions - StageLengths[i], 0);
                }
            }
        }
    }
}
