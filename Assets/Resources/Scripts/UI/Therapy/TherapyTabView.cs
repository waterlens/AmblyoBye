using System;
using AmblyoBye.Core;
using AmblyoBye.Therapy;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The training page: what each eye sees, the goal, the stages, the prescriptions and the single values.</summary>
    /// <remarks>
    /// The page shows what the engine reports and never the other way round. Every Show method uses setters that raise no event, so
    /// opening, reading and leaving the page writes nothing; a value reaches the engine only from the handler of a click or a drag.
    /// </remarks>
    public sealed class TherapyTabView : TabView
    {
        private const float PollSeconds = 0.25f;

        // The lines of the page. Below the windows six rows stand side by side in both halves; the stages and prescriptions take the
        // room of the first three at the left, with their first line on the first row.
        private const float WindowsY = 24f;
        private const float NamesY = 309f;
        private const float LineY = 352f;
        private const float RowPitch = 63f;
        private const float FirstRow = PageGrid.LastRow - RowPitch * 5f;
        private const float StageHeight = 72f;
        private const float StagesY = FirstRow - TreatmentCard.FirstLine - TreatmentCard.LineHeight * 0.5f;
        private const float SlotsY = StagesY + StageHeight + UITheme.Gap;

        private const float GoalWidth = 512f;

        private static readonly AmblyopicEye[] Goals = { AmblyopicEye.Left, AmblyopicEye.Balanced, AmblyopicEye.Right };

        private static readonly LocText[] GoalNames =
        {
            new LocText("强化左眼", "Train left eye"), new LocText("双眼均衡", "Balanced"), new LocText("强化右眼", "Train right eye")
        };

        // In the order of TherapyStage.
        private static readonly LocText[] StageNames =
        {
            new LocText("初阶 适应唤醒", "Stage 1: Adapt"), new LocText("中阶 抗抑制强化", "Stage 2: Boost"),
            new LocText("高阶 融合巩固", "Stage 3: Fuse")
        };

        private AppServices _services;
        private DichopticController _therapy;
        private AppSettingsStore _settings;
        private RowUndo _rowUndo;

        private EyePreviewView _leftEye;
        private EyePreviewView _rightEye;
        private EyeBalanceView _balance;
        private MaskMotionView _motion;
        private UISelector _goal;
        private TreatmentCard[] _stages;
        private PrescriptionShelf _prescriptions;
        private TherapyOptionsView _options;
        private TreatmentRow[] _rows;
        private TreatmentRow _luminanceRow;
        private bool _isShown;
        private float _nextPoll;

        public override void Build(RectTransform root, AppServices services)
        {
            if (services.Therapy == null || services.Settings == null)
            {
                UIBuilder.CreateLabel(root, "TherapyUnavailable", PageGrid.Left, 340f, PageGrid.Width, 60f,
                    new LocText("训练功能没有启动，请重新打开应用", "Training did not start. Please open the app again."), UITheme.BodySize,
                    UITheme.TextSecondary, TextAlignmentOptions.Center);
                return;
            }

            _services = services;
            _therapy = services.Therapy;
            _settings = services.Settings;
            _rowUndo = new RowUndo(services);

            // A drag on a slider redraws its canvas in every frame. The rest of the panel stays out of it.
            BuildPictures(UIBuilder.CreateNestedCanvas(root, "TherapyPicturesCanvas", 0f, 0f, UITheme.TabSize.x, LineY));
            UIBuilder.CreateDivider(root, "Line", PageGrid.Left, LineY, PageGrid.Width);
            BuildRows(UIBuilder.CreateNestedCanvas(root, "TherapyValuesCanvas", 0f, 0f, UITheme.TabSize.x, UITheme.TabSize.y));
            BuildStages(root);
            _prescriptions = new PrescriptionShelf(root, services, PageGrid.Left, SlotsY, ChangeTreatment);
            _motion = new MaskMotionView(root, PageGrid.LastRow - RowPitch * 2f, isSmooth => _settings.SmoothMorph = isSmooth, _therapy.ShuffleMaskNow,
                () => _therapy.SetMaskMotionFrozen(!_therapy.IsMaskMotionFrozen));
            _options = new TherapyOptionsView(root, services, PageGrid.LastRow - RowPitch, PageGrid.LastRow);
            ShowEverything(false);
        }

        public override void OnShown()
        {
            if (_therapy == null)
            {
                return;
            }

            if (!_isShown)
            {
                _isShown = true;
                _therapy.ParametersChanged += OnParametersChanged;
                _therapy.MaskMotionChanged += OnMaskMotionChanged;
                _therapy.ClearViewChanged += OnOptionsChanged;
                _therapy.WarmUpChanged += OnOptionsChanged;
                _therapy.PreviewSourceChanged += ShowPreviewSource;
                _settings.Changed += OnSettingsChanged;
                if (_services.Profiles != null)
                {
                    _services.Profiles.Changed += OnProfilesChanged;
                }
            }

            ShowEverything(false);
        }

        public override void OnHidden()
        {
            if (!_isShown)
            {
                return;
            }

            Unsubscribe();
            _rowUndo.Flush();
            _prescriptions.CloseMenu();
        }

        private void OnDestroy()
        {
            if (_isShown)
            {
                Unsubscribe();
            }
        }

        private void Update()
        {
            if (!_isShown)
            {
                return;
            }

            _rowUndo.Tick();
            if (Time.unscaledTime < _nextPoll)
            {
                return;
            }

            // Four looks a second show every second of the countdown. Nothing is written while nothing changed.
            _nextPoll = Time.unscaledTime + PollSeconds;
            _options.ShowCountdown();
            ShowPreviewSource();
        }

        private void Unsubscribe()
        {
            _isShown = false;
            _therapy.ParametersChanged -= OnParametersChanged;
            _therapy.MaskMotionChanged -= OnMaskMotionChanged;
            _therapy.ClearViewChanged -= OnOptionsChanged;
            _therapy.WarmUpChanged -= OnOptionsChanged;
            _therapy.PreviewSourceChanged -= ShowPreviewSource;
            _settings.Changed -= OnSettingsChanged;
            if (_services.Profiles != null)
            {
                _services.Profiles.Changed -= OnProfilesChanged;
            }
        }

        // ---------------------------------------------------------------- Building

        private void BuildPictures(RectTransform canvas)
        {
            _leftEye = new EyePreviewView(canvas, "LeftEye", PageGrid.Left, WindowsY, NamesY, AmblyopicEye.Left);
            _rightEye = new EyePreviewView(canvas, "RightEye", PageGrid.Right - EyePreviewView.Width, WindowsY, NamesY, AmblyopicEye.Right);
            _balance = new EyeBalanceView(canvas, PageGrid.Center, WindowsY + EyePreviewView.Height * 0.5f, _therapy.Parameters.EyeBias);
            _goal = UIBuilder.CreateSegmented(canvas, "GoalSelector", PageGrid.Center - GoalWidth * 0.5f, NamesY - WordButton.Height * 0.5f, GoalWidth,
                WordButton.Height, GoalNames, -1, ChooseGoal);
        }

        private void BuildStages(RectTransform root)
        {
            _stages = new TreatmentCard[StageNames.Length];
            for (int i = 0; i < _stages.Length; i++)
            {
                var stage = (TherapyStage)i;
                _stages[i] = new TreatmentCard(root, "Stage" + stage, PageGrid.Left + i * TreatmentCard.Pitch, StagesY, StageHeight,
                    TreatmentCard.TextWidth, () => ApplyStage(stage));
                I18n.Bind(_stages[i].Title, StageNames[i]);
            }
        }

        private void BuildRows(RectTransform canvas)
        {
            _rows = new TreatmentRow[TreatmentValue.All.Length];
            for (int i = 0; i < _rows.Length; i++)
            {
                _rows[i] = new TreatmentRow(canvas, PageGrid.RightHalf, FirstRow + i * RowPitch - TreatmentRow.Height * 0.5f, TreatmentValue.All[i],
                    _therapy.Parameters, ChangeValue, CommitValue);
            }

            _luminanceRow = Array.Find(_rows, row => row.Value == TreatmentValue.Luminance);
            WordButton.Create(canvas, "ResetButton", PageGrid.RightHalf - UITheme.Pad, PageGrid.LastRow, 120f, new LocText("恢复默认", "Reset"), AskReset)
                .AlignLeft();
        }

        // ---------------------------------------------------------------- Showing

        private void ShowEverything(bool animated)
        {
            ShowTreatment(animated);
            _prescriptions.Refresh(_therapy.Parameters);
            ShowMotion(animated);
            _options.Show(animated);
            ShowPreviewSource();
        }

        private void ShowTreatment(bool animated)
        {
            TherapyParameters parameters = _therapy.Parameters;
            AmblyopicEye eye = TherapyText.GetTrainedEye(parameters.EyeBias);
            _balance.ShowShare(parameters.EyeBias, animated);
            _goal.SetSelected(Array.IndexOf(Goals, eye), animated);
            _prescriptions.ShowCurrent(parameters);
            ShowStages();
            foreach (TreatmentRow row in _rows)
            {
                row.Show(parameters);
            }

            _luminanceRow.Interactable = eye != AmblyopicEye.Balanced;
        }

        private void ShowStages()
        {
            bool hasActive = _therapy.TryGetActiveStage(out TherapyStage active);

            // The engine allows a little tolerance, but just beside the middle one eye is dimmed already.
            hasActive &= active != TherapyStage.Fusion || _therapy.AmblyopicEye == AmblyopicEye.Balanced;
            for (int i = 0; i < _stages.Length; i++)
            {
                var stage = (TherapyStage)i;
                TreatmentCard card = _stages[i];
                bool canApply = _therapy.CanApplyStage(stage);
                card.Button.Interactable = canApply;
                card.IsActive = hasActive && stage == active;
                if (canApply)
                {
                    card.ShowRatio(_therapy.GetStageParameters(stage).EyeBias);
                }
                else
                {
                    card.HideRatio();
                }
            }
        }

        private void ShowMotion(bool animated)
        {
            _motion.Show(_settings.SmoothMorph, _therapy.IsMaskMotionFrozen, animated);
        }

        private void ShowPreviewSource()
        {
            _leftEye.ShowPicture(_therapy.PreviewTexture, _therapy.GetPreviewMaterial(AmblyopicEye.Left), _therapy.PreviewAspect);
            _rightEye.ShowPicture(_therapy.PreviewTexture, _therapy.GetPreviewMaterial(AmblyopicEye.Right), _therapy.PreviewAspect);
        }

        private void OnParametersChanged()
        {
            ShowTreatment(true);
        }

        private void OnMaskMotionChanged()
        {
            ShowMotion(true);
        }

        private void OnOptionsChanged()
        {
            _options.Show(true);
        }

        private void OnProfilesChanged()
        {
            _prescriptions.Refresh(_therapy.Parameters);
        }

        private void OnSettingsChanged()
        {
            ShowMotion(true);
            _options.Show(true);
            ShowStages();
        }

        // ---------------------------------------------------------------- Changing

        private void ChangeTreatment(Action change, Func<LocText> describe)
        {
            _rowUndo.Forget();
            TreatmentChange undo = TreatmentChange.Begin(_services);
            change();

            // A selector has already moved its own pill. This shows what the engine made of the choice.
            ShowTreatment(true);
            undo.Announce(describe());
        }

        private void ChooseGoal(int index)
        {
            LocText name = GoalNames[index];
            ChangeTreatment(() => _therapy.SetAmblyopicEye(Goals[index]), () =>
            {
                string ratio = TherapyText.GetRatio(_therapy.Parameters.EyeBias);
                return new LocText($"已切换到「{name.Zh}」，{ratio}", $"Switched to “{name.En}”, {ratio}");
            });
        }

        private void ApplyStage(TherapyStage stage)
        {
            ChangeTreatment(() => _therapy.ApplyStage(stage), () => TherapyText.GetApplied(StageNames[(int)stage], _therapy.Parameters.EyeBias));
        }

        private void ChangeValue(TreatmentValue value, float number)
        {
            _rowUndo.Apply(value, number);
            ShowTreatment(true);
        }

        private void CommitValue()
        {
            _rowUndo.Commit();
            if (!_isShown)
            {
                _rowUndo.Flush();
            }
        }

        private void AskReset()
        {
            LocText values = TherapyText.GetAllValues(TherapyParameters.Default);
            _services.Confirm?.Invoke(new ConfirmRequest
            {
                Title = new LocText("恢复默认参数？", "Reset to the defaults?"),
                Message = I18n.T($"五项参数会换成默认值：{values.Zh}。保存的处方不变。",
                    $"All five values go back to the defaults: {values.En}. Saved presets stay as they are."),
                ConfirmLabel = new LocText("恢复默认", "Reset"),
                OnConfirm = () => ChangeTreatment(_therapy.ResetToDefaults, () => new LocText("已恢复默认参数", "Reset to the defaults"))
            });
        }
    }
}
