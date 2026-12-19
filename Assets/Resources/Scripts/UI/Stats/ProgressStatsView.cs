using AmblyoBye.Gabor;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The progress page with its two views: time spent training, and what the eye gained from the Gabor sessions.</summary>
    public sealed class ProgressStatsView : TabView
    {
        private DurationStatsView _duration;
        private GaborStatsView _gabor;
        private UISelector _mode;
        private UISelector _eye;
        private bool _isShown;

        // For the time the app runs: the page opens as it was left.
        private bool _showsGabor;

        public override void Build(RectTransform root, AppServices services)
        {
            _mode = ModeStrip.CreateModes(root, "StatsMode", new[] { new LocText("时长", "Duration"), new LocText("知觉", "Gabor") },
                new[] { "Duration", "Gabor" }, index => ShowView(index == 1));
            ModeStrip.CreateLine(root);

            RectTransform duration = UIBuilder.CreateStretched(root, "DurationStats");
            _duration = duration.gameObject.AddComponent<DurationStatsView>();
            _duration.Build(duration, services);
            if (services.GaborStore == null)
            {
                _mode.SetInteractable(1, false);
                return;
            }

            RectTransform gabor = UIBuilder.CreateStretched(root, "GaborStats");
            _gabor = new GaborStatsView(gabor, services);
            _eye = ModeStrip.CreateEyes(root, "StatsEye", _gabor.ShowEye);
            ShowView(false);
        }

        public override void OnShown()
        {
            if (_duration == null)
            {
                return;
            }

            _isShown = true;
            if (_gabor != null)
            {
                // The eye in training, whatever was looked at last time.
                _gabor.Open();
                _eye.SetSelected((int)_gabor.Eye, false);
            }

            ShowView(_showsGabor);
        }

        public override void OnHidden()
        {
            if (_isShown)
            {
                _isShown = false;
                _duration.OnHidden();
                _gabor?.Close();
            }
        }

        private void OnDestroy()
        {
            OnHidden();
        }

        private void ShowView(bool showsGabor)
        {
            _showsGabor = showsGabor && _gabor != null;
            _mode.SetSelected(_showsGabor ? 1 : 0, _isShown);
            _duration.gameObject.SetActive(!_showsGabor);
            if (_gabor != null)
            {
                _gabor.IsVisible = _showsGabor;
                _eye.gameObject.SetActive(_showsGabor);
            }

            if (_isShown && !_showsGabor)
            {
                _duration.OnShown();
            }
            else
            {
                _duration.OnHidden();
            }
        }
    }
}
