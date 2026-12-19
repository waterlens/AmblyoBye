using System;
using System.Globalization;
using AmblyoBye.Cinema;
using AmblyoBye.Core;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The cinema page: where the screen is, picture format, playback, brightness of the room and language.</summary>
    public sealed class CinemaTabView : TabView
    {
        // Two columns and two bands. Space and one hairline hold them together, nothing has a frame.
        private const float Left = 24f;
        private const float LeftWidth = 700f;
        private const float Right = 788f;
        private const float RightWidth = 372f;
        private const float Pitch = 180f;
        private const float OptionLeft = 124f;
        private const float OptionWidth = 420f;
        private const float OptionHeight = 52f;
        private const float SwitchHeight = 76f;
        private const float TitleSize = 24f;

        // How far the veil of the pointer reaches beyond the words.
        private const float Overhang = 12f;

        private const float ChipWidth = 156f;
        private const float ChipHeight = 50f;
        private const float MenuPad = 20f;
        private const float MenuLabelWidth = 72f;

        // In the order of CinemaScreenController.AmbientColors.
        private static readonly LocText[] AmbientNames =
        {
            new LocText("纯黑", "Black"),
            new LocText("暗场", "Dark"),
            new LocText("柔灰", "Soft gray"),
        };

        private AppServices _services;
        private CinemaTabViewPosture[] _postures;
        private UISelector _distance;
        private CustomValue _customDistance;
        private UIButton _nearer;
        private UIButton _farther;
        private UISelector _size;
        private CustomValue _customSize;
        private UISwitch _lock;
        private UISwitch _autoMatch;
        private TextMeshProUGUI _movieFormat;
        private UIButton _resolutionButton;
        private TextMeshProUGUI _resolution;
        private UIPopover _resolutionMenu;
        private RectTransform _resolutionAnchor;
        private UIButton[] _resolutionChips;
        private UISwitch _videoInfo;
        private UISwitch _autoNext;
        private CinemaTabViewRoom[] _rooms;
        private UISelector _language;

        public override void Build(RectTransform root, AppServices services)
        {
            _services = services;
            BuildScreenPosition(root);
            BuildPicture(root);
            UIBuilder.CreateDivider(root, "Line", Left, 522f, Right + RightWidth - Left);
            BuildRoom(root);
            BuildGeneral(root);
            BuildResolutionMenu(root);
        }

        public override void OnShown()
        {
            _services.Cinema.Changed += Refresh;
            _services.Settings.Changed += Refresh;
            I18n.LanguageChanged += Refresh;
            if (_services.Playback != null)
            {
                _services.Playback.MediaInfoChanged += ShowMovieFormat;
                _services.Playback.CurrentChanged += OnMovieChanged;
            }

            Refresh();
        }

        public override void OnHidden()
        {
            Unsubscribe();
            _resolutionMenu.Close();
        }

        private void OnDestroy()
        {
            if (_services != null)
            {
                Unsubscribe();
            }
        }

        private void Unsubscribe()
        {
            _services.Cinema.Changed -= Refresh;
            _services.Settings.Changed -= Refresh;
            I18n.LanguageChanged -= Refresh;
            if (_services.Playback != null)
            {
                _services.Playback.MediaInfoChanged -= ShowMovieFormat;
                _services.Playback.CurrentChanged -= OnMovieChanged;
            }
        }

        // ---------------------------------------------------------------------------------------------- build

        private void BuildScreenPosition(RectTransform root)
        {
            CreateTitle(root, "ScreenTitle", Left, 44f, new LocText("银幕位置", "Screen position"));

            // The last letter, not the edge of the click area, stands on the edge of the column.
            UIBuilder.CreateButton(root, "RecenterButton", Left + LeftWidth - 140f, 19f, 160f, 50f, new LocText("重新居中", "Recenter"), OnRecenter,
                icon: UIIcon.Recenter, iconSize: 22f);

            int[] pitches = AppSettingsStore.ViewingPitchOptions;
            _postures = new CinemaTabViewPosture[pitches.Length];
            for (int i = 0; i < pitches.Length; i++)
            {
                int degrees = pitches[i];

                // The selected posture can be chosen as well: that brings back a screen that was moved by hand.
                _postures[i] = CinemaTabViewPosture.Create(root, Left + i * Pitch, 82f, degrees, () => _services.Cinema.SetPitch(degrees));
            }

            float[] distances = AppSettingsStore.ScreenDistanceOptions;
            _distance = CreateOptions(root, "Distance", 302f, new LocText("观看距离", "Distance"),
                Array.ConvertAll(distances, metres => new LocText(Number(metres, "0.0") + " 米", Number(metres, "0.0") + " m")),
                index => _services.Cinema.SetDistance(distances[index]));
            _customDistance = new CustomValue(root, "DistanceValue", 302f);
            _nearer = UIBuilder.CreateGlyphButton(root, "DistanceMinus", 630f, 274f, 56f, 56f, UIIcon.Minus, 20f, new LocText("近一点", "Closer"),
                () => StepDistance(-1));
            _farther = UIBuilder.CreateGlyphButton(root, "DistancePlus", 686f, 274f, 56f, 56f, UIIcon.Plus, 20f, new LocText("远一点", "Farther"),
                () => StepDistance(1));

            float[] scales = AppSettingsStore.ScreenScaleOptions;
            _size = CreateOptions(root, "Size", 366f, new LocText("画面大小", "Size"),
                Array.ConvertAll(scales, scale => new LocText(Number(scale * 100f, "0") + "%", Number(scale * 100f, "0") + "%")),
                index => _services.Cinema.SetScale(scales[index]));
            _customSize = new CustomValue(root, "SizeValue", 366f);

            _lock = CreateSwitch(root, "LockSwitch", Left, 446f, LeftWidth, new LocText("锁定银幕位置", "Lock the screen"),
                isOn => _services.Cinema.SetLocked(isOn));
        }

        private void BuildPicture(RectTransform root)
        {
            CreateTitle(root, "PictureTitle", Right, 44f, new LocText("画面", "Picture"));
            _autoMatch = CreateSwitch(root, "AutoMatchSwitch", Right, 116f, RightWidth, new LocText("自动匹配原片比例", "Match the movie's shape"),
                isOn => _services.Cinema.SetAutoMatchSource(isOn));

            UIBuilder.CreateLabel(root, "MovieFormatTitle", Right, 197f, RightWidth, 26f, new LocText("当前影片", "Current movie"), UITheme.SmallSize,
                UITheme.TextSecondary);
            _movieFormat = UIBuilder.CreateLabel(root, "MovieFormat", Right, 225f, RightWidth, 30f, string.Empty, UITheme.SecondarySize);

            // Its words stand on the edge of the column, the veil of the pointer reaches a little further.
            _resolutionButton = UIBuilder.CreateSurfaceButton(root, "ResolutionButton", Right - Overhang, 298f, RightWidth + Overhang * 2f, 76f,
                () => _resolutionMenu.Toggle(_resolutionAnchor, UIPopoverSide.Below), UIButtonStyle.Secondary);
            UIBuilder.CreateLabel(_resolutionButton.Content, "ResolutionTitle", Overhang, 9f, 320f, 26f, new LocText("手动分辨率", "Manual resolution"),
                UITheme.SmallSize, UITheme.TextSecondary);
            _resolution = UIBuilder.CreateLabel(_resolutionButton.Content, "Resolution", Overhang, 37f, 320f, 30f, string.Empty, UITheme.SecondarySize);
            UIBuilder.CreateIcon(_resolutionButton.Content, "Chevron", Overhang + RightWidth - 24f, 26f, 24f, UIIcon.ChevronDown, UITheme.Glyph);

            _videoInfo = CreateSwitch(root, "VideoInfoSwitch", Right, 446f, RightWidth, new LocText("显示分辨率与帧率", "Show video details"),
                isOn => _services.Cinema.SetShowVideoInfo(isOn));
        }

        private void BuildRoom(RectTransform root)
        {
            CreateTitle(root, "RoomTitle", Left, 566f, new LocText("环境亮度", "Room brightness"));
            Color[] colors = CinemaScreenController.AmbientColors;
            _rooms = new CinemaTabViewRoom[AmbientNames.Length];
            for (int i = 0; i < AmbientNames.Length; i++)
            {
                int level = i;
                _rooms[i] = CinemaTabViewRoom.Create(root, "Ambient" + i, Left + i * Pitch, 602f, colors[i], AmbientNames[i],
                    () => _services.Cinema.SetAmbientLevel(level));
            }
        }

        private void BuildGeneral(RectTransform root)
        {
            _autoNext = CreateSwitch(root, "AutoNextSwitch", Right, 566f, RightWidth, new LocText("自动连播下一集", "Play the next episode"),
                isOn => _services.Settings.AutoPlayNext = isOn);

            // Each language in its own words: they need no title, and everybody finds the way back.
            _language = UIBuilder.CreateSegmented(root, "LanguageOption", Right, 614f, RightWidth, OptionHeight,
                new[] { new LocText("中文", "中文"), new LocText("English", "English") }, -1,
                index => I18n.SetLanguage(index == 0 ? UiLanguage.Chinese : UiLanguage.English));
            UIBuilder.CreateLabel(root, "Version", Right, 684f, RightWidth, 26f, "AmblyoBye " + Application.version, UITheme.SmallSize,
                UITheme.TextSecondary);
        }

        // One line per picture format. A menu of all thirteen sizes would be higher than the page.
        private void BuildResolutionMenu(RectTransform root)
        {
            RenderResolutionPreset[] presets = RenderResolutionPresets.All;
            _resolutionMenu = UIBuilder.CreatePopover(root, "ResolutionMenu", 680f, 256f);
            _resolutionChips = new UIButton[presets.Length];
            string shape = null;
            int row = -1;
            int column = 0;
            int columns = 0;
            for (int i = 0; i < presets.Length; i++)
            {
                string presetShape = GetShape(presets[i].Width, presets[i].Height);
                if (presetShape != shape)
                {
                    shape = presetShape;
                    row++;
                    column = 0;
                    UIBuilder.CreateLabel(_resolutionMenu.Content, "Format" + row, MenuPad, MenuPad + row * (ChipHeight + UITheme.Gap), MenuLabelWidth,
                        ChipHeight, shape, UITheme.SecondarySize, UITheme.TextSecondary);
                }

                int index = i;
                string text = Size(presets[i].Width, presets[i].Height);
                UIButton chip = UIBuilder.CreateButton(_resolutionMenu.Content, "Resolution" + presets[i].Width + "x" + presets[i].Height,
                    MenuPad + MenuLabelWidth + column * (ChipWidth + UITheme.Gap), MenuPad + row * (ChipHeight + UITheme.Gap), ChipWidth, ChipHeight,
                    new LocText(text, text), () => OnResolutionChosen(index), UIButtonStyle.Ghost);
                chip.Label.fontSizeMax = UITheme.SecondarySize;
                chip.Surface.Radius = ChipHeight * 0.5f;
                _resolutionChips[i] = chip;
                column++;
                columns = Mathf.Max(columns, column);
            }

            float width = MenuPad * 2f + MenuLabelWidth + columns * (ChipWidth + UITheme.Gap) - UITheme.Gap;
            _resolutionMenu.SetSize(width, MenuPad * 2f + (row + 1) * (ChipHeight + UITheme.Gap) - UITheme.Gap);

            // It ends where the button ends, instead of on the edge of the panel.
            var button = (RectTransform)_resolutionButton.transform;
            _resolutionAnchor = UIBuilder.CreateRect(button, "ResolutionAnchor", button.sizeDelta.x - width, 0f, width, button.sizeDelta.y);
        }

        private static void CreateTitle(RectTransform root, string name, float x, float centerY, LocText text)
        {
            UIBuilder.CreateLabel(root, name, x, centerY - 18f, 340f, 36f, text, TitleSize, bold: true);
        }

        private static UISelector CreateOptions(RectTransform root, string name, float centerY, LocText title, LocText[] options, Action<int> onChosen)
        {
            UIBuilder.CreateLabel(root, name + "Title", Left, centerY - 15f, OptionLeft - Left, 30f, title, UITheme.SecondarySize);
            return UIBuilder.CreateSegmented(root, name + "Option", OptionLeft, centerY - OptionHeight * 0.5f, OptionWidth, OptionHeight, options, -1,
                onChosen);
        }

        private static UISwitch CreateSwitch(RectTransform root, string name, float x, float centerY, float width, LocText text, Action<bool> onChanged)
        {
            return UIBuilder.CreateSwitchRow(root, name, x, centerY - SwitchHeight * 0.5f, width, SwitchHeight, text, default, false, onChanged);
        }

        // ---------------------------------------------------------------------------------------------- actions

        private void OnRecenter()
        {
            _services.Cinema.Recenter();
            _services.ShowToast(I18n.T("已重新居中", "Recentered"), ToastKind.Success);
        }

        // To the next full tenth of a metre, from any value.
        private void StepDistance(int direction)
        {
            float tenths = _services.Cinema.Distance * 10f;
            float next = direction > 0 ? Mathf.Floor(tenths + 0.01f) + 1f : Mathf.Ceil(tenths - 0.01f) - 1f;
            _services.Cinema.SetDistance(next / 10f);
        }

        private void OnResolutionChosen(int index)
        {
            _resolutionMenu.Close();
            _services.Cinema.SetRenderResolutionPreset(index);
        }

        private void OnMovieChanged(MovieEntry movie)
        {
            ShowMovieFormat();
        }

        // ---------------------------------------------------------------------------------------------- display

        private void Refresh()
        {
            CinemaScreenController cinema = _services.Cinema;
            foreach (CinemaTabViewPosture posture in _postures)
            {
                posture.IsSelected = posture.Degrees == cinema.Pitch;
            }

            float[] distances = AppSettingsStore.ScreenDistanceOptions;
            if (_customDistance.Show(!Select(_distance, distances, cinema.Distance)))
            {
                UIFormat.SetNumber(_customDistance.Label, cinema.Distance, 1, I18n.T(" 米", " m"));
            }

            _nearer.Interactable = cinema.Distance > distances[0] + 0.001f;
            _farther.Interactable = cinema.Distance < distances[distances.Length - 1] - 0.001f;

            if (_customSize.Show(!Select(_size, AppSettingsStore.ScreenScaleOptions, cinema.Scale)))
            {
                UIFormat.SetPercent(_customSize.Label, cinema.Scale);
            }

            _lock.SetValue(cinema.IsLocked);
            _autoMatch.SetValue(cinema.AutoMatchSource);
            _videoInfo.SetValue(cinema.ShowVideoInfo);
            ShowResolution(cinema);
            ShowMovieFormat();

            _autoNext.SetValue(_services.Settings.AutoPlayNext);
            _language.SetSelected(I18n.IsChinese ? 0 : 1);
            for (int i = 0; i < _rooms.Length; i++)
            {
                _rooms[i].IsSelected = i == cinema.AmbientLevel;
            }
        }

        // True when the value is one of the options.
        private static bool Select(UISelector selector, float[] options, float value)
        {
            int index = Array.FindIndex(options, option => Mathf.Abs(option - value) < 0.005f);
            selector.SetSelected(index);
            return index >= 0;
        }

        private void ShowResolution(CinemaScreenController cinema)
        {
            _resolutionButton.Interactable = !cinema.AutoMatchSource;

            int selected = cinema.RenderResolutionPresetIndex;
            for (int i = 0; i < _resolutionChips.Length; i++)
            {
                _resolutionChips[i].IsSelected = i == selected;
            }

            if (selected < 0)
            {
                I18n.Bind(_resolution, new LocText("选择分辨率", "Choose a resolution"));
                return;
            }

            RenderResolutionPreset preset = RenderResolutionPresets.All[selected];
            UIBuilder.SetPlainText(_resolution, Join(GetShape(preset.Width, preset.Height), Size(preset.Width, preset.Height)));
        }

        private void ShowMovieFormat()
        {
            MoviePlaybackController playback = _services.Playback;
            if (playback == null || playback.Current == null)
            {
                I18n.Bind(_movieFormat, new LocText("还没有播放影片", "No movie yet"));
                return;
            }

            int width = playback.VideoWidth;
            int height = playback.VideoHeight;
            if (width <= 0 || height <= 0)
            {
                I18n.Bind(_movieFormat, new LocText("正在读取", "Loading"));
                return;
            }

            string text = Join(Size(width, height), GetShape(width, height));
            if (playback.VideoFrameRate > 0f)
            {
                text = Join(text, Number(playback.VideoFrameRate, "0.##") + I18n.T(" 帧/秒", " fps"));
            }

            UIBuilder.SetPlainText(_movieFormat, text);
        }

        // Films are cut to slightly different sizes, so the names cover a small range.
        private static string GetShape(int width, int height)
        {
            float ratio = (float)width / height;
            if (ratio > 2.3f && ratio < 2.42f)
            {
                return "21:9";
            }

            if (IsNear(ratio, 16f / 9f))
            {
                return "16:9";
            }

            if (IsNear(ratio, 4f / 3f))
            {
                return "4:3";
            }

            if (IsNear(ratio, 1.6f))
            {
                return "16:10";
            }

            if (IsNear(ratio, 1.5f))
            {
                return "3:2";
            }

            if (IsNear(ratio, 9f / 16f))
            {
                return "9:16";
            }

            return Number(ratio, "0.##") + ":1";
        }

        private static bool IsNear(float ratio, float named)
        {
            return Mathf.Abs(ratio / named - 1f) < 0.015f;
        }

        private static string Join(string first, string second)
        {
            return first + I18n.T("，", ", ") + second;
        }

        private static string Size(int width, int height)
        {
            return width + " × " + height;
        }

        private static string Number(float value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>Takes over the pill at the end of a row of options while the value lies between two of them.</summary>
        private readonly struct CustomValue
        {
            private readonly GameObject _pill;

            public CustomValue(RectTransform root, string name, float centerY)
            {
                const float width = 82f;
                const float height = 42f;
                UISurface pill = UIBuilder.CreateSurface(root, name + "Pill", OptionLeft + OptionWidth + 3f, centerY - height * 0.5f, width, height,
                    UITheme.ActiveVeil, height * 0.5f);
                _pill = pill.gameObject;
                Label = UIBuilder.CreateLabel(pill.transform, name, 0f, 0f, width, height, string.Empty, UITheme.SecondarySize, UITheme.GlyphHover,
                    TextAlignmentOptions.Center, true);
                _pill.SetActive(false);
            }

            public TextMeshProUGUI Label { get; }

            /// <summary>Returns what it was given.</summary>
            public bool Show(bool isVisible)
            {
                _pill.SetActive(isVisible);
                return isVisible;
            }
        }
    }
}
