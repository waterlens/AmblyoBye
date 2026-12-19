using System;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One page of the Control Center: built on first use, faded in and out, told when it is visible. A fault of the page is logged
    /// and stays here; the panel, the other pages and the movie go on.
    /// </summary>
    internal sealed class ControlCenterUIPage
    {
        private readonly string _name;
        private readonly RectTransform _panel;
        private readonly AppServices _services;
        private readonly Func<GameObject, TabView> _addView;

        private TabView _view;
        private UIPanel _fade;
        private bool _isShown;

        public ControlCenterUIPage(string name, RectTransform panel, AppServices services, Func<GameObject, TabView> addView)
        {
            _name = name;
            _panel = panel;
            _services = services;
            _addView = addView;
        }

        /// <summary>Builds the page unless that has happened already. The panel has to be active.</summary>
        public void Prepare()
        {
            if (_fade != null)
            {
                return;
            }

            RectTransform root = CreateRoot();
            if (!Attempt(() =>
                {
                    _view = _addView(root.gameObject);
                    _view.Build(root, _services);
                }))
            {
                // Half a page would react in unforeseeable ways.
                _view = null;
                root.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(root.gameObject);
                root = CreateRoot();
                BuildApology(root);
            }

            _fade = UIPanel.Attach(root, startsOpen: false, scales: false);
        }

        /// <summary>The page becomes visible, or the panel with it opens again.</summary>
        public void Enter()
        {
            Prepare();
            _fade.Open(UITheme.HoverSeconds);
            if (!_isShown)
            {
                _isShown = true;
                if (_view != null)
                {
                    Attempt(_view.OnShown);
                }
            }
        }

        /// <summary>The panel closes. The page stays the selected one.</summary>
        public void Pause()
        {
            if (_isShown)
            {
                _isShown = false;
                if (_view != null)
                {
                    Attempt(_view.OnHidden);
                }
            }
        }

        /// <summary>Another page takes over.</summary>
        public void Leave()
        {
            Pause();
            if (_fade != null)
            {
                _fade.Close(UITheme.HoverSeconds);
            }
        }

        private RectTransform CreateRoot()
        {
            return UIBuilder.CreateNestedCanvas(_panel, _name, UITheme.RailWidth, UITheme.HeaderHeight, UITheme.TabSize.x, UITheme.TabSize.y);
        }

        private static void BuildApology(RectTransform root)
        {
            UIBuilder.CreateIcon(root, "FaultIcon", 572f, 284f, 40f, UIIcon.Warning, UITheme.Glyph);
            UIBuilder.CreateLabel(root, "FaultTitle", 316f, 344f, 552f, 40f, new LocText("这个页面打不开", "This page cannot be opened"),
                UITheme.HeadingSize, alignment: TMPro.TextAlignmentOptions.Center, bold: true);
            UIBuilder.CreateLabel(root, "FaultHint", 316f, 396f, 552f, 32f,
                new LocText("影片和其他页面照常可用，重新打开应用再试一次", "Everything else still works. Restart the app to try again."),
                UITheme.SmallSize, UITheme.TextSecondary, TMPro.TextAlignmentOptions.Center);
        }

        private bool Attempt(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("[AmblyoBye] " + _name + " failed: " + exception);
                return false;
            }
        }
    }
}
