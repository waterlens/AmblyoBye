using AmblyoBye.Gabor;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The Gabor page: the programme with its curve, or the laboratory, for the eye chosen at the top, or the guide.</summary>
    /// <remarks>It shows what the store and the programme report. Opening and leaving the page writes nothing.</remarks>
    public sealed class GaborTabView : TabView
    {
        private const float LineInset = 24f;
        private const int ProgramMode = 0;
        private const int LabMode = 1;
        private const int GuideMode = 2;

        private AppServices _services;
        private GaborTrainingStore _store;
        private UISelector _mode;
        private UISelector _eye;
        private GaborProgramView _program;
        private GaborLabView _lab;
        private GaborGuideView _guide;
        private bool _isShown;

        // Not stored: the page opens with the programme or the laboratory.
        private bool _showsGuide;

        public override void Build(RectTransform root, AppServices services)
        {
            if (services.GaborStore == null || services.GaborProgram == null)
            {
                UIBuilder.CreateLabel(root, "GaborUnavailable", PageGrid.Left, 340f, PageGrid.Width, 60f,
                    new LocText("知觉训练没有启动，请重新打开应用", "Gabor training did not start. Please open the app again."), UITheme.BodySize,
                    UITheme.TextSecondary, TextAlignmentOptions.Center);
                return;
            }

            _services = services;
            _store = services.GaborStore;
            _mode = ModeStrip.CreateModes(root, "GaborMode", new[]
                {
                    new LocText("智能疗程", "Program"), new LocText("自由实验", "Lab"), new LocText("指南", "Guide")
                }, new[] { "Program", "Lab", "Guide" }, ChooseMode);
            _eye = ModeStrip.CreateEyes(root, "GaborEye", eye => _store.SelectedEye = eye);
            ModeStrip.CreateLine(root);

            const float columnLine = (PageGrid.Left + PageGrid.HalfWidth + PageGrid.RightHalf) * 0.5f;
            UIBuilder.CreateDivider(root, "ColumnLine", columnLine, ModeStrip.Bottom + LineInset, 1f,
                UITheme.TabSize.y - ModeStrip.Bottom - LineInset * 2f);
            _program = new GaborProgramView(root, services, Begin);
            _lab = new GaborLabView(root, services, Begin);
            _guide = new GaborGuideView(root);
            Show(false);
        }

        public override void OnShown()
        {
            if (_store == null)
            {
                return;
            }

            if (!_isShown)
            {
                _isShown = true;
                _showsGuide = false;
                _store.Changed += OnStoreChanged;
            }

            Show(false);
        }

        public override void OnHidden()
        {
            if (_isShown)
            {
                _isShown = false;
                _store.Changed -= OnStoreChanged;
            }
        }

        private void OnDestroy()
        {
            OnHidden();
            _lab?.Destroy();
        }

        private void Update()
        {
            if (_isShown && _store.ShowsLab && !_showsGuide)
            {
                _lab.Tick();
            }
        }

        private void OnStoreChanged()
        {
            Show(true);
        }

        private void ChooseMode(int mode)
        {
            _showsGuide = mode == GuideMode;
            if (!_showsGuide)
            {
                _store.ShowsLab = mode == LabMode;
            }

            // The store only reports what is new to it, and the guide is not its business.
            Show(true);
        }

        private void Show(bool animated)
        {
            GaborEye eye = _store.SelectedEye;
            int mode = _showsGuide ? GuideMode : _store.ShowsLab ? LabMode : ProgramMode;
            _mode.SetSelected(mode, animated);

            // The guide is the same for every eye.
            _eye.gameObject.SetActive(mode != GuideMode);
            _eye.SetSelected((int)eye, animated);
            _program.IsVisible = mode == ProgramMode;
            _lab.IsVisible = mode == LabMode;
            _guide.IsVisible = mode == GuideMode;
            if (mode == LabMode)
            {
                _lab.Show(eye, animated);
            }
            else if (mode == ProgramMode)
            {
                _program.Show(eye);
            }
        }

        private void Begin(GaborSessionPlan plan)
        {
            // The arena closes the panel by itself.
            if (_services.Gabor == null || !_services.Gabor.Begin(plan))
            {
                _services.ShowToast?.Invoke(I18n.T("现在无法开始", "Cannot start now"), ToastKind.Warning);
            }
        }
    }
}
