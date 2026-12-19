using System;
using System.Collections.Generic;
using System.Globalization;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Volume, speed and sound tracks above the volume glyph. A click on the glyph opens the panel until somebody clicks beside
    /// it: on the picture and around the bar that click does nothing else, on another glyph or a message it also does what they
    /// say. A ray that rests on the glyph opens the panel as well, but then it goes when the ray goes.
    /// </summary>
    internal sealed class CinemaHudVolumePopover
    {
        private const float Width = 376f;
        private const float GapToBar = 10f;
        private const float Pad = 8f;
        private const float RowHeight = 50f;
        private const float RowGap = 4f;

        // The glyphs of the rows stand exactly above the volume glyph of the bar.
        private const float GlyphX = 24f;
        private const float GlyphSize = 26f;

        // Where the track of the slider, the words of the lines and the picture format begin.
        private const float ValueX = 74f;
        private const float ValueEnd = 352f;
        private const float SpeedX = 64f;
        private const float LineX = ValueX - UITheme.Pad;
        private const float SpeedTop = Pad + RowHeight + RowGap;
        private const float TracksTop = SpeedTop + RowHeight + RowGap;
        private const float InfoHeight = 34f;
        private const int MaxTracks = 12;

        // How far away a click beside the panel still closes it.
        private const float Around = 2000f;

        private const float RestSeconds = 0.4f;
        private const float LeaveSeconds = 0.6f;

        // How long the ray has to be away before resting counts again.
        private const float ReturnSeconds = 0.25f;

        private static readonly LocText Mute = new LocText("静音", "Mute");
        private static readonly LocText Unmute = new LocText("取消静音", "Unmute");

        private readonly AppServices _services;
        private readonly CinemaHudCommands _commands;
        private readonly Action _onUsed;
        private readonly UIButton _glyph;
        private readonly UIPopover _popover;
        private readonly Graphic _outside;
        private readonly Graphic _beside;
        private readonly UIHoverSensor _hover;
        private readonly UIButton _mute;
        private readonly UISlider _slider;
        private readonly UISelector _speeds;
        private readonly Image _trackGlyph;
        private readonly List<UIButton> _tracks = new List<UIButton>();
        private readonly TextMeshProUGUI _info;
        private int _trackCount;
        private bool _isSilent;
        private float _height;

        // Opened by a click. Otherwise the panel follows the ray.
        private bool _isPinned;

        // The ray was on the glyph before resting there could mean anything.
        private bool _isRestIgnored;
        private float _restSeconds;
        private float _awaySeconds;

        public CinemaHudVolumePopover(RectTransform parent, AppServices services, CinemaHudCommands commands, UIButton glyph, Action onUsed)
        {
            _services = services;
            _commands = commands;
            _glyph = glyph;
            _onUsed = onUsed;
            _glyph.Clicked += Press;
            _popover = UIBuilder.CreatePopover(parent, "HudVolumePopover", Width, TracksTop + Pad);
            _popover.transform.localRotation = CinemaHudView.Upright;
            _popover.OpenChanged += OnOpenChanged;
            Transform outside = _popover.transform.Find("HudVolumePopoverOutside");
            _outside = outside != null ? outside.GetComponent<Graphic>() : null;

            // The area of the kit lies in front of everything, so it only covers the picture, see Place. This one covers the bar and
            // the room around it, but behind the glyphs and the track.
            _beside = UIBuilder.CreateHitArea(parent, "HudVolumePopoverBeside", -Around, 0f, UITheme.HudSize.x + Around * 2f,
                UITheme.HudSize.y + Around);
            _beside.raycastTarget = false;
            _beside.transform.SetAsFirstSibling();
            _beside.gameObject.AddComponent<ClickArea>().Clicked += Close;
            if (_commands != null)
            {
                _commands.ClosePopover = Close;
            }

            RectTransform content = _popover.Content;
            _hover = content.parent.gameObject.AddComponent<UIHoverSensor>();
            _mute = UIBuilder.CreateGlyphButton(content, "HudMuteButton", GlyphX - 13f, Pad, 52f, RowHeight, UIIcon.Volume, GlyphSize, Mute,
                ToggleMute, false);
            _mute.Clicked += _onUsed;
            _slider = UIBuilder.CreateSlider(content, "HudVolumeSlider", ValueX - 4f, Pad, ValueEnd - ValueX + 8f, RowHeight,
                new UISliderSpec { IsPlayback = true, Step = 0.01f, DeadZone = 8f, OnChanged = SetVolume });

            CreateRowGlyph(content, "SpeedGlyph", SpeedTop, UIIcon.Speed);
            _speeds = UIBuilder.CreateSegmented(content, "HudSpeedButton", SpeedX, SpeedTop, ValueEnd - SpeedX + 6f, RowHeight, GetSpeedTexts(), -1,
                SetSpeed);
            _trackGlyph = CreateRowGlyph(content, "TrackGlyph", TracksTop, UIIcon.AudioTrack);
            _trackGlyph.enabled = false;
            _info = UIBuilder.CreateLabel(content, "VideoInfo", ValueX, 0f, ValueEnd - ValueX, InfoHeight, string.Empty, UITheme.SmallSize,
                UITheme.TextHint);
        }

        /// <summary>Opened on purpose, or the volume is being dragged. A panel that only follows a resting ray leaves with the bar.</summary>
        public bool IsInUse => _slider.IsDragging || (_popover.IsOpen && _isPinned);

        public void Close()
        {
            _popover.Close();
        }

        /// <summary>Resting on the glyph opens nothing until the ray has left it and come back.</summary>
        public void IgnoreRestingRay()
        {
            _isRestIgnored = true;
            _restSeconds = 0f;
            _awaySeconds = 0f;
        }

        public void Tick(float deltaTime)
        {
            bool isOnGlyph = _glyph.IsHovered && _glyph.Interactable;
            if (_popover.IsOpen)
            {
                bool stays = _isPinned || _slider.IsDragging || isOnGlyph || _hover.IsHovered;
                _awaySeconds = stays ? 0f : _awaySeconds + deltaTime;
                if (_awaySeconds >= LeaveSeconds)
                {
                    Close();
                }

                return;
            }

            if (!isOnGlyph)
            {
                // A trembling ray at the edge of the glyph does not have to start again.
                _restSeconds = Mathf.Max(0f, _restSeconds - deltaTime);
                _awaySeconds += deltaTime;
                if (_awaySeconds >= ReturnSeconds)
                {
                    _isRestIgnored = false;
                }

                return;
            }

            _awaySeconds = 0f;
            if (_isRestIgnored)
            {
                return;
            }

            _restSeconds += deltaTime;
            if (_restSeconds >= RestSeconds)
            {
                Open(false);
            }
        }

        /// <summary>Cheap when nothing has changed.</summary>
        public void Refresh()
        {
            MoviePlaybackController playback = _services.Playback;
            if (playback == null)
            {
                return;
            }

            bool isSilent = playback.IsMuted || playback.Volume <= 0f;
            if (isSilent != _isSilent)
            {
                _isSilent = isSilent;
                ShowSilence(_glyph);
                ShowSilence(_mute);
            }

            if (!_glyph.Interactable)
            {
                Close();
            }

            if (_popover.IsOpen)
            {
                RefreshPanel(playback);
            }
        }

        private static LocText[] GetSpeedTexts()
        {
            var texts = new LocText[MoviePlaybackController.SpeedOptions.Length];
            for (int i = 0; i < texts.Length; i++)
            {
                string text = MoviePlaybackController.SpeedOptions[i].ToString("0.0#", CultureInfo.InvariantCulture);
                texts[i] = new LocText(text, text);
            }

            return texts;
        }

        private static Image CreateRowGlyph(RectTransform content, string name, float top, UIIcon icon)
        {
            return UIBuilder.CreateIcon(content, name, GlyphX, top + (RowHeight - GlyphSize) * 0.5f, GlyphSize, icon, UITheme.Glyph);
        }

        private void ShowSilence(UIButton button)
        {
            button.SetIcon(_isSilent ? UIIcon.Mute : UIIcon.Volume);
            button.IsSelected = _isSilent;
        }

        // While the panel is pinned, the area around it takes the click instead and closes it.
        private void Press()
        {
            if (_popover.IsOpen && _isPinned)
            {
                Close();
            }
            else
            {
                Open(true);
            }
        }

        private void Open(bool isPinned)
        {
            _isPinned = isPinned;
            _awaySeconds = 0f;

            // Nobody asked for a panel that follows the ray, so it must not swallow the next click on the picture.
            _beside.raycastTarget = isPinned;
            if (_outside != null)
            {
                _outside.raycastTarget = isPinned;
            }

            if (!_popover.IsOpen && _services.Playback != null)
            {
                RefreshPanel(_services.Playback);
                Place();
                _popover.Open(null);
            }
        }

        private void OnOpenChanged(bool isOpen)
        {
            _restSeconds = 0f;
            ReportTop(isOpen);
            if (isOpen)
            {
                _onUsed();
                return;
            }

            _beside.raycastTarget = false;
            if (_isPinned)
            {
                // Usually by a click on the glyph, and the ray is still there.
                IgnoreRestingRay();
                _onUsed();
            }
        }

        private void RefreshPanel(MoviePlaybackController playback)
        {
            _mute.SetTooltip(playback.IsMuted ? Unmute : Mute);
            if (!_slider.IsDragging)
            {
                _slider.SetWithoutNotify(playback.Volume);
            }

            _speeds.SetSelected(Array.IndexOf(MoviePlaybackController.SpeedOptions, playback.PlaybackSpeed), _popover.IsOpen);

            // Nothing is known about a file that is being opened. Usually it is like the one before, so the lines wait.
            if (playback.State != PlaybackState.Preparing)
            {
                RefreshLines(playback);
            }

            for (int i = 0; i < _trackCount; i++)
            {
                _tracks[i].IsSelected = i == playback.AudioTrackIndex;
                _tracks[i].Interactable = i < playback.AudioTrackCount;
            }
        }

        private void RefreshLines(MoviePlaybackController playback)
        {
            _trackCount = playback.AudioTrackCount > 1 ? Mathf.Min(playback.AudioTrackCount, MaxTracks) : 0;
            _trackGlyph.enabled = _trackCount > 0;
            for (int i = 0; i < Mathf.Max(_trackCount, _tracks.Count); i++)
            {
                if (i == _tracks.Count)
                {
                    AddTrack(i);
                }

                _tracks[i].gameObject.SetActive(i < _trackCount);
                if (i < _trackCount)
                {
                    _tracks[i].SetText(playback.GetAudioTrackLabel(i));
                }
            }

            string info = GetVideoInfo(playback);
            UIBuilder.SetPlainText(_info, info);
            float bottom = TracksTop + (_trackCount > 0 ? _trackCount * RowHeight : -RowGap);
            UIBuilder.Place(_info.rectTransform, ValueX, bottom, ValueEnd - ValueX, InfoHeight);
            float height = bottom + (info.Length > 0 ? InfoHeight : 0f) + Pad;
            if (height != _height)
            {
                _height = height;
                Place();
            }
        }

        private void AddTrack(int index)
        {
            UIButton line = UIBuilder.CreateButton(_popover.Content, "HudAudioTrackButton" + index, LineX, TracksTop + index * RowHeight,
                ValueEnd - LineX + 6f, RowHeight, default, () => SelectTrack(index), UIButtonStyle.Ghost).AlignLeft();
            line.Surface.SetMargin(3f, 4f);
            line.Surface.Radius = 21f;
            line.Clicked += _onUsed;
            _tracks.Add(line);
        }

        // Flat on the tilted bar, the upper part of the panel would be behind the picture. Its lower edge stays above the bar.
        private void Place()
        {
            var rect = (RectTransform)_popover.transform;
            UIBuilder.Place(rect, 0f, -GapToBar - _height, Width, _height);
            Vector3 up = CinemaHudView.Upright * Vector3.up;
            Vector3 position = rect.localPosition;
            position.y -= (1f - up.y) * _height * 0.5f;
            position.z = up.z * _height * 0.5f;
            rect.localPosition = position;
            if (_outside != null)
            {
                // Down to the upper edge of the bar.
                UIBuilder.Place(_outside.rectTransform, -Around, -Around, Around * 2f, Around + _height + GapToBar);
            }

            ReportTop(_popover.IsOpen);
        }

        private void ReportTop(bool isOpen)
        {
            if (_commands != null)
            {
                _commands.PopoverTop = isOpen ? GapToBar + _height : 0f;
            }
        }

        // Switched on in the Control Center.
        private string GetVideoInfo(MoviePlaybackController playback)
        {
            if (playback.VideoWidth <= 0 || _services.Cinema == null || !_services.Cinema.ShowVideoInfo)
            {
                return string.Empty;
            }

            string size = playback.VideoWidth + "×" + playback.VideoHeight;
            int frames = Mathf.RoundToInt(playback.VideoFrameRate);
            return frames > 0 ? size + I18n.T("，" + frames + " 帧", ", " + frames + " fps") : size;
        }

        private void SelectTrack(int index)
        {
            _services.Playback.SelectAudioTrack(index);
            Refresh();
        }

        private void SetSpeed(int index)
        {
            _services.Playback.PlaybackSpeed = MoviePlaybackController.SpeedOptions[index];
            _onUsed();
        }

        private void SetVolume(float value)
        {
            MoviePlaybackController playback = _services.Playback;
            playback.Volume = value;
            if (value > 0f && playback.IsMuted)
            {
                playback.IsMuted = false;
            }
        }

        private void ToggleMute()
        {
            _services.Playback.IsMuted = !_services.Playback.IsMuted;
        }

        /// <summary>Only takes clicks: movement and thumbstick go on to the sensor of the bar.</summary>
        [AddComponentMenu("")]
        private sealed class ClickArea : MonoBehaviour, IPointerClickHandler
        {
            public event Action Clicked;

            public void OnPointerClick(PointerEventData eventData)
            {
                Clicked?.Invoke();
            }
        }
    }
}
