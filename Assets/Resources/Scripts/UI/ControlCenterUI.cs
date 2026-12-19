using System;
using AmblyoBye.Core;
using AmblyoBye.Therapy;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The main panel: header, navigation rail, balance and one page at a time. It costs nothing while it is closed.</summary>
    public sealed class ControlCenterUI : MonoBehaviour
    {
        // The rail and the balance below it. Their words stand below the name of the app.
        private const float RailLeft = 8f;
        private const float RailItemWidth = 160f;

        // Between the edge of the panel and the hairlines.
        private const float Margin = 24f;

        // In the order of ControlCenterTab.
        private static readonly LocText[] TabNames =
        {
            new LocText("媒体库", "Library"),
            new LocText("分视", "Dichoptic"),
            new LocText("知觉", "Gabor"),
            new LocText("影院", "Cinema"),
            new LocText("统计", "Progress"),
        };

        private static readonly UIIcon[] TabIcons = { UIIcon.Library, UIIcon.Eye, UIIcon.Gabor, UIIcon.Cinema, UIIcon.Chart };

        private AppServices _services;
        private RectTransform _canvas;
        private UIPanel _panel;
        private UISelector _rail;
        private ControlCenterUIPage[] _pages;
        private TextMeshProUGUI _balance;
        private TextMeshProUGUI _balanceName;
        private bool _isBalanceOutdated;

        // Remembered until the app ends.
        private int _current;

        /// <summary>Raised when opening or closing starts.</summary>
        public event Action<bool> OpenChanged;

        public bool IsOpen => _panel != null && _panel.IsOpen;

        public static ControlCenterUI Create(Transform panelAnchor, AppServices services)
        {
            RectTransform canvas = UIBuilder.CreateWorldCanvas(panelAnchor, "ControlCenterCanvas", UITheme.ControlCenterSize,
                UITheme.PanelMetresPerPx, UITheme.ControlCenterOrder, new Vector2(0.5f, 0.5f));
            var controlCenter = canvas.gameObject.AddComponent<ControlCenterUI>();
            controlCenter.Build(canvas, services);
            return controlCenter;
        }

        /// <summary>Builds a page ahead of its first use, so that the panel opens without a hitch.</summary>
        public void Prepare(ControlCenterTab tab)
        {
            if (IsOpen)
            {
                return;
            }

            // Canvases and text have to be created on active objects. Nobody sees it: a closed panel is transparent.
            bool wasActive = _canvas.gameObject.activeSelf;
            _canvas.gameObject.SetActive(true);
            _pages[(int)tab].Prepare();
            _canvas.gameObject.SetActive(wasActive);
        }

        /// <summary>Does nothing while the Gabor arena is open: nothing may come between the viewer and the flashes.</summary>
        /// <param name="tab">null opens the last page.</param>
        public void Open(ControlCenterTab? tab = null)
        {
            if (_services.Gabor != null && _services.Gabor.IsOpen)
            {
                return;
            }

            bool isOpening = !IsOpen;
            if (isOpening)
            {
                if (_services.Cinema != null)
                {
                    _services.Cinema.PlacePanel();
                }

                _panel.Open();
            }

            ShowPage(tab.HasValue ? (int)tab.Value : _current);
            if (isOpening)
            {
                OpenChanged?.Invoke(true);
            }
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _pages[_current].Pause();
            _panel.Close();
            OpenChanged?.Invoke(false);
        }

        public void Toggle()
        {
            if (IsOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        /// <summary>For a viewer who comes back after a long break: the open page reads its data again, in front of the viewer.</summary>
        public void Refresh()
        {
            if (!IsOpen)
            {
                return;
            }

            if (_services.Cinema != null)
            {
                _services.Cinema.PlacePanel();
            }

            _pages[_current].Pause();
            _pages[_current].Enter();
        }

        private void Build(RectTransform canvas, AppServices services)
        {
            _services = services;
            _canvas = canvas;
            Vector2 size = UITheme.ControlCenterSize;
            UIBuilder.CreateGlass(canvas, "Glass", 0f, 0f, size.x, size.y);
            UIBuilder.CreateDivider(canvas, "HeaderLine", UITheme.RailWidth + Margin, UITheme.HeaderHeight,
                size.x - UITheme.RailWidth - Margin * 2f);

            UIBuilder.CreateLogo(canvas, "Logo", 22.4f, 23.9f, 26.2f);
            UIBuilder.CreateLabel(canvas, "AppName", 66f, 21f, 130f, 32f, "AmblyoBye", UITheme.SecondarySize, bold: true);

            _rail = UIBuilder.CreateNavRail(canvas, "Tab", RailLeft, 92f, RailItemWidth, 56f, 68f, TabNames, TabIcons, _current, ShowPage);
            for (int i = 0; i < TabNames.Length; i++)
            {
                // TabLibrary instead of Tab0, for the test hook.
                Transform item = _rail.transform.Find("Tab" + i);
                if (item != null)
                {
                    item.name = "Tab" + (ControlCenterTab)i;
                }
            }

            if (services.Therapy != null)
            {
                BuildBalance();
            }

            ControlCenterUIHeader.Create(canvas, services);
            _pages = new[]
            {
                new ControlCenterUIPage("LibraryPage", canvas, services, page => page.AddComponent<LibraryTabView>()),
                new ControlCenterUIPage("TherapyPage", canvas, services, page => page.AddComponent<TherapyTabView>()),
                new ControlCenterUIPage("GaborPage", canvas, services, page => page.AddComponent<GaborTabView>()),
                new ControlCenterUIPage("CinemaPage", canvas, services, page => page.AddComponent<CinemaTabView>()),
                new ControlCenterUIPage("StatsPage", canvas, services, page => page.AddComponent<ProgressStatsView>()),
            };

            _panel = UIPanel.Attach(canvas);
            services.OpenControlCenter = Open;
            services.CloseControlCenter = Close;
        }

        private void BuildBalance()
        {
            UIButton button = UIBuilder.CreateSurfaceButton(_canvas, "BalanceCard", RailLeft, 744f, RailItemWidth, 78f,
                () => ShowPage((int)ControlCenterTab.Therapy));
            UIBuilder.CreateLogo(button.Content, "BalanceLogo", 17.6f, 17.1f, 21.8f);
            _balance = UIBuilder.CreateLabel(button.Content, "BalanceValue", 58f, 12f, 96f, 32f, string.Empty, UITheme.SecondarySize, bold: true);
            _balanceName = UIBuilder.CreateLabel(button.Content, "BalanceName", 18f, 45f, 136f, 26f, string.Empty, UITheme.SmallSize,
                UITheme.TextSecondary);
            _services.Therapy.ParametersChanged += OnParametersChanged;
            _isBalanceOutdated = true;
        }

        private void ShowPage(int index)
        {
            if (index != _current)
            {
                _pages[_current].Leave();
                _current = index;
                _rail.SetSelected(index);
            }

            _pages[index].Enter();
        }

        private void Update()
        {
            // Runs only while the panel is open, so changes behind a closed panel are shown once.
            if (_isBalanceOutdated)
            {
                _isBalanceOutdated = false;
                ShowBalance();
            }
        }

        private void OnDestroy()
        {
            if (_balance != null && _services.Therapy != null)
            {
                _services.Therapy.ParametersChanged -= OnParametersChanged;
            }
        }

        private void OnParametersChanged()
        {
            _isBalanceOutdated = true;
        }

        private void ShowBalance()
        {
            DichopticController therapy = _services.Therapy;
            int left = therapy.LeftSharePercent;
            UIBuilder.SetPlainText(_balance, left + " : " + (100 - left));
            I18n.Bind(_balanceName, GetEyeText(therapy.AmblyopicEye));
        }

        private static LocText GetEyeText(AmblyopicEye eye)
        {
            switch (eye)
            {
                case AmblyopicEye.Left:
                    return new LocText("强化左眼", "Train left eye");
                case AmblyopicEye.Right:
                    return new LocText("强化右眼", "Train right eye");
                default:
                    return new LocText("双眼均衡", "Balanced");
            }
        }
    }
}
