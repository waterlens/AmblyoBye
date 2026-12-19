using System;
using AmblyoBye.Media;
using AmblyoBye.Therapy;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>First row of the player bar: bare glyphs. Beside its upper left corner floats the small disc that recentres the screen.</summary>
    internal sealed class CinemaHudControls
    {
        // A name bubble takes the 48 px above its rect. From here it ends in the gap between the bar and the picture.
        private const float Top = 25f;
        private const float Height = 44f;

        // Hands are not steady, so the air above and below the glyphs counts as well: left, bottom, right, top.
        private static readonly Vector4 Reach = new Vector4(0f, -5f, 0f, -17f);

        private const float DiscSize = 30f;
        private const float DiscGap = 10f;
        private const float DiscGlyphSize = 18f;

        private readonly AppServices _services;
        private readonly CinemaHudCommands _commands;
        private readonly Action _onUsed;
        private readonly UIButton _volume;
        private readonly UIButton _back;
        private readonly UIButton _play;
        private readonly UIButton _forward;
        private readonly UIButton _previous;
        private readonly UIButton _next;
        private readonly UIButton _clearView;
        private readonly CinemaHudVolumePopover _popover;
        private UIIcon _playIcon;
        private bool _isDimmed;

        public CinemaHudControls(RectTransform parent, AppServices services, CinemaHudCommands commands, Action onUsed)
        {
            _services = services;
            _commands = commands;
            _onUsed = onUsed;

            // Between the three in the middle and the four on the right lies visibly more space than inside either group.
            _volume = CreateGlyph(parent, "HudVolumeButton", 5f, 64f, UIIcon.Volume, 26f, default, null);
            _back = CreateGlyph(parent, "HudBack10Button", 254f, 60f, UIIcon.Rewind, 32f, new LocText("快退 10 秒", "Back 10 s"),
                () => _commands.Step(-1));
            _play = CreateGlyph(parent, "HudPlayButton", 318f, 84f, UIIcon.Play, 46f, default, () => _commands.PressPlay());
            _forward = CreateGlyph(parent, "HudForward10Button", 406f, 60f, UIIcon.FastForward, 32f, new LocText("快进 10 秒", "Forward 10 s"),
                () => _commands.Step(1));
            _previous = CreateGlyph(parent, "HudPrevButton", 508f, 50f, UIIcon.PrevTrack, 24f, new LocText("上一集", "Previous"),
                () => _services.Playback.PlayPrevious());
            _next = CreateGlyph(parent, "HudNextButton", 558f, 50f, UIIcon.NextTrack, 24f, new LocText("下一集", "Next"),
                () => _services.Playback.PlayNext());
            _clearView = CreateGlyph(parent, "HudClearViewButton", 608f, 50f, UIIcon.Eye, 26f, new LocText("临时原画", "Clear view"),
                ToggleClearView);
            CreateGlyph(parent, "HudLibraryButton", 658f, 50f, UIIcon.Menu, 26f, new LocText("控制中心", "Control Center"),
                () => _services.OpenControlCenter?.Invoke(null));

            float discX = -DiscGap - DiscSize;
            UIBuilder.CreateSurface(parent, "RecenterDisc", discX, 0f, DiscSize, DiscSize, UITheme.BarGlass, DiscSize * 0.5f);
            const float inset = (DiscSize - DiscGlyphSize) * 0.5f;
            UIButton recenter = UIBuilder.CreateGlyphButton(parent, "HudRecenterButton", discX + inset, inset, DiscGlyphSize, DiscGlyphSize,
                UIIcon.Recenter, DiscGlyphSize, new LocText("重新居中", "Recenter"), Recenter, false);
            recenter.Clicked += onUsed;
            recenter.Clicked += ClosePopover;

            _popover = new CinemaHudVolumePopover(parent, services, commands, _volume, onUsed);
        }

        /// <summary>Somebody works with the popover. The bar must not leave.</summary>
        public bool IsInUse => _popover.IsInUse;

        public void ClosePopover()
        {
            _popover.Close();
        }

        /// <summary>The bar has just appeared under the ray, which did not come for the volume.</summary>
        public void IgnoreRestingRay()
        {
            _popover.IgnoreRestingRay();
        }

        /// <summary>Call in every frame while the bar can be used.</summary>
        public void Tick(float deltaTime)
        {
            _popover.Tick(deltaTime);
        }

        /// <summary>Brings every glyph up to date. Cheap when nothing has changed.</summary>
        public void Refresh()
        {
            MoviePlaybackController playback = _services.Playback;
            PlaybackState state = _commands != null ? playback.State : PlaybackState.Idle;
            bool hasMovie = state != PlaybackState.Idle;
            bool isOpen = state == PlaybackState.Preparing || state == PlaybackState.Playing || state == PlaybackState.Paused;
            _volume.Interactable = hasMovie;
            _back.Interactable = isOpen || state == PlaybackState.Ended;
            _play.Interactable = hasMovie;
            _forward.Interactable = isOpen;
            _previous.Interactable = hasMovie && playback.HasPrevious;
            _next.Interactable = hasMovie && playback.HasNext;
            RefreshPlay(state);

            DichopticController therapy = _services.Therapy;
            _clearView.Interactable = therapy != null && hasMovie;
            _clearView.IsSelected = therapy != null && therapy.IsClearViewActive;
            _popover.Refresh();
        }

        private UIButton CreateGlyph(RectTransform parent, string name, float x, float width, UIIcon icon, float size, LocText tooltip, Action onClick)
        {
            UIButton button = UIBuilder.CreateGlyphButton(parent, name, x, Top, width, Height, icon, size, tooltip, onClick, false);
            button.Surface.raycastPadding = Reach;
            button.Clicked += _onUsed;
            if (onClick != null)
            {
                // Like every click beside it. Only the volume glyph decides for itself.
                button.Clicked += ClosePopover;
            }

            return button;
        }

        private void RefreshPlay(PlaybackState state)
        {
            UIIcon icon;
            LocText tooltip;
            if (state == PlaybackState.Ended)
            {
                icon = UIIcon.Repeat;
                tooltip = new LocText("从头播放", "Play again");
            }
            else if (state == PlaybackState.Error)
            {
                icon = UIIcon.Refresh;
                tooltip = new LocText("重试", "Try again");
            }
            else if (_commands != null && _commands.IsRunning)
            {
                icon = UIIcon.Pause;
                tooltip = new LocText("暂停", "Pause");
            }
            else
            {
                icon = UIIcon.Play;
                tooltip = new LocText("播放", "Play");
            }

            if (icon != _playIcon)
            {
                _playIcon = icon;
                _play.SetIcon(icon);
                _play.SetTooltip(tooltip);
            }

            // Still a button while the file is being opened: it decides whether the movie will play then.
            bool isDimmed = state == PlaybackState.Preparing;
            if (isDimmed != _isDimmed)
            {
                _isDimmed = isDimmed;
                _play.SetIconColor(isDimmed ? UITheme.WithAlpha(UITheme.Glyph, UITheme.DisabledAlpha) : (Color?)null);
            }
        }

        private void ToggleClearView()
        {
            if (_services.Therapy != null)
            {
                _services.Therapy.ToggleTimedClearView();
            }
        }

        private void Recenter()
        {
            if (_services.Cinema != null)
            {
                _services.Cinema.Recenter();
                _services.ShowToast?.Invoke(I18n.T("已重新居中", "Recentered"), ToastKind.Success);
            }
        }
    }
}
